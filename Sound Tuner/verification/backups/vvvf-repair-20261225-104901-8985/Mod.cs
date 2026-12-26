using Colossal;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;
using System;
using System.IO;
using System.Reflection;

namespace Sound_Tuner
{
    public class Mod : IMod
    {
        private const string SettingsId = "SoundTuner";

        public static ILog log =
            LogManager.GetLogger($"{nameof(Sound_Tuner)}.{nameof(Mod)}")
                .SetShowsErrorsInUI(false);

        public static Setting Settings { get; private set; }

        internal static bool DiagnosticsEnabled => Settings?.EnableVvvfDiagnostics == true;
        internal static void DiagnosticInfo(string message) { if (DiagnosticsEnabled) log.Info(message); }
        internal static void DiagnosticWarning(string message) { if (DiagnosticsEnabled) log.Warn(message); }
        internal static void DiagnosticError(string message) { if (DiagnosticsEnabled) log.Error(message); }

        public static string ModInstallPath { get; private set; }

        public static string SoundpacksPath =>
            string.IsNullOrWhiteSpace(ModInstallPath)
                ? null
                : Path.Combine(ModInstallPath, "Soundpacks");

        // User-managed packs always live here, even when the executable is subscribed.
        public static string LocalSoundpacksPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData", "LocalLow", "Colossal Order", "Cities Skylines II",
            "Mods", "Sound Tuner", "Soundpacks");

