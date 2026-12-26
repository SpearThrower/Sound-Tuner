using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sound_Tuner
{
    // Tracks electric engine sources and supplies a pitch ratio to the normal game-source path.
    // Audio samples, clips and source volume are left untouched.
    internal sealed class VvvfAudioSynth : MonoBehaviour
    {
        private const float MaxSpeedMetersPerSecond = 110f;
        private static readonly Dictionary<int, VvvfAudioSynth> s_filters = new Dictionary<int, VvvfAudioSynth>();
        private static readonly List<VvvfAudioSynth> s_registered = new List<VvvfAudioSynth>();
        private static readonly HashSet<string> s_reportedRejections = new HashSet<string>();
        private int m_sourceId;
        private AudioSource m_source;
        private string m_owner, m_category, m_audioKey;
        private bool m_requestedEnabled, m_hasPreviousSpeed, m_isDecelerating;
        private float m_speed, m_previousSpeed, m_acceleration, m_accelAccumulatedDt;
        private float m_pitchRatio = 1f, m_minPitchRatio = 1f, m_peakPitchRatio = 1f, m_lastOutputSlider = float.NaN;
        private int m_lastOutputBand = int.MinValue;
        private int m_lastSpeedFrame = int.MinValue, m_lastLoggedSpeedBand = int.MinValue;
        private bool m_lastLoggedDeceleration;
        private VvvfPattern m_pattern;

        internal static void BindSource(AudioSource source, string owner, string category, string audioKey, bool enabled)
        {
            if (source == null) return;
            int id = source.GetInstanceID();
            s_filters.TryGetValue(id, out VvvfAudioSynth filter);
            if (!enabled)
            {
                if (filter != null) filter.ResetMotion(false);
                return;
            }
            string reason = VehicleSoundSystem.GetVvvfEligibilityReason(owner, category, audioKey);
            if (reason != "eligible")
            {
                if (filter != null) filter.ResetMotion(false);
                if (Mod.Settings?.EnableVvvfDiagnostics == true && s_reportedRejections.Count < 128)
                {
                    string key = owner + "|" + category + "|" + audioKey + "|" + reason;
                    if (s_reportedRejections.Add(key)) Mod.log.Info("[VVVF bind] rejected " + key);
                }
                return;
            }
            bool created = filter == null;
            if (created)
            {
                filter = source.GetComponent<VvvfAudioSynth>();
                if (filter == null) filter = source.gameObject.AddComponent<VvvfAudioSynth>();
                s_filters[id] = filter;
                if (!s_registered.Contains(filter)) s_registered.Add(filter);
            }
            bool changed = filter.m_owner != owner || filter.m_category != category || filter.m_audioKey != audioKey
                || !filter.m_requestedEnabled;
            filter.m_source = source;
            filter.m_sourceId = id;
            filter.m_owner = owner;
            filter.m_category = category;
            filter.m_audioKey = audioKey;
            filter.SetPattern(VvvfPatternCatalog.Get(VehicleSoundSystem.GetAssetVvvfPatternId(owner)));
            if (changed) filter.ResetMotion(true);
            filter.m_requestedEnabled = true;
            if ((created || changed) && Mod.Settings?.EnableVvvfDiagnostics == true)
                Mod.log.Info("[VVVF bind] accepted owner=" + owner + " category=" + category + " key=" + audioKey
                    + " pattern=" + (filter.m_pattern?.Id ?? "<missing>") + " referenceKmh=35");
        }

        private void ResetMotion(bool enabled)
        {
            m_requestedEnabled = enabled;
            m_hasPreviousSpeed = false;
            m_isDecelerating = false;
            m_speed = m_previousSpeed = m_acceleration = m_accelAccumulatedDt = 0f;
            m_pitchRatio = 1f;
            m_lastSpeedFrame = m_lastLoggedSpeedBand = int.MinValue;
            if (!enabled) SetPattern(null);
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
            ratio = filter.m_pitchRatio;
            return true;
        }

        private void SetPattern(VvvfPattern pattern)
        {
            if (ReferenceEquals(m_pattern, pattern)) return;
            m_pattern = pattern;
            m_minPitchRatio = m_peakPitchRatio = 1f;
            if (pattern != null) pattern.GetPitchBounds(out m_minPitchRatio, out m_peakPitchRatio);
            m_lastOutputBand = int.MinValue;
            m_lastOutputSlider = float.NaN;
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
            int band = Mathf.FloorToInt(filter.m_speed * 3.6f / 5f);
            if (band == filter.m_lastOutputBand && slider == filter.m_lastOutputSlider) return;
            filter.m_lastOutputBand = band;
            filter.m_lastOutputSlider = slider;
            Mod.log.Info("[VVVF output] owner=" + owner + " pattern=" + (filter.m_pattern?.Id ?? "<missing>")
                + " speedKmh=" + (filter.m_speed * 3.6f).ToString("F1") + " basePitch=" + basePitch.ToString("F3")
                + " sliderOffset=" + slider.ToString("F3") + " effectiveOffset=" + effectiveSlider.ToString("F3")
                + " patternRatio=" + ratio.ToString("F3") + " appliedPitch=" + output.ToString("F3"));
        }
        internal static void PublishSpeed(AudioSource source, float speedMetersPerSecond)
        {
            if (!NeedsSpeed(source) || !s_filters.TryGetValue(source.GetInstanceID(), out VvvfAudioSynth filter)) return;
            float speed = float.IsNaN(speedMetersPerSecond) || float.IsInfinity(speedMetersPerSecond)
                ? 0f : Mathf.Clamp(Mathf.Abs(speedMetersPerSecond), 0f, MaxSpeedMetersPerSecond);
            int frame = Time.frameCount;
            if (filter.m_lastSpeedFrame == frame) return;
            filter.m_lastSpeedFrame = frame;
            filter.m_speed = speed;
            if (!filter.m_hasPreviousSpeed)
            {
                filter.m_previousSpeed = speed;
                filter.m_hasPreviousSpeed = true;
            }
            else
            {
                filter.m_accelAccumulatedDt += Mathf.Max(Time.unscaledDeltaTime, 0.001f);
                if (filter.m_accelAccumulatedDt >= 0.20f)
                {
                    float elapsed = filter.m_accelAccumulatedDt;
                    float acceleration = Mathf.Clamp((speed - filter.m_previousSpeed) / elapsed, -20f, 20f);
                    filter.m_acceleration = Mathf.Lerp(filter.m_acceleration, acceleration, 1f - Mathf.Exp(-elapsed / 0.45f));
                    filter.m_previousSpeed = speed;
                    filter.m_accelAccumulatedDt = 0f;
                }
            }
            if (speed < 0.05f) filter.m_isDecelerating = false;
            else if (filter.m_acceleration < -0.12f) filter.m_isDecelerating = true;
            else if (filter.m_acceleration > -0.04f) filter.m_isDecelerating = false;
            float accelerationForCurve = filter.m_isDecelerating ? -0.25f : 0f;
            float speedKmh = speed * 3.6f;
            filter.m_pitchRatio = filter.m_pattern.PitchRatio(speedKmh, accelerationForCurve);
            if (Mod.Settings?.EnableVvvfDiagnostics == true)
            {
                int band = Mathf.FloorToInt(speedKmh / 5f);
                if (band != filter.m_lastLoggedSpeedBand || filter.m_isDecelerating != filter.m_lastLoggedDeceleration)
                {
                    filter.m_lastLoggedSpeedBand = band;
                    filter.m_lastLoggedDeceleration = filter.m_isDecelerating;
                    Mod.log.Info("[VVVF pitch] owner=" + filter.m_owner + " key=" + filter.m_audioKey
                        + " pattern=" + filter.m_pattern.Id + " speedKmh=" + speedKmh.ToString("F1")
                        + " acceleration=" + filter.m_acceleration.ToString("F2")
                        + " ratio=" + filter.m_pitchRatio.ToString("F3") + (filter.m_pattern.PitchBands == null ? " referenceKmh=35" : " mode=pitchBands"));
                }
            }
        }

        internal static void RefreshBindings()
        {
            s_reportedRejections.Clear();
            for (int i = s_registered.Count - 1; i >= 0; i--)
            {
                var filter = s_registered[i];
                if (filter == null || filter.gameObject == null) { s_registered.RemoveAt(i); continue; }
                bool enabled = Mod.Settings?.EnableVvvfBeta == true
                    && VehicleSoundSystem.IsVvvfElectricEngine(filter.m_owner, filter.m_category, filter.m_audioKey);
                filter.ResetMotion(enabled);
                if (enabled) filter.SetPattern(VvvfPatternCatalog.Get(VehicleSoundSystem.GetAssetVvvfPatternId(filter.m_owner)));
            }
            SoundPlaybackHarmonyPatches.RefreshVvvfBindings();
            SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
        }

        internal static void RefreshOwnerPattern(string owner)
        {
            if (string.IsNullOrWhiteSpace(owner)) return;
            var pattern = VvvfPatternCatalog.Get(VehicleSoundSystem.GetAssetVvvfPatternId(owner));
            foreach (var filter in s_registered)
                if (filter != null && string.Equals(filter.m_owner, owner, StringComparison.Ordinal))
                {
                    filter.SetPattern(pattern);
                    filter.m_pitchRatio = 1f;
                    filter.m_lastSpeedFrame = int.MinValue;
                }
        }

        internal static void DisableAll()
        {
            foreach (var filter in s_registered) if (filter != null) filter.ResetMotion(false);
            s_reportedRejections.Clear();
            SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
        }

        private void OnDestroy()
        {
            m_requestedEnabled = false;
            if (s_filters.TryGetValue(m_sourceId, out var current) && ReferenceEquals(current, this))
                s_filters.Remove(m_sourceId);
            s_registered.Remove(this);
        }
    }
}