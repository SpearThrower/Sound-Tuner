using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sound_Tuner
{
    // Attached only to the existing looping AudioSources that represent electric rail engines.
    // When disabled or outside the LOD budget, Unity receives the original source audio unchanged.
    internal sealed class VvvfAudioSynth : MonoBehaviour
    {
        private const int MaxActiveSources = 6;
        private const float MaxProcessingDistance = 600f;
        private const float MaxSpeedMetersPerSecond = 110f;

        private static readonly Dictionary<int, VvvfAudioSynth> s_filters = new Dictionary<int, VvvfAudioSynth>();
        private static readonly List<VvvfAudioSynth> s_registered = new List<VvvfAudioSynth>();
        private static readonly VvvfAudioSynth[] s_nearest = new VvvfAudioSynth[MaxActiveSources];
        private static readonly float[] s_nearestDistance = new float[MaxActiveSources];
        private static Camera s_listenerCamera;
        private static int s_cameraLookupRetry;

        private volatile float m_speed;
        private volatile float m_acceleration;
        private volatile bool m_enabled;
        private bool m_requestedEnabled;
        private bool m_hasPreviousSpeed;
        private float m_previousSpeed;
        private double m_fundamentalPhase;
        private double m_carrierPhase;
        private float m_smoothedFundamentalHz;
        private float m_smoothedCarrierHz;
        private float m_smoothedModulation;
        private float m_smoothedAmplitude;
        private volatile VvvfPattern m_pattern;
        private string m_owner;
        private string m_category;
        private string m_audioKey;

        internal static void BindSource(AudioSource source, string owner, string category, string audioKey, bool enabled)
        {
            if (source == null) return;

            int id = source.GetInstanceID();
            bool eligible = enabled && VehicleSoundSystem.IsVvvfElectricEngine(owner, category, audioKey);
            if (!eligible)
            {
                if (s_filters.TryGetValue(id, out VvvfAudioSynth oldFilter) && oldFilter != null)
                {
                    oldFilter.m_requestedEnabled = false;
                    oldFilter.m_enabled = false;
                }
                return;
            }

            if (!s_filters.TryGetValue(id, out VvvfAudioSynth filter) || filter == null)
            {
                filter = source.GetComponent<VvvfAudioSynth>();
                if (filter == null) filter = source.gameObject.AddComponent<VvvfAudioSynth>();
                s_filters[id] = filter;
                if (!s_registered.Contains(filter)) s_registered.Add(filter);
            }

            bool identityChanged = !string.Equals(filter.m_owner, owner, StringComparison.Ordinal)
                || !string.Equals(filter.m_category, category, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(filter.m_audioKey, audioKey, StringComparison.OrdinalIgnoreCase);
            if (identityChanged)
            {
                filter.m_owner = owner;
                filter.m_category = category;
                filter.m_audioKey = audioKey;
                filter.m_hasPreviousSpeed = false;
                filter.m_previousSpeed = 0f;
                filter.m_speed = 0f;
                filter.m_acceleration = 0f;
                filter.m_fundamentalPhase = 0d;
                filter.m_carrierPhase = 0d;
                filter.m_smoothedFundamentalHz = 0f;
                filter.m_smoothedCarrierHz = 0f;
                filter.m_smoothedModulation = 0f;
                filter.m_smoothedAmplitude = 0f;
                filter.m_enabled = false;
            }

            filter.m_pattern = VvvfPatternCatalog.Get(VehicleSoundSystem.GetAssetVvvfPatternId(owner));
            filter.m_requestedEnabled = true;
        }

        internal static void PublishSpeed(AudioSource source, float speedMetersPerSecond)
        {
            if (source == null || !s_filters.TryGetValue(source.GetInstanceID(), out VvvfAudioSynth filter) || filter == null)
                return;

            if (float.IsNaN(speedMetersPerSecond) || float.IsInfinity(speedMetersPerSecond))
                speedMetersPerSecond = 0f;
            float speed = Mathf.Clamp(Mathf.Abs(speedMetersPerSecond), 0f, MaxSpeedMetersPerSecond);
            float deltaTime = Mathf.Max(Time.unscaledDeltaTime, 0.001f);
            float acceleration = filter.m_hasPreviousSpeed ? (speed - filter.m_previousSpeed) / deltaTime : 0f;
            filter.m_previousSpeed = speed;
            filter.m_hasPreviousSpeed = true;
            filter.m_speed = speed;
            filter.m_acceleration = Mathf.Clamp(acceleration, -20f, 20f);
        }

        // Re-evaluate existing bindings after the beta switch or profile catalog changes.
        internal static void RefreshBindings()
        {
            for (int i = s_registered.Count - 1; i >= 0; i--)
            {
                VvvfAudioSynth filter = s_registered[i];
                if (filter == null || filter.gameObject == null)
                {
                    s_registered.RemoveAt(i);
                    continue;
                }

                bool enabled = Mod.Settings != null && Mod.Settings.EnableVvvfBeta
                    && VehicleSoundSystem.IsVvvfElectricEngine(filter.m_owner, filter.m_category, filter.m_audioKey);
                filter.m_pattern = enabled
                    ? VvvfPatternCatalog.Get(VehicleSoundSystem.GetAssetVvvfPatternId(filter.m_owner))
                    : null;
                filter.m_requestedEnabled = enabled;
                filter.m_enabled = false;
                filter.m_hasPreviousSpeed = false;
                filter.m_previousSpeed = filter.m_speed;
                filter.m_acceleration = 0f;
            }
        }

        internal static void RefreshOwnerPattern(string owner)
        {
            if (string.IsNullOrWhiteSpace(owner)) return;
            VvvfPattern pattern = VvvfPatternCatalog.Get(VehicleSoundSystem.GetAssetVvvfPatternId(owner));
            for (int i = s_registered.Count - 1; i >= 0; i--)
            {
                VvvfAudioSynth filter = s_registered[i];
                if (filter == null || filter.gameObject == null)
                {
                    s_registered.RemoveAt(i);
                    continue;
                }

                if (!string.Equals(filter.m_owner, owner, StringComparison.Ordinal)) continue;
                filter.m_pattern = pattern;
                filter.m_enabled = false;
            }
        }

        internal static void DisableAll()
        {
            for (int i = s_registered.Count - 1; i >= 0; i--)
            {
                VvvfAudioSynth filter = s_registered[i];
                if (filter == null || filter.gameObject == null)
                {
                    s_registered.RemoveAt(i);
                    continue;
                }
                filter.m_requestedEnabled = false;
                filter.m_enabled = false;
                filter.m_pattern = null;
            }
        }

        internal static void UpdateLod()
        {
            if (s_listenerCamera == null)
            {
                if (++s_cameraLookupRetry < 30)
                {
                    DisableActiveFilters();
                    return;
                }
                s_cameraLookupRetry = 0;
                s_listenerCamera = Camera.main;
                if (s_listenerCamera == null)
                {
                    DisableActiveFilters();
                    return;
                }
            }
            else if (!s_listenerCamera.isActiveAndEnabled)
            {
                s_listenerCamera = null;
                DisableActiveFilters();
                return;
            }

            UpdateLod(s_listenerCamera);
        }

        private static void UpdateLod(Camera listenerCamera)
        {
            for (int i = 0; i < s_nearest.Length; i++)
            {
                s_nearest[i] = null;
                s_nearestDistance[i] = float.MaxValue;
            }

            if (listenerCamera == null)
            {
                DisableActiveFilters();
                return;
            }

            Vector3 listenerPosition = listenerCamera.transform.position;
            for (int i = s_registered.Count - 1; i >= 0; i--)
            {
                VvvfAudioSynth filter = s_registered[i];
                if (filter == null || filter.gameObject == null)
                {
                    s_registered.RemoveAt(i);
                    continue;
                }

                filter.m_enabled = false;
                if (!filter.m_requestedEnabled || filter.m_pattern == null) continue;
                AudioSource source = filter.GetComponent<AudioSource>();
                if (source == null || !source.isActiveAndEnabled || !source.isPlaying) continue;

                float radius = source.spatialBlend <= 0.01f
                    ? MaxProcessingDistance
                    : Mathf.Min(MaxProcessingDistance, Mathf.Max(0f, source.maxDistance));
                if (radius <= 0f) continue;
                float distance = (filter.transform.position - listenerPosition).sqrMagnitude;
                if (distance > radius * radius) continue;

                for (int slot = 0; slot < s_nearest.Length; slot++)
                {
                    if (distance >= s_nearestDistance[slot]) continue;
                    for (int move = s_nearest.Length - 1; move > slot; move--)
                    {
                        s_nearest[move] = s_nearest[move - 1];
                        s_nearestDistance[move] = s_nearestDistance[move - 1];
                    }
                    s_nearest[slot] = filter;
                    s_nearestDistance[slot] = distance;
                    break;
                }
            }

            for (int i = 0; i < s_nearest.Length; i++)
                if (s_nearest[i] != null) s_nearest[i].m_enabled = true;
        }

        private static void DisableActiveFilters()
        {
            for (int i = 0; i < s_registered.Count; i++)
                if (s_registered[i] != null) s_registered[i].m_enabled = false;
        }

        private void OnDestroy()
        {
            m_enabled = false;
            m_requestedEnabled = false;
            AudioSource source = GetComponent<AudioSource>();
            if (source != null) s_filters.Remove(source.GetInstanceID());
            s_registered.Remove(this);
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!m_enabled || data == null || channels <= 0) return;

            VvvfPattern pattern = m_pattern;
            if (pattern == null) return;

            float speed = m_speed;
            float acceleration = m_acceleration;
            float speedKmh = speed * 3.6f;

            VvvfPattern.SampledState state = pattern.Evaluate(speedKmh, acceleration);
            float targetFundamentalHz = state.FrequencyHz;
            int syncPulses = state.SyncPulses;
            float targetModulation = Mathf.Clamp(state.Modulation, 0.02f, 1.35f);

            int sampleRateValue = AudioSettings.outputSampleRate;
            double sampleRate = sampleRateValue > 0 ? sampleRateValue : 48000d;
            float targetCarrierHz = Mathf.Clamp(state.CarrierHz, 60f, (float)sampleRate * 0.45f);

            // Boost low-speed gain slightly so the Do-Re-Mi scale (0-12 km/h) remains clearly audible
            float baseGain = speed < 0.1f ? 0f : Mathf.Lerp(0.08f, 0.18f, Mathf.Clamp01(speedKmh / 65f));
            float targetAmplitude = baseGain;

            float freqSmoothing = 1f - Mathf.Exp(-1f / ((float)sampleRate * 0.015f));
            // Faster carrier smoothing so stepped musical notes transition cleanly without slurring
            float carrierSmoothing = 1f - Mathf.Exp(-1f / ((float)sampleRate * 0.004f));

            const double phaseScale = Math.PI * 2d;
            const double phaseOffsetB = 2.0943951023931953d; // 2*PI / 3

            for (int frame = 0; frame + channels <= data.Length; frame += channels)
            {
                m_smoothedFundamentalHz += (targetFundamentalHz - m_smoothedFundamentalHz) * freqSmoothing;
                m_smoothedCarrierHz += (targetCarrierHz - m_smoothedCarrierHz) * carrierSmoothing;
                m_smoothedModulation += (targetModulation - m_smoothedModulation) * freqSmoothing;
                m_smoothedAmplitude += (targetAmplitude - m_smoothedAmplitude) * freqSmoothing;

                double fundamentalStep = m_smoothedFundamentalHz / sampleRate;
                double electricalAngle = m_fundamentalPhase * phaseScale;

                double sigA = Math.Sin(electricalAngle);
                double sigB = Math.Sin(electricalAngle - phaseOffsetB);
                double sigC = Math.Sin(electricalAngle + phaseOffsetB);

                float phaseA, phaseB, phaseC;

                if (syncPulses == 1)
                {
                    // 1-pulse square-wave mode at high speed
                    phaseA = sigA >= 0d ? 1f : -1f;
                    phaseB = sigB >= 0d ? 1f : -1f;
                    phaseC = sigC >= 0d ? 1f : -1f;
                }
                else
                {
                    // Phase-lock carrier to fundamental frequency in synchronous mode (>1 pulse)
                    double activeCarrierPhase;
                    if (syncPulses > 1)
                    {
                        double scaled = m_fundamentalPhase * syncPulses;
                        activeCarrierPhase = scaled - Math.Floor(scaled);
                    }
                    else
                    {
                        activeCarrierPhase = m_carrierPhase;
                    }

                    double carrier = activeCarrierPhase < 0.5d
                        ? activeCarrierPhase * 4d - 1d
                        : 3d - activeCarrierPhase * 4d;

                    double mod = m_smoothedModulation;
                    phaseA = sigA * mod >= carrier ? 1f : -1f;
                    phaseB = sigB * mod >= carrier ? 1f : -1f;
                    phaseC = sigC * mod >= carrier ? 1f : -1f;
                }

                // Model the three inverter legs and render their phase-to-neutral motor voltage.
                float sample = (phaseA - 0.5f * (phaseB + phaseC)) * m_smoothedAmplitude;
                for (int channel = 0; channel < channels; channel++)
                    data[frame + channel] = sample;

                m_fundamentalPhase += fundamentalStep;
                if (m_fundamentalPhase >= 1d) m_fundamentalPhase -= 1d;

                double carrierStep = m_smoothedCarrierHz / sampleRate;
                m_carrierPhase += carrierStep;
                if (m_carrierPhase >= 1d) m_carrierPhase -= 1d;
            }
        }
    }
}