        public static string SubscribedModsPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData", "LocalLow", "Colossal Order", "Cities Skylines II",
            ".cache", "Mods", "pdx_mods");

        internal static bool IsLoadingSettings;
        private static IDictionarySource s_localeSource;

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info(nameof(OnLoad));
            Assembly assembly = typeof(Mod).Assembly;
            log.Info("[Sound Tuner build] path=" + assembly.Location + " mvid=" + assembly.ManifestModule.ModuleVersionId);

            ModInstallPath = ResolveModInstallPath(this);
            if (!string.IsNullOrWhiteSpace(ModInstallPath))
            {
                log.Info($"Mod installation directory: '{ModInstallPath}'.");
            }
            else
            {
                DiagnosticError(
                    "Could not determine the mod installation directory. " +
                    "Custom audio files and Harmony assembly loading may not work.");
            }

            try
            {
                Directory.CreateDirectory(LocalSoundpacksPath);
                log.Info($"Local soundpacks directory: '{LocalSoundpacksPath}'.");
            }
            catch (Exception exception)
            {
                DiagnosticWarning(
                    $"Could not create local soundpacks directory '{LocalSoundpacksPath}': " +
                    exception.GetBaseException().Message);
            }

            Settings = new Setting(this);
            VehicleSoundSystem.RefreshAssetAudioOwnerReferences();
            VehicleSoundSystem.RefreshAssetAudioRules();
            RegisterLocaleSource();

            bool settingsLoaded = false;

            try
            {
                IsLoadingSettings = true;
                AssetDatabase.global.LoadSettings(
                    SettingsId,
                    Settings,
                    new Setting(this));

                settingsLoaded = true;

                log.Info("Saved Sound Tuner settings loaded.");
                if (DiagnosticsEnabled)
                    log.Info("[VVVF settings] beta=" + Settings.EnableVvvfBeta + " defaultPattern=" + Settings.DefaultVvvfPatternId +
                        " diagnostics=" + Settings.EnableVvvfDiagnostics);
            }
            catch (Exception exception)
            {
                DiagnosticError(
                    $"Could not load saved settings: " +
                    $"{exception.GetBaseException().Message}");
            }
            finally
            {
                IsLoadingSettings = false;
            }

            // Migrate old pitch settings only after successful loading.
            if (settingsLoaded)
            {
                Settings.MigratePitchSettings();
            }

            // Register settings in the Options UI.
            Settings.RegisterInOptionsUI();

            // One Harmony hook handles both volume multipliers and custom AudioClip swapping.
            SoundVolumeHarmonyPatches.Install();

            updateSystem.UpdateAt<VehicleSoundSystem>(SystemUpdatePhase.MainLoop);
            updateSystem.UpdateAt<SoundTunerSystem>(SystemUpdatePhase.MainLoop);

            try
            {
                Settings.RefreshSoundpacks(false);
                log.Info("Soundpack catalog loaded and saved selections restored.");
            }
            catch (Exception exception)
            {
                DiagnosticError(
                    $"Could not initialize Soundpacks: " +
                    $"{exception.GetBaseException().Message}");
            }

            log.Info("Sound Tuner initialization completed.");
        }

        private static string ResolveModInstallPath(Mod mod)
        {
            string assetDirectory = null;
            try
            {
                if (GameManager.instance != null
                    && GameManager.instance.modManager != null
                    && GameManager.instance.modManager.TryGetExecutableAsset(mod, out var asset))
                {
                    assetDirectory = ResolveInstallPath(asset.path);
                    string assetRoot = FindDirectoryContainingModAssets(assetDirectory);
                    if (!string.IsNullOrWhiteSpace(assetRoot))
                    {
                        log.Info($"Resolved mod root from executable asset: '{assetRoot}'.");
                        return assetRoot;
                    }

                    DiagnosticWarning(
                        $"Could not find a Soundpacks or Properties marker " +
                        $"above executable asset directory '{assetDirectory}'.");
                }
            }
            catch (Exception exception)
            {
                DiagnosticWarning(
                    $"Could not resolve executable asset path: " +
                    $"{exception.GetBaseException().Message}");
            }

            string assemblyDirectory = null;
            try
            {
                string assemblyPath = typeof(Mod).Assembly.Location;
                assemblyDirectory = ResolveInstallPath(assemblyPath);
                string assemblyRoot = FindDirectoryContainingModAssets(assemblyDirectory);
                if (!string.IsNullOrWhiteSpace(assemblyRoot))
                {
                    log.Info($"Resolved mod root from assembly location: '{assemblyRoot}'.");
                    return assemblyRoot;
                }
            }
            catch (Exception exception)
            {
                DiagnosticWarning(
                    $"Could not resolve assembly directory: " +
                    $"{exception.GetBaseException().Message}");
            }

            if (!string.IsNullOrWhiteSpace(assetDirectory))
                return assetDirectory;
            if (!string.IsNullOrWhiteSpace(assemblyDirectory))
                return assemblyDirectory;
            return null;
        }

        private static string FindDirectoryContainingModAssets(string startDirectory)
        {
            if (string.IsNullOrWhiteSpace(startDirectory))
                return null;

            try
            {
                DirectoryInfo current = new DirectoryInfo(Path.GetFullPath(startDirectory));
                while (current != null)
                {
                    if (Directory.Exists(Path.Combine(current.FullName, "Soundpacks"))
                        || Directory.Exists(Path.Combine(current.FullName, "Properties")))
                    {
                        return current.FullName;
                    }

                    current = current.Parent;
                }
            }
            catch (Exception exception)
            {
                DiagnosticWarning($"Could not search for the mod root directory: {exception.Message}");
            }

            return null;
        }

        private static string ResolveInstallPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;

            try
            {
                string fullPath = Path.GetFullPath(path.Trim());
                if (Directory.Exists(fullPath))
                    return fullPath;

                string directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
                    return Path.GetFullPath(directory);
            }
            catch (Exception exception)
            {
                DiagnosticWarning($"Could not normalize path '{path}': {exception.Message}");
            }

            return null;
        }

        private static void RegisterLocaleSource()
        {
            try
            {
                object localizationManager = GameManager.instance?.localizationManager;
                if (localizationManager == null)
                {
                    DiagnosticWarning(
                        "Localization manager is not ready; " +
                        "custom settings labels were not registered.");
                    return;
                }

                s_localeSource = new SettingLocaleSource(Settings);
                MethodInfo addSource = localizationManager.GetType().GetMethod(
                    "AddSource",
                    new[] { typeof(string), typeof(IDictionarySource) });

                if (addSource == null)
                {
                    throw new MissingMethodException(
                        localizationManager.GetType().FullName,
                        "AddSource(string, IDictionarySource)");
                }

                addSource.Invoke(localizationManager, new object[] { "en-US", s_localeSource });
                log.Info("Registered in-memory en-US settings localization.");
            }
            catch (Exception exception)
            {
                s_localeSource = null;
                DiagnosticError(
                    $"Could not register settings localization: " +
                    $"{exception.GetBaseException().Message}");
            }
        }

        private static void UnregisterLocaleSource()
        {
            if (s_localeSource == null)
                return;

            try
            {
                object localizationManager = GameManager.instance?.localizationManager;
                MethodInfo removeSource = localizationManager?.GetType().GetMethod(
                    "RemoveSource",
                    new[] { typeof(string), typeof(IDictionarySource) });
                removeSource?.Invoke(localizationManager, new object[] { "en-US", s_localeSource });
            }
            catch (Exception exception)
            {
                DiagnosticWarning(
                    $"Could not unregister settings localization: " +
                    $"{exception.GetBaseException().Message}");
            }
            finally
            {
                s_localeSource = null;
            }
        }

        public void OnDispose()
        {
            log.Info(nameof(OnDispose));

            SoundVolumeHarmonyPatches.Uninstall();
            UnregisterLocaleSource();

            Settings?.UnregisterInOptionsUI();
            Settings = null;
            ModInstallPath = null;

            log.Info("Sound Tuner disposed.");
        }
    }
}
