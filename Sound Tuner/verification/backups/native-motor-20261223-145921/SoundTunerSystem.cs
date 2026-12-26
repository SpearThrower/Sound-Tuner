using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game;
using UnityEngine;
using UnityEngine.Networking;
using System.Reflection;
using Game.Prefabs;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;

namespace Sound_Tuner
{
    // IMPORTANT: all other partial declarations of SoundTunerSystem in this project
    // must use the same accessibility modifier (public in this replacement).
    public partial class SoundTunerSystem : GameSystemBase
    {

        private sealed class ClipRequest
        {
            public string Key;
            public string FilePath;
            public UnityWebRequest Request;
            public UnityWebRequestAsyncOperation Operation;
        }

        private struct ClipFileStamp : IEquatable<ClipFileStamp>
        {
            public long Length;
            public long LastWriteUtcTicks;

            public bool Equals(ClipFileStamp other) =>
                Length == other.Length && LastWriteUtcTicks == other.LastWriteUtcTicks;
        }

        private static readonly object s_clipLock = new object();
        private static readonly Dictionary<string, AudioClip> s_clips =
            new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, ClipFileStamp> s_clipFileStamps =
            new Dictionary<string, ClipFileStamp>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<AudioClip> s_retiredClips = new List<AudioClip>();
        private static volatile bool s_reloadRequested = true;
        private static volatile bool s_settingsRefreshRequested = true;
        private static volatile bool s_volumeRefreshRequested;
        public static void RequestVolumeRefresh() { s_volumeRefreshRequested=true; }
        private static volatile bool s_selectionUpdateRequested;
        private static volatile bool s_catalogRefreshRequested;
        private static readonly Dictionary<string, AudioClip> s_activeClips =
            new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> s_activeClipPaths =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> m_loadingMappings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<AudioClip> s_cleanupReferences = new HashSet<AudioClip>();
        private static bool s_hasArrivalEvents;
        private int m_arrivalGeneration;
        private int m_stationOwnerFailureCount;
        private Entity m_firstStationOwnerFailureVehicle,m_firstStationOwnerFailureWaypoint,m_firstStationOwnerFailureStop,m_firstStationOwnerFailureRoute;
        private float m_nextArrivalDiagnosticFlush;

        public static void RequestCatalogRefresh() { s_catalogRefreshRequested = true; }
        public static void RequestSettingsRefresh() { s_settingsRefreshRequested = true; }
        public static void RequestSelectionUpdate()
        {
            SoundpackCatalog.InvalidateSelectedRailRulePacks();
            s_selectionUpdateRequested = true;
        }
        private static volatile bool s_isClipsReady;

        private readonly Dictionary<string, AudioClip> m_pendingClips =
            new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ClipFileStamp> m_pendingClipFileStamps =
            new Dictionary<string, ClipFileStamp>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<AudioClip> m_reusedClips = new HashSet<AudioClip>();
        private readonly List<ClipRequest> m_requests = new List<ClipRequest>();

        private bool m_loadStarted;
        private bool m_loadCompleted;
        private bool m_clipsCommitted;

        internal static bool IsCustomClip(AudioClip clip) => clip!=null && (s_clips.Values.Contains(clip) || s_retiredClips.Contains(clip));

        public static bool IsClipsReady => s_isClipsReady;

        public static void RequestReload()
        {
            SoundpackCatalog.InvalidateSelectedRailRulePacks();
            s_reloadRequested = true;
        }

        /// <summary>
        /// Resolves the active custom AudioClip for a vanilla AudioClip key.
        /// </summary>
        public static bool TryResolveCustomClip(string audioKey, out AudioClip clip)
        {
            clip = null;
            if (string.IsNullOrWhiteSpace(audioKey))
                return false;

            lock (s_clipLock)
            {
                return s_activeClips.TryGetValue(audioKey.Trim(), out clip) && clip != null;
            }
        }

        internal static bool TryGetActiveMappingPath(string audioKey, out string path)
        {
            path = null;
            if (string.IsNullOrWhiteSpace(audioKey)) return false;
            lock (s_clipLock)
                return s_activeClipPaths.TryGetValue(audioKey.Trim(), out path);
        }
        protected override void OnCreate()
        {
            base.OnCreate();
            s_reloadRequested = true;
            CreateArrivalQuery();
        }

        protected override void OnDestroy()
        {
            FlushArrivalDiagnostics(true);
            SoundPlaybackHarmonyPatches.StopPlaybackTrace();
            ResetArrivalSession();
            // Restore vanilla clips before destroying the custom AudioClip objects.
            SoundPlaybackHarmonyPatches.RestoreAllOriginalClips();
            DisposePendingRequests();
            DestroyPendingClips();

            lock (s_clipLock)
            {
                s_activeClips.Clear();
                s_activeClipPaths.Clear();
                DestroyClipDictionary(s_clips);
                s_clipFileStamps.Clear();
                foreach (AudioClip retired in s_retiredClips)
                {
                    if (retired != null)
                        UnityEngine.Object.Destroy(retired);
                }
                s_retiredClips.Clear();
                s_cleanupReferences.Clear();
                s_hasArrivalEvents = false;
                s_isClipsReady = false;
            }

            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            SoundPlaybackHarmonyPatches.AdvancePlaybackTraceFrame();
            bool railSceneReady = !Game.SceneFlow.GameManager.instance.isGameLoading;
            if (railSceneReady && SoundPlaybackHarmonyPatches.PlaybackTraceActive
                && m_railTraceGeneration != SoundPlaybackHarmonyPatches.PlaybackTraceGeneration)
            {
                m_railTraceGeneration = SoundPlaybackHarmonyPatches.PlaybackTraceGeneration;
                LogRailSceneSnapshot(Mod.Settings?.PlaybackTraceOwner);
                m_railSnapshotPending = false;
            }
            else if (railSceneReady && m_railSnapshotPending)
            {
                m_railSnapshotPending = false;
                if (Mod.Settings?.EnableVvvfDiagnostics == true) LogRailSceneSnapshot(null);
            }
            if (s_catalogRefreshRequested)
            {
                s_catalogRefreshRequested = false;
                Mod.Settings?.RefreshSoundpacks();
            }
            if (s_selectionUpdateRequested)
            {
                s_selectionUpdateRequested = false;
                Mod.Settings?.RestoreSelectedSoundpacks();
                if (Mod.Settings?.EnableVvvfBeta == true) VvvfAudioSynth.RefreshBindings();
                s_reloadRequested = true;
            }
            if(s_volumeRefreshRequested)
            {
                s_volumeRefreshRequested=false;
                SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
            }
            if (s_settingsRefreshRequested)
            {
                s_settingsRefreshRequested = false;
                SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
            }
            if (s_reloadRequested)
            {
                s_reloadRequested = false;
                ResetClipLoading();
                BeginClipLoading();
            }

            if (m_loadStarted && !m_loadCompleted)
                PollClipRequests();

            if (m_loadCompleted && !m_clipsCommitted && !s_reloadRequested && !s_selectionUpdateRequested && !s_catalogRefreshRequested)
            {
                CommitPendingClips();
                m_clipsCommitted = true;
            }

            UpdateArrivals();
            UpdateVehicleFallbackSources();
            // Electric engine pitch is updated through the existing source path.
            FlushArrivalDiagnostics();
            CleanupRetiredClips();
        }

        private void ResetClipLoading()
        {
            m_arrivalGeneration++;
            DisposePendingRequests();
            DestroyPendingClips();
            m_loadStarted = false;
            m_loadCompleted = false;
            m_clipsCommitted = false;
        }

