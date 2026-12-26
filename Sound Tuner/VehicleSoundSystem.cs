using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using Game;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using Newtonsoft.Json.Linq;
using Game.Audio;
using Game.Vehicles;
using Game.Prefabs.Effects;

namespace Sound_Tuner
{
    public partial class VehicleSoundSystem : GameSystemBase
    {
        private const int MaxMotorBindingDiagnostics = 512;

        private EntityQuery vehicles;
        private PrefabSystem prefabs;
        private static int unavailableOriginalCount;
        private static Entity firstUnavailableOriginalEntity;
        private static int firstUnavailableOriginalEffect;
        private static string firstUnavailableOriginalClip;
        private static float nextBindingDiagnosticFlush;
        private static string lastClassMetadataError;
        private static int s_bindingEpoch;

        private sealed class PlaybackOwnerBinding
        {
            public AudioManager Manager;
            public AudioSource Source;
            public Entity SourceEntity;
            public Entity OwnerEntity;
            public Entity OwnerPrefab;
            public Entity? TractionController;
            public int EffectIndex;
            public SFX Sfx;
            public AudioClip OriginalClip;
            public string OwnerName;
            public string Category;
            public string EffectiveCategory;
            public string AudioKey;
            public bool IsVehicle;
            public bool IsMotor;
            public bool VerifiedElectric;
            public int BindingEpoch;
        }

        private static readonly Dictionary<int, PlaybackOwnerBinding> playbackOwnerBindings =
            new Dictionary<int, PlaybackOwnerBinding>();

