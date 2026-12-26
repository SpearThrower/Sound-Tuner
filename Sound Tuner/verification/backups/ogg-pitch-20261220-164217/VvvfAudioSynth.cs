using System;
using System.Collections.Generic;
using System.Threading;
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
        private const float LodIntervalSeconds = 0.20f;
        private const int SineTableSize = 4096;
        private static readonly float[] s_sineTable = CreateSineTable();
        private static volatile int s_outputSampleRate = 48000;

        private static readonly Dictionary<int, VvvfAudioSynth> s_filters = new Dictionary<int, VvvfAudioSynth>();
        private static readonly List<VvvfAudioSynth> s_registered = new List<VvvfAudioSynth>();
        private static readonly VvvfAudioSynth[] s_nearest = new VvvfAudioSynth[MaxActiveSources];
        private static readonly float[] s_nearestDistance = new float[MaxActiveSources];
        private static AudioListener s_audioListener;
        private static Camera s_listenerCamera;
        private static int s_cameraLookupRetry;
        private static bool s_listenerMissingReported;
        private static float s_nextLodUpdateAt;
        private static readonly HashSet<string> s_reportedRejections = new HashSet<string>();

        private AudioSource m_source;
        private int m_sourceId;
        private volatile float m_speed;
        private volatile float m_acceleration;
        private volatile bool m_isDecelerating;
        private volatile bool m_enabled;
        private bool m_requestedEnabled;
        private bool m_hasPreviousSpeed;
        private float m_previousSpeed;
        private float m_accelAccumulatedDt;
        private int m_lastSpeedFrame = int.MinValue;
        private int m_lodState = -1;
        private bool m_lodCandidate;
        private bool m_selectedForLod;
        private int m_audioCallbackCount;
        private int m_lastReportedCallbackCount;
        private float m_nextCallbackReportAt;
        private volatile float m_lastSynthSpeedKmh;
        private volatile float m_lastSynthTargetHz;
        private volatile float m_lastSynthAmplitude;
        private volatile float m_lastSynthCarrierHz;
        private volatile float m_lastSynthAcceleration;
        private int m_lastLoggedSpeedBand = int.MinValue;
        private bool m_lastLoggedDeceleration;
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

        private static float[] CreateSineTable()
        {
            var table = new float[SineTableSize];
            for (int i = 0; i < table.Length; i++)
                table[i] = (float)Math.Sin(i * (Math.PI * 2d / SineTableSize));
            return table;
        }

        private static float SineAtPhase(double phase)
        {
            double index = phase * SineTableSize;
            int whole = (int)index;
            float fraction = (float)(index - whole);
            float a = s_sineTable[whole & (SineTableSize - 1)];
            float b = s_sineTable[(whole + 1) & (SineTableSize - 1)];
            return a + (b - a) * fraction;
        }

        internal static void BindSource(AudioSource source, string owner, string category, string audioKey, bool enabled)
        {
            if (source == null) return;

            int id = source.GetInstanceID();
            if (!enabled)
            {
                if (s_filters.TryGetValue(id, out VvvfAudioSynth inactive) && inactive != null && inactive.m_requestedEnabled)
                {
                    inactive.enabled = false;
                    inactive.m_requestedEnabled = false;
                    inactive.m_enabled = false;
                    inactive.m_pattern = null;
                }
                return;
            }
            string rejection = VehicleSoundSystem.GetVvvfEligibilityReason(owner, category, audioKey);
            bool eligible = string.Equals(rejection, "eligible", StringComparison.Ordinal);
            if (!eligible)
            {
                if (s_filters.TryGetValue(id, out VvvfAudioSynth oldFilter) && oldFilter != null)
                {
                    oldFilter.enabled = false;
                    oldFilter.m_requestedEnabled = false;
                    oldFilter.m_enabled = false;
                    oldFilter.m_pattern = null;
                }
                if (Mod.Settings?.EnableVvvfDiagnostics == true && !eligible && s_reportedRejections.Count < 128)
                {
                    string diagnostic = (owner ?? "<none>") + "|" + category + "|" + audioKey + "|" + rejection;
                    if (s_reportedRejections.Add(diagnostic))
                        Mod.log.Info("[VVVF bind] rejected owner=" + (owner ?? "<none>") + " category=" + (category ?? "<none>") +
                            " key=" + (audioKey ?? "<none>") + " reason=" + rejection + " source=" + id);
                }
                return;
            }

            bool created = false;
            if (!s_filters.TryGetValue(id, out VvvfAudioSynth filter) || filter == null)
            {
                filter = source.GetComponent<VvvfAudioSynth>();
                if (filter == null) filter = source.gameObject.AddComponent<VvvfAudioSynth>();
                s_filters[id] = filter;
                if (!s_registered.Contains(filter)) s_registered.Add(filter);
                created = true;
            }

            filter.m_source = source;
            filter.m_sourceId = id;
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
                filter.m_isDecelerating = false;
                filter.m_accelAccumulatedDt = 0f;
                filter.m_lastSpeedFrame = int.MinValue;
                filter.m_fundamentalPhase = 0d;
                filter.m_carrierPhase = 0d;
                filter.m_smoothedFundamentalHz = 0f;
                filter.m_smoothedCarrierHz = 0f;
                filter.m_smoothedModulation = 0f;
                filter.m_smoothedAmplitude = 0f;
                filter.m_enabled = false;
                filter.m_lodState = -1;
                filter.m_lastReportedCallbackCount = 0;
                filter.m_nextCallbackReportAt = 0f;
                filter.m_lastSynthSpeedKmh = 0f;
                filter.m_lastSynthTargetHz = 0f;
                filter.m_lastSynthAmplitude = 0f;
                Interlocked.Exchange(ref filter.m_audioCallbackCount, 0);
            }

            filter.m_pattern = VvvfPatternCatalog.Get(VehicleSoundSystem.GetAssetVvvfPatternId(owner));
            filter.m_requestedEnabled = true;
            filter.enabled = true;
            if ((created || identityChanged) && Mod.Settings?.EnableVvvfDiagnostics == true)
                Mod.log.Info("[VVVF bind] accepted owner=" + owner + " category=" + category + " key=" + audioKey +
                    " pattern=" + (filter.m_pattern?.Id ?? "<missing>") + " source=" + id + " registered=" + s_registered.Count);
        }

        internal static bool NeedsSpeed(AudioSource source)
        {
            return Mod.Settings?.EnableVvvfBeta == true && source != null
                && s_filters.TryGetValue(source.GetInstanceID(), out VvvfAudioSynth filter)
                && filter != null && filter.m_requestedEnabled
                && (filter.m_selectedForLod || filter.m_lodState < 0);
        }

        internal static void PublishSpeed(AudioSource source, float speedMetersPerSecond)
        {
            if (!NeedsSpeed(source) || !s_filters.TryGetValue(source.GetInstanceID(), out VvvfAudioSynth filter) || filter == null)
                return;

            if (float.IsNaN(speedMetersPerSecond) || float.IsInfinity(speedMetersPerSecond))
                speedMetersPerSecond = 0f;
            float speed = Mathf.Clamp(Mathf.Abs(speedMetersPerSecond), 0f, MaxSpeedMetersPerSecond);
            int frame = Time.frameCount;
            if (filter.m_lastSpeedFrame == frame)
            {
                filter.m_speed = speed;
                return;
            }
            filter.m_lastSpeedFrame = frame;
            float deltaTime = Mathf.Max(Time.unscaledDeltaTime, 0.001f);
            if (!filter.m_hasPreviousSpeed)
            {
                filter.m_previousSpeed = speed;
                filter.m_hasPreviousSpeed = true;
                filter.m_accelAccumulatedDt = 0f;
                filter.m_acceleration = 0f;
                filter.m_isDecelerating = false;
                filter.m_speed = speed;
                return;
            }

            // ECS velocity is sampled at a different cadence from rendering. Measure
            // over a time window so unchanged render frames do not erase braking.
            filter.m_accelAccumulatedDt += deltaTime;
            float smoothedAcceleration = filter.m_acceleration;
            if (filter.m_accelAccumulatedDt >= 0.20f)
            {
                float elapsed = filter.m_accelAccumulatedDt;
                float instantAcceleration = Mathf.Clamp((speed - filter.m_previousSpeed) / elapsed, -20f, 20f);
                float blend = 1f - Mathf.Exp(-elapsed / 0.45f);
                smoothedAcceleration = Mathf.Lerp(smoothedAcceleration, instantAcceleration, blend);
                filter.m_acceleration = smoothedAcceleration;
                filter.m_previousSpeed = speed;
                filter.m_accelAccumulatedDt = 0f;
            }
            if (speed < 0.05f) filter.m_isDecelerating = false;
            else if (smoothedAcceleration < -0.12f) filter.m_isDecelerating = true;
            else if (smoothedAcceleration > -0.04f) filter.m_isDecelerating = false;
            filter.m_speed = speed;

            if (Mod.Settings?.EnableVvvfDiagnostics == true)
            {
                int speedBand = Mathf.FloorToInt(speed * 3.6f / 5f);
                bool decelerating = filter.m_isDecelerating;
                if (speedBand != filter.m_lastLoggedSpeedBand || decelerating != filter.m_lastLoggedDeceleration)
                {
                    filter.m_lastLoggedSpeedBand = speedBand;
                    filter.m_lastLoggedDeceleration = decelerating;
                    Mod.log.Info("[VVVF speed] owner=" + filter.m_owner + " category=" + filter.m_category +
                        " key=" + filter.m_audioKey + " pattern=" + (filter.m_pattern?.Id ?? "<missing>") +
                        " speedKmh=" + (speed * 3.6f).ToString("F1") + " acceleration=" + filter.m_acceleration.ToString("F2") +
                        " curve=" + (decelerating ? "deceleration" : "acceleration/coast"));
                }
            }
        }

        // Re-evaluate existing bindings after the beta switch or profile catalog changes.
        internal static void RefreshBindings()
        {
            s_nextLodUpdateAt = 0f;
            s_reportedRejections.Clear();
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
                filter.m_lodState = -1;
                filter.m_selectedForLod = false;
                filter.enabled = enabled;
                filter.m_enabled = false;
                filter.m_hasPreviousSpeed = false;
                filter.m_lastSpeedFrame = int.MinValue;
                filter.m_previousSpeed = filter.m_speed;
                filter.m_acceleration = 0f;
                filter.m_isDecelerating = false;
                filter.m_accelAccumulatedDt = 0f;
            }

            // Include already tracked game and fallback AudioSources which were created before
            // the beta was enabled and therefore do not yet have a synth component.
            SoundPlaybackHarmonyPatches.RefreshVvvfBindings();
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
                filter.enabled = false;
                filter.m_enabled = false;
                filter.m_pattern = null;
            }
        }

        internal static void UpdateLod()
        {
            if (Mod.Settings == null || !Mod.Settings.EnableVvvfBeta || s_registered.Count == 0) return;
            float now = Time.unscaledTime;
            if (now < s_nextLodUpdateAt) return;
            s_nextLodUpdateAt = now + LodIntervalSeconds;
            int sampleRate = AudioSettings.outputSampleRate;
            if (sampleRate > 0) s_outputSampleRate = sampleRate;

            Transform listenerTransform = null;
            if (s_audioListener != null && s_audioListener.isActiveAndEnabled)
                listenerTransform = s_audioListener.transform;
            else
            {
                s_audioListener = null;
                if (s_listenerCamera != null && s_listenerCamera.isActiveAndEnabled)
                    listenerTransform = s_listenerCamera.transform;

                if (listenerTransform == null && ++s_cameraLookupRetry >= 30)
                {
                    s_cameraLookupRetry = 0;
                    // The game audio listener is the correct spatial LOD reference. Camera.main
                    // remains a fallback for scenes where the listener is hosted elsewhere.
                    s_audioListener = UnityEngine.Object.FindObjectOfType<AudioListener>();
                    if (s_audioListener != null && s_audioListener.isActiveAndEnabled)
                        listenerTransform = s_audioListener.transform;
                    else
                    {
                        s_listenerCamera = Camera.main;
                        if (s_listenerCamera != null && s_listenerCamera.isActiveAndEnabled)
                            listenerTransform = s_listenerCamera.transform;
                    }
                }

                if (listenerTransform == null)
                {
                    DisableActiveFilters("listener-unavailable");
                    if (!s_listenerMissingReported && Mod.Settings?.EnableVvvfDiagnostics == true)
                        Mod.DiagnosticWarning("[VVVF LOD] no active AudioListener or Camera.main; synthesized sources are disabled until a listener is found.");
                    s_listenerMissingReported = true;
                    return;
                }
            }

            s_cameraLookupRetry = 0;
            s_listenerMissingReported = false;
            UpdateLod(listenerTransform.position);
        }

        private static void UpdateLod(Vector3 listenerPosition)
        {
            for (int i = 0; i < s_nearest.Length; i++)
            {
                s_nearest[i] = null;
                s_nearestDistance[i] = float.MaxValue;
            }

            for (int i = s_registered.Count - 1; i >= 0; i--)
            {
                VvvfAudioSynth filter = s_registered[i];
                if (filter == null || filter.gameObject == null)
                {
                    s_registered.RemoveAt(i);
                    continue;
                }

                filter.m_lodCandidate = false;
                filter.m_selectedForLod = false;
                if (!filter.m_requestedEnabled || filter.m_pattern == null)
                {
                    SetLodState(filter, 0, "not-requested-or-pattern-missing", 0f);
                    continue;
                }
                AudioSource source = filter.m_source;
                if (source == null || !source.isActiveAndEnabled || !source.isPlaying)
                {
                    SetLodState(filter, 1, source == null ? "audio-source-missing" : "source-not-playing", 0f);
                    continue;
                }

                float radius = source.spatialBlend <= 0.01f
                    ? MaxProcessingDistance
                    : Mathf.Min(MaxProcessingDistance, Mathf.Max(0f, source.maxDistance));
                if (radius <= 0f)
                {
                    SetLodState(filter, 2, "zero-audible-radius", 0f);
                    continue;
                }
                float distance = (filter.transform.position - listenerPosition).sqrMagnitude;
                if (distance > radius * radius)
                {
                    SetLodState(filter, 2, "outside-audible-radius", Mathf.Sqrt(distance));
                    continue;
                }
                filter.m_lodCandidate = true;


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
            {
                VvvfAudioSynth selected = s_nearest[i];
                if (selected == null) continue;
                selected.m_selectedForLod = true;
                SetLodState(selected, 6, "active-lod-slot", (selected.transform.position - listenerPosition).magnitude);
            }

            for (int i = 0; i < s_registered.Count; i++)
            {
                VvvfAudioSynth filter = s_registered[i];
                if (filter == null || filter.gameObject == null || !filter.m_lodCandidate || filter.m_selectedForLod) continue;
                SetLodState(filter, 4, "outside-six-source-budget", (filter.transform.position - listenerPosition).magnitude);
            }

            if (Mod.Settings?.EnableVvvfDiagnostics != true) return;
            float now = Time.unscaledTime;
            for (int i = 0; i < s_nearest.Length; i++)
            {
                VvvfAudioSynth filter = s_nearest[i];
                if (filter == null || now < filter.m_nextCallbackReportAt) continue;
                int callbackCount = Volatile.Read(ref filter.m_audioCallbackCount);
                if (callbackCount == 0 || callbackCount == filter.m_lastReportedCallbackCount) continue;
                filter.m_lastReportedCallbackCount = callbackCount;
                filter.m_nextCallbackReportAt = now + 5f;
                Mod.log.Info("[VVVF callback] owner=" + filter.m_owner + " category=" + filter.m_category +
                    " key=" + filter.m_audioKey + " pattern=" + (filter.m_pattern?.Id ?? "<missing>") +
                    " source=" + filter.m_source?.GetInstanceID() + " callbacks=" + callbackCount +
                    " speedKmh=" + filter.m_lastSynthSpeedKmh.ToString("F1") +
                    " acceleration=" + filter.m_lastSynthAcceleration.ToString("F2") +
                    " targetHz=" + filter.m_lastSynthTargetHz.ToString("F1") +
                    " carrierHz=" + filter.m_lastSynthCarrierHz.ToString("F1") +
                    " amplitude=" + filter.m_lastSynthAmplitude.ToString("F3"));
            }
        }

        private static void SetLodState(VvvfAudioSynth filter, int state, string reason, float distance)
        {
            filter.m_enabled = state == 6 && filter.m_selectedForLod;
            if (filter.m_lodState == state) return;
            if (state == 6 || filter.m_lodState == 6)
            {
                filter.m_hasPreviousSpeed = false;
                filter.m_accelAccumulatedDt = 0f;
                filter.m_acceleration = 0f;
                filter.m_isDecelerating = false;
            }
            filter.m_lodState = state;
            if (Mod.Settings?.EnableVvvfDiagnostics != true) return;
            Mod.log.Info("[VVVF LOD] owner=" + filter.m_owner + " category=" + filter.m_category + " key=" + filter.m_audioKey +
                " pattern=" + (filter.m_pattern?.Id ?? "<missing>") + " source=" + filter.m_source?.GetInstanceID() +
                " state=" + reason + " distance=" + distance.ToString("F1") + "m");
        }

        private static void DisableActiveFilters(string reason)
        {
            for (int i = 0; i < s_registered.Count; i++)
            {
                VvvfAudioSynth filter = s_registered[i];
                if (filter == null) continue;
                filter.m_lodCandidate = false;
                filter.m_selectedForLod = false;
                SetLodState(filter, 5, reason, 0f);
            }
        }

        private void OnDestroy()
        {
            enabled = false;
            m_enabled = false;
            m_requestedEnabled = false;
            if (s_filters.TryGetValue(m_sourceId, out VvvfAudioSynth current) && ReferenceEquals(current, this))
                s_filters.Remove(m_sourceId);
            s_registered.Remove(this);
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!m_enabled || data == null || channels <= 0) return;

            VvvfPattern pattern = m_pattern;
            if (pattern == null) return;

            float speed = m_speed;
            float acceleration = m_isDecelerating ? Math.Min(m_acceleration, -0.25f) : Math.Max(m_acceleration, 0f);
            float speedKmh = speed * 3.6f;

            VvvfPattern.SampledState state = pattern.Evaluate(speedKmh, acceleration);
            float targetFundamentalHz = state.FrequencyHz;
            int syncPulses = state.SyncPulses;
            float targetModulation = Mathf.Clamp(state.Modulation, 0.02f, 1.35f);

            int sampleRateValue = s_outputSampleRate;
            double sampleRate = sampleRateValue > 0 ? sampleRateValue : 48000d;
            float targetCarrierHz = Mathf.Clamp(state.CarrierHz, 60f, (float)sampleRate * 0.45f);

            // Boost low-speed gain slightly so the Do-Re-Mi scale (0-12 km/h) remains clearly audible
            float baseGain = speed < 0.1f ? 0f : Mathf.Lerp(0.08f, 0.18f, Mathf.Clamp01(speedKmh / 65f));
            float targetAmplitude = baseGain;

            float freqSmoothing = 1f - Mathf.Exp(-1f / ((float)sampleRate * 0.015f));
            // Faster carrier smoothing so stepped musical notes transition cleanly without slurring
            float carrierSmoothing = 1f - Mathf.Exp(-1f / ((float)sampleRate * 0.004f));


            for (int frame = 0; frame + channels <= data.Length; frame += channels)
            {
                m_smoothedFundamentalHz += (targetFundamentalHz - m_smoothedFundamentalHz) * freqSmoothing;
                m_smoothedCarrierHz += (targetCarrierHz - m_smoothedCarrierHz) * carrierSmoothing;
                m_smoothedModulation += (targetModulation - m_smoothedModulation) * freqSmoothing;
                m_smoothedAmplitude += (targetAmplitude - m_smoothedAmplitude) * freqSmoothing;

                double fundamentalStep = m_smoothedFundamentalHz / sampleRate;
                double sigA = SineAtPhase(m_fundamentalPhase);
                double sigB = SineAtPhase(m_fundamentalPhase + 2d / 3d);
                double sigC = SineAtPhase(m_fundamentalPhase + 1d / 3d);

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

            // Publish completed audio work for diagnostics on the main thread.
            m_lastSynthSpeedKmh = speedKmh;
            m_lastSynthTargetHz = targetFundamentalHz;
            m_lastSynthCarrierHz = targetCarrierHz;
            m_lastSynthAcceleration = acceleration;
            m_lastSynthAmplitude = m_smoothedAmplitude;
            Interlocked.Increment(ref m_audioCallbackCount);
        }
    }
}