        private void BeginClipLoading()
        {
            m_loadStarted = true;

            // Use the validated in-memory mappings; a disk reload could discard a fresh UI selection.
            // Snapshot keys and paths together. Playback keeps the previous snapshot until commit.
            m_loadingMappings.Clear();
            foreach (string key in SoundpackCatalog.GetAllSupportedAudioKeys())
                if (SoundpackMappingStore.TryGet(key, out string path))
                    m_loadingMappings[key] = Path.GetFullPath(path);
            VehicleSoundSystem.AddMappings(m_loadingMappings);
            SoundpackMappingStore.AddEffectMappings(m_loadingMappings);
            string[] mappedFiles = m_loadingMappings.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (string filePath in mappedFiles)
            {
                try
                {
                    string fullPath = Path.GetFullPath(filePath);
                    if(!TryGetClipFileStamp(fullPath,out ClipFileStamp currentStamp))
                    {
                        Mod.DiagnosticWarning("Selected OGG is no longer available; its original sound will be used: "+fullPath);
                        continue;
                    }

                    AudioClip cached=null;
                    bool unchanged=false;
                    lock(s_clipLock)
                        unchanged=s_clips.TryGetValue(fullPath,out cached)
                            &&s_clipFileStamps.TryGetValue(fullPath,out ClipFileStamp cachedStamp)
                            &&cachedStamp.Equals(currentStamp);
                    if(unchanged && IsUsableAudioClip(cached))
                    {
                        m_pendingClips[fullPath]=cached;
                        m_pendingClipFileStamps[fullPath]=currentStamp;
                        m_reusedClips.Add(cached);
                    }
                    else StartClipRequest(fullPath, fullPath);
                }
                catch (Exception ex)
                {
                    Mod.DiagnosticWarning(string.Format(
                        "Could not prepare mapped OGG '{0}': {1}", filePath, ex.Message));
                }
            }

            if (m_requests.Count == 0)
            {
                if(m_pendingClips.Count==0)
                    Mod.log.Info("No selected custom OGG files are available. Vanilla audio will be retained.");
                else
                    Mod.log.Info("Reusing "+m_pendingClips.Count+" unchanged decoded custom OGG clip(s).");
                m_loadCompleted = true;
                return;
            }

            Mod.log.Info(string.Format(
                "Started loading {0} selected/legacy custom OGG clip(s).",
                m_requests.Count));
        }

        private void StartClipRequest(string key, string fullFilePath)
        {
            try
            {
                string uri = new Uri(fullFilePath).AbsoluteUri;
                UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(uri, AudioType.OGGVORBIS);
                if (request.downloadHandler is DownloadHandlerAudioClip handler)
                    handler.streamAudio = false;

                UnityWebRequestAsyncOperation operation = request.SendWebRequest();
                m_requests.Add(new ClipRequest
                {
                    Key = key,
                    FilePath = fullFilePath,
                    Request = request,
                    Operation = operation
                });
            }
            catch (Exception ex)
            {
                Mod.DiagnosticWarning(string.Format(
                    "Could not start OGG load for '{0}': {1}. Vanilla audio will be retained.",
                    fullFilePath, ex.Message));
            }
        }

