using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Sound_Tuner
{
    // Unity object access occurs on the game thread at per-source AudioManager boundaries.
    internal static class SoundPlaybackHarmonyPatches
    {

        private sealed class SourceState
        {
            public AudioSource Source;
            public string Vehicle;
            public bool IsEffect;
            public bool IsMotorSource;
            public bool IsNativeMotorSource;
            public Unity.Entities.Entity MotorEntity;
            public bool VerifiedElectricTraction;
            public string AudioKey;
            public string VehicleAudioKey;
            public string AssetRuleKey;
            public string Category;
            public string CategorySource;
            public string DetectedCategory;
            public AudioClip OriginalClip;
            public AudioClip AppliedCustomClip;
            public bool OriginalLoop;
            public float BasePitch;
            public float BaseVolume;
            public float AppliedPitch;
            public float AppliedVolume;
            public float SpeedVolumeMultiplier = 1f;
            public float SpeedPitchMultiplier = 1f;
            public bool HasAppliedValues;
            public float PitchOffset = float.NaN;
            public float PitchMultiplier = 1f;
        }

        private static readonly Dictionary<int, SourceState> s_states = new Dictionary<int, SourceState>();

        private static readonly List<KeyValuePair<int, SourceState>> s_refreshSnapshot = new List<KeyValuePair<int, SourceState>>();
        private static readonly List<int> s_deadSources = new List<int>();
        private static bool s_refreshing;
        private static void ReportVolume(SourceState state)
        {
            TraceSource(state.Source, state.Vehicle, state.Category, "gain-applied");
        }

        internal static string OriginalLoopKey(AudioSource source)
        {
            if (source == null || !source.loop || source.clip == null) return null;
            if (s_states.TryGetValue(source.GetInstanceID(), out var state) &&
               (source.clip == state.AppliedCustomClip || source.clip == state.OriginalClip)) return state.AudioKey;
            return SoundTunerSystem.IsCustomClip(source.clip) ? null : NormalizeClipName(source.clip.name);
        }
        internal static void SetVehicle(AudioSource source, string name)
        {
            if (source != null && s_states.TryGetValue(source.GetInstanceID(), out var state) && state.Source == source)
            {
                if (state.Vehicle != name)
                {
                    state.SpeedVolumeMultiplier = state.SpeedPitchMultiplier = 1f;
                    state.PitchOffset = float.NaN;
                    state.CategorySource = state.AssetRuleKey = null;
                    if (state.IsMotorSource)
                    {
                        VvvfAudioSynth.UnbindSource(source);
                        state.IsMotorSource = state.IsNativeMotorSource = state.VerifiedElectricTraction = false;
                        state.MotorEntity = default;
                    }
                }
                state.Vehicle = name;
                state.DetectedCategory = VehicleSoundSystem.GetDetectedVehicleCategory(name, state.DetectedCategory ?? state.Category);
                state.VehicleAudioKey = string.IsNullOrEmpty(name) ? null : VehicleSoundSystem.Key(name, state.AudioKey);
            }
        }
        internal static void BindVehicle(AudioSource source, string owner, string category, AudioClip original)
            => BindVehicle(source, owner, category, original, original == null ? null : original.name);

        internal static void BindVehicle(AudioSource source, string owner, string category, AudioClip original, string routingAudioKey)
            => BindVehicleCore(source, owner, category, original, routingAudioKey, false, false, false, original);

        internal static void BindMotorVehicle(AudioSource source, string owner, string category, AudioClip original,
            string audioKey, bool isNativeAudioSource = false, bool verifiedElectricTraction = false, Unity.Entities.Entity entity = default)
            => BindVehicleCore(source, owner, category, original, audioKey, true, isNativeAudioSource, verifiedElectricTraction, original, entity);

        internal static void BindFallbackVehicle(AudioSource source, string owner, string category, AudioClip original,
            string audioKey, bool motor)
            => BindVehicleCore(source, owner, category, original, audioKey, motor, false, false, source == null ? null : source.clip);

        private static void BindVehicleCore(AudioSource source, string owner, string category, AudioClip original,
            string routingAudioKey, bool motor, bool native, bool verified, AudioClip playback, Unity.Entities.Entity entity = default)
        {
            if (source == null || string.IsNullOrEmpty(routingAudioKey)) return;
            int id = source.GetInstanceID();
            string audioKey = NormalizeClipName(routingAudioKey);
            if (!s_states.TryGetValue(id, out var state) || state.Source != source || state.IsEffect
                || state.OriginalClip != original || state.Vehicle != owner
                || !string.Equals(state.AudioKey, audioKey, StringComparison.OrdinalIgnoreCase))
            {
                if (state != null) RestoreValues(state);
                state = new SourceState
                {
                    Source = source, Vehicle = owner, Category = category, DetectedCategory = category,
                    AudioKey = audioKey, VehicleAudioKey = VehicleSoundSystem.Key(owner, audioKey),
                    OriginalClip = original, OriginalLoop = source.loop, BasePitch = source.pitch,
                    BaseVolume = source.volume
                };
                s_states[id] = state;
            }
            state.AppliedCustomClip = source.clip != original && SoundTunerSystem.IsCustomClip(source.clip)
                ? source.clip : playback != original ? playback : null;
            // A native motor's category was verified against the live rail prefab/controller.
            state.DetectedCategory = native ? category : VehicleSoundSystem.GetDetectedVehicleCategory(owner, category);
            state.IsMotorSource = motor;
            state.IsNativeMotorSource = native;
            state.VerifiedElectricTraction = verified;
            state.MotorEntity = entity;
            string effective = VehicleSoundSystem.ResolveAudioCategory(owner, state.DetectedCategory, audioKey).Category;
            if (motor)
                VvvfAudioSynth.BindSource(source, owner, effective, audioKey, Mod.Settings?.EnableVvvfBeta == true, verified, native, entity);
            else
                VvvfAudioSynth.UnbindSource(source);
            TrackAndApply(source, true);
        }

        // Rebind owned electric motor sources when the feature is toggled.
        // Sources first observed while the beta was off have no VvvfAudioSynth component yet.
        internal static int RefreshVvvfBindings()
        {
            bool enabled = Mod.Settings != null && Mod.Settings.EnableVvvfBeta;
            int eligible = 0;
            foreach (SourceState state in s_states.Values)
            {
                if (state == null || state.Source == null || !state.IsMotorSource || state.IsEffect || string.IsNullOrWhiteSpace(state.Vehicle)
                    || string.IsNullOrWhiteSpace(state.AudioKey)) continue;

                string category = VehicleSoundSystem.ResolveAudioCategory(state.Vehicle, state.DetectedCategory ?? state.Category, state.AudioKey).Category;
                bool isEligible = VehicleSoundSystem.IsVvvfElectricEngine(state.Vehicle, category, state.AudioKey, state.VerifiedElectricTraction);
                if (isEligible) eligible++;
                VvvfAudioSynth.BindSource(state.Source, state.Vehicle, category, state.AudioKey, enabled && isEligible, state.VerifiedElectricTraction, state.IsNativeMotorSource, state.MotorEntity);
                if (enabled && isEligible && state.IsNativeMotorSource)
                    VehicleSoundSystem.RefreshSpeedForBoundSource(state.Source);
            }

            if (Mod.Settings?.EnableVvvfDiagnostics == true)
                Mod.log.Info("[VVVF rebind] beta=" + enabled + " trackedSources=" + s_states.Count + " eligibleSources=" + eligible);
            return eligible;
        }

        public static void ApplyToSource(AudioSource source)
        {
            TrackAndApply(source, true);
        }

        internal static void UpdateVehicleSpeed(AudioSource source, float volumeMultiplier, float pitchMultiplier)
        {
            if (source == null || !s_states.TryGetValue(source.GetInstanceID(), out var state)
                || state.Source != source || state.IsEffect || state.Vehicle == null) return;
            state.SpeedVolumeMultiplier = volumeMultiplier;
            state.SpeedPitchMultiplier = pitchMultiplier;
            if (!ApplyCachedValues(state)) TrackAndApply(source, true);
        }

        internal static bool IsBoundToOwner(AudioSource source, string owner, AudioClip original)
        {
            if (source == null || original == null || !s_states.TryGetValue(source.GetInstanceID(), out var state))
                return false;
            return state.Source == source && string.Equals(state.Vehicle, owner, StringComparison.Ordinal)
                && state.OriginalClip == original && state.AudioKey != null;
        }

        internal static bool RefreshBoundSource(AudioSource source)
        {
            if (source == null || !s_states.TryGetValue(source.GetInstanceID(), out var state) || state.Source != source)
                return false;
            if (!ApplyCachedValues(state)) TrackAndApply(source, true);
            return true;
        }

        private static bool ApplyCachedValues(SourceState state)
        {
            AudioSource source = state.Source;
            if (source == null || (source.clip != state.OriginalClip && source.clip != state.AppliedCustomClip))
                return false;
            if (source.clip == state.OriginalClip && state.AppliedCustomClip != null
                && (source.loop || !source.isPlaying))
                SwitchClip(source, state.AppliedCustomClip, state.OriginalLoop);

            if (!state.HasAppliedValues || !Mathf.Approximately(source.volume, state.AppliedVolume))
                state.BaseVolume = source.volume;
            if (!state.IsEffect && (!state.HasAppliedValues || !Mathf.Approximately(source.pitch, state.AppliedPitch)))
                state.BasePitch = source.pitch;

            float volumeMultiplier = Setting.GetVolumeMultiplier(state.Category);
            state.AppliedVolume = Mathf.Clamp01(state.BaseVolume * volumeMultiplier * state.SpeedVolumeMultiplier);
            source.volume = state.AppliedVolume;

            if (!state.IsEffect)
            {
                ApplyPitch(state, source);
            }
            state.HasAppliedValues = true;
            ReportVolume(state);
            return true;
        }

        internal static void BeforeSourceUpdate(AudioSource source) => RestoreSourceValues(source);
        internal static void BeforeSourceConfiguration(AudioSource source)
        {
            RestoreSourceValues(source);
        }

        private static void RestoreSourceValues(AudioSource source)
        {
            if (source != null && s_states.TryGetValue(source.GetInstanceID(), out var state) && state.Source == source)
                RestoreValues(state);
        }

        internal static void ForgetSource(AudioSource source, bool released = false)
        {
            if (source == null) return;
            VehicleSoundSystem.InvalidatePlaybackBinding(source);
            VvvfAudioSynth.UnbindSource(source);
            if (!s_states.TryGetValue(source.GetInstanceID(), out var state) || state.Source != source) return;
            RestoreValues(state);
            // The pool owns a released source. Switching its clip can restart playback.
            if (!released && state.AppliedCustomClip != null && source.clip == state.AppliedCustomClip)
                SwitchClip(source, state.OriginalClip, state.OriginalLoop);
            s_states.Remove(source.GetInstanceID());
        }

        // SetAudioSourceData can run in the middle of AudioManager's update.
        // Replace the clip before Play(), but leave gain/pitch to the frame postfix.
        public static void OnSourceConfigured(AudioSource source)
        {
            if (source == null || SoundTunerSystem.IsArrivalSource(source)) return;
            VehicleSoundSystem.InvalidatePlaybackBinding(source);
            int id = source.GetInstanceID();
            if (s_states.TryGetValue(id, out var previous) && previous.Source == source)
            {
                RestoreValues(previous);
                if (previous.AppliedCustomClip != null && source.clip == previous.AppliedCustomClip)
                    SwitchClip(source, previous.OriginalClip, previous.OriginalLoop);
            }
            VvvfAudioSynth.UnbindSource(source);
            s_states.Remove(id);
            AudioClip clip = source.clip;
            if (clip == null) return;
            string clipName = clip.name;
            if (clipName.StartsWith("zones_", StringComparison.OrdinalIgnoreCase)
                || clipName.StartsWith("amb_", StringComparison.OrdinalIgnoreCase))
                return;
            // Let Identify bind an owner before applying an unowned rail mapping.
            TrackAndApply(source, false, false);
        }

        internal static bool HandleUnresolvedRailOwner(AudioSource source, AudioClip original, string entity, int effectIndex)
        {
            if (source == null || original == null) return false;
            string audioKey = NormalizeClipName(original.name);
            if (!SoundpackCatalog.TryGetCategoryForAudioClipKey(audioKey, out string category)
                || SoundpackCatalog.KnownVehicleSoundSlot(category, audioKey) == null) return false;

            int id = source.GetInstanceID();
            s_states.TryGetValue(id, out SourceState state);
            bool sourceHasCustomClip = source.clip != original && SoundTunerSystem.IsCustomClip(source.clip);
            if (state == null || state.Source != source || state.IsEffect
                || !string.Equals(state.AudioKey, audioKey, StringComparison.OrdinalIgnoreCase))
            {
                if (state != null) RestoreValues(state);
                state = new SourceState
                {
                    Source = source,
                    AudioKey = audioKey,
                    Category = category,
                    DetectedCategory = category,
                    OriginalClip = original,
                    OriginalLoop = source.loop,
                    BasePitch = source.pitch,
                    BaseVolume = source.volume,
                    AppliedCustomClip = sourceHasCustomClip ? source.clip : null
                };
                s_states[id] = state;
            }
            else
            {
                RestoreValues(state);
                if (sourceHasCustomClip) state.AppliedCustomClip = source.clip;
                else if (source.clip == original) state.AppliedCustomClip = null;
                state.OriginalClip = original;
                state.Category = category;
                state.DetectedCategory = category;
                state.OriginalLoop = source.loop;
                state.SpeedVolumeMultiplier = state.SpeedPitchMultiplier = 1f;
            }

            state.IsMotorSource = state.IsNativeMotorSource = state.VerifiedElectricTraction = false;
            state.MotorEntity = default;
            state.Vehicle = null;
            state.VehicleAudioKey = state.AssetRuleKey = state.CategorySource = null;
            state.SpeedVolumeMultiplier = state.SpeedPitchMultiplier = 1f;
            state.PitchOffset = float.NaN;
            state.HasAppliedValues = false;

            VvvfAudioSynth.UnbindSource(source);
            // An unresolved owner may use only the global AudioClip key, never a vehicle key.
            TrackAndApply(source, true);

            if (PlaybackTraceActive && s_states.TryGetValue(id, out state))
                TraceSource(source, null, category, "binding-rejected", "entity=" + (entity ?? "<unknown>") + " effectIndex=" + effectIndex +
                " original=" + audioKey + " owner-resolution=unresolved action=" +
                (state.AppliedCustomClip == null ? "keep-original" : "generic-only") +
                " generic=" + (state.AppliedCustomClip == null ? "<none>" : state.AppliedCustomClip.name));
            return true;
        }

        private static void RestoreValues(SourceState state)
        {
            AudioSource source = state.Source;
            if (source == null || !state.HasAppliedValues) return;
            if (Mathf.Approximately(source.volume, state.AppliedVolume))
                source.volume = state.BaseVolume;
            if (!state.IsEffect && Mathf.Approximately(source.pitch, state.AppliedPitch))
                source.pitch = state.BasePitch;
            state.HasAppliedValues = false;
        }

        public static void RefreshTrackedAudioSources(bool discover = true)
        {
            // Nested refreshes are covered by the active pass; do not overwrite its buffers.
            if (s_refreshing) return;
            s_refreshing = true;
            try
            {
                foreach (var entry in s_states) s_refreshSnapshot.Add(entry);
                foreach (var item in s_refreshSnapshot)
                {
                    if (item.Value.Source == null) s_deadSources.Add(item.Key);
                    else TrackAndApply(item.Value.Source, true);
                }
                foreach (int id in s_deadSources)
                {
                    s_states.Remove(id);
                    VehicleSoundSystem.InvalidatePlaybackBinding(id);
                }
                if (discover)
                    foreach (AudioSource source in UnityEngine.Object.FindObjectsOfType<AudioSource>())
                        if (source != null && (!s_states.TryGetValue(source.GetInstanceID(), out var state) || state.Source != source))
                            TrackAndApply(source, true);
            }
            finally { s_refreshSnapshot.Clear(); s_deadSources.Clear(); s_refreshing = false; }
        }

        public static HashSet<AudioClip> GetReferencedCustomClips(HashSet<AudioClip> destination = null)
        {
            var clips = destination ?? new HashSet<AudioClip>();
            clips.Clear();
            foreach (SourceState state in s_states.Values)
            {
                if (state.Source != null && state.Source.clip != null) clips.Add(state.Source.clip);
                if (state.AppliedCustomClip != null) clips.Add(state.AppliedCustomClip);
            }
            return clips;
        }

        public static void RestoreAllOriginalClips()
        {
            VvvfAudioSynth.DisableAll(false);
            foreach (SourceState state in s_states.Values)
            {
                RestoreValues(state);
                AudioSource source = state.Source;
                if (source != null && state.AppliedCustomClip != null && source.clip == state.AppliedCustomClip)
                    SwitchClip(source, state.OriginalClip, state.OriginalLoop);
            }
            s_states.Clear();
            VehicleSoundSystem.ClearPlaybackBindings();
        }

        public static string NormalizeClipName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            name = name.Trim().Replace('\\', '/');
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name.Substring(slash + 1);
            const string clone = "(Clone)";
            if (name.EndsWith(clone, StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - clone.Length).Trim();
            if (name.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 4);
            return name;
        }

        private static void TrackAndApply(AudioSource source, bool applyValues, bool allowUnownedRailMappings = true)
        {
            if (source == null || SoundTunerSystem.IsArrivalSource(source)) return;
            int id = source.GetInstanceID();
            s_states.TryGetValue(id, out SourceState state);
            AudioClip clip = source.clip;
            bool sameClip = state != null && state.AudioKey != null && state.Source == source &&
                (clip == state.OriginalClip || (state.AppliedCustomClip != null && clip == state.AppliedCustomClip));
            if (!sameClip)
            {
                VvvfAudioSynth.UnbindSource(source);
                if (state != null) RestoreValues(state);
                string key = clip == null ? string.Empty : NormalizeClipName(clip.name);
                if (!SoundpackCatalog.TryGetCategoryForAudioClipKey(key, out string category))
                {
                    // Keep the slot until the enumeration finishes; never apply stale category data.
                    if (state != null) { state.AudioKey = null; state.AppliedCustomClip = null; }
                    return;
                }
                state = new SourceState
                {
                    Source = source,
                    AudioKey = key,
                    Category = category,
                    DetectedCategory = category,
                    OriginalClip = clip,
                    OriginalLoop = source.loop,
                    BasePitch = source.pitch,
                    BaseVolume = source.volume
                };
                s_states[id] = state;
            }
            if (state.AudioKey == null) return;
            string privateMode = null;
            bool hasPrivateRule = false;
            if (!state.IsEffect && state.Vehicle != null)
            {
                var categoryResolution = VehicleSoundSystem.ResolveAudioCategoryAndSlotRule(state.Vehicle,
                    state.DetectedCategory ?? state.Category, state.AudioKey, state.AudioKey,
                    out hasPrivateRule, out privateMode, out _);
                state.Category = categoryResolution.Category;
                state.CategorySource = categoryResolution.Source;
                if (state.VehicleAudioKey == null) state.VehicleAudioKey = VehicleSoundSystem.Key(state.Vehicle, state.AudioKey);
            }

            if (state.IsEffect) { ApplyEffect(state); return; }

            AudioClip target = state.OriginalClip;
            bool enabled = IsCategoryEnabled(state.Category);
            AudioClip custom = null;
            bool privateOriginal = hasPrivateRule && string.Equals(privateMode,"GameOriginal",StringComparison.OrdinalIgnoreCase);
            bool privateCustom = hasPrivateRule && string.Equals(privateMode,"CustomOgg",StringComparison.OrdinalIgnoreCase);
            bool usesGameSounds = VehicleSoundSystem.UsesGameSoundsForEffectiveCategory(state.Vehicle, state.Category, state.AudioKey);
            bool allowCategoryClip = !usesGameSounds;
            bool deferUnownedRailClip = state.Vehicle == null && !allowUnownedRailMappings
                && SoundpackCatalog.KnownVehicleSoundSlot(state.Category, state.AudioKey) != null;
            bool canUseCustom = !deferUnownedRailClip && !privateOriginal
                && (privateCustom || enabled && allowCategoryClip);
            bool hasCustom = false;
            if (canUseCustom)
            {
                if (state.Vehicle != null)
                {
                    hasCustom = SoundTunerSystem.TryResolveCustomClip(
                        state.VehicleAudioKey ?? VehicleSoundSystem.Key(state.Vehicle, state.AudioKey), out custom);
                    if (!hasCustom && string.Equals(state.Category,"BulletTrain",StringComparison.OrdinalIgnoreCase))
                        hasCustom = SoundTunerSystem.TryResolveCustomClip(
                            VehicleSoundSystem.BulletTrainFallbackKey(state.Vehicle, state.AudioKey), out custom);
                }
                else
                    hasCustom = SoundTunerSystem.TryResolveCustomClip(state.AudioKey, out custom);
            }
            if (hasCustom && custom != null) target = custom;
            if (source.clip != target)
                SwitchClip(source, target, state.OriginalLoop);
            state.AppliedCustomClip = target != state.OriginalClip ? target : null;
            if (!applyValues) return;

            // Only treat values as game baselines when our previous result is absent.
            if (!state.HasAppliedValues || !Mathf.Approximately(source.volume, state.AppliedVolume))
                state.BaseVolume = source.volume;
            if (!state.HasAppliedValues || !Mathf.Approximately(source.pitch, state.AppliedPitch))
                state.BasePitch = source.pitch;
            float offset = 0f;
            if (state.Vehicle != null) Setting.TryGetPitchOffsetForCategory(state.Category, out offset);
            else Setting.TryGetPitchOffset(state.AudioKey, out offset);
            if (offset != state.PitchOffset)
            {
                state.PitchOffset = offset;
                state.PitchMultiplier = Mathf.Pow(2f, offset * 4f / 12f);
            }
            ApplyPitch(state, source);
            state.AppliedVolume = Mathf.Clamp01(state.BaseVolume * Setting.GetVolumeMultiplier(state.Category) * state.SpeedVolumeMultiplier);
            source.volume = state.AppliedVolume;
            state.HasAppliedValues = true;
            ReportVolume(state);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static void ApplyPitch(SourceState state, AudioSource source)
        {
            float basePitch = IsFinite(state.BasePitch) ? state.BasePitch : 1f;
            float multiplier = IsFinite(state.PitchMultiplier) && state.PitchMultiplier > 0f ? state.PitchMultiplier : 1f;
            float speedPitch = IsFinite(state.SpeedPitchMultiplier) ? state.SpeedPitchMultiplier : 1f;
            if (!VvvfAudioSynth.TryGetPitchLimits(source, state.Vehicle, state.AudioKey, out float ratio, out float minimum, out float peak))
            {
                state.AppliedPitch = Mathf.Clamp(basePitch * multiplier * speedPitch, -3f, 3f);
                source.pitch = state.AppliedPitch;
                return;
            }
            if (!IsFinite(ratio) || ratio <= 0f) ratio = 1f;
            float safeMinimum = IsFinite(minimum) && minimum > 0f ? Math.Max(0.01f, minimum) : 0.01f;
            float safePeak = IsFinite(peak) && peak > 0f ? Math.Max(safeMinimum, Math.Max(ratio, peak)) : Math.Max(safeMinimum, ratio);
            float effectiveBase = state.IsNativeMotorSource ? 1f : basePitch;
            float magnitude = Math.Abs(effectiveBase);
            if (magnitude > 0f)
            {
                magnitude = Math.Min(magnitude, 3f / safePeak);
                effectiveBase = effectiveBase < 0f ? -magnitude : magnitude;
            }
            // Apply one scale to the complete curve, preserving the interval under the Unity pitch cap.
            float lower = 0.01f / safeMinimum;
            float upper = magnitude > 0f ? 3f / (magnitude * safePeak) : multiplier;
            float scale = Math.Max(Math.Min(lower, upper), Math.Min(upper, multiplier));
            state.AppliedPitch = Mathf.Clamp(effectiveBase * ratio * scale, -3f, 3f);
            source.pitch = state.AppliedPitch;
            VvvfAudioSynth.ReportPitchOutput(source, state.Vehicle, effectiveBase, multiplier, scale, ratio, state.AppliedPitch);
        }

        private static void SwitchClip(AudioSource source, AudioClip target, bool loop)
        {
            bool playing = source.isPlaying;
            float time = playing ? source.time : 0f;
            source.clip = target;
            source.loop = loop;
            if (target != null && playing)
            {
                source.time = Mathf.Clamp(target.length > 0f ? (loop ? time % target.length : time) : 0f, 0f, Mathf.Max(0f, target.length - 0.01f));
                source.Play();
            }
        }

        private static bool IsCategoryEnabled(string category)
        {
            Setting setting = Mod.Settings;
            if (setting == null) return true;
            if (category.Equals("Subway", StringComparison.OrdinalIgnoreCase)) return setting.EnableSubway;
            if (category.Equals("Tram", StringComparison.OrdinalIgnoreCase)) return setting.EnableTram;
            if (category.Equals("Train", StringComparison.OrdinalIgnoreCase)) return setting.EnableTrain;
            if (category.Equals("BulletTrain", StringComparison.OrdinalIgnoreCase)) return setting.EnableBulletTrain;
            if (category.Equals("Flight", StringComparison.OrdinalIgnoreCase)) return setting.EnableFlight;
            if (category.Equals("Car", StringComparison.OrdinalIgnoreCase)) return setting.EnableCar;
            return true;
        }


        internal static bool WasNativeArrival(AudioSource source, string owner, AudioClip clip) => source != null &&
            s_states.TryGetValue(source.GetInstanceID(), out var state) && state.Source == source && state.IsEffect && state.Category == "TrainArrival" && state.Vehicle == owner && state.OriginalClip == clip;
        internal static void BindEffect(AudioSource source, string owner, string category, AudioClip original)
        {
            if (source == null || original == null) return;
            int id = source.GetInstanceID();
            string ruleKey = SoundpackCatalog.EffectKey(category, owner, NormalizeClipName(original.name));
            var categoryResolution = VehicleSoundSystem.ResolveAudioCategory(owner, category, null, false);
            string effectiveCategory = categoryResolution.Category;
            string key = SoundpackCatalog.EffectKey(effectiveCategory, owner, NormalizeClipName(original.name));
            if (s_states.TryGetValue(id, out var state) && state.Source == source && state.IsEffect && state.AudioKey == key && state.OriginalClip == original)
            { ApplyEffect(state); return; }
            VvvfAudioSynth.UnbindSource(source);
            if (state != null) RestoreValues(state);
            state = new SourceState
            {
                Source = source,
                Vehicle = owner,
                Category = effectiveCategory,
                CategorySource = categoryResolution.Source,
                DetectedCategory = category,
                AudioKey = key,
                AssetRuleKey = ruleKey,
                OriginalClip = original,
                OriginalLoop = source.loop,
                IsEffect = true,
                BaseVolume = source.volume
            };
            s_states[id] = state;
            ApplyEffect(state);
        }
        private static void ApplyEffect(SourceState state)
        {
            var source = state.Source;
            var categoryResolution = VehicleSoundSystem.ResolveAudioCategory(state.Vehicle, state.DetectedCategory ?? state.Category, null, false);
            string effectiveCategory = categoryResolution.Category;
            if (effectiveCategory != state.Category || categoryResolution.Source != state.CategorySource)
            {
                state.Category = effectiveCategory;
                state.CategorySource = categoryResolution.Source;
                state.AudioKey = SoundpackCatalog.EffectKey(effectiveCategory, state.Vehicle, NormalizeClipName(state.OriginalClip.name));
            }
            bool hasPrivateRule = VehicleSoundSystem.TryGetAssetAudioSlotRule(state.Vehicle, state.AssetRuleKey ?? state.AudioKey, out string privateMode, out _);
            bool privateOriginal = hasPrivateRule && string.Equals(privateMode,"GameOriginal",StringComparison.OrdinalIgnoreCase);
            bool privateCustom = hasPrivateRule && string.Equals(privateMode,"CustomOgg",StringComparison.OrdinalIgnoreCase);
            bool defaults = Mod.Settings == null || string.IsNullOrEmpty(Mod.Settings.EffectPack(state.Category)) || Mod.Settings.EffectPack(state.Category) == Setting.DefaultPackId;
            AudioClip target = state.OriginalClip;
            if (!privateOriginal && (!defaults || privateCustom)
                && SoundTunerSystem.TryResolveCustomClip(state.AudioKey, out var custom)) target = custom;
            // A playing one-shot keeps its current snapshot; a default/reset explicitly restores it.
            if (source.loop || !source.isPlaying || defaults && !privateCustom || privateOriginal)
            {
                if (source.clip != target) SwitchClip(source, target, state.OriginalLoop);
                state.AppliedCustomClip = target != state.OriginalClip ? target : null;
            }
            // Per-source prefixes restore the prior result before game writes; this postfix
            // sees the current game values and applies the selected gain without a global scan.
            if (!state.HasAppliedValues || !Mathf.Approximately(source.volume, state.AppliedVolume))
                state.BaseVolume = source.volume;
            state.AppliedVolume = Mathf.Clamp01(state.BaseVolume * Setting.GetVolumeMultiplier(state.Category));
            source.volume = state.AppliedVolume;
            state.HasAppliedValues = true;
            ReportVolume(state);
        }


        private static bool s_traceActive;
        private static float s_traceUntil;
        private static string s_traceFilter;
        private static int s_traceLines, s_traceFrame, s_traceGeneration, s_traceUnknownSources;
        internal static int PlaybackTraceGeneration => s_traceGeneration;
        private static AudioListener s_traceListener;
        private static readonly HashSet<int> s_traceSources = new HashSet<int>();
        private static readonly HashSet<string> s_traceRecords = new HashSet<string>();
        private static readonly HashSet<int> s_traceSignalClips = new HashSet<int>();
        internal static bool PlaybackTraceActive
        {
            get { if (s_traceActive && (!Mod.DiagnosticsEnabled || Time.realtimeSinceStartup >= s_traceUntil)) StopPlaybackTrace(); return s_traceActive; }
        }
        internal static void StartPlaybackTrace(string ownerFilter)
        {
            if (!Mod.DiagnosticsEnabled) return;
            StopPlaybackTrace();
            s_traceFilter = (ownerFilter ?? "").Trim(); s_traceUntil = Time.realtimeSinceStartup + 10f;
            s_traceSources.Clear(); s_traceRecords.Clear(); s_traceSignalClips.Clear(); s_traceLines = 0; s_traceFrame = 0; s_traceUnknownSources = 0;
            var listeners = UnityEngine.Object.FindObjectsOfType<AudioListener>();
            s_traceListener = listeners.Length == 1 ? listeners[0] : null;
            s_traceActive = true;
            ++s_traceGeneration;
            Application.onBeforeRender += TraceBeforeRender;
            Mod.log.Info("[Playback trace start] filter=" + s_traceFilter + " seconds=10 sources=16 records=256 listeners=" + listeners.Length);
            try { SoundVolumeHarmonyPatches.ReportAudioPatchOwners(); }
            catch (Exception ex) { Mod.DiagnosticWarning("[Audio patch inspection unavailable] " + ex.Message); }
            TraceSnapshot("start");
        }
        internal static void StopPlaybackTrace()
        {
            if (!s_traceActive) return;
            Application.onBeforeRender -= TraceBeforeRender;
            s_traceActive = false;
            if (Mod.DiagnosticsEnabled) Mod.log.Info("[Playback trace end] records=" + s_traceLines + " sources=" + s_traceSources.Count);
            s_traceSources.Clear(); s_traceRecords.Clear(); s_traceSignalClips.Clear(); s_traceListener = null;
        }
        private static void TraceBeforeRender() { TraceSnapshot("before-render"); }
        internal static void AdvancePlaybackTraceFrame()
        {
            if (PlaybackTraceActive) ++s_traceFrame;
        }
        internal static void TraceSnapshot(string stage)
        {
            if (!PlaybackTraceActive) return;
            foreach (var state in s_states.Values) TraceSource(state.Source, state.Vehicle, state.Category, stage);
            SoundTunerSystem.TraceArrivalSources(stage);
        }
        internal static void TraceSource(AudioSource source, string owner, string category, string stage, string details = null)
        {
            if (!PlaybackTraceActive || source == null || s_traceLines >= 256) return;
            if (!string.IsNullOrEmpty(s_traceFilter) && !string.IsNullOrEmpty(owner) && owner.IndexOf(s_traceFilter, StringComparison.OrdinalIgnoreCase) < 0) return;
            int id = source.GetInstanceID();
            s_states.TryGetValue(id, out var state);
            // Busy roads must not exhaust a capture before a native rail motor reaches the camera.
            if (s_traceFilter.Length == 0 && state?.IsNativeMotorSource != true &&
                (s_traceLines >= 192 || (s_traceSources.Count >= 12 && !s_traceSources.Contains(id)))) return;
            // A filtered capture reserves capacity for matching owners; unknown emissions still have a small sample.
            if (string.IsNullOrEmpty(owner) && !s_traceSources.Contains(id))
            {
                if (s_traceUnknownSources >= 4) return;
                s_traceUnknownSources++;
            }
            if (!s_traceSources.Contains(id))
            { if (s_traceSources.Count >= 16) return; s_traceSources.Add(id); }
            int window = s_traceFrame < 3 ? s_traceFrame : s_traceFrame < 60 ? 3 : 4;
            string token = id + "|" + owner + "|" + stage + "|" + window;
            if (!s_traceRecords.Add(token)) return;
            s_traceLines++;
            if (state != null)
            {
                if (string.IsNullOrEmpty(owner)) owner = state.Vehicle;
                if (string.IsNullOrEmpty(category)) category = state.Category;
            }
            string position = "unavailable", listenerPosition = "unavailable", distance = "unavailable";
            if (source.gameObject != null)
            {
                var pos = source.gameObject.transform.position; position = pos.ToString();
                if (s_traceListener != null && s_traceListener.gameObject != null)
                {
                    var listener = s_traceListener.gameObject.transform.position;
                    listenerPosition = listener.ToString();
                    double x = pos.x - listener.x, y = pos.y - listener.y, z = pos.z - listener.z;
                    distance = Math.Sqrt(x * x + y * y + z * z).ToString("F2");
                }
            }
            string selected = category == "Tram" || category == "Car" || category == "Flight" || category == "Subway" || category == "Train" || category == "BulletTrain"
                ? VehicleSoundSystem.SelectedVehiclePack(owner, category, state?.AudioKey) : Mod.Settings?.EffectPack(category ?? "");
            string selection = VehicleSoundSystem.GetPlaybackSelectionDiagnostic(owner, category, state?.AudioKey);
            Mod.log.Info("[Playback trace] stage=" + stage + " frame=" + s_traceFrame + " source=" + id +
                " owner=" + owner + " " + VehicleSoundSystem.GetAssetIdentityDescription(owner) +
                " category=" + category + " category-source=" + (state?.CategorySource ?? "clip-default") + " selected=" + selected + " original=" + state?.AudioKey +
                " clip=" + (source.clip == null ? "<null>" : source.clip.name) + " enabled=" + source.enabled + " mute=" + source.mute +
                " playing=" + source.isPlaying + " loop=" + source.loop +
                " base=" + (state == null ? "untracked" : state.BaseVolume.ToString()) + " multiplier=" + Setting.GetVolumeMultiplier(category) +
                " applied=" + (state == null ? "untracked" : state.AppliedVolume.ToString()) + " actual=" + source.volume + " pitch=" + source.pitch +
                " position=" + position + " listenerPosition=" + listenerPosition + " listenerDistance=" + distance +
                " spatialBlend=" + source.spatialBlend + " rolloff=" + source.rolloffMode + " minDistance=" + source.minDistance +
                " maxDistance=" + source.maxDistance + " doppler=" + source.dopplerLevel + " spread=" + source.spread + " priority=" + source.priority +
                " mixer=" + (source.outputAudioMixerGroup == null ? "<null>" : source.outputAudioMixerGroup.name) + " " + selection + " " + details);
            TraceClipSignal(source, owner, category, state?.AudioKey);
        }

        private static void TraceClipSignal(AudioSource source, string owner, string category, string audioKey)
        {
            AudioClip clip = source.clip;
            if (clip == null || s_traceSignalClips.Contains(clip.GetInstanceID()) || s_traceSignalClips.Count >= 8) return;
            s_traceSignalClips.Add(clip.GetInstanceID());

            string file = "<game-or-unmapped>";
            if (!string.IsNullOrWhiteSpace(audioKey))
            {
                if (!string.IsNullOrWhiteSpace(owner)
                    && SoundTunerSystem.TryGetActiveMappingPath(VehicleSoundSystem.Key(owner, audioKey), out string ownerPath))
                    file = ownerPath;
                else if (SoundTunerSystem.TryGetActiveMappingPath(audioKey, out string commonPath))
                    file = commonPath;
            }

            if (clip.loadState != AudioDataLoadState.Loaded || clip.channels <= 0 || clip.samples < 128)
            {
                Mod.log.Info("[Audio clip signal] source=" + source.GetInstanceID() + " clip=" + clip.name + " file=" + file + " status=not-readable");
                return;
            }

            const int windows = 8, framesPerWindow = 128;
            var data = new float[framesPerWindow * clip.channels];
            double sumSquares = 0;
            float peak = 0;
            int sampleCount = 0;
            int lastOffset = Math.Max(0, clip.samples - framesPerWindow);
            for (int window = 0; window < windows; window++)
            {
                int offset = windows == 1 ? 0 : (int)((long)lastOffset * window / (windows - 1));
                if (!clip.GetData(data, offset))
                {
                    Mod.log.Info("[Audio clip signal] source=" + source.GetInstanceID() + " clip=" + clip.name + " file=" + file + " status=GetData-unavailable");
                    return;
                }
                foreach (float sample in data)
                {
                    float magnitude = Math.Abs(sample);
                    if (magnitude > peak) peak = magnitude;
                    sumSquares += sample * sample;
                    sampleCount++;
                }
            }
            double rms = Math.Sqrt(sumSquares / sampleCount);
            string rmsDbfs = rms <= 1e-8 ? "-inf" : (20.0 * Math.Log10(rms)).ToString("F1", CultureInfo.InvariantCulture);
            Mod.log.Info("[Audio clip signal] source=" + source.GetInstanceID() + " owner=" + (owner ?? "<unresolved>") + " category=" + (category ?? "<unresolved>") +
                " audioKey=" + (audioKey ?? "<unknown>") + " clip=" + clip.name + " file=" + file + " windows=" + windows + " framesPerWindow=" + framesPerWindow +
                " peak=" + peak.ToString("F5", CultureInfo.InvariantCulture) + " rmsDbfs=" + rmsDbfs);
        }
    }
}
