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
using Game.Prefabs.Effects;

namespace Sound_Tuner
{
    public partial class VehicleSoundSystem : GameSystemBase
    {

        private EntityQuery vehicles;
        private PrefabSystem prefabs;
        private static int unavailableOriginalCount;
        private static Entity firstUnavailableOriginalEntity;
        private static int firstUnavailableOriginalEffect;
        private static string firstUnavailableOriginalClip;
        private static float nextBindingDiagnosticFlush;
        private static string lastClassMetadataError;
        private sealed class PlaybackOwnerBinding
        {
            public AudioSource Source;
            public Entity SourceEntity;
            public Entity OwnerEntity;
            public Entity OwnerPrefab;
            public int EffectIndex;
            public SFX Sfx;
            public AudioClip OriginalClip;
            public string OwnerName;
            public string Category;
            public bool IsVehicle;
        }
        private static readonly Dictionary<int, PlaybackOwnerBinding> playbackOwnerBindings =
            new Dictionary<int, PlaybackOwnerBinding>();
        private static readonly HashSet<string> reportedVehicleClassFallbacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> reportedVehicleAssetIdentities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        protected override void OnCreate()
        {
            base.OnCreate();
            prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            vehicles = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<PrefabData>() }, Any = new[] { ComponentType.ReadOnly<VehicleData>(), ComponentType.ReadOnly<CarData>(), ComponentType.ReadOnly<TrainData>(), ComponentType.ReadOnly<BicycleData>(), ComponentType.ReadOnly<AirplaneData>(), ComponentType.ReadOnly<HelicopterData>() }, Options = EntityQueryOptions.IncludePrefab });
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
            if (pendingEffectTargets) ExportEffectTargets();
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

        // Direct AudioSourceData uses effect index -1. Accept only a verified
        // rail owner for a known motor clip; other direct sounds remain excluded.
        private static bool HasDirectRailOwner(AudioManager manager, Game.Effects.SourceInfo info)
        {
            var em = manager.EntityManager;
            var ps = manager.World.GetExistingSystemManaged<PrefabSystem>();
            Entity owner = info.m_Entity;
            for (int depth = 0; depth < 8 && owner != Entity.Null && em.Exists(owner); depth++)
            {
                if (em.HasComponent<PrefabRef>(owner))
                {
                    var reference = em.GetComponentData<PrefabRef>(owner);
                    if (em.HasComponent<TrainData>(reference.m_Prefab) && ps.TryGetPrefab(reference, out PrefabBase _))
                        return true;
                }
                if (!em.HasComponent<Game.Common.Owner>(owner)) break;
                Entity next = em.GetComponentData<Game.Common.Owner>(owner).m_Owner;
                if (next == owner) break;
                owner = next;
            }
            return false;
        }

        private static readonly HashSet<string> motorBindingDiagnostics = new HashSet<string>();
        private static void ReportMotorBinding(string owner, string clip, Game.Effects.SourceInfo info, string reason)
        {
            if (Mod.Settings?.EnableVvvfDiagnostics != true || motorBindingDiagnostics.Count >= 128) return;
            string key = (owner ?? "<unresolved>") + "|" + clip + "|" + info.m_EffectIndex + "|" + reason;
            if (motorBindingDiagnostics.Add(key))
                Mod.log.Info("[VVVF source binding] owner=" + (owner ?? "<unresolved>") + " original=" + clip
                    + " entity=" + info.m_Entity + " effectIndex=" + info.m_EffectIndex + " reason=" + reason);
        }

        public static void Identify(Game.Audio.AudioManager __instance, AudioSource __0, Game.Effects.SourceInfo __7, Game.Prefabs.Effects.SFX __1)
        {
            if (__0 == null || __1?.m_AudioClip == null || __7.m_Entity == Entity.Null) return;
            // BindSource also handles verified direct rail sources (effect index -1).
            // Do not reject them before the per-frame binding can mute or restore them.
            if (BindSource(__instance, __0, __1, __7)) return;
            if (IsUnownedAmbientOrInvalidSource(__1, __7)) return;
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
            Observe(name, __0);
            SoundPlaybackHarmonyPatches.ApplyToSource(__0);
            SoundPlaybackHarmonyPatches.SetVehicle(__0, name);
            SoundPlaybackHarmonyPatches.ApplyToSource(__0);
        }


        protected override void OnDestroy()
        {
            ClearPlaybackBindings();
            FlushBindingDiagnostics(true);
            effectTargets.Clear(); arrivalRuleTargets.Clear(); effectInventoryReady = false; pendingEffectTargets = false; effectInventoryPending = false;
            origins.Clear();
            assetOwnersByIdentity.Clear();
            inventory.Clear();
            observed.Clear();
            SoundpackCatalog.DiscoveredClips.Clear();
            vanillaVehicleClips.Clear();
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
            if (failed == 0) Mod.log.Info(summary); else Mod.DiagnosticWarning(summary);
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
                                SoundpackCatalog.DiscoveredClips[clip] = category;
                            }
                        }
            if (category == "Train") groups = TrainSoundRouting.GetGroups(clips, category);

            string identityKey = prefabName + "|" + origin.Kind + "|" + origin.Id + "|" + origin.Package + "|" + origin.Subscription + "|" + category;
            if (Mod.DiagnosticsEnabled && category == "Flight" && !reportedVehicleAssetIdentities.Contains(identityKey))
                foreach (string clip in clips) Mod.DiagnosticInfo("[Flight original clip] owner=" + prefabName + " group=" + string.Join(",", groups) + " audioKey=" + clip);
            if (Mod.DiagnosticsEnabled && reportedVehicleAssetIdentities.Add(identityKey))
            {
                Mod.DiagnosticInfo("[Asset identity] name=" + prefabName + " source=" + origin.Kind + " id=" + origin.Id + " package=" + origin.Package + " subscription=" + origin.Subscription + " category=" + category);
                if (clips.Count == 0 && (EntityManager.HasComponent<TrainData>(entity)
                    || category == "Train" || category == "Subway" || category == "Tram"))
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
            if (failed == 0) Mod.log.Info(summary); else Mod.DiagnosticWarning(summary);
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
        internal static void ClearPlaybackBindings() => playbackOwnerBindings.Clear();

        internal static void InvalidatePlaybackBinding(AudioSource source)
        {
            if (source != null) playbackOwnerBindings.Remove(source.GetInstanceID());
        }

        private static void RememberPlaybackBinding(AudioSource source, SFX sfx, Game.Effects.SourceInfo info,
            Entity ownerEntity, string ownerName, string category, bool isVehicle, Entity ownerPrefab)
        {
            if (source == null || sfx?.m_AudioClip == null) return;
            playbackOwnerBindings[source.GetInstanceID()] = new PlaybackOwnerBinding
            {
                Source = source,
                SourceEntity = info.m_Entity,
                OwnerEntity = ownerEntity,
                OwnerPrefab = ownerPrefab,
                EffectIndex = info.m_EffectIndex,
                Sfx = sfx,
                OriginalClip = sfx.m_AudioClip,
                OwnerName = ownerName,
                Category = category,
                IsVehicle = isVehicle
            };
        }

        private static bool TryRefreshCachedPlaybackBinding(AudioManager manager, AudioSource source, SFX sfx,
            Game.Effects.SourceInfo info)
        {
            int id = source.GetInstanceID();
            if (!playbackOwnerBindings.TryGetValue(id, out PlaybackOwnerBinding binding)) return false;
            var em = manager.EntityManager;
            if (binding.Source != source || binding.SourceEntity != info.m_Entity
                || binding.EffectIndex != info.m_EffectIndex || !ReferenceEquals(binding.Sfx, sfx)
                || binding.OriginalClip != sfx.m_AudioClip || !em.Exists(binding.OwnerEntity) || !em.HasComponent<PrefabRef>(binding.OwnerEntity) || em.GetComponentData<PrefabRef>(binding.OwnerEntity).m_Prefab != binding.OwnerPrefab
                )
            {
                playbackOwnerBindings.Remove(id);
                return false;
            }


            if (binding.IsVehicle) PublishVehicleSpeed(source, em, binding.OwnerEntity);

            if (!SoundPlaybackHarmonyPatches.IsBoundToOwner(source, binding.OwnerName, binding.OriginalClip)
                || !SoundPlaybackHarmonyPatches.RefreshBoundSource(source))
            {
                playbackOwnerBindings.Remove(id);
                return false;
            }
            if (SoundPlaybackHarmonyPatches.PlaybackTraceActive)
                SoundPlaybackHarmonyPatches.TraceSource(source, binding.OwnerName, binding.Category,
                    "cached-owner-bound", "effectIndex=" + binding.EffectIndex + " ownerEntity=" + binding.OwnerEntity);
            return true;
        }

        private static bool PublishVehicleSpeed(AudioSource source, EntityManager em, Entity owner)
        {
            if (!VvvfAudioSynth.NeedsSpeed(source)) return false;
            float speed = em.HasComponent<Game.Objects.Moving>(owner)
                ? Unity.Mathematics.math.length(em.GetComponentData<Game.Objects.Moving>(owner).m_Velocity) : 0f;
            if (float.IsNaN(speed) || float.IsInfinity(speed)) speed = 0f;
            VvvfAudioSynth.PublishSpeed(source, speed);
            return true;
        }

        internal static bool BindSource(AudioManager manager, AudioSource source, SFX sfx, Game.Effects.SourceInfo info)
        {
            if (source == null || sfx?.m_AudioClip == null)
            { ReportUnboundSource(info, "source-or-original-unavailable", null); return false; }
            if (IsUnownedAmbientOrInvalidSource(sfx, info))
            {
                if (info.m_Entity == Entity.Null || info.m_EffectIndex >= 0 || Mod.Settings?.EnableVvvfBeta != true)
                    return false;
                string directKey = SoundPlaybackHarmonyPatches.NormalizeClipName(sfx.m_AudioClip.name);
                if (info.m_Entity == Entity.Null || info.m_EffectIndex >= 0 || Mod.Settings?.EnableVvvfBeta != true
                    || !IsVvvfEngineAudioKey(directKey) || !HasDirectRailOwner(manager, info))
                {
                    if (Mod.Settings?.EnableVvvfBeta == true && IsVvvfEngineAudioKey(directKey))
                        ReportMotorBinding(null, directKey, info, "direct-rail-owner-unresolved");
                    return false;
                }
                ReportMotorBinding(null, directKey, info, "direct-rail-owner-found");
            }
            if (TryRefreshCachedPlaybackBinding(manager, source, sfx, info)) return true;
            var em = manager.EntityManager;
            var ps = manager.World.GetExistingSystemManaged<PrefabSystem>();
            Entity owner = info.m_Entity;
            bool trace = SoundPlaybackHarmonyPatches.PlaybackTraceActive;
            string chain = trace ? owner.ToString() : null;
            if (trace) SoundPlaybackHarmonyPatches.TraceSource(source, null, null, "configuration", "entity=" + info.m_Entity +
                " sourceEntityPosition=" + EntityPosition(em, info.m_Entity) + " effectIndex=" + info.m_EffectIndex +
                " sfx=" + sfx.name + " original=" + sfx.m_AudioClip.name);
            // Effect instances and child objects can refer to their actual owner through Owner.
            for (int depth = 0; depth < 8 && owner != Entity.Null; depth++)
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
                            SoundPlaybackHarmonyPatches.BindEffect(source, name, category, sfx.m_AudioClip);
                            RememberPlaybackBinding(source, sfx, info, owner, name, category, false, reference.m_Prefab);
                            if (trace) SoundPlaybackHarmonyPatches.TraceSource(source, name, null, "owner-bound", "chain=" + chain + " entity=" + info.m_Entity + " effectIndex=" + info.m_EffectIndex);
                            return true;
                        }
                        if ((info.m_EffectIndex >= 0 || train)
                            && (em.HasComponent<VehicleData>(reference.m_Prefab) || train || em.HasComponent<AirplaneData>(reference.m_Prefab) || em.HasComponent<HelicopterData>(reference.m_Prefab)))
                        {
                            RegisterPlaybackVehicle(manager, reference.m_Prefab);
                            bool hasVehicleSfx = sfx.GetComponent<VehicleSFX>() != null;
                            if (Mod.DiagnosticsEnabled && effectDiagnostics.Add("vehicle|" + name + "|" + clip))
                                Mod.DiagnosticInfo("[Vehicle source] entity=" + info.m_Entity + " owner=" + owner + " prefab=" + name +
                                    " original=" + clip + " sfxLoop=" + sfx.m_Loop + " sourceLoop=" + source.loop +
                                    " vehicleSfx=" + hasVehicleSfx);
                            // Bind to the game's actual engine source. Traction is verified on
                            // this prefab, independently of inventory and soundpack mappings.
                            bool nativeElectricEngine = em.HasComponent<TrainData>(reference.m_Prefab)
                                && (em.GetComponentData<TrainData>(reference.m_Prefab).m_EnergyType & Game.Vehicles.EnergyTypes.Electricity) != 0
                                && IsVvvfEngineAudioKey(clip);
                            if (nativeElectricEngine)
                            {
                                ObserveVehicleClip(name, sfx.m_AudioClip, out string observedCategory);
                                string railCategory = observedCategory ?? CategoryForTrackType(em.GetComponentData<TrainData>(reference.m_Prefab).m_TrackType);
                                if (IsVvvfElectricEngine(name, railCategory, clip, true))
                                {
                                    SoundPlaybackHarmonyPatches.BindMotorVehicle(source, name, railCategory, sfx.m_AudioClip, clip, true);
                                    if (PublishVehicleSpeed(source, em, owner))
                                        SoundPlaybackHarmonyPatches.RefreshBoundSource(source);
                                    RememberPlaybackBinding(source, sfx, info, owner, name, railCategory, true, reference.m_Prefab);
                                    return true;
                                }
                            }
                            // A confirmed electric engine also needs VVVF when no pack is selected
                            // and the game does not mark this source as a loop yet.
                            bool vvvfEngine = Mod.Settings?.EnableVvvfBeta == true
                                && IsVvvfElectricEngine(name, GetDetectedVehicleCategory(name, null), clip);
                            if (Mod.Settings?.EnableVvvfBeta == true && IsVvvfEngineAudioKey(clip))
                                ReportMotorBinding(name, clip, info,
                                    GetVvvfEligibilityReason(name, GetDetectedVehicleCategory(name, null), clip));
                            if ((hasVehicleSfx || sfx.m_Loop || source.loop || vvvfEngine || IsMappedVehicleClip(name, clip))
                                && ObserveVehicleClip(name, sfx.m_AudioClip, out string vehicleCategory))
                            {

                                SoundPlaybackHarmonyPatches.BindVehicle(source, name, vehicleCategory, sfx.m_AudioClip);
                                if (PublishVehicleSpeed(source, em, owner))
                                    SoundPlaybackHarmonyPatches.RefreshBoundSource(source);
                                RememberPlaybackBinding(source, sfx, info, owner, name, vehicleCategory, true, reference.m_Prefab);
                            }
                            else { Observe(name, source); SoundPlaybackHarmonyPatches.ApplyToSource(source); SoundPlaybackHarmonyPatches.SetVehicle(source, name); }

                            if (trace) SoundPlaybackHarmonyPatches.TraceSource(source, name, null, "owner-bound", "chain=" + chain + " entity=" + info.m_Entity + " effectIndex=" + info.m_EffectIndex);
                            return true;
                        }
                    }
                }
                if (!em.HasComponent<Game.Common.Owner>(owner)) break;
                Entity next = em.GetComponentData<Game.Common.Owner>(owner).m_Owner;
                if (next == owner) break;
                owner = next;
                if (trace) chain += " -> " + owner;
            }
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