        private void PollClipRequests()
        {
            for (int i = m_requests.Count - 1; i >= 0; i--)
            {
                ClipRequest item = m_requests[i];
                if (item.Operation != null && !item.Operation.isDone)
                    continue;

                try
                {
                    if (item.Request.result != UnityWebRequest.Result.Success)
                    {
                        Mod.DiagnosticWarning(string.Format(
                            "Could not load '{0}': {1}", item.FilePath, item.Request.error));
                    }
                    else
                    {
                        AudioClip clip = DownloadHandlerAudioClip.GetContent(item.Request);
                        if (clip == null)
                        {
                            Mod.DiagnosticWarning(string.Format(
                                "OGG decoder returned an invalid AudioClip for '{0}'.", item.FilePath));
                        }
                        else
                        {
                            if (clip.loadState != AudioDataLoadState.Loaded)
                                clip.LoadAudioData();

                            if (!IsUsableAudioClip(clip))
                            {
                                Mod.DiagnosticWarning(string.Format(
                                    "Audio data failed after decoding for '{0}'.", item.FilePath));
                                UnityEngine.Object.Destroy(clip);
                            }
                            else
                            {
                                if(!TryGetClipFileStamp(item.FilePath,out ClipFileStamp stamp))
                                {
                                    Mod.DiagnosticWarning("OGG disappeared while loading; preserving the original sound: "+item.FilePath);
                                    UnityEngine.Object.Destroy(clip);
                                    continue;
                                }
                                clip.name = Path.GetFileNameWithoutExtension(item.FilePath);
                                m_pendingClips[item.Key] = clip;
                                m_pendingClipFileStamps[item.Key]=stamp;
                                Mod.DiagnosticInfo(string.Format(
                                    "Loaded pending audio: {0} ({1}ch, {2}Hz, {3:0.00}s).",
                                    clip.name, clip.channels, clip.frequency, clip.length));
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Mod.DiagnosticWarning(string.Format(
                        "Could not finish loading '{0}': {1}", item.FilePath, ex.Message));
                }
                finally
                {
                    item.Request?.Dispose();
                    m_requests.RemoveAt(i);
                }
            }

            if (m_requests.Count == 0)
                m_loadCompleted = true;
        }

        private static bool IsUsableAudioClip(AudioClip clip)
        {
            return clip != null
                && clip.loadState == AudioDataLoadState.Loaded
                && clip.samples > 0
                && clip.channels > 0
                && clip.frequency > 0;
        }

        private void CommitPendingClips()
        {
            int activeCount;
            lock (s_clipLock)
            {
                foreach (AudioClip oldClip in s_clips.Values)
                {
                    if (oldClip != null && !m_reusedClips.Contains(oldClip))
                        s_retiredClips.Add(oldClip);
                }

                s_clips.Clear();
                s_clipFileStamps.Clear();
                foreach (KeyValuePair<string, AudioClip> item in m_pendingClips)
                {
                    s_clips[item.Key] = item.Value;
                    if(m_pendingClipFileStamps.TryGetValue(item.Key,out ClipFileStamp stamp))
                        s_clipFileStamps[item.Key]=stamp;
                }

                s_activeClips.Clear();
                s_activeClipPaths.Clear();
                foreach (KeyValuePair<string, string> mapping in m_loadingMappings)
                    if (s_clips.TryGetValue(mapping.Value, out AudioClip loaded))
                    {
                        s_activeClips[mapping.Key] = loaded;
                        s_activeClipPaths[mapping.Key] = mapping.Value;
                    }
                s_hasArrivalEvents = s_activeClips.Keys.Any(key => key.StartsWith("effect/TrainArrival/", StringComparison.Ordinal)
                    && (key.EndsWith("/event/Arrived", StringComparison.Ordinal) || key.EndsWith("/event/Approaching", StringComparison.Ordinal)));
                m_pendingClips.Clear();
                m_pendingClipFileStamps.Clear();
                m_reusedClips.Clear();
                activeCount = s_clips.Count;
                s_isClipsReady = activeCount > 0;
            }

            Mod.log.Info(string.Format(
                "Custom audio reload complete. {0} decoded OGG clip(s) are active for {1} mapping(s).",
                activeCount,s_activeClips.Count));

            // Swap all existing tracked/scene AudioSources to the newly loaded clip objects.
            SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
            CleanupRetiredClips();
        }

        private static void CleanupRetiredClips()
        {
            if (s_retiredClips.Count == 0) return;
            // Do not nest s_clipLock and the playback tracker lock: playback resolution takes
            // those locks in the opposite order. Capture references first to avoid lock inversion.
            HashSet<AudioClip> currentlyReferenced = SoundPlaybackHarmonyPatches.GetReferencedCustomClips(s_cleanupReferences);
            foreach (var source in s_arrivalSources) if(source != null && source.clip != null) currentlyReferenced.Add(source.clip);

            lock (s_clipLock)
            {
                if (s_retiredClips.Count == 0)
                    return;

                int destroyedCount = 0;
                for (int i = s_retiredClips.Count - 1; i >= 0; i--)
                {
                    AudioClip clip = s_retiredClips[i];
                    if (clip == null)
                    {
                        s_retiredClips.RemoveAt(i);
                        continue;
                    }

                    if (!currentlyReferenced.Contains(clip))
                    {
                        UnityEngine.Object.Destroy(clip);
                        s_retiredClips.RemoveAt(i);
                        destroyedCount++;
                    }
                }

                if (destroyedCount > 0)
                {
                    Mod.DiagnosticInfo(string.Format(
                        "Old AudioClip cleanup completed. Destroyed: {0}, retained temporarily: {1}.",
                        destroyedCount, s_retiredClips.Count));
                }
            }
            s_cleanupReferences.Clear();
        }

        private void DisposePendingRequests()
        {
            foreach (ClipRequest item in m_requests)
                item.Request?.Dispose();
            m_requests.Clear();
        }

        private void DestroyPendingClips()
        {
            foreach(AudioClip clip in m_pendingClips.Values)
                if(clip!=null && !m_reusedClips.Contains(clip)) UnityEngine.Object.Destroy(clip);
            m_pendingClips.Clear();
            m_pendingClipFileStamps.Clear();
            m_reusedClips.Clear();
        }

        private static bool TryGetClipFileStamp(string filePath,out ClipFileStamp stamp)
        {
            stamp=default(ClipFileStamp);
            try
            {
                var file=new FileInfo(filePath);
                if(!file.Exists) return false;
                stamp=new ClipFileStamp {Length=file.Length,LastWriteUtcTicks=file.LastWriteTimeUtc.Ticks};
                return true;
            }
            catch(IOException ex)
            {
                Mod.DiagnosticWarning("Could not inspect selected OGG '"+filePath+"': "+ex.Message);
                return false;
            }
            catch(UnauthorizedAccessException ex)
            {
                Mod.DiagnosticWarning("Could not inspect selected OGG '"+filePath+"': "+ex.Message);
                return false;
            }
        }

        private static void DestroyClipDictionary(Dictionary<string, AudioClip> dictionary)
        {
            foreach (AudioClip clip in dictionary.Values)
            {
                if (clip != null)
                    UnityEngine.Object.Destroy(clip);
            }
            dictionary.Clear();
        }


        private struct ArrivalState { public Entity Stop, Route, Waypoint; public bool Boarding, Arriving; public ApproachVisit Approach; }
        private sealed class VehicleFallbackSource
        {
            public Entity Entity;
            public string Owner;
            public string Category;
            public string AudioKey;
            public AudioClip Clip;
            public GameObject GameObject;
            public AudioSource Source;
            public VehicleSpeedProfile SpeedProfile;
            public bool VanillaFallback;
            public bool IsMotor;
        }
        private struct VehicleSpeedProfile
        {
            public float MinSpeed,MaxSpeed;
            public float MinPitch,MaxPitch;
            public float MinVolume,MaxVolume;
            public string Source;
        }
        private const float VehicleSpeedFadeInMetersPerSecond=1f;
        private const float VehicleStoppedSpeedThreshold=0.05f;
        private EntityQuery m_arrivalQuery;
        private EntityQuery m_vehicleFallbackQuery;
        private EntityQuery m_unclassifiedVehicleFallbackQuery;
        private EntityQuery m_railSceneQuery;
        private bool m_railSnapshotPending;
        private int m_railTraceGeneration;
        private sealed class RailSceneSample
        {
            public string Name;
            public Entity Vehicle, Prefab;
            public int Count;
            public float DistanceSquared, Speed;
        }
        private readonly Dictionary<Entity,ArrivalState> m_arrivals = new Dictionary<Entity,ArrivalState>();
        private readonly Dictionary<string,VehicleFallbackSource> m_vehicleFallbackSources = new Dictionary<string,VehicleFallbackSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<AudioSource> s_arrivalSources = new List<AudioSource>();
        private sealed class MotorRequest
        {
            public string Owner, Category, Key;
            public AudioClip Original;
            public int LastFrame;
            public bool FromFallback;
        }
        private sealed class MutedMotorSource
        {
            public AudioSource Source;
            public Entity Owner;
            public bool WasMuted;
        }
        private static readonly Dictionary<Entity, MotorRequest> s_motorRequests = new Dictionary<Entity, MotorRequest>();
        private static readonly Dictionary<Entity, VehicleFallbackSource> s_motorSources = new Dictionary<Entity, VehicleFallbackSource>();
        private static readonly Dictionary<int, MutedMotorSource> s_mutedMotors = new Dictionary<int, MutedMotorSource>();
        private static readonly HashSet<string> s_reportedMotorTransitions = new HashSet<string>();
        private static readonly List<int> s_motorRestoreIds = new List<int>();
        private readonly List<Entity> m_expiredMotorRequests = new List<Entity>();
        private struct MotorCandidate { public Entity Entity; public float DistanceSquared; }
        private readonly List<MotorCandidate> m_motorCandidates = new List<MotorCandidate>(8);
        private Camera m_motorCamera;
        private AudioListener m_motorListener;
        private int m_motorListenerCheckFrame = -120;
        private const int MaxMotorSources = 8;
        private const float MotorRangeSquared = 200f * 200f;

        internal static bool TryUseMotorSource(AudioSource source, Entity ownerEntity, string owner, string category, AudioClip original)
        {
            if (source == null || original == null || Mod.Settings?.EnableVvvfBeta != true)
            {
                RestoreMotorOriginal(source);
                return false;
            }
            string key = SoundPlaybackHarmonyPatches.NormalizeClipName(original.name);
            if (!VehicleSoundSystem.IsVvvfElectricEngine(owner, category, key))
            {
                RestoreMotorOriginal(source);
                return false;
            }
            QueueMotorRequest(ownerEntity, owner, category, key, original);
            if (!s_motorSources.TryGetValue(ownerEntity, out var motor) || motor.Source == null
                || !motor.Source.isPlaying || motor.AudioKey != key || motor.Source == source)
            {
                RestoreMotorOriginal(source);
                return false;
            }
            int id = source.GetInstanceID();
            if (!s_mutedMotors.TryGetValue(id, out var muted) || muted.Source != source || muted.Owner != ownerEntity)
            {
                RestoreMotorOriginal(source);
                SoundPlaybackHarmonyPatches.ForgetSource(source);
                s_mutedMotors[id] = new MutedMotorSource { Source = source, Owner = ownerEntity, WasMuted = source.mute };
                if (Mod.Settings?.EnableVvvfDiagnostics == true && s_reportedMotorTransitions.Count < 128
                    && s_reportedMotorTransitions.Add(owner + "|" + key))
                    Mod.log.Info("[VVVF replacement active] owner=" + owner + " entity=" + ownerEntity
                        + " original=" + key + " nativeSource=" + id + " motorSource=" + motor.Source.GetInstanceID()
                        + " motorPlaying=" + motor.Source.isPlaying);
            }
            source.mute = true;
            if (SoundPlaybackHarmonyPatches.PlaybackTraceActive)
            {
                SoundPlaybackHarmonyPatches.TraceSource(source, owner, category, "native-muted",
                    "entity=" + ownerEntity + " original=" + key + " motorSource=" + motor.Source.GetInstanceID());
                SoundPlaybackHarmonyPatches.TraceSource(motor.Source, owner, category, "motor-playing",
                    "entity=" + ownerEntity + " original=" + key + " nativeSource=" + id);
            }
            return true;
        }

        private static void QueueMotorRequest(Entity entity, string owner, string category, string key, AudioClip original, bool fromFallback = false)
        {
            if (!s_motorRequests.TryGetValue(entity, out var request))
                s_motorRequests[entity] = request = new MotorRequest();
            request.Owner = owner; request.Category = category; request.Key = key;
            request.Original = original; request.LastFrame = UnityEngine.Time.frameCount;
            request.FromFallback = fromFallback;
        }
        internal static void RestoreMotorOriginal(AudioSource source)
        {
            if (source == null) return;
            int id = source.GetInstanceID();
            if (!s_mutedMotors.TryGetValue(id, out var muted) || muted.Source != source) return;
            source.mute = muted.WasMuted;
            s_mutedMotors.Remove(id);
        }

        internal static void RestoreMotorOriginals()
        {
            foreach (var muted in s_mutedMotors.Values)
                if (muted.Source != null) muted.Source.mute = muted.WasMuted;
            s_mutedMotors.Clear();
        }

        private static void RestoreMotorOriginals(Entity owner)
        {
            s_motorRestoreIds.Clear();
            foreach (var pair in s_mutedMotors)
                if (pair.Value.Owner == owner) s_motorRestoreIds.Add(pair.Key);
            foreach (int id in s_motorRestoreIds)
            {
                var muted = s_mutedMotors[id];
                if (muted.Source != null) muted.Source.mute = muted.WasMuted;
                s_mutedMotors.Remove(id);
            }
            s_motorRestoreIds.Clear();
        }
        private bool m_arrivalSessionReady;
        private int m_observedArrivalGeneration;
        private readonly HashSet<Entity> m_seenArrivals = new HashSet<Entity>();
        private readonly List<Entity> m_deadArrivals = new List<Entity>();
        private readonly HashSet<string> m_seenVehicleFallbackSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> m_deadVehicleFallbackSources = new List<string>();
        private readonly HashSet<string> m_reportedMissingVanillaFallbackClips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private void CreateArrivalQuery()
        {
            m_arrivalQuery=GetEntityQuery(ComponentType.ReadOnly<Game.Vehicles.PublicTransport>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Game.Common.Target>(), ComponentType.ReadOnly<Game.Routes.CurrentRoute>());
            m_vehicleFallbackQuery=GetEntityQuery(ComponentType.ReadOnly<Game.Vehicles.Train>(),
                ComponentType.ReadOnly<PrefabRef>(),ComponentType.ReadOnly<Game.Objects.Transform>());
            m_unclassifiedVehicleFallbackQuery=GetEntityQuery(ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadOnly<Game.Objects.Transform>());
            m_railSceneQuery=GetEntityQuery(ComponentType.ReadOnly<Game.Vehicles.Train>(),
                ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Objects.Transform>());
        }
        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose,mode);
            ResetArrivalSession();
            SoundPlaybackHarmonyPatches.RestoreAllOriginalClips();
            m_arrivalSessionReady=mode==GameMode.Game;
            m_railSnapshotPending=mode==GameMode.Game && Mod.Settings?.EnableVvvfDiagnostics==true;
            s_reloadRequested=true;
        }
        private void ResetArrivalSession()
        {
            m_arrivals.Clear(); m_seenArrivals.Clear(); m_deadArrivals.Clear(); m_arrivalSessionReady=false;
            StopArrivalSources();
            StopVehicleFallbackSources();
        }
        internal static bool IsArrivalSource(AudioSource source) => s_arrivalSources.Contains(source);
        internal static void TraceArrivalSources(string stage)
        {
            foreach(var source in s_arrivalSources)
                if(source!=null) SoundPlaybackHarmonyPatches.TraceSource(source,source.gameObject==null?null:source.gameObject.name,"TrainArrival",stage);
        }
        internal static void StopArrivalSources()
        {
            foreach(var source in s_arrivalSources)
                if(source!=null) { source.Stop(); UnityEngine.Object.Destroy(source.gameObject); }
            s_arrivalSources.Clear();
        }
        // One ECS snapshot at city load or on an explicit playback trace. This
        // describes live entities, not prefab inventory, and never creates audio.
        private void LogRailSceneSnapshot(string ownerFilter)
        {
            if (m_railSceneQuery == null || Game.SceneFlow.GameManager.instance.isGameLoading) return;
            var prefabs = World.GetExistingSystemManaged<PrefabSystem>();
            if (prefabs == null) return;
            string filter = (ownerFilter ?? "").Trim();
            var samples = new Dictionary<Entity, RailSceneSample>();
            var camera = Camera.main;
            Vector3 listener = camera != null ? camera.transform.position : Vector3.zero;
            int total = 0, matched = 0;
            using (var entities = m_railSceneQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity entity in entities)
                {
                    total++;
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab;
                    if (!prefabs.TryGetPrefab(prefab, out PrefabBase _)) continue;
                    string name = prefabs.GetPrefabName(prefab);
                    bool match = filter.Length != 0
                        ? name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                        : name == "SubwayEngine01" || name == "SubwayCar01"
                            || name == "EU_TrainPassengerEngine01" || name == "NA_TrainPassengerEngine01"
                            || name == "TramEngine01";
                    if (!match) continue;
                    matched++;
                    var p = EntityManager.GetComponentData<Game.Objects.Transform>(entity).m_Position;
                    float dx=p.x-listener.x, dy=p.y-listener.y, dz=p.z-listener.z;
                    float distance = camera != null ? dx*dx+dy*dy+dz*dz : float.PositiveInfinity;
                    if (!samples.TryGetValue(prefab, out var sample))
                        samples[prefab] = sample = new RailSceneSample { Name=name, Prefab=prefab, DistanceSquared=float.PositiveInfinity };
                    sample.Count++;
                    if (sample.Vehicle == Entity.Null || distance < sample.DistanceSquared)
                    {
                        sample.Vehicle=entity; sample.DistanceSquared=distance;
                        sample.Speed=EntityManager.HasComponent<Game.Objects.Moving>(entity)
                            ? Unity.Mathematics.math.length(EntityManager.GetComponentData<Game.Objects.Moving>(entity).m_Velocity) : float.NaN;
                    }
                }
            }
            Mod.log.Info("[Rail scene snapshot] filter=" + (filter.Length == 0 ? "<stock comparison>" : filter)
                + " trainEntities=" + total + " matched=" + matched + " prefabs=" + samples.Count
                + " camera=" + (camera != null));
            if (filter.Length == 0)
                foreach (string expected in new[] { "SubwayEngine01", "SubwayCar01", "EU_TrainPassengerEngine01", "NA_TrainPassengerEngine01", "TramEngine01" })
                    if (!samples.Values.Any(v => v.Name == expected))
                        Mod.log.Info("[Rail scene snapshot] owner=" + expected + " liveEntities=0");
            foreach (var sample in samples.Values.OrderBy(v => v.DistanceSquared).Take(24))
            {
                string energy="<unavailable>", track="<unavailable>";
                if (EntityManager.HasComponent<TrainData>(sample.Prefab))
                {
                    var data=EntityManager.GetComponentData<TrainData>(sample.Prefab);
                    energy=data.m_EnergyType.ToString(); track=data.m_TrackType.ToString();
                }
                Mod.log.Info("[Rail scene snapshot] owner=" + sample.Name + " liveEntities=" + sample.Count
                    + " sample=" + sample.Vehicle + " prefab=" + sample.Prefab
                    + " distance=" + Math.Sqrt(sample.DistanceSquared).ToString("F1")
                    + " speedKmh=" + (sample.Speed*3.6f).ToString("F1") + " energy=" + energy + " track=" + track
                    + " directOnEntity=" + EntityManager.HasBuffer<Game.Prefabs.AudioSourceData>(sample.Vehicle));
                Entity directEntity = EntityManager.HasBuffer<Game.Prefabs.AudioSourceData>(sample.Vehicle)
                    ? sample.Vehicle : sample.Prefab;
                if (EntityManager.HasBuffer<Game.Prefabs.AudioSourceData>(directEntity))
                {
                    var directSources = EntityManager.GetBuffer<Game.Prefabs.AudioSourceData>(directEntity, true);
                    for (int i=0; i<directSources.Length && i<8; i++)
                    {
                        Entity sfxEntity = directSources[i].m_SFXEntity;
                        string directClip = "<unresolved>";
                        if (prefabs.TryGetPrefab(sfxEntity, out PrefabBase directPrefab))
                            directClip = directPrefab.components.OfType<Game.Prefabs.Effects.SFX>()
                                .Select(sfx => sfx.m_AudioClip == null ? "<null>" : sfx.m_AudioClip.name).FirstOrDefault() ?? "<none>";
                        Mod.log.Info("[Rail direct source] owner=" + sample.Name + " dataEntity=" + directEntity
                            + " slot=" + i + " sfxEntity=" + sfxEntity + " original=" + directClip);
                    }
                }
                if (!EntityManager.HasBuffer<Effect>(sample.Prefab)) continue;
                var effects=EntityManager.GetBuffer<Effect>(sample.Prefab, true);
                for (int i=0, reported=0; i<effects.Length && reported<8; i++)
                {
                    if (!prefabs.TryGetPrefab(effects[i].m_Effect, out PrefabBase fx)) continue;
                    foreach (var sfx in fx.components.OfType<Game.Prefabs.Effects.SFX>())
                    {
                        if (sfx.m_AudioClip == null || reported >= 8) continue;
                        string key=SoundPlaybackHarmonyPatches.NormalizeClipName(sfx.m_AudioClip.name);
                        string category=VehicleSoundSystem.GetDetectedVehicleCategory(sample.Name, "Train");
                        Mod.log.Info("[Rail prefab effect] owner=" + sample.Name + " effectIndex=" + i + " original=" + key
                            + " loop=" + sfx.m_Loop + " vehicleSfx=" + (sfx.GetComponent<Game.Prefabs.Effects.VehicleSFX>() != null)
                            + " eligibility=" + VehicleSoundSystem.GetVvvfEligibilityReason(sample.Name, category, key));
                        reported++;
                    }
                }
            }
        }