        private static readonly HashSet<string> reportedVehicleClassFallbacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> reportedVehicleAssetIdentities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> motorBindingDiagnostics = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        protected override void OnCreate()
        {
            base.OnCreate();
            prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            vehicles = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<PrefabData>() },
                Any = new[]
                {
                    ComponentType.ReadOnly<VehicleData>(),
                    ComponentType.ReadOnly<CarData>(),
                    ComponentType.ReadOnly<TrainData>(),
                    ComponentType.ReadOnly<BicycleData>(),
                    ComponentType.ReadOnly<AirplaneData>(),
                    ComponentType.ReadOnly<HelicopterData>()
                },
                Options = EntityQueryOptions.IncludePrefab
            });
        }

        // Prefabs must be loaded before the single startup inventory is collected.
        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (mode != GameMode.Game)
            {
                SetAssetAudioInventoryStatus("Load a city to discover vehicle assets.");
                return;
            }
            ClearPlaybackBindings();
            ClearVvvfDiagnosticState();
            VvvfAudioSynth.ResetSessionState();
            BeginVehicleSession();
            inventoryFlushAt = -1f;
            DiscoverEffectInventory();
            DiscoverSubscribedVehicles();
        }

        protected override void OnUpdate()
        {
            if (Game.SceneFlow.GameManager.instance.isGameLoading) return;
            FlushBindingDiagnostics();
            if (TakeAssetAudioInventoryRefreshRequest())
            {
                discoveryComplete = false; discoveryAttempts = 0; discoveryFrames = 0; discoveryPending = true;
                lastVehicleCandidates = lastVehicleFailures = lastVehicleSubscribed = lastVehicleBuiltin = lastVehicleUnknown = 0;
                lastVehicleScanError = null;
                SetAssetAudioInventoryStatus("Refreshing vehicle asset inventory.");
                DiscoverSubscribedVehicles();
                return;
            }
            // At most three startup attempts, spaced by frames; never a periodic scan.
            if (discoveryPending && !discoveryComplete && ++discoveryFrames >= 30)
            { discoveryFrames = 0; DiscoverSubscribedVehicles(); }
            if (effectInventoryPending && !effectInventoryReady && ++effectInventoryFrames >= 30)
            { effectInventoryFrames = 0; DiscoverEffectInventory(); }
            if (!ShouldFlushInventory(pendingEffectTargets || pendingClipChanges, UnityEngine.Time.realtimeSinceStartup)) return;
            if (pendingEffectTargets) { ExportEffectTargets(); SoundTunerSystem.RequestReload(); }
            if (!pendingClipChanges) return;
            pendingClipChanges = false;
            SaveVehicleInventory(false);
            SoundTunerSystem.RequestReload();
        }

        private void DiscoverSubscribedVehicles() => RunInitialDiscovery(ScanPackVehicles, SaveVehicleInventory);

        private void DiscoverEffectInventory()
        {
            if (effectInventoryReady || effectInventoryAttempts >= 3) return;
            effectInventoryAttempts++;
            try { effectInventoryReady = InventoryEffects(); }
            catch (Exception ex) { effectInventoryReady = false; Mod.DiagnosticWarning("Effect inventory: " + ex.Message); }
            effectInventoryPending = !effectInventoryReady && effectInventoryAttempts < 3;
            if (!effectInventoryPending && !effectInventoryReady)
                Mod.DiagnosticWarning("Effect inventory incomplete after bounded attempts; prior reference records retained.");
            if (effectInventoryReady) pendingEffectTargets = true;
        }

        private static bool IsUnownedAmbientOrInvalidSource(SFX sfx, Game.Effects.SourceInfo info)
        {
            if (info.m_Entity == Entity.Null || info.m_EffectIndex < 0)
                return true;
            string clipName = sfx?.m_AudioClip?.name;
            return !string.IsNullOrEmpty(clipName)
                && (clipName.StartsWith("zones_", StringComparison.OrdinalIgnoreCase)
                    || clipName.StartsWith("amb_", StringComparison.OrdinalIgnoreCase));
        }

        // Follow the actual ECS ownership links used by effects and rail controllers.
        private static Entity NextPlaybackOwner(EntityManager em, Entity entity)
        {
            if (em.HasComponent<Game.Common.Owner>(entity))
            {
                Entity owner = em.GetComponentData<Game.Common.Owner>(entity).m_Owner;
                if (owner != Entity.Null && owner != entity && em.Exists(owner)) return owner;
            }
            if (em.HasComponent<Controller>(entity))
            {
                Entity controller = em.GetComponentData<Controller>(entity).m_Controller;
                if (controller != Entity.Null && controller != entity) return controller;
            }
            return Entity.Null;
        }

        // A temporary object gets its motion and prefab identity from the original, as in AudioManager.
        private static Entity PlaybackEntity(EntityManager em, Entity entity)
        {
            if (em.HasComponent<Game.Tools.Temp>(entity))
            {
                Entity original = em.GetComponentData<Game.Tools.Temp>(entity).m_Original;
                if (original != Entity.Null && em.Exists(original)) return original;
            }
            return entity;
        }

        private static Entity RailController(EntityManager em, Entity entity)
        {
            if (!em.HasComponent<Controller>(entity)) return Entity.Null;
            Entity controller = em.GetComponentData<Controller>(entity).m_Controller;
            if (controller == Entity.Null || controller == entity || !em.HasComponent<PrefabRef>(controller)) return Entity.Null;
            Entity prefab = em.GetComponentData<PrefabRef>(controller).m_Prefab;
            return em.HasComponent<TrainData>(prefab) ? controller : Entity.Null;
        }

        // Preserve the emitting carriage. Only missing traction may inherit from its consist.
        internal static bool ResolveElectricRailTraction(EntityManager em, Entity owner, Entity prefab, out Entity railPrefab)
        {
            railPrefab = Entity.Null;
            for (int depth = 0; depth < 8; depth++)
            {
                if (em.HasComponent<TrainData>(prefab))
                {
                    if (railPrefab == Entity.Null) railPrefab = prefab;
                    var energy = em.GetComponentData<TrainData>(prefab).m_EnergyType;
                    if (energy != 0) return (energy & EnergyTypes.Electricity) != 0;
                }
                Entity next = RailController(em, owner);
                if (next == Entity.Null) next = NextPlaybackOwner(em, owner);
                if (next == Entity.Null || !em.Exists(next)) break;
                owner = next;
                prefab = em.HasComponent<PrefabRef>(owner) ? em.GetComponentData<PrefabRef>(owner).m_Prefab : Entity.Null;
            }
            return false;
        }

        private static void ReportMotorBinding(string owner, string category, string clip, Game.Effects.SourceInfo info, string reason, bool verifiedElectric, string tractionSource = "not-applicable")
        {
            if (Mod.Settings?.EnableVvvfDiagnostics != true || motorBindingDiagnostics.Count >= MaxMotorBindingDiagnostics) return;
            string key = (owner ?? "<unresolved>") + "|" + (category ?? "<none>") + "|" + clip + "|" + info.m_EffectIndex + "|" + reason + "|" + verifiedElectric + "|" + tractionSource;
            if (motorBindingDiagnostics.Add(key))
                Mod.log.Info("[VVVF source binding] owner=" + (owner ?? "<unresolved>")
                    + " category=" + (category ?? "<none>")
                    + " original=" + clip
                    + " entity=" + info.m_Entity
                    + " effectIndex=" + info.m_EffectIndex
                    + " gameElectric=" + verifiedElectric + " tractionSource=" + tractionSource
                    + " beta=" + (Mod.Settings?.EnableVvvfBeta == true)
                    + " reason=" + reason);
        }

        internal static string DescribeNativeMotor(Entity entity)
        {
            // Called only for the bounded diagnostic scene sample, never for each audio frame.
            int count = 0, playing = 0, patterned = 0;
            foreach (var binding in playbackOwnerBindings.Values)
            {
                if (binding.OwnerEntity != entity || !binding.IsMotor || binding.Source == null) continue;
                count++;
                if (!binding.Source.isPlaying) continue;
                playing++;
                if (VvvfAudioSynth.TryGetPitchRatio(binding.Source, binding.OwnerName, binding.AudioKey, out _)) patterned++;
            }
            return " nativeMotors=" + count + " playingMotors=" + playing + " withPattern=" + patterned;
        }

        private static void ClearVvvfDiagnosticState()
        {
            motorBindingDiagnostics.Clear();
            effectDiagnostics.Clear();
        }

        public static void Identify(Game.Audio.AudioManager __instance, AudioSource __0, Game.Effects.SourceInfo __7, Game.Prefabs.Effects.SFX __1, bool __result)
        {
            if (__0 == null) return;
            if (!__result)
            {
                // The game already removed this emitter. Never bind it again during fade-out.
                SoundPlaybackHarmonyPatches.ForgetSource(__0, released: true);
                return;
            }
            if (__1?.m_AudioClip == null || __7.m_Entity == Entity.Null)
            {
                InvalidatePlaybackAndVvvf(__0);
                return;
            }
            // BindSource also handles verified direct rail sources (effect index -1).
            if (BindSource(__instance, __0, __1, __7)) return;
            if (IsUnownedAmbientOrInvalidSource(__1, __7))
            {
                InvalidatePlaybackAndVvvf(__0);
                return;
            }
            if (__1?.m_AudioClip != null && SoundPlaybackHarmonyPatches.HandleUnresolvedRailOwner(
                __0, __1.m_AudioClip, __7.m_Entity.ToString(), __7.m_EffectIndex)) return;
            var entity = __7.m_Entity;
            string name = null;
            if (__instance.EntityManager.HasComponent<PrefabRef>(entity))
            {
                var reference = __instance.EntityManager.GetComponentData<PrefabRef>(entity);
                if (__instance.World.GetExistingSystemManaged<PrefabSystem>().TryGetPrefab(reference, out PrefabBase prefab))
                    name = __instance.World.GetExistingSystemManaged<PrefabSystem>().GetPrefabName(reference.m_Prefab);
            }
            if (name != null && ObserveVehicleClip(name, __1.m_AudioClip, out string category))
            {
                VvvfAudioSynth.UnbindSource(__0);
                SoundPlaybackHarmonyPatches.BindVehicle(__0, name, category, __1.m_AudioClip);
            }
            else
            {
                InvalidatePlaybackAndVvvf(__0);
                SoundPlaybackHarmonyPatches.ApplyToSource(__0);
            }
        }

        protected override void OnDestroy()
        {
            ClearPlaybackBindings();
            ClearVvvfDiagnosticState();
            VvvfAudioSynth.ResetSessionState();
            FlushBindingDiagnostics(true);
            effectTargets.Clear(); arrivalRuleTargets.Clear(); effectInventoryReady = false; pendingEffectTargets = false; effectInventoryPending = false;
            origins.Clear();
            assetOwnersByIdentity.Clear();
            inventory.Clear();
            observed.Clear();
            SoundpackCatalog.ClearDiscoveredClips();
            vanillaVehicleClips.Clear();
            vanillaVehicleSpeedProfiles.Clear();
            pendingClipChanges = false;
            SetAssetAudioInventoryStatus("Waiting for a city to load.");
            base.OnDestroy();
        }

        private static string[] Groups(string category, params string[] values) =>
            values.Where(v => v != null).Select(v => category + "/" + v).ToArray();

        private static readonly HashSet<string> PassengerClasses = new HashSet<string>(new[] { "City Car", "Hatchback", "Minivan", "Sedan", "Sports Car", "Pickup", "SUV", "Muscle Car" });

        private static Dictionary<string, string[]> ReadClasses()
        {
            string path = Path.Combine(Path.GetDirectoryName(Mod.SubscribedModsPath), "..", "..", "ModsData", "VehicleController", "vehicleClasses.json");
            string json;
            if (File.Exists(path)) json = File.ReadAllText(path);
            else using (var reader = new StreamReader(typeof(VehicleSoundSystem).Assembly.GetManifestResourceStream("SoundTuner.VehicleClasses.json"))) json = reader.ReadToEnd();
            return JArray.Parse(json).SelectMany(c => ((JArray)c["Prefabs"]).Select(p => new { Prefab = (string)p, Class = (string)c["Name"] })).GroupBy(p => p.Prefab).ToDictionary(g => g.Key, g => g.Select(p => p.Class).Distinct().ToArray());
        }

        private static Origin ReadOrigin(PrefabBase prefab)
        {
            var asset = prefab.asset;
            string id = asset == null ? null : asset.id.guid.ToString();
            var origin = ResolveOrigin(prefab.isSubscribedMod, prefab.isBuiltin, id, asset?.path);
            string databaseRoot = asset?.database?.rootPath;
            if (!string.IsNullOrEmpty(databaseRoot) && string.IsNullOrEmpty(origin.Subscription))
            {
                var fromDatabase = ResolveOrigin(prefab.isSubscribedMod, prefab.isBuiltin, id, databaseRoot);
                if (fromDatabase.Kind == "Subscribed" && !string.IsNullOrEmpty(fromDatabase.Subscription)) origin = fromDatabase;
                else if (origin.Kind == "Unknown" && !string.IsNullOrEmpty(asset?.path) && !Path.IsPathRooted(asset.path))
                    origin = ResolveOrigin(false, false, id, Path.Combine(databaseRoot, asset.path));
            }
            if (origin.Kind == "Subscribed" && string.IsNullOrWhiteSpace(origin.Subscription)) origin.Kind = "Unknown";
            return origin;
        }

        private Dictionary<string, string[]> classTable;

        private bool ScanPackVehicles()
        {
            lastVehicleCandidates = lastVehicleFailures = lastVehicleSubscribed = lastVehicleBuiltin = lastVehicleUnknown = 0;
            lastVehicleScanError = null;
            try { classTable = ReadClasses(); lastClassMetadataError = null; }
            catch (Exception ex)
            {
                classTable = new Dictionary<string, string[]>();
                if (!string.Equals(lastClassMetadataError, ex.Message, StringComparison.Ordinal))
                {
                    lastClassMetadataError = ex.Message;
                    Mod.DiagnosticWarning("Vehicle class metadata unavailable; component classification retained: " + ex.Message);
                }
            }
            int candidates = 0, failed = 0;
            string firstFailure = null;
            using (var entities = vehicles.ToEntityArray(Allocator.Temp))
                foreach (var entity in entities)
                {
                    candidates++;
                    try { RegisterVehicle(entity); }
                    catch (Exception ex) { failed++; if (firstFailure == null) firstFailure = entity + " " + ex.Message; }
                }
            int subscribed = inventory.Count(v => v.Value.Subscribed);
            int builtin = inventory.Count(v => origins.TryGetValue(v.Key, out var origin) && origin.Kind == "Builtin");
            int unknown = inventory.Count(v => !origins.TryGetValue(v.Key, out var origin) || origin.Kind == "Unknown");
            lastVehicleCandidates = candidates; lastVehicleFailures = failed; lastVehicleSubscribed = subscribed;
            lastVehicleBuiltin = builtin; lastVehicleUnknown = unknown;
            bool complete = candidates > 0 && failed == 0;
            string summary = "[Vehicle discovery] attempt=" + discoveryAttempts + "/3 candidates=" + candidates + " subscribedConfirmed=" + subscribed +
                " builtin=" + builtin + " unknown=" + unknown + " registered=" + inventory.Count + " failed=" + failed + " complete=" + complete +
                " path=" + IndexPath + (firstFailure == null ? "" : " sampleFailure=" + firstFailure);
            if (failed == 0) Mod.DiagnosticInfo(summary); else Mod.DiagnosticWarning(summary);
            if (candidates == 0) return false;
            SoundTunerSystem.RequestReload();
            return failed == 0;
        }

        private void RegisterVehicle(Unity.Entities.Entity entity)
        {
            if (!prefabs.TryGetPrefab(entity, out PrefabBase prefab)) throw new InvalidOperationException("Prefab not ready");
            if (classTable == null) classTable = new Dictionary<string, string[]>();
            string prefabName = prefabs.GetPrefabName(entity);
            if (!classTable.TryGetValue(prefabName, out var classes)) classes = Array.Empty<string>();
            var origin = ReadOrigin(prefab);
            string category = "Other";
            bool electricTraction = false;
            string[] groups = Array.Empty<string>();
            if (EntityManager.HasComponent<TrainData>(entity))
            {
                var train = EntityManager.GetComponentData<TrainData>(entity);
                electricTraction = (train.m_EnergyType & Game.Vehicles.EnergyTypes.Electricity) != 0;
                category = CategoryForTrackType(train.m_TrackType);
                if (category == "Tram") groups = Groups(category, "Engine", "Rolling");
                else if (category != "Train")
                {
                    bool electric = (train.m_EnergyType & Game.Vehicles.EnergyTypes.Electricity) != 0;
                    bool fuel = (train.m_EnergyType & Game.Vehicles.EnergyTypes.Fuel) != 0;
                    groups = Groups(category, electric ? "Electric" : null, fuel ? "Diesel" : null);
                }
            }
            else if (EntityManager.HasComponent<AirplaneData>(entity) || EntityManager.HasComponent<HelicopterData>(entity))
            {
                category = "Flight";
                groups = Groups(category, EntityManager.HasComponent<HelicopterData>(entity) ? "Helicopter" : "Airplane");
            }
            else if (EntityManager.HasComponent<CarData>(entity) || EntityManager.HasComponent<BicycleData>(entity))
            {
                category = "Car";
                string type = EntityManager.HasComponent<DeliveryTruckData>(entity) ? "Truck" :
                    EntityManager.HasComponent<PublicTransportVehicleData>(entity) && EntityManager.GetComponentData<PublicTransportVehicleData>(entity).m_TransportType == TransportType.Bus ? "Bus" :
                    EntityManager.HasComponent<PersonalCarData>(entity) ? "PassengerCar" : null;
                if (classes.Any(PassengerClasses.Contains)) type = "PassengerCar";
                if (EntityManager.HasComponent<BicycleData>(entity)) type = "Bicycle";
                if (Mod.DiagnosticsEnabled && classes.Length == 0 && prefab.isSubscribedMod && reportedVehicleClassFallbacks.Add(prefabName))
                    Mod.DiagnosticInfo("Vehicle classification uses available game components: " + prefabName + " (" + category + "/" + type + ")");
                groups = Groups(category, classes.Concat(new[] { type }).Where(v => v != null).Distinct().ToArray());
            }
            var clips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (category != "Other" && EntityManager.HasBuffer<Effect>(entity))
                foreach (var effect in EntityManager.GetBuffer<Effect>(entity, true))
                    if (prefabs.TryGetPrefab(effect.m_Effect, out PrefabBase fx))
                        foreach (var sfx in fx.components.OfType<Game.Prefabs.Effects.SFX>())
                        {
                            var vehicleSfx = sfx.GetComponent<Game.Prefabs.Effects.VehicleSFX>();
                            if (sfx.m_AudioClip != null && (sfx.m_Loop || vehicleSfx != null))
                            {
                                string clip = SoundPlaybackHarmonyPatches.NormalizeClipName(sfx.m_AudioClip.name);
                                if (origin.Kind == "Builtin")
                                {
                                    RememberVanillaFallbackClip(category, clip, sfx.m_AudioClip);
                                    if (vehicleSfx != null)
                                        RememberVanillaVehicleSpeedProfile(category, clip,
                                            vehicleSfx.m_SpeedLimits.x, vehicleSfx.m_SpeedLimits.y,
                                            vehicleSfx.m_SpeedPitches.x, vehicleSfx.m_SpeedPitches.y,
                                            vehicleSfx.m_SpeedVolumes.x, vehicleSfx.m_SpeedVolumes.y);
                                }
                                clips.Add(clip);
                                SoundpackCatalog.RecordDiscoveredClip(clip, category);
                            }
                        }
            if (category == "Train") groups = TrainSoundRouting.GetGroups(clips, category);

            string identityKey = prefabName + "|" + origin.Kind + "|" + origin.Id + "|" + origin.Package + "|" + origin.Subscription + "|" + category;
            if (Mod.DiagnosticsEnabled && category == "Flight" && !reportedVehicleAssetIdentities.Contains(identityKey))
                foreach (string clip in clips) Mod.DiagnosticInfo("[Flight original clip] owner=" + prefabName + " group=" + string.Join(",", groups) + " audioKey=" + clip);
            if (Mod.DiagnosticsEnabled && reportedVehicleAssetIdentities.Add(identityKey))
            {
                Mod.DiagnosticInfo("[Asset identity] name=" + prefabName + " source=" + origin.Kind + " id=" + origin.Id + " package=" + origin.Package + " subscription=" + origin.Subscription + " category=" + category);
                if (clips.Count == 0 && (EntityManager.HasComponent<TrainData>(entity) || IsVvvfSupportedCategory(category)))
                {
                    string trackType = EntityManager.HasComponent<TrainData>(entity)
                        ? EntityManager.GetComponentData<TrainData>(entity).m_TrackType.ToString() : "<unavailable>";
                    string energyType = EntityManager.HasComponent<TrainData>(entity)
                        ? EntityManager.GetComponentData<TrainData>(entity).m_EnergyType.ToString() : "<unavailable>";
                    Mod.DiagnosticInfo("[Vehicle no-original-clips] owner=" + prefabName + " category=" + category +
                        " prefabType=" + prefab.GetType().FullName + " trackType=" + trackType + " energyType=" + energyType +
                        " groups=" + string.Join(",", groups) + " default=spatial-loop");
                }
            }
            RegisterVehicleSlot(prefabName, origin, category, groups, clips.OrderBy(k => k).ToArray());
            SetVehicleElectricTraction(prefabName, electricTraction);
            pendingClipChanges = true;
        }

        private static void RegisterPlaybackVehicle(Game.Audio.AudioManager manager, Unity.Entities.Entity prefab)
        {
            var system = manager.World.GetExistingSystemManaged<VehicleSoundSystem>();
            if (system == null) return;
            string name = system.prefabs.GetPrefabName(prefab);
            if (inventory.ContainsKey(name) && origins.TryGetValue(name, out var origin) && origin.Kind != "Unknown") return;
            if (!playbackIdentityAttempts.Add(name)) return;
            try { system.RegisterVehicle(prefab); }
            catch (Exception ex) { Mod.DiagnosticWarning("Playback vehicle registration: " + name + " " + ex.Message); }
        }

        private static readonly HashSet<string> effectDiagnostics = new HashSet<string>();

        private bool InventoryEffects()
        {
            int candidates = 0, failed = 0, subscribed = 0, builtin = 0, unknown = 0;
            string firstFailure = null;
            try
            {
                using (var query = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<PrefabData>() }, Options = EntityQueryOptions.IncludePrefab }))
                using (var entities = query.ToEntityArray(Unity.Collections.Allocator.Temp))
                    foreach (var entity in entities)
                    {
                        try
                        {
                            bool emergency = EntityManager.HasComponent<PoliceCarData>(entity) || EntityManager.HasComponent<FireEngineData>(entity) || EntityManager.HasComponent<AmbulanceData>(entity);
                            bool building = EntityManager.HasComponent<BuildingData>(entity);
                            if (!emergency && !building) continue;
                            candidates++;
                            if (!prefabs.TryGetPrefab(entity, out PrefabBase prefab)) throw new InvalidOperationException("Prefab not ready");
                            string owner = prefabs.GetPrefabName(entity);
                            var origin = ReadOrigin(prefab);
                            StoreOrigin(owner, origin);
                            if (IsVerifiedSubscription(origin)) subscribed++;
                            else if (origin.Kind == "Builtin") builtin++;
                            else unknown++;
                            bool station = EntityManager.HasComponent<PublicTransportStationData>(entity);
                            if (station) { RecordEffectTarget("TrainArrival", owner, null, "Arrived", false, "station arrival event"); RecordEffectTarget("TrainArrival", owner, null, "Approaching", false, "scheduled train approach event"); }
                            RecordEffectCandidate(owner, prefab.GetComponent<SFX>(), emergency, station, "direct");
                            var effects = prefab.GetComponent<EffectSource>();
                            if (effects?.m_Effects == null) continue;
                            foreach (var effect in effects.m_Effects)
                                if (effect?.m_Effect != null) RecordEffectCandidate(owner, effect.m_Effect.GetComponent<SFX>(), emergency, station, effect.m_Effect.name);
                        }
                        catch (Exception ex) { failed++; if (firstFailure == null) firstFailure = entity + " " + ex.Message; }
                    }
            }
            catch (Exception ex) { Mod.DiagnosticWarning("Effect inventory query failed on attempt " + effectInventoryAttempts + "/3: " + ex.Message); return false; }
            bool complete = failed == 0;
            string summary = "[Effect discovery] attempt=" + effectInventoryAttempts + "/3 candidates=" + candidates + " subscribedConfirmed=" + subscribed +
                " builtin=" + builtin + " unknown=" + unknown + " discoveredTargets=" + effectTargets.Count + " failed=" + failed +
                " complete=" + complete + " path=" + IndexPath + (firstFailure == null ? "" : " sampleFailure=" + firstFailure);
            if (failed == 0) Mod.DiagnosticInfo(summary); else Mod.DiagnosticWarning(summary);
            return complete;
        }

        private static void RecordEffectCandidate(string owner, SFX sfx, bool emergency, bool station, string evidence)
        {
            if (sfx?.m_AudioClip == null) return;
            if (emergency && sfx.GetComponent<VehicleSFX>() != null) return;
            string category = emergency ? "Siren" : station && sfx.m_Loop ? "StationAmbient" : "Building";
            RecordEffectTarget(category, owner, SoundPlaybackHarmonyPatches.NormalizeClipName(sfx.m_AudioClip.name), null, sfx.m_Loop, evidence);
        }

        private static string EntityPosition(Unity.Entities.EntityManager em, Entity entity)
        {
            if (entity == Entity.Null || !em.HasComponent<Game.Objects.Transform>(entity)) return "<unavailable>";
            var position = em.GetComponentData<Game.Objects.Transform>(entity).m_Position;
            return position.x + "," + position.y + "," + position.z;
        }

        internal static void ClearPlaybackBindings()
        {
            s_bindingEpoch++;
            playbackOwnerBindings.Clear();
        }

        internal static void InvalidateVvvfBindings()
        {
            s_bindingEpoch++;
        }

        internal static void InvalidatePlaybackBinding(int id) => playbackOwnerBindings.Remove(id);

        internal static void InvalidatePlaybackBinding(AudioSource source)
        {
            if (source != null) playbackOwnerBindings.Remove(source.GetInstanceID());
        }

        private static void InvalidatePlaybackAndVvvf(AudioSource source)
        {
            if (source == null) return;
            playbackOwnerBindings.Remove(source.GetInstanceID());
            VvvfAudioSynth.UnbindSource(source);
        }

        private static void RememberPlaybackBinding(AudioManager manager, AudioSource source, SFX sfx,
            Game.Effects.SourceInfo info, Entity ownerEntity, string ownerName, string category,
            string effectiveCategory, string audioKey, bool isVehicle, bool isMotor,
            bool verifiedElectric, Entity ownerPrefab, Entity? tractionController = null)
        {
            if (source == null || sfx?.m_AudioClip == null) return;
            playbackOwnerBindings[source.GetInstanceID()] = new PlaybackOwnerBinding
            {
                Manager = manager,
                Source = source,
                SourceEntity = info.m_Entity,
                OwnerEntity = ownerEntity,
                OwnerPrefab = ownerPrefab,
                TractionController = tractionController,
                EffectIndex = info.m_EffectIndex,
                Sfx = sfx,
                OriginalClip = sfx.m_AudioClip,
                OwnerName = ownerName,
                Category = category,
                EffectiveCategory = effectiveCategory,
                AudioKey = audioKey,
                IsVehicle = isVehicle,
                IsMotor = isMotor,
                VerifiedElectric = verifiedElectric,
                BindingEpoch = s_bindingEpoch
            };
        }

        private static bool HasCurrentMotorOwner(EntityManager em, PlaybackOwnerBinding binding)
        {
            if (binding.TractionController.HasValue && RailController(em, binding.OwnerEntity) != binding.TractionController.Value)
                return false;
            if (!binding.IsMotor || binding.SourceEntity == binding.OwnerEntity) return true;
            // Only indirect emitters need their links checked. An effect may move to a different train.
            Entity current = PlaybackEntity(em, binding.SourceEntity);
            for (int depth = 0; depth < 8 && current != Entity.Null && em.Exists(current); depth++)
            {
                if (current == binding.OwnerEntity) return true;
                current = NextPlaybackOwner(em, current);
            }
            return false;
        }

        private static bool TryRefreshCachedPlaybackBinding(AudioManager manager, AudioSource source, SFX sfx,
            Game.Effects.SourceInfo info)
        {
            int id = source.GetInstanceID();
            if (!playbackOwnerBindings.TryGetValue(id, out PlaybackOwnerBinding binding)) return false;
            var em = manager.EntityManager;
            if (binding.BindingEpoch != s_bindingEpoch || binding.Manager != manager
                || binding.Source != source || binding.SourceEntity != info.m_Entity
                || binding.EffectIndex != info.m_EffectIndex || !ReferenceEquals(binding.Sfx, sfx)
                || binding.OriginalClip != sfx.m_AudioClip || !em.Exists(binding.OwnerEntity)
                || !em.HasComponent<PrefabRef>(binding.OwnerEntity)
                || em.GetComponentData<PrefabRef>(binding.OwnerEntity).m_Prefab != binding.OwnerPrefab
                || !HasCurrentMotorOwner(em, binding))
            {
                playbackOwnerBindings.Remove(id);
                return false;
            }

            bool betaEnabled = Mod.Settings?.EnableVvvfBeta == true;
            if (binding.IsMotor && betaEnabled && !VvvfAudioSynth.NeedsSpeed(source))
            {
                playbackOwnerBindings.Remove(id);
                return false;
            }
            if ((!binding.IsMotor || !betaEnabled) && VvvfAudioSynth.NeedsSpeed(source))
            {
                VvvfAudioSynth.UnbindSource(source);
            }

            if (binding.IsMotor && betaEnabled) PublishVehicleSpeed(source, em, binding.OwnerEntity);

            if (!SoundPlaybackHarmonyPatches.IsBoundToOwner(source, binding.OwnerName, binding.OriginalClip)
                || !SoundPlaybackHarmonyPatches.RefreshBoundSource(source))
            {
                playbackOwnerBindings.Remove(id);
                return false;
            }
            if (SoundPlaybackHarmonyPatches.PlaybackTraceActive)
                SoundPlaybackHarmonyPatches.TraceSource(source, binding.OwnerName,
                    !string.IsNullOrEmpty(binding.EffectiveCategory) ? binding.EffectiveCategory : binding.Category,
                    "cached-owner-bound",
                    "effectIndex=" + binding.EffectIndex + " ownerEntity=" + binding.OwnerEntity
                    + " motor=" + binding.IsMotor + " electric=" + binding.VerifiedElectric
                    + " vvvf=" + VvvfAudioSynth.NeedsSpeed(source) + " original=" + (binding.AudioKey ?? "<none>"));
            return true;
        }

        internal static bool RefreshSpeedForBoundSource(AudioSource source, float rawSpeed = float.NaN)
        {
            if (source == null || !VvvfAudioSynth.NeedsSpeed(source)) return false;
            int id = source.GetInstanceID();
            if (!playbackOwnerBindings.TryGetValue(id, out PlaybackOwnerBinding binding)) return false;
            if (binding.Source != source || !binding.IsVehicle || !binding.IsMotor) return false;
            if (binding.Manager == null || binding.Manager.World == null || !binding.Manager.World.IsCreated)
            {
                playbackOwnerBindings.Remove(id);
                return false;
            }
            if (VvvfAudioSynth.HasCurrentSpeed(source)) return true;
            // The velocity argument is in m/s only before the game normalizes it.
            // EffectInstance (-1) receives a placeholder zero instead of vehicle velocity.
            if (binding.EffectIndex >= 0 && rawSpeed > 0f && !float.IsInfinity(rawSpeed))
            {
                VvvfAudioSynth.PublishSpeed(source, rawSpeed);
                return true;
            }
            return PublishVehicleSpeed(source, binding.Manager.EntityManager, binding.OwnerEntity);
        }

        internal static void TraceVelocityUpdate(AudioSource source, float velocityArg,
            float vanillaPitch, float appliedPitch, bool speedRefreshed, bool pitchRefreshed)
        {
            if (!SoundPlaybackHarmonyPatches.PlaybackTraceActive || source == null) return;
            playbackOwnerBindings.TryGetValue(source.GetInstanceID(), out PlaybackOwnerBinding binding);
            string owner = binding?.OwnerName;
            string category = !string.IsNullOrEmpty(binding?.EffectiveCategory) ? binding.EffectiveCategory : binding?.Category;
            string detail = "speedBeforeNormalizationMps=" + velocityArg.ToString("F3")
                + " vanillaPitch=" + vanillaPitch.ToString("F3")
                + " appliedPitch=" + appliedPitch.ToString("F3")
                + " speedRefreshed=" + speedRefreshed
                + " pitchRefreshed=" + pitchRefreshed
                + " motor=" + (binding != null && binding.IsMotor)
                + " electric=" + (binding != null && binding.VerifiedElectric)
                + " vvvf=" + VvvfAudioSynth.NeedsSpeed(source)
                + " original=" + (binding?.AudioKey ?? "<none>");
            SoundPlaybackHarmonyPatches.TraceSource(source, owner, category, "velocity-vvvf", detail);
        }

        private static bool PublishVehicleSpeed(AudioSource source, EntityManager em, Entity owner)
        {
            if (!VvvfAudioSynth.NeedsSpeed(source)) return false;
            if (VvvfAudioSynth.HasCurrentSpeed(source)) return true;
            for (int depth = 0; depth < 8 && owner != Entity.Null && em.Exists(owner); depth++)
            {
                Entity movingEntity = owner;
                if (!em.HasComponent<Game.Objects.Moving>(movingEntity) && em.HasComponent<Controller>(owner))
                {
                    Entity controller = em.GetComponentData<Controller>(owner).m_Controller;
                    if (controller != Entity.Null && em.Exists(controller)) movingEntity = controller;
                }
                if (em.HasComponent<Game.Objects.Moving>(movingEntity))
                {
                    float speed = Unity.Mathematics.math.length(em.GetComponentData<Game.Objects.Moving>(movingEntity).m_Velocity);
                    VvvfAudioSynth.PublishSpeed(source, speed);
                    return true;
                }
                owner = NextPlaybackOwner(em, owner);
            }
            return false;
        }

        internal static bool BindSource(AudioManager manager, AudioSource source, SFX sfx, Game.Effects.SourceInfo info)
        {
            if (source == null || sfx?.m_AudioClip == null)
            {
                InvalidatePlaybackAndVvvf(source);
                ReportUnboundSource(info, "source-or-original-unavailable", null);
                return false;
            }
            if (TryRefreshCachedPlaybackBinding(manager, source, sfx, info)) return true;
            if (IsUnownedAmbientOrInvalidSource(sfx, info))
            {
                if (info.m_Entity == Entity.Null || info.m_EffectIndex != -1)
                {
                    InvalidatePlaybackAndVvvf(source);
                    return false;
                }
                string directKey = SoundPlaybackHarmonyPatches.NormalizeClipName(sfx.m_AudioClip.name);
                if (IsVvvfRollingAudioKey(directKey) || !IsVvvfEngineOrMotorAudioKey(directKey))
                {
                    InvalidatePlaybackAndVvvf(source);
                    return false;
                }
            }

            var em = manager.EntityManager;
            var ps = manager.World.GetExistingSystemManaged<PrefabSystem>();
            Entity owner = PlaybackEntity(em, info.m_Entity);
            bool trace = SoundPlaybackHarmonyPatches.PlaybackTraceActive;
            string chain = trace ? owner.ToString() : null;
            if (trace) SoundPlaybackHarmonyPatches.TraceSource(source, null, null, "configuration", "entity=" + info.m_Entity +
                " sourceEntityPosition=" + EntityPosition(em, info.m_Entity) + " effectIndex=" + info.m_EffectIndex +
                " sfx=" + sfx.name + " original=" + sfx.m_AudioClip.name);

            // Effect instances and child objects can refer to their actual owner through Owner.
            for (int depth = 0; depth < 8 && owner != Entity.Null && em.Exists(owner); depth++)
            {
                if (em.HasComponent<PrefabRef>(owner))
                {
                    var reference = em.GetComponentData<PrefabRef>(owner);
                    if (ps.TryGetPrefab(reference, out PrefabBase prefab))
                    {
                        string name = ps.GetPrefabName(reference.m_Prefab);
                        if (trace) SoundPlaybackHarmonyPatches.TraceSource(source, name, null, "owner-candidate", "chain=" + chain +
                            " ownerEntity=" + owner + " ownerPosition=" + EntityPosition(em, owner) + " prefabEntity=" + reference.m_Prefab +
                            " effectIndex=" + info.m_EffectIndex + " original=" + sfx.m_AudioClip.name);
                        bool emergency = em.HasComponent<PoliceCarData>(reference.m_Prefab) || em.HasComponent<FireEngineData>(reference.m_Prefab) || em.HasComponent<AmbulanceData>(reference.m_Prefab);
                        bool building = em.HasComponent<BuildingData>(reference.m_Prefab);
                        bool station = em.HasComponent<PublicTransportStationData>(reference.m_Prefab);
                        bool train = em.HasComponent<TrainData>(reference.m_Prefab);
                        string clip = SoundPlaybackHarmonyPatches.NormalizeClipName(sfx.m_AudioClip.name);

                        // VehicleSFX contains speed-driven engines, not stationary emergency sirens.
                        string category = emergency && sfx.GetComponent<VehicleSFX>() == null ? "Siren" :
                            station && sfx.m_Loop ? "StationAmbient" : building ? "Building" : train && !sfx.m_Loop && sfx.GetComponent<VehicleSFX>() == null && SoundpackCatalog.IsNativeArrival(name, clip) ? "TrainArrival" : null;
                        if (category != null && info.m_EffectIndex >= 0)
                        {
                            string diagnostic = category + " | " + name + " | " + clip;
                            if (Mod.DiagnosticsEnabled && effectDiagnostics.Add(diagnostic)) Mod.DiagnosticInfo("[Effect candidate] " + diagnostic + " | loop=" + sfx.m_Loop + " | effectIndex=" + info.m_EffectIndex + " | type=" + sfx.GetType().FullName);
                            // Native station arrival clips require an explicit TrainArrival mapping.
                            if (!sfx.m_Loop && (station || train) && (SoundpackCatalog.IsNativeArrival(name, clip) || SoundPlaybackHarmonyPatches.WasNativeArrival(source, name, sfx.m_AudioClip))) category = "TrainArrival";
                            if (!origins.ContainsKey(name)) { StoreOrigin(name, ReadOrigin(prefab)); }
                            RecordEffectTarget(category, name, clip, null, sfx.m_Loop, "observed playback");
                            VvvfAudioSynth.UnbindSource(source);
                            SoundPlaybackHarmonyPatches.BindEffect(source, name, category, sfx.m_AudioClip);
                            RememberPlaybackBinding(manager, source, sfx, info, owner, name, category, category, clip, false, false, false, reference.m_Prefab);
                            if (trace) SoundPlaybackHarmonyPatches.TraceSource(source, name, category, "owner-bound", "chain=" + chain + " entity=" + info.m_Entity + " effectIndex=" + info.m_EffectIndex);
                            return true;
                        }

                        if ((info.m_EffectIndex >= 0 || train)
                            && (em.HasComponent<VehicleData>(reference.m_Prefab) || train || em.HasComponent<AirplaneData>(reference.m_Prefab) || em.HasComponent<HelicopterData>(reference.m_Prefab)))
                        {
                            RegisterPlaybackVehicle(manager, reference.m_Prefab);
                            bool hasVehicleSfx = sfx.GetComponent<VehicleSFX>() != null;
                            bool isLoopingSource = hasVehicleSfx || sfx.m_Loop || source.loop;
                            if (Mod.DiagnosticsEnabled && effectDiagnostics.Add("vehicle|" + name + "|" + clip))
                                Mod.DiagnosticInfo("[Vehicle source] entity=" + info.m_Entity + " owner=" + owner + " prefab=" + name +
                                    " original=" + clip + " sfxLoop=" + sfx.m_Loop + " sourceLoop=" + source.loop +
                                    " vehicleSfx=" + hasVehicleSfx);

                            bool observed = ObserveVehicleClip(name, sfx.m_AudioClip, out string vehicleCategory);
                            Entity railPrefab = Entity.Null;
                            bool verifiedElectric = (train || IsVvvfSupportedCategory(vehicleCategory) || em.HasComponent<Controller>(owner))
                                && ResolveElectricRailTraction(em, owner, reference.m_Prefab, out railPrefab);
                            if ((!observed || vehicleCategory == "Other") && railPrefab != Entity.Null)
                                vehicleCategory = CategoryForTrackType(em.GetComponentData<TrainData>(railPrefab).m_TrackType);

                            string effectiveCategory = ResolveAudioCategory(name, vehicleCategory, clip).Category;
                            string motorCategory = !string.IsNullOrWhiteSpace(effectiveCategory) ? effectiveCategory : vehicleCategory;
                            bool inRailScope = train || railPrefab != Entity.Null || IsVvvfSupportedCategory(vehicleCategory);
                            string tractionSource = "not-applicable";
                            string eligibilityReason = inRailScope
                                ? EvaluateVvvfEligibility(name, motorCategory, clip, verifiedElectric, out tractionSource)
                                : "category-out-of-scope";
                            if (eligibilityReason == "eligible" && !isLoopingSource)
                                eligibilityReason = "non-looping-source";
                            bool motorEligible = eligibilityReason == "eligible";
                            if (inRailScope && Mod.DiagnosticsEnabled)
                                ReportMotorBinding(name, motorCategory, clip, info, eligibilityReason, verifiedElectric, tractionSource);

                            // Eligibility survives a disabled toggle. The playback state owns activation.
                            if (motorEligible || observed && (isLoopingSource || IsMappedVehicleClip(name, clip)))
                            {
                                if (motorEligible)
                                    SoundPlaybackHarmonyPatches.BindMotorVehicle(
                                        source, name, vehicleCategory, sfx.m_AudioClip, clip, true, verifiedElectric, owner);
                                else
                                    SoundPlaybackHarmonyPatches.BindVehicle(source, name, vehicleCategory, sfx.m_AudioClip, clip);
                                if (motorEligible && PublishVehicleSpeed(source, em, owner))
                                    SoundPlaybackHarmonyPatches.RefreshBoundSource(source);
                                // Traction-less cars can acquire a powered controller after their first audio frame.
                                bool dependsOnController = (motorEligible || eligibilityReason == "electric-traction-not-confirmed")
                                    && (!train || em.GetComponentData<TrainData>(reference.m_Prefab).m_EnergyType == 0);
                                RememberPlaybackBinding(manager, source, sfx, info, owner, name, vehicleCategory,
                                    motorCategory, clip, true, motorEligible, verifiedElectric, reference.m_Prefab,
                                    dependsOnController ? RailController(em, owner) : (Entity?)null);
                            }
                            else
                            {
                                VvvfAudioSynth.UnbindSource(source);
                                Observe(name, source);
                                SoundPlaybackHarmonyPatches.ApplyToSource(source);
                                SoundPlaybackHarmonyPatches.SetVehicle(source, name);
                            }

                            if (trace) SoundPlaybackHarmonyPatches.TraceSource(source, name, motorCategory, "owner-bound",
                                "chain=" + chain + " entity=" + info.m_Entity + " effectIndex=" + info.m_EffectIndex
                                + " motor=" + motorEligible + " vvvf=" + VvvfAudioSynth.NeedsSpeed(source) + " reason=" + eligibilityReason);
                            return true;
                        }
                    }
                }
                owner = NextPlaybackOwner(em, owner);
                if (trace) chain += " -> " + owner;
            }
            InvalidatePlaybackAndVvvf(source);
            if (info.m_EffectIndex == -1)
                ReportMotorBinding(null, null, sfx.m_AudioClip.name, info, "direct-rail-owner-unresolved", false);
            if (trace) SoundPlaybackHarmonyPatches.TraceSource(source, null, null, "binding-rejected", "chain=" + chain + " reason=owner-not-resolved original=" + sfx.m_AudioClip.name);
            return false;
        }

        private static void ReportUnboundSource(Game.Effects.SourceInfo info, string reason, string original)
        {
            if (reason == "owner-not-resolved") return;
            if (unavailableOriginalCount == 0)
            { firstUnavailableOriginalEntity = info.m_Entity; firstUnavailableOriginalEffect = info.m_EffectIndex; firstUnavailableOriginalClip = original; }
            if (unavailableOriginalCount < int.MaxValue) unavailableOriginalCount++;
        }

        internal static void FlushBindingDiagnostics(bool force = false)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (!force && now < nextBindingDiagnosticFlush) return;
            nextBindingDiagnosticFlush = now + 10f;
            if (unavailableOriginalCount > 0)
            {
                Mod.DiagnosticWarning("[Audio binding skipped] count=" + unavailableOriginalCount + " reason=source-or-original-unavailable sample=" +
                    firstUnavailableOriginalEntity + " effectIndex=" + firstUnavailableOriginalEffect + " original=" + (firstUnavailableOriginalClip ?? "<unknown>"));
                unavailableOriginalCount = 0; firstUnavailableOriginalClip = null;
            }
        }
    }
}