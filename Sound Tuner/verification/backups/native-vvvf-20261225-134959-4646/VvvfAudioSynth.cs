using System;
using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace Sound_Tuner
{
    // Tracks electric engine sources and supplies a pitch ratio to the normal game-source path.
    // Audio samples, clips and source volume are left untouched.
    internal sealed class VvvfAudioSynth
    {
        private const float MaxSpeedMetersPerSecond = 110f;
        private const float MinPitchRatio = 0.01f;
        private const float MaxPitchRatio = 3f;
        private const float PitchSmoothingSeconds = 0.12f;
        private const float DecelBlendSeconds = 0.18f;
        private const float MaxSmoothDtSeconds = 0.10f;
        private const float MinAccelWindowSeconds = 0.20f;
        private const float MaxAccelWindowSeconds = 0.50f;
        private const int PruneIntervalFrames = 120;
        private const int MaxIdleMotionFrames = 1800;

        private sealed class MotionState
        {
            public bool HasPreviousSpeed;
            public bool HasPitchRatio;
            public bool IsDecelerating;
            public float Speed;
            public float PreviousSpeed;
            public float Acceleration;
            public float AccelAccumulatedDt;
            public float DecelBlend;
            public float PitchRatio = 1f;
            public float TargetPitchRatio = 1f;
            public string PatternId;
            public int LastSpeedFrame = int.MinValue;
            public int LastTouchedFrame = int.MinValue;
            public int LastLoggedSpeedBand = int.MinValue;
            public bool LastLoggedDeceleration;

            public void Reset()
            {
                HasPreviousSpeed = false;
                HasPitchRatio = false;
                IsDecelerating = false;
                Speed = PreviousSpeed = Acceleration = AccelAccumulatedDt = DecelBlend = 0f;
                PitchRatio = TargetPitchRatio = 1f;
                PatternId = null;
                LastSpeedFrame = LastLoggedSpeedBand = int.MinValue;
                LastLoggedDeceleration = false;
            }
        }

        private static float s_simulationSpeed = 1f;
        private static int s_lastPruneFrame = int.MinValue;

        private static readonly Dictionary<int, VvvfAudioSynth> s_filters = new Dictionary<int, VvvfAudioSynth>();
        private static readonly Dictionary<Entity, MotionState> s_entityMotions = new Dictionary<Entity, MotionState>();
        private static readonly Dictionary<int, Entity> s_pendingOwnerEntities = new Dictionary<int, Entity>();
        private static readonly List<int> s_deadFilters = new List<int>();
        private static readonly List<Entity> s_deadMotions = new List<Entity>();
        private static readonly HashSet<MotionState> s_referencedMotions = new HashSet<MotionState>();
        private static readonly HashSet<string> s_reportedRejections = new HashSet<string>();

        private readonly MotionState m_localMotion = new MotionState();
        private MotionState m_motion;
        private Entity m_ownerEntity;
        private bool m_hasSharedEntityMotion;

        private AudioSource m_source;
        private string m_owner, m_category, m_audioKey;
        private bool m_verifiedElectricTraction, m_requestedEnabled;
        private float m_minPitchRatio = 1f, m_peakPitchRatio = 1f, m_lastOutputSlider = float.NaN;
        private int m_lastOutputBand = int.MinValue;
        private VvvfPattern m_pattern;

        private VvvfAudioSynth()
        {
            m_motion = m_localMotion;
        }

        internal static void SetPendingOwnerEntity(AudioSource source, Entity ownerEntity)
        {
            if (source == null) return;
            int id = source.GetInstanceID();
            if (ownerEntity != Entity.Null) s_pendingOwnerEntities[id] = ownerEntity;
            else s_pendingOwnerEntities.Remove(id);
        }

        internal static void ClearPendingOwnerEntity(AudioSource source)
        {
            if (source != null) s_pendingOwnerEntities.Remove(source.GetInstanceID());
        }

        internal static void SetSimulationSpeed(float speed)
        {
            s_simulationSpeed = IsFinite(speed) ? Mathf.Max(0f, speed) : 0f;
            PruneDeadStateIfNeeded();
        }

        private static void PruneDeadStateIfNeeded()
        {
            int frame = Time.frameCount;
            if (s_lastPruneFrame != int.MinValue && frame >= s_lastPruneFrame && frame - s_lastPruneFrame < PruneIntervalFrames)
                return;
            s_lastPruneFrame = frame;

            if (s_filters.Count != 0)
            {
                s_deadFilters.Clear();
                foreach (var pair in s_filters)
                    if (pair.Value == null || pair.Value.m_source == null) s_deadFilters.Add(pair.Key);
                for (int i = 0; i < s_deadFilters.Count; i++) s_filters.Remove(s_deadFilters[i]);
                s_deadFilters.Clear();
            }

            if (s_entityMotions.Count == 0 || s_simulationSpeed <= 0f) return;

            s_referencedMotions.Clear();
            foreach (var filter in s_filters.Values)
                if (filter != null && filter.m_hasSharedEntityMotion && filter.m_motion != null)
                    s_referencedMotions.Add(filter.m_motion);

            s_deadMotions.Clear();
            foreach (var pair in s_entityMotions)
            {
                MotionState motion = pair.Value;
                if (motion == null) { s_deadMotions.Add(pair.Key); continue; }
                if (s_referencedMotions.Contains(motion)) continue;
                int age = motion.LastTouchedFrame == int.MinValue ? int.MaxValue : frame - motion.LastTouchedFrame;
                if (age >= MaxIdleMotionFrames || age < 0) s_deadMotions.Add(pair.Key);
            }
            for (int i = 0; i < s_deadMotions.Count; i++) s_entityMotions.Remove(s_deadMotions[i]);
            s_deadMotions.Clear();
            s_referencedMotions.Clear();
        }

        private static MotionState GetOrCreateEntityMotion(Entity ownerEntity)
        {
            if (!s_entityMotions.TryGetValue(ownerEntity, out MotionState motion) || motion == null)
            {
                motion = new MotionState();
                s_entityMotions[ownerEntity] = motion;
            }
            motion.LastTouchedFrame = Time.frameCount;
            return motion;
        }

        internal static void BindSource(AudioSource source, string owner, string category, string audioKey,
            bool enabled, bool verifiedElectricTraction = false, bool nativeAudioSource = false)
        {
            if (source == null) return;
            int id = source.GetInstanceID();
            s_filters.TryGetValue(id, out VvvfAudioSynth filter);
            if (!enabled)
            {
                UnbindSource(source);
                return;
            }

            string reason = VehicleSoundSystem.EvaluateVvvfEligibility(owner, category, audioKey, verifiedElectricTraction);
            if (reason != "eligible")
            {
                UnbindSource(source);
                if (Mod.Settings?.EnableVvvfDiagnostics == true && s_reportedRejections.Count < 512)
                {
                    string key = owner + "|" + category + "|" + audioKey + "|" + reason;
                    if (s_reportedRejections.Add(key)) Mod.log.Info("[VVVF bind] rejected " + key);
                }
                return;
            }

            bool created = filter == null;
            if (created)
            {
                filter = new VvvfAudioSynth();
                s_filters[id] = filter;
            }

            bool hasPendingEntity = s_pendingOwnerEntities.TryGetValue(id, out Entity pendingEntity) && pendingEntity != Entity.Null;
            bool ownerOrKeyChanged = filter.m_owner != owner
                || !string.Equals(filter.m_audioKey, audioKey, StringComparison.OrdinalIgnoreCase)
                || !filter.m_requestedEnabled;
            bool entityChanged = hasPendingEntity && pendingEntity != filter.m_ownerEntity;
            bool changed = ownerOrKeyChanged || entityChanged;
            bool selectionChanged = changed || filter.m_category != category || filter.m_verifiedElectricTraction != verifiedElectricTraction;

            if (hasPendingEntity)
            {
                filter.m_ownerEntity = pendingEntity;
                filter.m_hasSharedEntityMotion = true;
                filter.m_motion = GetOrCreateEntityMotion(pendingEntity);
            }
            else if (ownerOrKeyChanged)
            {
                // 엔티티가 제공되지 않은 fallback 또는 다른 에셋으로 전환 시 이전 공유 엔티티 참조를 분리한다.
                filter.m_ownerEntity = Entity.Null;
                filter.m_hasSharedEntityMotion = false;
                filter.m_motion = filter.m_localMotion;
                filter.m_localMotion.Reset();
            }
            else if (filter.m_hasSharedEntityMotion && filter.m_motion != null)
            {
                filter.m_motion.LastTouchedFrame = Time.frameCount;
            }

            filter.m_verifiedElectricTraction = verifiedElectricTraction;
            filter.m_source = source;
            filter.m_owner = owner;
            filter.m_category = category;
            filter.m_audioKey = audioKey;
            if (changed)
            {
                filter.m_lastOutputBand = int.MinValue;
                filter.m_lastOutputSlider = float.NaN;
                if (!filter.m_hasSharedEntityMotion) filter.m_localMotion.Reset();
            }
            if (selectionChanged || filter.m_pattern == null)
                filter.SetPattern(VvvfPatternCatalog.Get(VehicleSoundSystem.GetAssetVvvfPatternId(owner, category, audioKey, true)));
            filter.m_requestedEnabled = true;

            if ((created || changed) && Mod.Settings?.EnableVvvfDiagnostics == true)
                Mod.log.Info("[VVVF bind] accepted owner=" + owner
                    + " ownerEntity=" + (filter.m_hasSharedEntityMotion ? filter.m_ownerEntity.ToString() : "<local>")
                    + " category=" + category + " key=" + audioKey
                    + " pattern=" + (filter.m_pattern?.Id ?? "<missing>")
                    + " path=" + (nativeAudioSource ? "native" : "fallback")
                    + " tractionVerified=" + verifiedElectricTraction + " mode=logBands");
        }

        internal static void UnbindSource(AudioSource source)
        {
            if (source == null) return;
            int id = source.GetInstanceID();
            s_pendingOwnerEntities.Remove(id);
            if (!s_filters.TryGetValue(id, out var filter)) return;
            s_filters.Remove(id);
            if (filter == null) return;
            // 공유 Entity MotionState는 다른 풀링 소스가 다시 붙을 수 있으므로 초기화하지 않는다.
            filter.m_requestedEnabled = false;
            if (!filter.m_hasSharedEntityMotion) filter.m_localMotion.Reset();
            filter.m_hasSharedEntityMotion = false;
            filter.m_ownerEntity = Entity.Null;
            filter.m_motion = filter.m_localMotion;
            filter.m_pattern = null;
            filter.m_minPitchRatio = filter.m_peakPitchRatio = 1f;
            filter.m_lastOutputBand = int.MinValue;
            filter.m_lastOutputSlider = float.NaN;
            filter.m_source = null;
            filter.m_owner = filter.m_category = filter.m_audioKey = null;
        }

        internal static bool NeedsSpeed(AudioSource source)
        {
            return Mod.Settings?.EnableVvvfBeta == true && source != null
                && s_filters.TryGetValue(source.GetInstanceID(), out VvvfAudioSynth filter)
                && filter != null && filter.m_source == source && filter.m_requestedEnabled && filter.m_pattern != null;
        }

        internal static bool TryGetPitchRatio(AudioSource source, string owner, string audioKey, out float ratio)
        {
            ratio = 1f;
            if (!NeedsSpeed(source) || !s_filters.TryGetValue(source.GetInstanceID(), out VvvfAudioSynth filter)
                || !string.Equals(filter.m_owner, owner, StringComparison.Ordinal)
                || !string.Equals(filter.m_audioKey, audioKey, StringComparison.OrdinalIgnoreCase)) return false;
            ratio = filter.m_motion.PitchRatio;
            return true;
        }

        private void SetPattern(VvvfPattern pattern)
        {
            bool referenceSame = ReferenceEquals(m_pattern, pattern);
            m_pattern = pattern;
            if (!referenceSame)
            {
                m_minPitchRatio = m_peakPitchRatio = 1f;
                pattern?.GetPitchBounds(out m_minPitchRatio, out m_peakPitchRatio);
                m_lastOutputBand = int.MinValue;
                m_lastOutputSlider = float.NaN;
            }
            if (pattern == null) return;

            bool patternChangedOnMotion = !string.Equals(m_motion.PatternId, pattern.Id, StringComparison.Ordinal);
            m_motion.PatternId = pattern.Id;
            if (m_motion.HasPreviousSpeed && (patternChangedOnMotion || !m_motion.HasPitchRatio))
            {
                m_motion.PitchRatio = m_motion.TargetPitchRatio = EvaluateTargetPitchRatio(pattern, m_motion.Speed * 3.6f, m_motion.DecelBlend);
                m_motion.HasPitchRatio = true;
            }
        }

        internal static bool TryGetPitchLimits(AudioSource source, string owner, string audioKey, out float ratio, out float minimum, out float peak)
        {
            minimum = peak = 1f;
            if (!TryGetPitchRatio(source, owner, audioKey, out ratio)
                || !s_filters.TryGetValue(source.GetInstanceID(), out var filter)) return false;
            minimum = filter.m_minPitchRatio;
            peak = filter.m_peakPitchRatio;
            return true;
        }

        internal static void ReportPitchOutput(AudioSource source, string owner, float basePitch, float slider,
            float effectiveSlider, float ratio, float output)
        {
            if (Mod.Settings?.EnableVvvfDiagnostics != true || source == null
                || !s_filters.TryGetValue(source.GetInstanceID(), out var filter) || filter == null
                || filter.m_owner != owner || !filter.m_requestedEnabled) return;
            float speedKmh = filter.m_motion.Speed * 3.6f;
            int band = GetLogSpeedBand(speedKmh);
            if (band == filter.m_lastOutputBand && slider == filter.m_lastOutputSlider) return;
            filter.m_lastOutputBand = band;
            filter.m_lastOutputSlider = slider;
            Mod.log.Info("[VVVF output] owner=" + owner
                + " ownerEntity=" + (filter.m_hasSharedEntityMotion ? filter.m_ownerEntity.ToString() : "<local>")
                + " pattern=" + (filter.m_pattern?.Id ?? "<missing>")
                + " speedKmh=" + speedKmh.ToString("F1") + " basePitch=" + basePitch.ToString("F3")
                + " requestedScale=" + slider.ToString("F3") + " effectiveScale=" + effectiveSlider.ToString("F3")
                + " patternRatio=" + ratio.ToString("F3") + " appliedPitch=" + output.ToString("F3"));
        }

        internal static void PublishSpeed(AudioSource source, float speedMetersPerSecond)
        {
            if (!NeedsSpeed(source) || !s_filters.TryGetValue(source.GetInstanceID(), out VvvfAudioSynth filter)) return;
            MotionState motion = filter.m_motion;
            int frame = Time.frameCount;
            motion.LastTouchedFrame = frame;
            if (motion.LastSpeedFrame == frame) return;
            motion.LastSpeedFrame = frame;
            if (s_simulationSpeed <= 0f) return;

            float speed = !IsFinite(speedMetersPerSecond)
                ? 0f : Mathf.Clamp(Mathf.Abs(speedMetersPerSecond), 0f, MaxSpeedMetersPerSecond);
            motion.Speed = speed;

            float rawDt = Time.unscaledDeltaTime;
            float frameDt = IsFinite(rawDt) && rawDt > 0f ? Mathf.Max(rawDt, 0.001f) : 0.016f;
            float smoothDt = Mathf.Min(frameDt * s_simulationSpeed, MaxSmoothDtSeconds);

            if (!motion.HasPreviousSpeed)
            {
                motion.PreviousSpeed = speed;
                motion.HasPreviousSpeed = true;
            }
            else if (frameDt > MaxSmoothDtSeconds)
            {
                // 스터터 프레임 직후 같은 속도를 바로 빼서 가속도를 0으로 덮지 않도록 누적 창만 초기화한다.
                motion.PreviousSpeed = speed;
                motion.AccelAccumulatedDt = 0f;
            }
            else
            {
                motion.AccelAccumulatedDt = Mathf.Min(
                    motion.AccelAccumulatedDt + frameDt * s_simulationSpeed,
                    MaxAccelWindowSeconds);
                if (motion.AccelAccumulatedDt >= MinAccelWindowSeconds)
                {
                    float elapsed = motion.AccelAccumulatedDt;
                    float acceleration = Mathf.Clamp((speed - motion.PreviousSpeed) / elapsed, -20f, 20f);
                    motion.Acceleration = Mathf.Lerp(motion.Acceleration, acceleration, 1f - Mathf.Exp(-elapsed / 0.45f));
                    motion.PreviousSpeed = speed;
                    motion.AccelAccumulatedDt = 0f;
                }
            }

            if (speed < 0.05f)
            {
                motion.IsDecelerating = false;
                motion.Acceleration = motion.AccelAccumulatedDt = motion.PreviousSpeed = 0f;
            }
            else if (motion.Acceleration < -0.12f) motion.IsDecelerating = true;
            else if (motion.Acceleration > -0.04f) motion.IsDecelerating = false;

            float targetDecelBlend = motion.IsDecelerating ? 1f : 0f;
            if (!motion.HasPitchRatio)
            {
                motion.DecelBlend = targetDecelBlend;
            }
            else
            {
                float decelAlpha = 1f - Mathf.Exp(-smoothDt / DecelBlendSeconds);
                motion.DecelBlend = Mathf.Lerp(motion.DecelBlend, targetDecelBlend, decelAlpha);
            }

            float speedKmh = speed * 3.6f;
            float targetRatio = EvaluateTargetPitchRatio(filter.m_pattern, speedKmh, motion.DecelBlend);
            motion.TargetPitchRatio = targetRatio;
            if (!motion.HasPitchRatio)
            {
                motion.PitchRatio = targetRatio;
                motion.HasPitchRatio = true;
            }
            else
            {
                float pitchAlpha = 1f - Mathf.Exp(-smoothDt / PitchSmoothingSeconds);
                motion.PitchRatio = ClampRatio(LogLerp(motion.PitchRatio, targetRatio, pitchAlpha));
            }

            if (Mod.Settings?.EnableVvvfDiagnostics == true)
            {
                int band = GetLogSpeedBand(speedKmh);
                if (band != motion.LastLoggedSpeedBand || motion.IsDecelerating != motion.LastLoggedDeceleration)
                {
                    motion.LastLoggedSpeedBand = band;
                    motion.LastLoggedDeceleration = motion.IsDecelerating;
                    Mod.log.Info("[VVVF pitch] owner=" + filter.m_owner
                        + " ownerEntity=" + (filter.m_hasSharedEntityMotion ? filter.m_ownerEntity.ToString() : "<local>")
                        + " key=" + filter.m_audioKey
                        + " pattern=" + filter.m_pattern.Id + " speedKmh=" + speedKmh.ToString("F1")
                        + " acceleration=" + motion.Acceleration.ToString("F2")
                        + " decelBlend=" + motion.DecelBlend.ToString("F2")
                        + " targetRatio=" + motion.TargetPitchRatio.ToString("F3")
                        + " ratio=" + motion.PitchRatio.ToString("F3")
                        + " mode=logBands");
                }
            }
        }

        internal static float EvaluateTargetPitchRatio(VvvfPattern pattern, float speedKmh, float decelBlend)
        {
            if (pattern == null) return 1f;
            float blend = Mathf.Clamp01(decelBlend);
            float accelRatio = EvaluatePitchBandsLog(pattern.PitchBands, speedKmh);
            if (blend <= 0.0001f) return accelRatio;

            if (pattern.DecelerationPitchBands == null) return accelRatio;
            float decelRatio = EvaluatePitchBandsLog(pattern.DecelerationPitchBands, speedKmh);
            if (blend >= 0.9999f) return decelRatio;

            return ClampRatio(LogLerp(accelRatio, decelRatio, blend));
        }

        private static float EvaluatePitchBandsLog(VvvfPattern.PitchBand[] bands, float speedKmh)
        {
            if (bands == null || bands.Length == 0) return 1f;
            float speed = IsFinite(speedKmh) ? Math.Max(0f, speedKmh) : 0f;
            for (int i = 0; i < bands.Length; i++)
            {
                var band = bands[i];
                if (speed >= band.EndKmh) continue;
                if (float.IsPositiveInfinity(band.EndKmh))
                    return ClampRatio(band.StartMultiplier);
                float range = band.EndKmh - band.StartKmh;
                float t = range <= 0f ? 0f : Mathf.Clamp01((speed - band.StartKmh) / range);
                return ClampRatio(LogLerp(band.StartMultiplier, band.EndMultiplier, t));
            }
            return ClampRatio(bands[bands.Length - 1].EndMultiplier);
        }

        private static float LogLerp(float a, float b, float t)
        {
            t = Mathf.Clamp01(t);
            if (!IsFinite(a) || !IsFinite(b)) return 1f;
            if (a <= 0f || b <= 0f) return a + (b - a) * t;
            if (Mathf.Approximately(a, b)) return a;
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            double logA = Math.Log(a);
            double logB = Math.Log(b);
            return (float)Math.Exp(logA + (logB - logA) * t);
        }

        private static float ClampRatio(float value)
        {
            if (!IsFinite(value)) return 1f;
            return Mathf.Clamp(value, MinPitchRatio, MaxPitchRatio);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static int GetLogSpeedBand(float speedKmh)
        {
            return speedKmh < 20f ? Mathf.FloorToInt(speedKmh) : 20 + Mathf.FloorToInt(speedKmh / 5f);
        }

        internal static void RefreshBindings()
        {
            s_reportedRejections.Clear();
            VehicleSoundSystem.InvalidateVvvfBindings();
            if (Mod.Settings?.EnableVvvfBeta != true) { DisableAll(); return; }
            foreach (var filter in s_filters.Values)
                if (filter != null && filter.m_requestedEnabled)
                    filter.SetPattern(VvvfPatternCatalog.Get(
                        VehicleSoundSystem.GetAssetVvvfPatternId(filter.m_owner, filter.m_category, filter.m_audioKey, true)));
            SoundPlaybackHarmonyPatches.RefreshVvvfBindings();
            SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
        }

        internal static void RefreshOwnerPattern(string owner)
        {
            if (string.IsNullOrWhiteSpace(owner) || Mod.Settings?.EnableVvvfBeta != true) return;
            VehicleSoundSystem.InvalidateVvvfBindings();
            foreach (var filter in s_filters.Values)
                if (filter != null && filter.m_requestedEnabled && string.Equals(filter.m_owner, owner, StringComparison.Ordinal))
                    filter.SetPattern(VvvfPatternCatalog.Get(
                        VehicleSoundSystem.GetAssetVvvfPatternId(owner, filter.m_category, filter.m_audioKey, true)));
            SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
        }

        internal static void ResetSessionState()
        {
            s_filters.Clear();
            s_entityMotions.Clear();
            s_pendingOwnerEntities.Clear();
            s_deadFilters.Clear();
            s_deadMotions.Clear();
            s_referencedMotions.Clear();
            s_reportedRejections.Clear();
            s_lastPruneFrame = int.MinValue;
        }

        internal static void DisableAll(bool refresh = true)
        {
            ResetSessionState();
            if (refresh) SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
        }
    }
}