        private void UpdateVehicleFallbackSources()
        {
            if(m_vehicleFallbackQuery==null) return;
            if(!VehicleSoundSystem.HasNoOriginalClipFallbackMappings() && Mod.Settings?.EnableVvvfBeta != true)
            {
                StopVehicleFallbackSources();
                return;
            }
            if(Game.SceneFlow.GameManager.instance.isGameLoading)
            {
                StopVehicleFallbackSources();
                return;
            }
            m_seenVehicleFallbackSources.Clear();
            var prefabSystem=World.GetExistingSystemManaged<PrefabSystem>();
            EntityQuery fallbackQuery=VehicleSoundSystem.HasUnclassifiedNoOriginalClipFallbackMappings()
                ? m_unclassifiedVehicleFallbackQuery : m_vehicleFallbackQuery;
            if (VehicleSoundSystem.HasNoOriginalClipFallbackMappings())
            using(var entities=fallbackQuery.ToEntityArray(Allocator.Temp))
            foreach(var entity in entities)
            {
                var reference=EntityManager.GetComponentData<PrefabRef>(entity);
                if(!prefabSystem.TryGetPrefab(reference.m_Prefab,out PrefabBase prefab)) continue;
                string owner=prefabSystem.GetPrefabName(reference.m_Prefab);
                string detectedCategory=VehicleSoundSystem.GetDetectedVehicleCategory(owner,"Train");
                foreach(string audioKey in VehicleSoundSystem.GetNoOriginalClipFallbackAudioKeys(owner))
                {
                    string category=VehicleSoundSystem.GetVehicleAudioCategory(owner,detectedCategory,audioKey);
                    string mappingKey=VehicleSoundSystem.Key(owner,audioKey);
                    bool vanillaFallback=!TryResolveCustomClip(mappingKey,out AudioClip clip);
                    if(vanillaFallback && !VehicleSoundSystem.TryGetVanillaFallbackClip(audioKey,out clip))
                    {
                        string missingKey=owner+"|"+audioKey;
                        if(m_reportedMissingVanillaFallbackClips.Add(missingKey))
                            Mod.DiagnosticWarning("[Vehicle fallback] source=skipped owner="+owner+" category="+category+
                                " key="+audioKey+" reason=vanilla-clip-unavailable");
                        continue;
                    }
                    if (Mod.Settings?.EnableVvvfBeta == true
                        && VehicleSoundSystem.IsVvvfElectricEngine(owner, category, audioKey))
                    {
                        AudioClip motorOriginal = VehicleSoundSystem.TryGetVanillaFallbackClip(audioKey, out var original)
                            ? original : clip;
                        QueueMotorRequest(entity, owner, category, audioKey, motorOriginal, true);
                        continue;
                    }
                    string sourceKey=entity+"|"+owner+"|"+audioKey;
                    m_seenVehicleFallbackSources.Add(sourceKey);
                    if(!m_vehicleFallbackSources.TryGetValue(sourceKey,out VehicleFallbackSource fallback)
                        || fallback.Source==null || fallback.GameObject==null)
                    {
                        if(fallback!=null) RemoveVehicleFallbackSource(sourceKey);
                        if(!CreateVehicleFallbackSource(entity,reference.m_Prefab,owner,category,audioKey,clip,vanillaFallback,prefab,out fallback)) continue;
                        m_vehicleFallbackSources[sourceKey]=fallback;
                    }
                    else if(fallback.Clip!=clip || fallback.VanillaFallback!=vanillaFallback
                        || !string.Equals(fallback.Category,category,StringComparison.OrdinalIgnoreCase))
                    {
                        fallback.Category=category;
                        fallback.Clip=clip;
                        fallback.VanillaFallback=vanillaFallback;
                        fallback.Source.loop=true;
                        SoundPlaybackHarmonyPatches.BindVehicle(fallback.Source,owner,category,clip,audioKey);
                    }
                    UpdateFallbackMotion(fallback, entity);
                }
            }
            UpdateMotorSources();
            m_deadVehicleFallbackSources.Clear();
            foreach(string sourceKey in m_vehicleFallbackSources.Keys)
                if(!m_seenVehicleFallbackSources.Contains(sourceKey)) m_deadVehicleFallbackSources.Add(sourceKey);
            foreach(string sourceKey in m_deadVehicleFallbackSources) RemoveVehicleFallbackSource(sourceKey);
            m_deadVehicleFallbackSources.Clear();
        }
        private void UpdateFallbackMotion(VehicleFallbackSource fallback, Entity entity)
        {
        var position=EntityManager.GetComponentData<Game.Objects.Transform>(entity).m_Position;
        fallback.GameObject.transform.position=new Vector3(position.x,position.y,position.z);
        // AudioManager.UpdateAudioSourceByVelocity derives speed from Moving.m_Velocity.
        float speed=EntityManager.HasComponent<Game.Objects.Moving>(entity)
            ? Unity.Mathematics.math.length(EntityManager.GetComponentData<Game.Objects.Moving>(entity).m_Velocity) : 0f;
        if(float.IsNaN(speed)||float.IsInfinity(speed)) speed=0f;
        float speedRange=fallback.SpeedProfile.MaxSpeed-fallback.SpeedProfile.MinSpeed;
        float normalizedSpeed=speedRange>0f
            ? Mathf.Clamp((speed-fallback.SpeedProfile.MinSpeed)/speedRange,0f,1f) : 0f;
        float speedPitch=fallback.SpeedProfile.MinPitch+
            (fallback.SpeedProfile.MaxPitch-fallback.SpeedProfile.MinPitch)*normalizedSpeed;
        float speedVolume=fallback.SpeedProfile.MinVolume+
            (fallback.SpeedProfile.MaxVolume-fallback.SpeedProfile.MinVolume)*normalizedSpeed;
        speedVolume*=Mathf.Clamp01(speed/VehicleSpeedFadeInMetersPerSecond);
        if(speed<=VehicleStoppedSpeedThreshold) speedVolume=0f;
        if (VvvfAudioSynth.NeedsSpeed(fallback.Source))
            VvvfAudioSynth.PublishSpeed(fallback.Source, speed);
        SoundPlaybackHarmonyPatches.UpdateVehicleSpeed(fallback.Source,speedVolume,speedPitch);
        }

