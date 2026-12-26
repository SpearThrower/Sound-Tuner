using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Game.Audio;
using Game.Effects;
using UnityEngine;

namespace Sound_Tuner
{
    /// <summary>
    /// Installs source-configuration hooks and a minimal owner-context transpiler.
    /// Per-source boundaries preserve game baselines and delegate audio changes to
    /// SoundPlaybackHarmonyPatches.
    /// </summary>
    internal static class SoundVolumeHarmonyPatches
    {
        private const string HarmonyId = "Sound_Tuner.Volume";
        private const int HarmonyPriorityFirstFallback = 800;

        private static object s_harmonyInstance;
        private static MethodInfo s_harmonyPatchMethod;
        private static bool s_installed;

        public static void Install()
        {
            if (s_installed)
                return;

            try
            {
                Type audioManagerType = FindType("Game.Audio.AudioManager");
                if (audioManagerType == null)
                {
                    Mod.DiagnosticWarning("[Sound Tuner] Could not find Game.Audio.AudioManager. Audio patch was not installed.");
                    return;
                }

                Assembly harmonyAssembly = LoadHarmonyAssembly();
                if (harmonyAssembly == null)
                {
                    Mod.log.Warn("[Sound Tuner] Harmony 2.4.3 could not be loaded. Check that 0Harmony.dll is beside Sound Tuner.dll. Audio patches were not installed.");
                    return;
                }

                Type harmonyType = harmonyAssembly.GetType("HarmonyLib.Harmony", false);
                Type harmonyMethodType = harmonyAssembly.GetType("HarmonyLib.HarmonyMethod", false);
                if (harmonyType == null || harmonyMethodType == null)
                {
                    Mod.DiagnosticError("[Sound Tuner] 0Harmony was loaded, but Harmony/HarmonyMethod could not be found.");
                    return;
                }

                s_harmonyInstance = Activator.CreateInstance(harmonyType, new object[] { HarmonyId });
                s_harmonyPatchMethod = FindHarmonyPatchMethod(harmonyType);
                if (s_harmonyInstance == null || s_harmonyPatchMethod == null)
                {
                    Mod.DiagnosticError("[Sound Tuner] Could not initialize the Harmony patch API through reflection.");
                    s_harmonyInstance = null;
                    s_harmonyPatchMethod = null;
                    return;
                }

                MethodInfo contextTranspiler = CreateContextTranspiler(harmonyAssembly);
                MethodInfo sourcePrefix = typeof(SoundVolumeHarmonyPatches).GetMethod(nameof(BeforeSetAudioSourceData), BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo sourcePostfix = typeof(SoundVolumeHarmonyPatches).GetMethod(nameof(AudioManagerPostfix), BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo updatePrefix = typeof(SoundVolumeHarmonyPatches).GetMethod(nameof(BeforeUpdateAudioSource), BindingFlags.Static | BindingFlags.NonPublic);

                MethodInfo velocityPrefix = typeof(SoundVolumeHarmonyPatches).GetMethod(nameof(BeforeVelocityUpdate), BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo velocityPostfix = typeof(SoundVolumeHarmonyPatches).GetMethod(nameof(AfterVelocityUpdate), BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo framePrefix = typeof(SoundVolumeHarmonyPatches).GetMethod(nameof(BeginFrameContext), BindingFlags.Static | BindingFlags.NonPublic);
                MethodInfo frameFinalizer = typeof(SoundVolumeHarmonyPatches).GetMethod(nameof(EndFrameContext), BindingFlags.Static | BindingFlags.NonPublic);
                int patchedCount = 0;
                bool contextPatched = false;
                bool sourcePatched = false;
                bool updatePatched = false;
                bool velocityPatched = false;

                foreach (MethodInfo method in audioManagerType.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    ParameterInfo[] parameters = method.GetParameters();
                    bool isFrameContext = method.Name == "OnUpdate" && method.DeclaringType == audioManagerType && parameters.Length == 0;
                    bool isSourceConfiguration = method.Name == "SetAudioSourceData" && parameters.Length == 3
                        && parameters[0].ParameterType == typeof(AudioSource)
                        && parameters[1].ParameterType.FullName == "Game.Prefabs.Effects.SFX"
                        && parameters[2].ParameterType == typeof(float);
                    bool isVehicleUpdate = method.Name == "UpdateAudioSource" && parameters.Length == 8
                        && method.ReturnType == typeof(bool) && parameters[0].ParameterType == typeof(AudioSource)
                        && parameters[1].ParameterType == typeof(Game.Prefabs.Effects.SFX)
                        && parameters[7].ParameterType.FullName == "Game.Effects.SourceInfo";
                    bool isVelocityUpdate = method.Name == "UpdateAudioSourceByVelocity" && parameters.Length == 4
                        && parameters[0].ParameterType == typeof(AudioSource) && parameters[1].ParameterType == typeof(float);
                    if (!isFrameContext && !isSourceConfiguration && !isVehicleUpdate && !isVelocityUpdate) continue;

                    object prefix = isSourceConfiguration
                        ? CreateHarmonyMethod(harmonyMethodType, sourcePrefix, harmonyAssembly)
                        : isVehicleUpdate ? CreateHarmonyMethod(harmonyMethodType, updatePrefix, harmonyAssembly)
                        : isVelocityUpdate ? CreateHarmonyMethod(harmonyMethodType, velocityPrefix, harmonyAssembly)
                        : isFrameContext ? CreateHarmonyMethod(harmonyMethodType, framePrefix, harmonyAssembly) : null;
                    object postfix = isSourceConfiguration
                        ? CreateHarmonyMethod(harmonyMethodType, sourcePostfix, harmonyAssembly)
                        : isVehicleUpdate ? CreateHarmonyMethod(harmonyMethodType, typeof(VehicleSoundSystem).GetMethod(nameof(VehicleSoundSystem.Identify)), harmonyAssembly)
                        : isVelocityUpdate ? CreateHarmonyMethod(harmonyMethodType, velocityPostfix, harmonyAssembly) : null;
                    object transpiler = isFrameContext
                        ? CreateHarmonyMethod(harmonyMethodType, contextTranspiler, harmonyAssembly)
                        : null;

                    object finalizer = isFrameContext ? CreateHarmonyMethod(harmonyMethodType, frameFinalizer, harmonyAssembly) : null;
                    s_harmonyPatchMethod.Invoke(s_harmonyInstance, new object[] { method, prefix, postfix, transpiler, finalizer });
                    patchedCount++;
                    if (isFrameContext) contextPatched = true;
                    if (isSourceConfiguration) sourcePatched = true;
                    if (isVehicleUpdate) updatePatched = true;
                    if (isVelocityUpdate) velocityPatched = true;
                }
                if (!contextPatched) throw new MissingMethodException(audioManagerType.FullName, "OnUpdate owner-context layout");
                if (!sourcePatched) throw new MissingMethodException(audioManagerType.FullName, "SetAudioSourceData(AudioSource, SFX, Single)");
                if (!updatePatched) throw new MissingMethodException(audioManagerType.FullName, "UpdateAudioSource(AudioSource, ..., SourceInfo)");
                if (!velocityPatched) throw new MissingMethodException(audioManagerType.FullName, "UpdateAudioSourceByVelocity");

                s_installed = patchedCount > 0;
                if (s_installed)
                {
                    Mod.log.Info(string.Format(
                        "[Sound Tuner] Audio hooks installed on {0} methods: source configuration, per-source update, velocity pitch, and OnUpdate context transpiler. SyncAudioSources and global frame scans are not hooked.",
                        patchedCount));
                }
                else
                {
                    Mod.DiagnosticWarning("[Sound Tuner] No matching AudioManager methods were found. Custom playback and volume hooks are inactive.");
                    Uninstall();
                }
            }
            catch (Exception exception)
            {
                Mod.log.Warn(string.Format(
                    "[Sound Tuner] Audio patch installation failed: {0}",
                    Unwrap(exception)));
                Uninstall();
            }
        }

        /// <summary>
        /// Removes only this mod's Harmony patches and restores tracked base volumes.
        /// </summary>
        public static void Uninstall()
        {
            try
            {
                if (s_harmonyInstance != null)
                    InvokeHarmonyUnpatch(s_harmonyInstance);
            }
            catch (Exception exception)
            {
                Mod.DiagnosticWarning(string.Format(
                    "[Sound Tuner] Could not completely remove Harmony patches: {0}",
                    Unwrap(exception).Message));
            }
            finally
            {
                SoundPlaybackHarmonyPatches.StopPlaybackTrace();
                SoundTunerSystem.StopArrivalSources();
                SoundPlaybackHarmonyPatches.RestoreAllOriginalClips();
                VehicleSoundSystem.ClearPlaybackBindings();
                VvvfAudioSynth.ResetSessionState();
                s_harmonyInstance = null;
                s_harmonyPatchMethod = null;
                s_installed = false;
            }
        }

        private static void InvokeHarmonyUnpatch(object harmonyInstance)
        {
            Type harmonyType = harmonyInstance.GetType();
            MethodInfo unpatchSelf = harmonyType.GetMethod(
                "UnpatchSelf",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                Type.EmptyTypes,
                null);

            if (unpatchSelf != null)
            {
                unpatchSelf.Invoke(harmonyInstance, null);
                return;
            }

            // Compatibility fallback for Harmony builds exposing UnpatchAll(string).
            MethodInfo[] methods = harmonyType.GetMethods(BindingFlags.Instance | BindingFlags.Public);
            foreach (MethodInfo method in methods)
            {
                if (method.Name != "UnpatchAll")
                    continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length == 1 && parameters[0].ParameterType == typeof(string))
                {
                    method.Invoke(harmonyInstance, new object[] { HarmonyId });
                    return;
                }
            }

            throw new MissingMethodException(harmonyType.FullName, "UnpatchSelf/UnpatchAll");
        }

        private static readonly Version RequiredHarmonyVersion = new Version(2, 4, 3, 0);

        private static bool IsRequiredHarmony(Assembly assembly)
        {
            AssemblyName name = assembly.GetName();
            return string.Equals(name.Name, "0Harmony", StringComparison.OrdinalIgnoreCase)
                && name.Version == RequiredHarmonyVersion;
        }

        private static Assembly LoadHarmonyAssembly()
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { if (IsRequiredHarmony(assembly)) return assembly; }
                catch { /* Ignore dynamic assemblies without a normal identity. */ }
            }

            // Load the copy shipped beside the mod before relying on the loader's search path.
            string directory = null;
            try { directory = Path.GetDirectoryName(typeof(SoundVolumeHarmonyPatches).Assembly.Location); }
            catch { }
            foreach (string folder in new[] { directory, Mod.ModInstallPath })
            {
                if (string.IsNullOrWhiteSpace(folder)) continue;
                string path = Path.Combine(folder, "0Harmony.dll");
                if (!File.Exists(path)) continue;
                try
                {
                    AssemblyName name = AssemblyName.GetAssemblyName(path);
                    if (!string.Equals(name.Name, "0Harmony", StringComparison.OrdinalIgnoreCase)
                        || name.Version != RequiredHarmonyVersion) continue;
                    Assembly assembly = Assembly.LoadFrom(path);
                    if (IsRequiredHarmony(assembly)) return assembly;
                }
                catch (Exception ex) { Mod.log.Warn("[Sound Tuner] Harmony load failed: " + ex.Message); }
            }

            try
            {
                Assembly assembly = Assembly.Load(new AssemblyName("0Harmony, Version=2.4.3.0, Culture=neutral, PublicKeyToken=null"));
                if (IsRequiredHarmony(assembly)) return assembly;
            }
            catch { /* The loader may not have a compatible Harmony. */ }
            return null;
        }

        internal static MethodInfo CreateContextTranspiler(Assembly harmony)
        {
            Type instructionType = harmony.GetType("HarmonyLib.CodeInstruction", true);
            MethodInfo implementation = typeof(SoundVolumeHarmonyPatches)
                .GetMethod(nameof(BindEffectContext), BindingFlags.Public | BindingFlags.Static)
                .MakeGenericMethod(instructionType);
            string directory = null;
            try { directory = Path.GetDirectoryName(typeof(SoundVolumeHarmonyPatches).Assembly.Location); }
            catch { }
            string path = string.IsNullOrWhiteSpace(directory) ? null : Path.Combine(directory, "SoundTuner.HarmonyBridge.dll");
            if (path == null || !File.Exists(path))
                path = string.IsNullOrWhiteSpace(Mod.ModInstallPath) ? null : Path.Combine(Mod.ModInstallPath, "SoundTuner.HarmonyBridge.dll");
            if (path == null || !File.Exists(path))
                throw new FileNotFoundException("Sound Tuner's Harmony bridge is missing.", path);
            Assembly bridge = Assembly.LoadFrom(path);
            Type bridgeType = bridge.GetType("SoundTunerBridge.HarmonyBridge", true);
            MethodInfo configure = bridgeType.GetMethod("Configure", BindingFlags.Public | BindingFlags.Static);
            if (configure == null) throw new MissingMethodException(bridgeType.FullName, "Configure");
            return (MethodInfo)configure.Invoke(null, new object[] { implementation, harmony });
        }

        private static MethodInfo FindHarmonyPatchMethod(Type harmonyType)
        {
            MethodInfo[] methods = harmonyType.GetMethods(BindingFlags.Instance | BindingFlags.Public);
            foreach (MethodInfo method in methods)
            {
                if (method.Name != "Patch")
                    continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length == 5 && parameters[0].ParameterType == typeof(MethodBase))
                    return method;
            }

            return null;
        }

