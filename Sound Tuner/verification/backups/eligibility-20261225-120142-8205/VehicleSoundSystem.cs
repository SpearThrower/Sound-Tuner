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
        private static readonly char[] AudioKeySeparators = { '_', '-', '.', '/', '\\', ' ' };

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
        private static readonly Dictionary<string, bool> s_electricTractionByPrefab =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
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

        private static string NormalizeVvvfCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category)) return string.Empty;
            string normalized = category.Trim().Replace(" ", string.Empty);
            int slash = normalized.IndexOf('/');
            if (slash > 0) normalized = normalized.Substring(0, slash);
            return normalized;
        }

        internal static bool IsVvvfSupportedCategory(string category)
        {
            string normalized = NormalizeVvvfCategory(category);
            return string.Equals(normalized, "Train", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "Subway", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "Tram", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "BulletTrain", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsRollingGroupCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category)) return false;
            string[] parts = category.Split(AudioKeySeparators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.Equals(part, "Rolling", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "WheelTruck", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "Wheel", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "Bogie", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "Brake", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "Braking", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string StripTrailingDigits(string token)
        {
            if (string.IsNullOrEmpty(token)) return string.Empty;
            int end = token.Length;
            while (end > 0 && char.IsDigit(token[end - 1]))
                end--;
            return end == token.Length ? token : token.Substring(0, end);
        }

        internal static bool IsVvvfRollingAudioKey(string audioKey)
        {
            if (string.IsNullOrWhiteSpace(audioKey)) return false;
            string[] rawParts = audioKey.Split(AudioKeySeparators, StringSplitOptions.RemoveEmptyEntries);
            string prev = string.Empty;
            for (int i = 0; i < rawParts.Length; i++)
            {
                string token = StripTrailingDigits(rawParts[i]).ToLowerInvariant();
                if (token.Length == 0) continue;

                if (token == "rolling" || token == "roll" || token == "wheel" || token == "wheels"
                    || token == "wheeltruck" || token == "bogie" || token == "bogies"
                    || token == "flange" || token == "railjoint" || token == "trackjoint" || token == "clack")
                    return true;

                // public_transportation_train_car_loop, public_transportation_subway_car_loop 등 대차 롤링 키 차단
                if (token == "loop" && (prev == "car" || prev == "cars" || prev == "carriage" || prev == "coach" || prev == "trailer"))
                    return true;

                prev = token;
            }
            return false;
        }

        private static bool IsNonTractionAudioKey(string audioKey)
        {
            if (string.IsNullOrWhiteSpace(audioKey)) return false;
            string[] rawParts = audioKey.Split(AudioKeySeparators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rawParts.Length; i++)
            {
                string token = StripTrailingDigits(rawParts[i]).ToLowerInvariant();
                if (token == "horn" || token == "horns" || token == "bell" || token == "bells"
                    || token == "whistle" || token == "door" || token == "doors"
                    || token == "brake" || token == "brakes" || token == "braking"
                    || token == "siren" || token == "sirens" || token == "arrival" || token == "arriving"
                    || token == "announcement" || token == "chime" || token == "squeal"
                    || token == "compressor" || token == "pantograph" || token == "beep"
                    || token == "buzzer" || token == "alarm")
                    return true;
            }
            return false;
        }

        internal static bool IsVvvfEngineOrMotorAudioKey(string audioKey)
        {
            if (string.IsNullOrWhiteSpace(audioKey)) return false;
            string[] rawParts = audioKey.Split(AudioKeySeparators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rawParts.Length; i++)
            {
                string token = StripTrailingDigits(rawParts[i]).ToLowerInvariant();
                if (token == "engine" || token == "engines" || token == "motor" || token == "motors")
                    return true;
            }
            return false;
        }

        private static void RecordElectricTraction(string prefabName, bool isElectric)
        {
            if (!string.IsNullOrWhiteSpace(prefabName))
                s_electricTractionByPrefab[prefabName] = isElectric;
        }

        internal static bool IsRegisteredElectricTraction(string owner)
        {
            return !string.IsNullOrWhiteSpace(owner)
                && s_electricTractionByPrefab.TryGetValue(owner, out bool isElectric)
                && isElectric;
        }

        /// <summary>
        /// 네이티브 풀 소스와 fallback 소스가 공통으로 사용하는 단일 VVVF 적격 판정 게이트.
        /// 범위: Train, Subway, Tram, BulletTrain / 롤링 제외 / engine·motor 중 전기 견인만 허용.
        /// </summary>
        internal static string EvaluateVvvfEligibility(string owner, string category, string audioKey, bool verifiedElectricTraction)
        {
            if (string.IsNullOrWhiteSpace(owner)) return "owner-missing";
            if (string.IsNullOrWhiteSpace(audioKey)) return "audio-key-missing";
            if (!IsVvvfSupportedCategory(category)) return "category-out-of-scope";
            if (IsRollingGroupCategory(category)) return "rolling-group-excluded";
            if (IsVvvfRollingAudioKey(audioKey)) return "rolling-excluded";
            if (IsNonTractionAudioKey(audioKey)) return "non-traction-excluded";
            if (!IsVvvfEngineOrMotorAudioKey(audioKey)) return "key-not-engine-or-motor";
            // An audio category override does not establish the vehicle's traction type.
            bool electric = GetAssetVvvfTractionOverride(owner)
                ?? (verifiedElectricTraction || IsRegisteredElectricTraction(owner));
            return electric ? "eligible" : "electric-traction-not-confirmed";
        }

        internal static bool IsEligibleElectricVvvfSource(string owner, string category, string audioKey, bool verifiedElectricTraction)
        {
            return EvaluateVvvfEligibility(owner, category, audioKey, verifiedElectricTraction) == "eligible";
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
                if (owner != Entity.Null && owner != entity) return owner;
            }
            if (em.HasComponent<Controller>(entity))
            {
                Entity controller = em.GetComponentData<Controller>(entity).m_Controller;
                if (controller != Entity.Null && controller != entity) return controller;
            }
            return Entity.Null;
        }

        private static bool TryResolveElectricRailTraction(
            EntityManager em, Entity startOwner, Entity currentPrefab,
            out bool isElectric, out bool isTrainComponent, out Entity resolvedRailPrefab)
        {
            isElectric = false;
            isTrainComponent = false;
            resolvedRailPrefab = Entity.Null;

            // 현재 프리팹에 TrainData가 있으면 그 에너지 타입을 우선 확정한다.
            // Fuel 등 비전기 에너지가 명시된 동력차가 상위 컨트롤러의 Electricity를 잘못 상속하지 않게 막는다.
            if (currentPrefab != Entity.Null && em.Exists(currentPrefab) && em.HasComponent<TrainData>(currentPrefab))
            {
                isTrainComponent = true;
                resolvedRailPrefab = currentPrefab;
                var train = em.GetComponentData<TrainData>(currentPrefab);
                if ((train.m_EnergyType & Game.Vehicles.EnergyTypes.Electricity) != 0)
                {
                    isElectric = true;
                    return true;
                }
                if (train.m_EnergyType != 0)
                    return true;
            }

            // 현재 엔티티가 자식 이펙트/부속이거나 EnergyType이 0(미지정)인 경우 Owner/Controller 체인을 탐색한다.
            Entity cursor = NextPlaybackOwner(em, startOwner);
            for (int depth = 0; depth < 8 && cursor != Entity.Null && em.Exists(cursor); depth++)
            {
                if (em.HasComponent<PrefabRef>(cursor))
                {
                    Entity prefab = em.GetComponentData<PrefabRef>(cursor).m_Prefab;
                    if (prefab != Entity.Null && em.Exists(prefab) && em.HasComponent<TrainData>(prefab))
                    {
                        isTrainComponent = true;
                        resolvedRailPrefab = prefab;
                        var train = em.GetComponentData<TrainData>(prefab);
                        if ((train.m_EnergyType & Game.Vehicles.EnergyTypes.Electricity) != 0)
                        {
                            isElectric = true;
                            return true;
                        }
                        if (train.m_EnergyType != 0)
                            return true;
                    }
                }
                cursor = NextPlaybackOwner(em, cursor);
            }

            return isTrainComponent;
        }

        private static bool HasDirectRailOwner(AudioManager manager, Game.Effects.SourceInfo info)
        {
            var em = manager.EntityManager;
            Entity owner = info.m_Entity;
            for (int depth = 0; depth < 8 && owner != Entity.Null && em.Exists(owner); depth++)
            {
                if (em.HasComponent<PrefabRef>(owner))
                {
                    Entity prefab = em.GetComponentData<PrefabRef>(owner).m_Prefab;
                    if (em.Exists(prefab) && em.HasComponent<TrainData>(prefab)) return true;
                }
                owner = NextPlaybackOwner(em, owner);
            }
            return false;
        }

        private static void ReportMotorBinding(string owner, string category, string clip, Game.Effects.SourceInfo info, string reason, bool verifiedElectric)
        {
            if (Mod.Settings?.EnableVvvfDiagnostics != true || motorBindingDiagnostics.Count >= MaxMotorBindingDiagnostics) return;
            string key = (owner ?? "<unresolved>") + "|" + (category ?? "<none>") + "|" + clip + "|" + info.m_EffectIndex + "|" + reason + "|" + verifiedElectric;
            if (motorBindingDiagnostics.Add(key))
                Mod.log.Info("[VVVF source binding] owner=" + (owner ?? "<unresolved>")
                    + " category=" + (category ?? "<none>")
                    + " original=" + clip
                    + " entity=" + info.m_Entity
                    + " effectIndex=" + info.m_EffectIndex
                    + " electric=" + verifiedElectric
                    + " beta=" + (Mod.Settings?.EnableVvvfBeta == true)
                    + " reason=" + reason);
        }

        private static void ClearVvvfDiagnosticState()
        {
            motorBindingDiagnostics.Clear();
            effectDiagnostics.Clear();
            s_electricTractionByPrefab.Clear();
        }

        public static void Identify(Game.Audio.AudioManager __instance, AudioSource __0, Game.Effects.SourceInfo __7, Game.Prefabs.Effects.SFX __1)
        {
            if (__0 == null) return;
            if (__1?.m_AudioClip == null || __7.m_Entity == Entity.Null)
            {
                InvalidatePlaybackAndVvvf(__0);
                return;
            }
            // BindSource also handles verified direct rail sources (effect index -1).
            // Do not reject them before the per-frame binding can mute or restore them.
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
            bool verifiedElectric, Entity ownerPrefab)
        {
            if (source == null || sfx?.m_AudioClip == null) return;
            playbackOwnerBindings[source.GetInstanceID()] = new PlaybackOwnerBinding
            {
                Manager = manager,
                Source = source,
                SourceEntity = info.m_Entity,
                OwnerEntity = ownerEntity,
                OwnerPrefab = ownerPrefab,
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

        private static bool TryRefreshCachedPlaybackBinding(AudioManager manager, AudioSource source, SFX sfx,
            Game.Effects.SourceInfo info)
        {
            int id = source.GetInstanceID();
            if (!playbackOwnerBindings.TryGetValue(id, out PlaybackOwnerBinding binding)) return false;
            var em = manager.EntityManager;
            if (binding.BindingEpoch != s_bindingEpoch
                || binding.Source != source || binding.SourceEntity != info.m_Entity
                || binding.EffectIndex != info.m_EffectIndex || !ReferenceEquals(binding.Sfx, sfx)
                || binding.OriginalClip != sfx.m_AudioClip || !em.Exists(binding.OwnerEntity)
                || !em.HasComponent<PrefabRef>(binding.OwnerEntity)
                || em.GetComponentData<PrefabRef>(binding.OwnerEntity).m_Prefab != binding.OwnerPrefab)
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

            if (binding.IsVehicle) PublishVehicleSpeed(source, em, binding.OwnerEntity);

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

        internal static bool RefreshSpeedForBoundSource(AudioSource source)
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
            return PublishVehicleSpeed(source, binding.Manager.EntityManager, binding.OwnerEntity);
        }

        internal static void TraceVelocityUpdate(AudioSource source, float velocityArg,
            float vanillaPitch, float appliedPitch, bool speedRefreshed, bool pitchRefreshed)
        {
            if (!SoundPlaybackHarmonyPatches.PlaybackTraceActive || source == null) return;
            playbackOwnerBindings.TryGetValue(source.GetInstanceID(), out PlaybackOwnerBinding binding);
            string owner = binding?.OwnerName;
            string category = !string.IsNullOrEmpty(binding?.EffectiveCategory) ? binding.EffectiveCategory : binding?.Category;
            string detail = "velocityArg=" + velocityArg.ToString("F3")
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
            if (IsUnownedAmbientOrInvalidSource(sfx, info))
            {
                if (info.m_Entity == Entity.Null || info.m_EffectIndex >= 0)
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
                if (!HasDirectRailOwner(manager, info))
                {
                    ReportMotorBinding(null, null, directKey, info, "direct-rail-owner-unresolved", false);
                    InvalidatePlaybackAndVvvf(source);
                    return false;
                }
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

                            bool hasRailTraction = TryResolveElectricRailTraction(
                                em, owner, reference.m_Prefab, out bool verifiedElectric, out bool isTrainComponent, out Entity resolvedRailPrefab);
                            if (hasRailTraction)
                                RecordElectricTraction(name, verifiedElectric);

                            bool observed = ObserveVehicleClip(name, sfx.m_AudioClip, out string vehicleCategory);
                            if (!observed && (train || isTrainComponent))
                            {
                                Entity trackPrefab = em.HasComponent<TrainData>(reference.m_Prefab) ? reference.m_Prefab : resolvedRailPrefab;
                                if (trackPrefab != Entity.Null && em.HasComponent<TrainData>(trackPrefab))
                                    vehicleCategory = CategoryForTrackType(em.GetComponentData<TrainData>(trackPrefab).m_TrackType);
                            }

                            string effectiveCategory = ResolveAudioCategory(name, vehicleCategory, clip).Category;
                            string motorCategory = !string.IsNullOrWhiteSpace(effectiveCategory) ? effectiveCategory : vehicleCategory;
                            bool inRailScope = train || isTrainComponent
                                || IsVvvfSupportedCategory(vehicleCategory)
                                || IsVvvfSupportedCategory(motorCategory);

                            string eligibilityReason = EvaluateVvvfEligibility(name, motorCategory, clip, verifiedElectric);
                            if (eligibilityReason == "eligible" && !isLoopingSource)
                                eligibilityReason = "non-looping-source";
                            bool motorEligible = eligibilityReason == "eligible";
                            bool motorActive = motorEligible && Mod.Settings?.EnableVvvfBeta == true;

                            if ((Mod.Settings?.EnableVvvfBeta == true || Mod.Settings?.EnableVvvfDiagnostics == true)
                                && (inRailScope || IsVvvfEngineOrMotorAudioKey(clip)))
                            {
                                ReportMotorBinding(name, motorCategory, clip, info, eligibilityReason, verifiedElectric);
                            }

                            if (motorActive || observed && (isLoopingSource || IsMappedVehicleClip(name, clip)))
                            {
                                if (motorActive)
                                {
                                    VvvfAudioSynth.SetPendingOwnerEntity(source, owner);
                                    try
                                    {
                                        SoundPlaybackHarmonyPatches.BindMotorVehicle(
                                            source, name, motorCategory, sfx.m_AudioClip, clip, true, verifiedElectric);
                                        // 미첨부 SoundPlaybackHarmonyPatches 내부 구형 키 필터에 막힌 경우 직접 바인딩한다.
                                        if (!VvvfAudioSynth.NeedsSpeed(source))
                                            VvvfAudioSynth.BindSource(source, name, motorCategory, clip, true, verifiedElectric, true);
                                    }
                                    finally
                                    {
                                        VvvfAudioSynth.ClearPendingOwnerEntity(source);
                                    }
                                }
                                else
                                {
                                    VvvfAudioSynth.UnbindSource(source);
                                    SoundPlaybackHarmonyPatches.BindVehicle(source, name, vehicleCategory, sfx.m_AudioClip, clip);
                                }
                                if (PublishVehicleSpeed(source, em, owner))
                                    SoundPlaybackHarmonyPatches.RefreshBoundSource(source);
                                RememberPlaybackBinding(manager, source, sfx, info, owner, name, vehicleCategory,
                                    motorCategory, clip, true, motorActive, verifiedElectric, reference.m_Prefab);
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
                                + " motor=" + motorActive + " reason=" + eligibilityReason);
                            return true;
                        }
                    }
                }
                owner = NextPlaybackOwner(em, owner);
                if (trace) chain += " -> " + owner;
            }
            InvalidatePlaybackAndVvvf(source);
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