        private bool CreateVehicleFallbackSource(Entity entity,Entity prefabEntity,string owner,string category,string audioKey,
            AudioClip clip,bool vanillaFallback,PrefabBase prefab,out VehicleFallbackSource fallback)
        {
            fallback=null;
            var audio=World.GetExistingSystemManaged<Game.Audio.AudioManager>();
            var mixer=typeof(Game.Audio.AudioManager).GetField("m_WorldGroup",BindingFlags.NonPublic|BindingFlags.Instance);
            var group=audio==null || mixer==null?null:mixer.GetValue(audio) as UnityEngine.Audio.AudioMixerGroup;
            if(group==null)
            {
                Mod.DiagnosticWarning("[Vehicle fallback] source=skipped owner="+owner+" category="+category+" key="+audioKey+
                    " reason=world-mixer-unavailable");
                return false;
            }
            var go=new GameObject("Sound Tuner vehicle fallback");
            var source=go.AddComponent<AudioSource>();
            source.playOnAwake=false;
            source.loop=true;
            source.spatialBlend=1f;
            source.volume=1f;
            source.minDistance=15f;
            source.maxDistance=200f;
            source.rolloffMode=AudioRolloffMode.Linear;
            source.dopplerLevel=0f;
            source.outputAudioMixerGroup=group;
            source.clip=clip;
            if (VehicleSoundSystem.IsVvvfElectricEngine(owner, category, audioKey))
                SoundPlaybackHarmonyPatches.BindMotorVehicle(source,owner,category,clip,audioKey);
            else SoundPlaybackHarmonyPatches.BindVehicle(source,owner,category,clip,audioKey);
            source.Play();
            VehicleSpeedProfile speedProfile=GetVehicleSpeedProfile(prefabEntity,audioKey);
            fallback=new VehicleFallbackSource {Entity=entity,Owner=owner,Category=category,AudioKey=audioKey,
                Clip=clip,GameObject=go,Source=source,SpeedProfile=speedProfile,VanillaFallback=vanillaFallback};
            var position=EntityManager.GetComponentData<Game.Objects.Transform>(entity).m_Position;
            go.transform.position=new Vector3(position.x,position.y,position.z);
            Mod.DiagnosticInfo("[Vehicle fallback] source=created owner="+owner+" category="+category+" key="+audioKey+
                " prefabType="+prefab.GetType().FullName+" entity="+entity+" position="+go.transform.position+
                " clip-source="+(vanillaFallback?"vanilla":"custom")+" clip="+clip.name+" default=spatial-loop speed-profile="+
                speedProfile.Source+" mixer="+group.name);
            return true;
        }
        private void UpdateMotorSources()
        {
            if (Mod.Settings?.EnableVvvfBeta != true)
            {
                RestoreMotorOriginals();
                s_motorSources.Clear();
                s_motorRequests.Clear();
                return;
            }
            m_expiredMotorRequests.Clear();
            m_motorCandidates.Clear();
            if (s_motorRequests.Count == 0) return;
            int frame = UnityEngine.Time.frameCount;
            if (frame - m_motorListenerCheckFrame >= 120)
            {
                m_motorListenerCheckFrame = frame;
                m_motorCamera = Camera.main;
                if (m_motorCamera == null) m_motorListener = UnityEngine.Object.FindObjectOfType<AudioListener>();
            }
            bool hasListener = m_motorCamera != null || m_motorListener != null;
            Vector3 listener = m_motorCamera != null ? m_motorCamera.transform.position
                : m_motorListener != null ? m_motorListener.transform.position : new Vector3();
            foreach (var pair in s_motorRequests)
            {
                Entity entity = pair.Key;
                MotorRequest request = pair.Value;
                if ((request.FromFallback && request.LastFrame != frame) || frame - request.LastFrame > 120 || !EntityManager.Exists(entity)
                    || !EntityManager.HasComponent<PrefabRef>(entity)
                    || !EntityManager.HasComponent<Game.Objects.Transform>(entity))
                {
                    m_expiredMotorRequests.Add(entity);
                    continue;
                }
                var p = EntityManager.GetComponentData<Game.Objects.Transform>(entity).m_Position;
                float dx = p.x - listener.x, dy = p.y - listener.y, dz = p.z - listener.z;
                float distance = hasListener ? dx * dx + dy * dy + dz * dz
                    : s_motorSources.ContainsKey(entity) ? 0f : 1f;
                if (distance > MotorRangeSquared) continue;
                int index = m_motorCandidates.Count;
                while (index > 0 && m_motorCandidates[index - 1].DistanceSquared > distance) index--;
                if (index >= MaxMotorSources) continue;
                m_motorCandidates.Insert(index, new MotorCandidate { Entity = entity, DistanceSquared = distance });
                if (m_motorCandidates.Count > MaxMotorSources) m_motorCandidates.RemoveAt(MaxMotorSources);
            }
            foreach (Entity entity in m_expiredMotorRequests) s_motorRequests.Remove(entity);
            m_expiredMotorRequests.Clear();
            foreach (var pair in s_motorSources)
            {
                bool selected = false;
                foreach (var candidate in m_motorCandidates)
                    if (candidate.Entity == pair.Key) { selected = true; break; }
                if (!selected) m_expiredMotorRequests.Add(pair.Key);
            }
            foreach (Entity entity in m_expiredMotorRequests)
            {
                if (s_motorSources.TryGetValue(entity, out var oldMotor))
                    RemoveVehicleFallbackSource(entity + "|" + oldMotor.Owner + "|" + oldMotor.AudioKey);
            }
            m_expiredMotorRequests.Clear();
            var prefabSystem = World.GetExistingSystemManaged<PrefabSystem>();
            foreach (var candidate in m_motorCandidates)
            {
                Entity entity = candidate.Entity;
                MotorRequest request = s_motorRequests[entity];
                var reference = EntityManager.GetComponentData<PrefabRef>(entity);
                if (prefabSystem.GetPrefabName(reference.m_Prefab) != request.Owner
                    || !prefabSystem.TryGetPrefab(reference.m_Prefab, out PrefabBase prefab)) continue;
                if (s_motorSources.TryGetValue(entity, out var previous)
                    && (previous.AudioKey != request.Key || previous.Clip != request.Original))
                    RemoveVehicleFallbackSource(entity + "|" + previous.Owner + "|" + previous.AudioKey);
                string sourceKey = entity + "|" + request.Owner + "|" + request.Key;
                m_seenVehicleFallbackSources.Add(sourceKey);
                if (!m_vehicleFallbackSources.TryGetValue(sourceKey, out var motor)
                    || motor.Source == null || motor.GameObject == null)
                {
                    if (motor != null) RemoveVehicleFallbackSource(sourceKey);
                    if (!CreateVehicleFallbackSource(entity, reference.m_Prefab, request.Owner, request.Category,
                        request.Key, request.Original, true, prefab, out motor)) continue;
                    m_vehicleFallbackSources[sourceKey] = motor;
                }
                motor.IsMotor = true;
                s_motorSources[entity] = motor;
                UpdateFallbackMotion(motor, entity);
            }
            m_expiredMotorRequests.Clear();
        }