        private static object CreateHarmonyMethod(
            Type harmonyMethodType,
            MethodInfo patchMethod,
            Assembly harmonyAssembly)
        {
            object harmonyMethod = null;
            ConstructorInfo constructor = harmonyMethodType.GetConstructor(new[] { typeof(MethodInfo) });
            if (constructor != null)
            {
                harmonyMethod = constructor.Invoke(new object[] { patchMethod });
            }
            else
            {
                harmonyMethod = Activator.CreateInstance(harmonyMethodType);
                FieldInfo methodField = harmonyMethodType.GetField(
                    "method", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (methodField != null)
                    methodField.SetValue(harmonyMethod, patchMethod);
            }

            if (harmonyMethod == null)
                return null;

            bool runFirst = patchMethod.Name == nameof(BeforeSetAudioSourceData)
                || patchMethod.Name == nameof(BeforeUpdateAudioSource) || patchMethod.Name == nameof(BeforeVelocityUpdate);
            bool runLast = patchMethod.Name == nameof(AfterVelocityUpdate) || patchMethod.Name == nameof(AudioManagerPostfix)
                || patchMethod.Name == nameof(VehicleSoundSystem.Identify);
            int priority = runFirst ? HarmonyPriorityFirstFallback : runLast ? -800 : 0;
            Type priorityType = harmonyAssembly.GetType("HarmonyLib.Priority", false);
            if (priorityType != null && (runFirst || runLast))
            {
                FieldInfo priorityValue = priorityType.GetField(runFirst ? "First" : "Last", BindingFlags.Static | BindingFlags.Public);
                if (priorityValue != null && priorityValue.FieldType == typeof(int))
                    priority = (int)priorityValue.GetValue(null);
            }

            FieldInfo priorityField = harmonyMethodType.GetField(
                "priority", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (priorityField != null && priorityField.FieldType == typeof(int))
            {
                priorityField.SetValue(harmonyMethod, priority);
            }
            else
            {
                PropertyInfo priorityProperty = harmonyMethodType.GetProperty(
                    "priority", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (priorityProperty != null && priorityProperty.CanWrite
                    && priorityProperty.PropertyType == typeof(int))
                {
                    priorityProperty.SetValue(harmonyMethod, priority, null);
                }
            }

            return harmonyMethod;
        }

        private static Type FindType(string fullName)
        {
            Type type = Type.GetType(fullName, false);
            if (type != null)
                return type;

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    type = assembly.GetType(fullName, false);
                    if (type != null)
                        return type;
                }
                catch
                {
                    // Continue searching loaded assemblies.
                }
            }

            return null;
        }

        private static Exception Unwrap(Exception exception)
        {
            TargetInvocationException invocationException = exception as TargetInvocationException;
            if (invocationException != null && invocationException.InnerException != null)
                return invocationException.InnerException;
            return exception;
        }

        public static void RefreshAll()
        {
            SoundTunerSystem.RequestSettingsRefresh();
        }

        private static object ReadPatchMember(object value, string name)
        {
            if (value == null) return null;
            Type type = value.GetType();
            return type.GetField(name)?.GetValue(value) ?? type.GetProperty(name)?.GetValue(value, null);
        }

        internal static void ReportAudioPatchOwners()
        {
            if (!Mod.DiagnosticsEnabled) return;
            Assembly harmony = s_harmonyInstance?.GetType().Assembly;
            if (harmony == null) return;
            Mod.log.Info("[Audio patch assembly] " + harmony.FullName + " path=" + harmony.Location);
            MethodInfo getInfo = harmony.GetType("HarmonyLib.Harmony", true).GetMethod("GetPatchInfo", new[] { typeof(MethodBase) });
            if (getInfo == null) return;
            foreach (MethodInfo method in typeof(AudioManager).GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (method.Name != "OnUpdate" && method.Name != "SyncAudioSources" && method.Name != "SetAudioSourceData" && method.Name != "UpdateAudioSource" && method.Name != "UpdateAudioSourceByVelocity") continue;
                object info = getInfo.Invoke(null, new object[] { method });
                foreach (string kind in new[] { "Prefixes", "Postfixes", "Transpilers", "Finalizers" })
                {
                    if (!(ReadPatchMember(info, kind) is IEnumerable patches)) continue;
                    foreach (object patch in patches)
                        Mod.log.Info("[Audio patch owner] method=" + method + " owner=" + ReadPatchMember(patch, "owner")
                            + " priority=" + ReadPatchMember(patch, "priority") + " patch=" + ReadPatchMember(patch, "PatchMethod"));
                }
            }
        }

        private struct EffectContext
        {
            public AudioManager Manager;
            public SourceInfo Source;
        }

        [ThreadStatic] private static List<EffectContext> s_contexts;

        private static void BeginFrameContext(out int __state) => __state = s_contexts?.Count ?? 0;

        private static void EndFrameContext(int __state)
        {
            if (s_contexts == null) return;
            if (s_contexts.Count > __state) s_contexts.RemoveRange(__state, s_contexts.Count - __state);
        }

        private static void BeforeSetAudioSourceData(AudioSource __0)
        {
            SoundPlaybackHarmonyPatches.BeforeSourceConfiguration(__0);
            // 풀링 AudioSource 재구성 전에 이전 소유자 캐시를 비워 stale 키 전파를 막는다.
            VehicleSoundSystem.InvalidatePlaybackBinding(__0);
        }

        private static void BeforeUpdateAudioSource(AudioSource __0)
        {
            SoundPlaybackHarmonyPatches.BeforeSourceUpdate(__0);
        }

        private static void BeforeVelocityUpdate(AudioSource __0, float __1, out float __state)
        {
            // Game.dll normalizes the argument in place. Preserve the incoming speed in m/s.
            __state = __1;
            SoundPlaybackHarmonyPatches.BeforeSourceUpdate(__0);
        }

        private static void AfterVelocityUpdate(AudioSource __0, float __state)
        {
            if (__0 == null) return;
            bool trace = SoundPlaybackHarmonyPatches.PlaybackTraceActive;
            float vanillaPitch = trace ? __0.pitch : 0f;
            bool speedRefreshed = VehicleSoundSystem.RefreshSpeedForBoundSource(__0, __state);
            bool pitchRefreshed = SoundPlaybackHarmonyPatches.RefreshBoundSource(__0);
            if (trace)
                VehicleSoundSystem.TraceVelocityUpdate(__0, __state, vanillaPitch, __0.pitch, speedRefreshed, pitchRefreshed);
        }

        public static void CaptureEffectContext(AudioManager manager, SourceInfo source)
        {
            if (s_contexts == null) s_contexts = new List<EffectContext>();
            s_contexts.Add(new EffectContext { Manager = manager, Source = source });
        }

        public static void ClearEffectContext()
        {
            if (s_contexts != null && s_contexts.Count != 0) s_contexts.RemoveAt(s_contexts.Count - 1);
        }

        // OnUpdate's finalizer restores the context depth even if configuration throws.
        public static IEnumerable<T> BindEffectContext<T>(IEnumerable<T> instructions, MethodBase __originalMethod)
        {
            var locals = __originalMethod.GetMethodBody().LocalVariables.Where(v => v.LocalType == typeof(SourceInfo)).ToArray();
            var code = instructions.ToList();
            var operand = typeof(T).GetField("operand");
            T Make(OpCode opcode, object value = null) => (T)Activator.CreateInstance(typeof(T), new object[] { opcode, value });
            void Move(string field, T from, T to)
            {
                var source = (IList)typeof(T).GetField(field).GetValue(from);
                var destination = (IList)typeof(T).GetField(field).GetValue(to);
                foreach (var value in source) destination.Add(value);
                source.Clear();
            }
            int count = code.Count(i => operand.GetValue(i) is MethodInfo m && m.Name == "SetAudioSourceData" && m.DeclaringType == typeof(AudioManager));
            if (locals.Length != 1 || count != 2) throw new InvalidOperationException("AudioManager layout changed; refusing unsafe effect-owner hook.");
            foreach (var instruction in code)
            {
                bool configure = operand.GetValue(instruction) is MethodInfo m && m.Name == "SetAudioSourceData" && m.DeclaringType == typeof(AudioManager);
                if (configure)
                {
                    var first = Make(OpCodes.Ldarg_0);
                    Move("labels", instruction, first);
                    Move("blocks", instruction, first);
                    yield return first;
                    yield return Make(OpCodes.Ldloc, (short)locals[0].LocalIndex);
                    yield return Make(OpCodes.Call, typeof(SoundVolumeHarmonyPatches).GetMethod(nameof(CaptureEffectContext)));
                }
                yield return instruction;
                if (configure) yield return Make(OpCodes.Call, typeof(SoundVolumeHarmonyPatches).GetMethod(nameof(ClearEffectContext)));
            }
        }

        private static void AudioManagerPostfix(AudioSource __0, Game.Prefabs.Effects.SFX __1)
        {
            bool ownerBound = false;
            if (__0 != null && __1 != null && s_contexts != null && s_contexts.Count != 0)
            {
                EffectContext context = s_contexts[s_contexts.Count - 1];
                ownerBound = VehicleSoundSystem.BindSource(context.Manager, __0, __1, context.Source);
            }
            if (!ownerBound)
            {
                VehicleSoundSystem.InvalidatePlaybackBinding(__0);
                VvvfAudioSynth.UnbindSource(__0);
                SoundPlaybackHarmonyPatches.OnSourceConfigured(__0);
            }
        }
    }
}