        private VehicleSpeedProfile GetVehicleSpeedProfile(Entity prefabEntity,string audioKey)
        {
            var fallback=new VehicleSpeedProfile
            {
                MinSpeed=0f,MaxSpeed=Game.Vehicles.VehicleUtils.MAX_TRAIN_SPEED,
                MinPitch=0.8f,MaxPitch=1.25f,MinVolume=0.2f,MaxVolume=1f,Source="default"
            };
            VehicleSpeedProfile? firstProfile=null;
            if(EntityManager.HasBuffer<Effect>(prefabEntity))
            {
                var prefabSystem=World.GetExistingSystemManaged<PrefabSystem>();
                var effects=EntityManager.GetBuffer<Effect>(prefabEntity,true);
                for(int i=0;i<effects.Length;i++)
                {
                    var effect=effects[i];
                    if(!prefabSystem.TryGetPrefab(effect.m_Effect,out PrefabBase effectPrefab)) continue;
                    foreach(var sfx in effectPrefab.components.OfType<Game.Prefabs.Effects.SFX>())
                    {
                        var vehicleSfx=sfx.GetComponent<Game.Prefabs.Effects.VehicleSFX>();
                        if(vehicleSfx==null) continue;
                        var limits=vehicleSfx.m_SpeedLimits;
                        var pitches=vehicleSfx.m_SpeedPitches;
                        var volumes=vehicleSfx.m_SpeedVolumes;
                        if(float.IsNaN(limits.x)||float.IsInfinity(limits.x)||float.IsNaN(limits.y)||float.IsInfinity(limits.y)
                            ||limits.y<=limits.x||float.IsNaN(pitches.x)||float.IsInfinity(pitches.x)
                            ||float.IsNaN(pitches.y)||float.IsInfinity(pitches.y)||float.IsNaN(volumes.x)
                            ||float.IsInfinity(volumes.x)||float.IsNaN(volumes.y)||float.IsInfinity(volumes.y)) continue;
                        var profile=new VehicleSpeedProfile {MinSpeed=limits.x,MaxSpeed=limits.y,
                            MinPitch=pitches.x,MaxPitch=pitches.y,MinVolume=volumes.x,MaxVolume=volumes.y,Source="VehicleSFX"};
                        if(sfx.m_AudioClip!=null && string.Equals(
                            SoundPlaybackHarmonyPatches.NormalizeClipName(sfx.m_AudioClip.name),audioKey,StringComparison.OrdinalIgnoreCase))
                            return profile;
                        if(!firstProfile.HasValue) firstProfile=profile;
                    }
                }
            }
            if(VehicleSoundSystem.TryGetVanillaVehicleSpeedProfile(audioKey,out var vanillaProfile))
                return new VehicleSpeedProfile {MinSpeed=vanillaProfile.MinSpeed,MaxSpeed=vanillaProfile.MaxSpeed,
                    MinPitch=vanillaProfile.MinPitch,MaxPitch=vanillaProfile.MaxPitch,
                    MinVolume=vanillaProfile.MinVolume,MaxVolume=vanillaProfile.MaxVolume,Source="vanilla-SFX"};
            return firstProfile??fallback;
        }
        private void RemoveVehicleFallbackSource(string sourceKey)
        {
            if(!m_vehicleFallbackSources.TryGetValue(sourceKey,out VehicleFallbackSource fallback)) return;
            m_vehicleFallbackSources.Remove(sourceKey);
            if (fallback.IsMotor)
            {
                s_motorSources.Remove(fallback.Entity);
                RestoreMotorOriginals(fallback.Entity);
            }
            if(fallback.Source!=null)
            {
                SoundPlaybackHarmonyPatches.ForgetSource(fallback.Source);
                fallback.Source.Stop();
                UnityEngine.Object.Destroy(fallback.Source);
            }
            if(fallback.GameObject!=null) UnityEngine.Object.Destroy(fallback.GameObject);
        }
        private void StopVehicleFallbackSources()
        {
            s_reportedMotorTransitions.Clear();
            RestoreMotorOriginals();
            s_motorSources.Clear();
            s_motorRequests.Clear();
            m_deadVehicleFallbackSources.Clear();
            m_deadVehicleFallbackSources.AddRange(m_vehicleFallbackSources.Keys);
            foreach(string sourceKey in m_deadVehicleFallbackSources) RemoveVehicleFallbackSource(sourceKey);
            m_deadVehicleFallbackSources.Clear();
            m_seenVehicleFallbackSources.Clear();
        }
        private void UpdateArrivals()
        {
            if(Game.SceneFlow.GameManager.instance.isGameLoading) { ResetArrivalSession(); return; }
            bool defaults=(Mod.Settings==null || Mod.Settings.EffectPack("TrainArrival")==Setting.DefaultPackId)
                && !VehicleSoundSystem.HasPrivateArrivalOverrides();
            if(defaults) StopArrivalSources();
            foreach(var activeSource in s_arrivalSources)
                if(activeSource!=null) activeSource.volume=Mathf.Clamp01(Setting.GetVolumeMultiplier("TrainArrival"));
            for(int i=s_arrivalSources.Count-1;i>=0;i--)
                if(s_arrivalSources[i]==null || !s_arrivalSources[i].isPlaying)
                { if(s_arrivalSources[i]!=null) UnityEngine.Object.Destroy(s_arrivalSources[i].gameObject); s_arrivalSources.RemoveAt(i); }
            if(!ShouldScanArrivals(m_arrivalSessionReady, defaults, s_hasArrivalEvents))
            { m_arrivals.Clear(); return; }
            // Clearing state while disabled makes the first re-enabled observation a baseline.
            if(m_observedArrivalGeneration!=m_arrivalGeneration) { m_arrivals.Clear(); m_observedArrivalGeneration=m_arrivalGeneration; }
            var seen=m_seenArrivals;
            seen.Clear();
            using(var entities=m_arrivalQuery.ToEntityArray(Allocator.Temp))
            foreach(var entity in entities)
            {
                if(EntityManager.HasComponent<Controller>(entity))
                { var controller=EntityManager.GetComponentData<Controller>(entity).m_Controller; if(controller!=Entity.Null && controller!=entity) continue; }
                var prefab=EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab;
                if(!EntityManager.HasComponent<PublicTransportVehicleData>(prefab) ||
                    EntityManager.GetComponentData<PublicTransportVehicleData>(prefab).m_TransportType!=TransportType.Train) continue;
                seen.Add(entity);
                Entity waypoint=EntityManager.GetComponentData<Game.Common.Target>(entity).m_Target;
                Entity stop=waypoint;
                if(EntityManager.HasComponent<Game.Routes.Connected>(stop))
                { var connected=EntityManager.GetComponentData<Game.Routes.Connected>(stop).m_Connected; if(connected!=Entity.Null) stop=connected; }
                Entity route=EntityManager.GetComponentData<Game.Routes.CurrentRoute>(entity).m_Route;
                var flags=EntityManager.GetComponentData<Game.Vehicles.PublicTransport>(entity).m_State;
                bool boarding=(flags & PublicTransportFlags.Boarding)!=0;
                bool arriving=(flags & PublicTransportFlags.Arriving)!=0;
                bool known=m_arrivals.TryGetValue(entity,out var previous);
                bool sameRoute=known && route!=Entity.Null && previous.Route==route;
                bool changedWaypoint=known && previous.Waypoint!=waypoint;
                bool eligible=waypoint!=Entity.Null && EntityManager.Exists(waypoint) && route!=Entity.Null
                    && (flags & PublicTransportFlags.EnRoute)!=0
                    && (flags & (PublicTransportFlags.Returning|PublicTransportFlags.AbandonRoute|PublicTransportFlags.DummyTraffic))==0
                    && IsScheduledWaypoint(route,waypoint);
                bool ready=!s_reloadRequested && !s_selectionUpdateRequested && !s_catalogRefreshRequested && m_clipsCommitted;
                // A new waypoint opens a visit but does not play. Initial observation,
                // generation changes and route replacement establish a silent baseline.
                var visit=changedWaypoint && sameRoute ? new ApproachVisit() : previous.Approach;
                bool approachEdge=known && sameRoute && !changedWaypoint && arriving && !previous.Arriving;
                bool approach=AdvanceApproach(ref visit,known,sameRoute,approachEdge,eligible,arriving,boarding,ready);
                bool edge=IsArrivalEdge(known,previous.Boarding,boarding,eligible && sameRoute && !changedWaypoint);
                if(approach)
                {
                    bool resolved=PlayArrival(entity,waypoint,route,"Approaching",out string reason);
                    if(resolved) CompleteApproach(ref visit);
                    else if(visit.AttemptsLeft==0)
                        ReportArrivalFailure(reason,entity,waypoint,stop,route);
                }
                else if(edge && ready && !PlayArrival(entity,waypoint,route,"Arrived",out string arrivedReason))
                    ReportArrivalFailure(arrivedReason,entity,waypoint,stop,route);
                m_arrivals[entity]=new ArrivalState {Stop=stop,Waypoint=waypoint,Route=route,Boarding=boarding,Arriving=arriving,Approach=visit};

            }
            m_deadArrivals.Clear();
            foreach(var entity in m_arrivals.Keys) if(!seen.Contains(entity)) m_deadArrivals.Add(entity);
            foreach(var dead in m_deadArrivals) m_arrivals.Remove(dead);
            seen.Clear(); m_deadArrivals.Clear();
        }
        private void ReportArrivalFailure(string reason,Entity vehicle,Entity waypoint,Entity stop,Entity route)
        {
            if(reason=="station-owner-unresolved")
            {
                if(m_stationOwnerFailureCount==0)
                { m_firstStationOwnerFailureVehicle=vehicle;m_firstStationOwnerFailureWaypoint=waypoint;m_firstStationOwnerFailureStop=stop;m_firstStationOwnerFailureRoute=route; }
                if(m_stationOwnerFailureCount<int.MaxValue) m_stationOwnerFailureCount++;
                return;
            }
            Mod.DiagnosticWarning("[Arrival skipped] reason="+reason+" vehicle="+vehicle+" waypoint="+waypoint+" connected="+stop+" route="+route);
        }
        private void FlushArrivalDiagnostics(bool force=false)
        {
            float now=UnityEngine.Time.realtimeSinceStartup;
            if(!force && now<m_nextArrivalDiagnosticFlush) return;
            m_nextArrivalDiagnosticFlush=now+10f;
            if(m_stationOwnerFailureCount==0) return;
            Mod.DiagnosticWarning("[Arrival skipped] count="+m_stationOwnerFailureCount+" reason=station-owner-unresolved sampleVehicle="+
                m_firstStationOwnerFailureVehicle+" waypoint="+m_firstStationOwnerFailureWaypoint+" stop="+m_firstStationOwnerFailureStop+" route="+m_firstStationOwnerFailureRoute);
            m_stationOwnerFailureCount=0;
        }
        private bool IsScheduledWaypoint(Entity route,Entity waypoint)
        {
            if(!EntityManager.HasBuffer<Game.Routes.RouteWaypoint>(route)) return false;
            var stops=EntityManager.GetBuffer<Game.Routes.RouteWaypoint>(route,true);
            for(int i=0;i<stops.Length;i++) if(stops[i].m_Waypoint==waypoint) return true;
            return false;
        }
        // Resolve the scheduled stop first, then verify its station owner before
        // choosing a fixed emitter. Never use an arbitrary Owner Transform.
        private Entity ArrivalOwner(Entity entity)
        {
            if(entity==Entity.Null || !EntityManager.Exists(entity) || !EntityManager.HasComponent<Game.Common.Owner>(entity)) return Entity.Null;
            var owner=EntityManager.GetComponentData<Game.Common.Owner>(entity).m_Owner;
            return owner==entity?Entity.Null:owner;
        }
        private bool FindArrivalStop(Entity candidate,out Entity stop)
        {
            for(int depth=0;depth<8 && candidate!=Entity.Null && EntityManager.Exists(candidate);depth++,candidate=ArrivalOwner(candidate))
                if(EntityManager.HasComponent<Game.Routes.TransportStop>(candidate)) { stop=candidate; return true; }
            stop=Entity.Null; return false;
        }
        private bool ResolveArrivalStop(Entity waypoint,out Entity stop)
        {
            if(waypoint!=Entity.Null && EntityManager.Exists(waypoint) && EntityManager.HasComponent<Game.Routes.Connected>(waypoint))
            {
                var connected=EntityManager.GetComponentData<Game.Routes.Connected>(waypoint).m_Connected;
                if(FindArrivalStop(connected,out stop)) return true;
            }
            return FindArrivalStop(waypoint,out stop);
        }
        private bool ResolveArrivalStation(Entity stop,out Entity station,out string name)
        {
            station=Entity.Null; name=null;
            var ps=World.GetExistingSystemManaged<PrefabSystem>();
            if(ps==null) return false;
            for(int depth=0;depth<12 && stop!=Entity.Null && EntityManager.Exists(stop);depth++,stop=ArrivalOwner(stop))
            {
                if(!EntityManager.HasComponent<PrefabRef>(stop)) continue;
                var prefab=EntityManager.GetComponentData<PrefabRef>(stop).m_Prefab;
                if(!EntityManager.HasComponent<PublicTransportStationData>(prefab) || !ps.TryGetPrefab(prefab,out PrefabBase ignored)) continue;
                station=stop; name=ps.GetPrefabName(prefab); return true;
            }
            return false;
        }
        private bool PlayArrival(Entity vehicle,Entity waypoint,Entity route,string ev,out string reason)
        {
            reason=null;
            if(!ResolveArrivalStop(waypoint,out Entity stop)) { reason="transport-stop-unresolved"; return false; }
            if(!ResolveArrivalStation(stop,out Entity station,out string name)) { reason="station-owner-unresolved"; return false; }
            // Prefer the verified station itself; a platform position is allowed only
            // after its ownership by that station has been established.
            Entity emitter=EntityManager.HasComponent<Game.Objects.Transform>(station)?station:stop;
            if(!EntityManager.HasComponent<Game.Objects.Transform>(emitter)) { reason="fixed-position-unavailable station="+station; return false; }
            var position=EntityManager.GetComponentData<Game.Objects.Transform>(emitter).m_Position;
            // Common mappings require no explicit target in JSON, but the emitter must
            // belong to a verified station. Exact station mappings retain precedence.
            if(ev=="Arrived" && HasEventMapping(name,"Approaching")) return true;
            if(!HasEventMapping(name,ev))
            { Mod.DiagnosticInfo("[Arrival skipped] reason=mapping-absent event="+ev+" target="+name+" stop="+stop); return true; }
            if(!ResolveEventClip(name,ev,out var clip))
            { Mod.DiagnosticWarning("[Arrival skipped] reason=clip-unavailable event="+ev+" target="+name+" stop="+stop); return true; }
            var audio=World.GetExistingSystemManaged<Game.Audio.AudioManager>();
            var mixer=typeof(Game.Audio.AudioManager).GetField("m_WorldGroup",BindingFlags.NonPublic|BindingFlags.Instance);
            var group=audio==null || mixer==null?null:mixer.GetValue(audio) as UnityEngine.Audio.AudioMixerGroup;
            if(group==null)
            { Mod.DiagnosticWarning("[Arrival skipped] reason=world-mixer-unavailable event="+ev+" stop="+stop); return true; }
            var go=new GameObject("Sound Tuner arrival");
            go.transform.position=new Vector3(position.x,position.y,position.z);
            var source=go.AddComponent<AudioSource>();
            source.playOnAwake=false; source.loop=false; source.spatialBlend=1f; source.volume=Mathf.Clamp01(Setting.GetVolumeMultiplier("TrainArrival"));
            source.minDistance=15f; source.maxDistance=200f; source.rolloffMode=AudioRolloffMode.Linear;
            source.dopplerLevel=0f; source.outputAudioMixerGroup=group;
            source.clip=clip; s_arrivalSources.Add(source); source.Play();
            if (Mod.DiagnosticsEnabled) Mod.log.Info("[Arrival event] target="+(name??"<common stop>")+" vehicle="+vehicle+" stop="+stop+" route="+route+
                " station="+station+" emitter="+emitter+" trigger=game-arriving event="+ev+" clip="+clip.name+" position="+go.transform.position+" mixer="+group.name+
                " volume="+source.volume+" spatialBlend="+source.spatialBlend+" minDistance="+source.minDistance+" maxDistance="+source.maxDistance);
            return true;
        }


        private bool HasEventMapping(string owner,string ev) =>
            (!string.IsNullOrEmpty(owner) && m_loadingMappings.ContainsKey(SoundpackCatalog.EffectKey("TrainArrival",owner,ev,true))) ||
            m_loadingMappings.ContainsKey(SoundpackCatalog.CommonArrivalKey(ev));
        private bool ResolveEventClip(string owner,string ev,out UnityEngine.AudioClip clip)
        {
            string individual=string.IsNullOrEmpty(owner)?null:SoundpackCatalog.EffectKey("TrainArrival",owner,ev,true);
            // Presence includes failed explicit overrides: never fall through to a different jingle.
            return TryResolveCustomClip(individual!=null && m_loadingMappings.ContainsKey(individual)?individual:SoundpackCatalog.CommonArrivalKey(ev),out clip);
        }
        internal struct ApproachVisit { internal int AttemptsLeft; internal bool Consumed; }
        // The ECS adapter supplies an Arriving rising edge for the same scheduled visit.
        // The game's navigation state, not a next-waypoint assignment, arms playback.
        internal static bool AdvanceApproach(ref ApproachVisit visit,bool known,bool sameRoute,bool approachEdge,
            bool eligible,bool arriving,bool boarding,bool ready)
        {
            if(!known || !sameRoute || !eligible || boarding || !ready)
            { visit.AttemptsLeft=0; visit.Consumed=true; return false; }
            if(!arriving) { visit.AttemptsLeft=0; return false; }
            if(approachEdge && !visit.Consumed) visit.AttemptsLeft=8;
            if(visit.AttemptsLeft==0) return false;
            visit.AttemptsLeft--;
            if(visit.AttemptsLeft==0) visit.Consumed=true;
            return true;
        }
        internal static void CompleteApproach(ref ApproachVisit visit) { visit.AttemptsLeft=0; visit.Consumed=true; }
        internal static bool ShouldScanArrivals(bool sessionReady, bool defaults, bool hasEvents) => sessionReady && !defaults && hasEvents;
        internal static bool IsArrivalEdge(bool known, bool wasBoarding, bool boarding, bool sameVisit) =>
            known && boarding && !wasBoarding && sameVisit;
    }
}
