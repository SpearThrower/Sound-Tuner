using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;
using Game.UI;
using Game.UI.Localization;
using Game.UI.Widgets;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Sound_Tuner
{
    [FileLocation("SoundTuner")]
    [SettingsUITabOrder(MainTab, TrainTab, BulletTrainTab, TramTab, SubwayTab, CarTab, FlightTab, EffectsTab, AssetAudioTab)]
    [SettingsUIGroupOrder(ToolbarGroup, SoundpackGroup, TrainGroup, BulletTrainGroup, TramGroup, SubwayGroup, CarGroup, FlightGroup, EffectsGroup, AssetAudioGroup)]
    [SettingsUIShowGroupName(SoundpackGroup, TrainGroup, BulletTrainGroup, TramGroup, SubwayGroup, CarGroup, FlightGroup, EffectsGroup, AssetAudioGroup)]
    public class Setting : ModSetting
    {

        public const string MainTab = "SoundTuner";
        public const string TrainTab = "TrainTab";
        public const string BulletTrainTab = "BulletTrainTab";
        public const string SubwayTab = "SubwayTab";
        public const string TramTab = "TramTab";
        public const string CarTab = "CarTab";
        public const string FlightTab = "FlightTab";
        public const string EffectsTab = "EffectsTab";
        public const string AssetAudioTab = "AssetAudioTab";
        public const string ToolbarGroup = "SoundpackToolbar";
        public const string SoundpackGroup = "Soundpack";
        public const string TrainGroup = "Train";
        public const string BulletTrainGroup = "BulletTrain";
        public const string SubwayGroup = "Subway";
        public const string TramGroup = "Tram";
        public const string CarGroup = "Car";
        public const string FlightGroup = "Flight";
        public const string AssetAudioGroup = "AssetAudio";
        public const string DefaultPackId = "__DEFAULT_GAME_SOUNDS__";

        public const string FollowDefaultVvvfPattern = "__FOLLOW_DEFAULT_VVVF__";

        private string m_TramVvvfPattern;
        [SettingsUISection(TramTab, TramGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideVvvfPatternSelectors))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCategoryVvvfPatternItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetVvvfPatternListVersion))]
        public string TramVvvfPattern
        {
            get => m_TramVvvfPattern ?? FollowDefaultVvvfPattern;
            set => SetCategoryVvvfPattern(ref m_TramVvvfPattern, value);
        }

        private string m_SubwayVvvfPattern;
        [SettingsUISection(SubwayTab, SubwayGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideVvvfPatternSelectors))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCategoryVvvfPatternItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetVvvfPatternListVersion))]
        public string SubwayVvvfPattern
        {
            get => m_SubwayVvvfPattern ?? FollowDefaultVvvfPattern;
            set => SetCategoryVvvfPattern(ref m_SubwayVvvfPattern, value);
        }

        private string m_TrainVvvfPattern;
        [SettingsUISection(TrainTab, TrainGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideVvvfPatternSelectors))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCategoryVvvfPatternItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetVvvfPatternListVersion))]
        public string TrainVvvfPattern
        {
            get => m_TrainVvvfPattern ?? FollowDefaultVvvfPattern;
            set => SetCategoryVvvfPattern(ref m_TrainVvvfPattern, value);
        }

        private string m_BulletTrainVvvfPattern;
        [SettingsUISection(BulletTrainTab, BulletTrainGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideVvvfPatternSelectors))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCategoryVvvfPatternItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetVvvfPatternListVersion))]
        public string BulletTrainVvvfPattern
        {
            get => m_BulletTrainVvvfPattern ?? FollowDefaultVvvfPattern;
            set => SetCategoryVvvfPattern(ref m_BulletTrainVvvfPattern, value);
        }

        public bool HideVvvfPatternSelectors() => !EnableVvvfBeta;

        internal string GetCategoryVvvfPatternId(string category)
        {
            string selected = string.Equals(category, "Tram", StringComparison.OrdinalIgnoreCase) ? m_TramVvvfPattern
                : string.Equals(category, "Subway", StringComparison.OrdinalIgnoreCase) ? m_SubwayVvvfPattern
                : string.Equals(category, "Train", StringComparison.OrdinalIgnoreCase) ? m_TrainVvvfPattern
                : string.Equals(category, "BulletTrain", StringComparison.OrdinalIgnoreCase) ? m_BulletTrainVvvfPattern : null;
            return string.IsNullOrWhiteSpace(selected) ? DefaultVvvfPatternId : VvvfPatternCatalog.NormalizeId(selected);
        }

        private void SetCategoryVvvfPattern(ref string field, string value)
        {
            string next = string.IsNullOrWhiteSpace(value) || value == FollowDefaultVvvfPattern
                ? null : VvvfPatternCatalog.NormalizeId(value);
            if (string.Equals(field, next, StringComparison.OrdinalIgnoreCase)) return;
            field = next;
            if (!Mod.IsLoadingSettings && ReferenceEquals(Mod.Settings, this)) VvvfAudioSynth.RefreshBindings();
        }

        private bool m_enableVvvfBeta;
        [SettingsUISection(MainTab, SoundpackGroup)]
        public bool EnableVvvfBeta
        {
            get => m_enableVvvfBeta;
            set
            {
                if (m_enableVvvfBeta == value) return;
                m_enableVvvfBeta = value;
                if (!Mod.IsLoadingSettings) VvvfAudioSynth.RefreshBindings();
                if (!Mod.IsLoadingSettings && Mod.DiagnosticsEnabled)
                    Mod.log.Info("[VVVF settings] beta=" + value + " defaultPattern=" + DefaultVvvfPatternId);
            }
        }

        private string m_defaultVvvfPatternId = "hyundai-rotem-igbt";
        [SettingsUISection(MainTab, SoundpackGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetVvvfPatternItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetVvvfPatternListVersion))]
        public string DefaultVvvfPatternId
        {
            get => VvvfPatternCatalog.NormalizeId(m_defaultVvvfPatternId);
            set
            {
                string next = VvvfPatternCatalog.NormalizeId(value);
                if (string.Equals(m_defaultVvvfPatternId, next, StringComparison.OrdinalIgnoreCase)) return;
                m_defaultVvvfPatternId = next;
                if (!Mod.IsLoadingSettings) VvvfAudioSynth.RefreshBindings();
                if (!Mod.IsLoadingSettings && Mod.DiagnosticsEnabled)
                    Mod.log.Info("[VVVF settings] beta=" + EnableVvvfBeta + " defaultPattern=" + next);
            }
        }

        private bool m_enableVvvfDiagnostics;
        [SettingsUISection(MainTab, SoundpackGroup)]
        public bool EnableVvvfDiagnostics
        {
            get => m_enableVvvfDiagnostics;
            set
            {
                m_enableVvvfDiagnostics = value;
                if (!value) SoundPlaybackHarmonyPatches.StopPlaybackTrace();
            }
        }

        private const int CurrentPitchSettingsVersion = 2;

        // Pitch: 0 = original, +1 = C to E (4 semitones).
        private float m_subwayPitchMin = 0f;
        private float m_subwayPitchMax = 0f;
        private float m_subwayVolume = 100f;
        private bool m_enableSubway = true;

        private float m_tramPitchMin = 0f;
        private float m_tramPitchMax = 0f;
        private float m_tramVolume = 100f;
        private bool m_enableTram = true;

        private float m_trainPitchMin = 0f;
        private float m_trainPitchMax = 0f;
        private float m_trainVolume = 100f;
        private bool m_enableTrain = true;

        private float m_bulletTrainPitchMin = 0f;
        private float m_bulletTrainPitchMax = 0f;
        private float m_bulletTrainVolume = 100f;
        private bool m_enableBulletTrain = true;

        private float m_carPitchMin = 0f;
        private float m_carPitchMax = 0f;
        private float m_carVolume = 100f;
        private bool m_enableCar = true;

        private float m_bulletTrainPitch, m_trainPitch, m_tramPitch, m_subwayPitch, m_carPitch, m_flightPitch;

        // Hidden serialized marker for one-time migration.
        [SettingsUIHidden]
        public int PitchSettingsVersion { get; set; }

        public Setting(IMod mod) : base(mod)
        {
            SetDefaults();

            // Detect old settings files that do not contain a pitch version.
            PitchSettingsVersion = 0;
        }

        [SettingsUISection(BulletTrainTab, BulletTrainGroup)]
        public bool EnableBulletTrain
        {
            get => m_enableBulletTrain;
            set
            {
                if(m_enableBulletTrain==value) return;
                m_enableBulletTrain=value;
                SoundTunerSystem.RequestSettingsRefresh();
            }
        }

        [SettingsUISection(BulletTrainTab, BulletTrainGroup)]
        [SettingsUISlider(min = -5f, max = 5f, step = 0.1f, unit = Unit.kFloatTwoFractions)]
        public float BulletTrainPitch
        {
            get => m_bulletTrainPitch;
            set
            {
                m_bulletTrainPitch = NormalizePitchOffset(value);
                m_bulletTrainPitchMin = m_bulletTrainPitchMax = m_bulletTrainPitch;
                SoundTunerSystem.RequestSettingsRefresh();
            }
        }

        // Hidden properties read older settings files for migration.
        [SettingsUIHidden]
        public float BulletTrainPitchMin { get => m_bulletTrainPitchMin; set => m_bulletTrainPitchMin = NormalizePitchOffset(value); }
        [SettingsUIHidden]
        public float BulletTrainPitchMax { get => m_bulletTrainPitchMax; set => m_bulletTrainPitchMax = NormalizePitchOffset(value); }
        [SettingsUISection(BulletTrainTab, BulletTrainGroup)]
        [SettingsUISlider(min = 0f, max = 200f, step = 5f, unit = "integer")]
        public float BulletTrainVolume
        {
            get => m_bulletTrainVolume;
            set { m_bulletTrainVolume = ClampValue(value, 0f, 200f); SoundTunerSystem.RequestVolumeRefresh(); }
        }

        private string m_selectedBulletTrainSoundpack = DefaultPackId;

        [SettingsUISection(BulletTrainTab, BulletTrainGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetBulletTrainSoundpackItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        public string SelectedBulletTrainSoundpack
        {
            get => m_selectedBulletTrainSoundpack;
            set
            {
                if (string.Equals(m_selectedBulletTrainSoundpack, value, StringComparison.Ordinal)) return;
                m_selectedBulletTrainSoundpack = value;
                if (!Mod.IsLoadingSettings) SetSubcategoryPacks("BulletTrain", value);
                if (ReferenceEquals(Mod.Settings, this)) SoundTunerSystem.RequestSelectionUpdate();
            }
        }

        [SettingsUISection(BulletTrainTab, BulletTrainGroup)]
        [SettingsUIButton]
        public bool ApplyBulletTrainSoundpack
        {
            get => false;
            set { if (value) ApplySelectedSoundpack("BulletTrain", SelectedBulletTrainSoundpack); }
        }

        // ==================================================
        // TRAIN
        // ==================================================

        [SettingsUISection(TrainTab, TrainGroup)]
        public bool EnableTrain
        {
            get => m_enableTrain;
            set { m_enableTrain = value; SoundTunerSystem.RequestSettingsRefresh(); }
        }

        [SettingsUISection(TrainTab, TrainGroup)]
        [SettingsUISlider(min = -5f, max = 5f, step = 0.1f, unit = Unit.kFloatTwoFractions)]
        public float TrainPitch
        {
            get => m_trainPitch;
            set
            {
                m_trainPitch = NormalizePitchOffset(value);
                m_trainPitchMin = m_trainPitchMax = m_trainPitch;
                SoundTunerSystem.RequestSettingsRefresh();
            }
        }

        // Hidden properties read older settings files for migration.
        [SettingsUIHidden]
        public float TrainPitchMin { get => m_trainPitchMin; set => m_trainPitchMin = NormalizePitchOffset(value); }
        [SettingsUIHidden]
        public float TrainPitchMax { get => m_trainPitchMax; set => m_trainPitchMax = NormalizePitchOffset(value); }
        [SettingsUISection(TrainTab, TrainGroup)]
        [SettingsUISlider(min = 0f, max = 200f, step = 5f, unit = "integer")]
        public float TrainVolume
        {
            get => m_trainVolume;
            set { m_trainVolume = ClampValue(value, 0f, 200f); SoundTunerSystem.RequestVolumeRefresh(); }
        }

        private string m_selectedTrainSoundpack = DefaultPackId;

        [SettingsUISection(TrainTab, TrainGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetTrainSoundpackItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        public string SelectedTrainSoundpack
        {
            get => m_selectedTrainSoundpack;
            set
            {
                if (string.Equals(m_selectedTrainSoundpack, value, StringComparison.Ordinal)) return;
                m_selectedTrainSoundpack = value;
                if (!Mod.IsLoadingSettings) SetSubcategoryPacks("Train", value);
                if (ReferenceEquals(Mod.Settings, this)) SoundTunerSystem.RequestSelectionUpdate();
            }
        }

        [SettingsUISection(TrainTab, TrainGroup)]
        [SettingsUIButton]
        public bool ApplyTrainSoundpack
        {
            get => false;
            set { if (value) ApplySelectedSoundpack("Train", SelectedTrainSoundpack); }
        }

        // ==================================================
        // TRAM
        // ==================================================

        [SettingsUISection(TramTab, TramGroup)]
        public bool EnableTram
        {
            get => m_enableTram;
            set { m_enableTram = value; SoundTunerSystem.RequestSettingsRefresh(); }
        }

        [SettingsUISection(TramTab, TramGroup)]
        [SettingsUISlider(min = -5f, max = 5f, step = 0.1f, unit = Unit.kFloatTwoFractions)]
        public float TramPitch
        {
            get => m_tramPitch;
            set
            {
                m_tramPitch = NormalizePitchOffset(value);
                m_tramPitchMin = m_tramPitchMax = m_tramPitch;
                SoundTunerSystem.RequestSettingsRefresh();
            }
        }

        // Hidden properties read older settings files for migration.
        [SettingsUIHidden]
        public float TramPitchMin { get => m_tramPitchMin; set => m_tramPitchMin = NormalizePitchOffset(value); }
        [SettingsUIHidden]
        public float TramPitchMax { get => m_tramPitchMax; set => m_tramPitchMax = NormalizePitchOffset(value); }
        [SettingsUISection(TramTab, TramGroup)]
        [SettingsUISlider(min = 0f, max = 200f, step = 5f, unit = "integer")]
        public float TramVolume
        {
            get => m_tramVolume;
            set { m_tramVolume = ClampValue(value, 0f, 200f); SoundTunerSystem.RequestVolumeRefresh(); }
        }

        private string m_selectedTramSoundpack = DefaultPackId;

        [SettingsUISection(TramTab, TramGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetTramSoundpackItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        public string SelectedTramSoundpack
        {
            get => m_selectedTramSoundpack;
            set
            {
                if (string.Equals(m_selectedTramSoundpack, value, StringComparison.Ordinal)) return;
                m_selectedTramSoundpack = value;
                if (!Mod.IsLoadingSettings) SetSubcategoryPacks("Tram", value);
                if (ReferenceEquals(Mod.Settings, this)) SoundTunerSystem.RequestSelectionUpdate();
            }
        }

        [SettingsUISection(TramTab, TramGroup)]
        [SettingsUIButton]
        public bool ApplyTramSoundpack
        {
            get => false;
            set { if (value) ApplySelectedSoundpack("Tram", SelectedTramSoundpack); }
        }

        // ==================================================
        // SOUNDPACK GROUP
        // ==================================================

        [SettingsUISection(MainTab, ToolbarGroup)]
        [SettingsUIButtonGroup(ToolbarGroup)]
        [SettingsUIButton]
        public bool OpenSoundsFolder
        {
            set
            {
                if (!value)
                    return;

                string folderPath = Mod.LocalSoundpacksPath;

                if (string.IsNullOrWhiteSpace(folderPath))
                {
                    Mod.DiagnosticWarning(
                        "Cannot open Soundpacks folder: mod installation path is unavailable.");
                    return;
                }

                try
                {
                    Directory.CreateDirectory(folderPath);

                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = "\"" + folderPath + "\"",
                        UseShellExecute = true,
                        CreateNoWindow = true
                    });
                }
                catch (Exception ex)
                {
                    Mod.DiagnosticWarning(
                        string.Format(
                            "Could not open Soundpacks folder: {0}",
                            ex.Message));
                }
            }
        }

        [SettingsUISection(MainTab, ToolbarGroup)]
        [SettingsUIButtonGroup(ToolbarGroup)]
        [SettingsUIButton]
        public bool ReloadSounds
        {
            set
            {
                if (!value)
                    return;

                Mod.DiagnosticInfo(
                    "Soundpack catalog refresh requested. Active pack folder='" +
                    (Mod.LocalSoundpacksPath ?? "<unavailable>") + "'.");

                SoundTunerSystem.RequestCatalogRefresh();
            }
        }

        [SettingsUISection(MainTab, SoundpackGroup)]
        [SettingsUIButton]
        public bool LogSupportedAudioKeys
        {
            get => false;
            set
            {
                if (!value || !Mod.DiagnosticsEnabled)
                    return;

                foreach (string category in
                    SoundpackCatalog.GetSupportedCategories())
                {
                    foreach (string key in
                        SoundpackCatalog.GetSupportedAudioKeys(category))
                    {
                        Mod.log.Info(
                            string.Format(
                                "[Sound Tuner supported AudioClip keys] {0}: {1}",
                                category,
                                key));
                    }
                }
            }
        }

        // ==================================================
        // SUBWAY
        // ==================================================

        [SettingsUISection(SubwayTab, SubwayGroup)]
        public bool EnableSubway
        {
            get => m_enableSubway;
            set { m_enableSubway = value; SoundTunerSystem.RequestSettingsRefresh(); }
        }

        [SettingsUISection(SubwayTab, SubwayGroup)]
        [SettingsUISlider(min = -5f, max = 5f, step = 0.1f, unit = Unit.kFloatTwoFractions)]
        public float SubwayPitch
        {
            get => m_subwayPitch;
            set
            {
                m_subwayPitch = NormalizePitchOffset(value);
                m_subwayPitchMin = m_subwayPitchMax = m_subwayPitch;
                SoundTunerSystem.RequestSettingsRefresh();
            }
        }

        // Hidden properties read older settings files for migration.
        [SettingsUIHidden]
        public float SubwayPitchMin { get => m_subwayPitchMin; set => m_subwayPitchMin = NormalizePitchOffset(value); }
        [SettingsUIHidden]
        public float SubwayPitchMax { get => m_subwayPitchMax; set => m_subwayPitchMax = NormalizePitchOffset(value); }
        [SettingsUISection(SubwayTab, SubwayGroup)]
        [SettingsUISlider(
            min = 0f,
            max = 200f,
            step = 5f,
            unit = "integer")]
        public float SubwayVolume
        {
            get => m_subwayVolume;
            set { m_subwayVolume = ClampValue(value, 0f, 200f); SoundTunerSystem.RequestVolumeRefresh(); }
        }

        private string m_selectedSubwaySoundpack = DefaultPackId;

        [SettingsUISection(SubwayTab, SubwayGroup)]
        [SettingsUIDropdown(
            typeof(Setting),
            nameof(GetSubwaySoundpackItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        public string SelectedSubwaySoundpack
        {
            get => m_selectedSubwaySoundpack;
            set
            {
                if (string.Equals(m_selectedSubwaySoundpack, value, StringComparison.Ordinal)) return;
                m_selectedSubwaySoundpack = value;
                if (!Mod.IsLoadingSettings) SetSubcategoryPacks("Subway", value);
                if (ReferenceEquals(Mod.Settings, this)) SoundTunerSystem.RequestSelectionUpdate();
            }
        }

        [SettingsUISection(SubwayTab, SubwayGroup)]
        [SettingsUIButton]
        public bool ApplySubwaySoundpack
        {
            get => false;
            set
            {
                if (value)
                    ApplySelectedSoundpack(
                        "Subway",
                        SelectedSubwaySoundpack);
            }
        }

        // ==================================================
        // CAR
        // ==================================================

        [SettingsUISection(CarTab, CarGroup)]
        public bool EnableCar
        {
            get => m_enableCar;
            set { m_enableCar = value; SoundTunerSystem.RequestSettingsRefresh(); }
        }

        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUISlider(min = -5f, max = 5f, step = 0.1f, unit = Unit.kFloatTwoFractions)]
        public float CarPitch
        {
            get => m_carPitch;
            set
            {
                m_carPitch = NormalizePitchOffset(value);
                m_carPitchMin = m_carPitchMax = m_carPitch;
                SoundTunerSystem.RequestSettingsRefresh();
            }
        }

        // Hidden properties read older settings files for migration.
        [SettingsUIHidden]
        public float CarPitchMin { get => m_carPitchMin; set => m_carPitchMin = NormalizePitchOffset(value); }
        [SettingsUIHidden]
        public float CarPitchMax { get => m_carPitchMax; set => m_carPitchMax = NormalizePitchOffset(value); }
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUISlider(
            min = 0f,
            max = 200f,
            step = 5f,
            unit = "integer")]
        public float CarVolume
        {
            get => m_carVolume;
            set { m_carVolume = ClampValue(value, 0f, 200f); SoundTunerSystem.RequestVolumeRefresh(); }
        }

        private string m_selectedCarSoundpack = DefaultPackId;

        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIDropdown(
            typeof(Setting),
            nameof(GetCarSoundpackItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        public string SelectedCarSoundpack
        {
            get => m_selectedCarSoundpack;
            set
            {
                if (string.Equals(m_selectedCarSoundpack, value, StringComparison.Ordinal)) return;
                m_selectedCarSoundpack = value;
                if (!Mod.IsLoadingSettings) SetSubcategoryPacks("Car", value);
                if (ReferenceEquals(Mod.Settings, this)) SoundTunerSystem.RequestSelectionUpdate();
            }
        }

        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIButton]
        public bool ApplyCarSoundpack
        {
            get => false;
            set
            {
                if (value)
                    ApplySelectedSoundpack(
                        "Car",
                        SelectedCarSoundpack);
            }
        }

        private bool m_enableFlight = true;
        private float m_flightPitchMin, m_flightPitchMax;
        private float m_flightVolume = 100f;
        private string m_selectedFlightSoundpack = DefaultPackId;
        private string m_airplanePack, m_helicopterPack;

        [SettingsUISection(FlightTab, FlightGroup)]
        public bool EnableFlight
        {
            get => m_enableFlight;
            set { m_enableFlight = value; SoundTunerSystem.RequestSettingsRefresh(); }
        }

        [SettingsUISection(FlightTab, FlightGroup)]
        [SettingsUISlider(min = -5f, max = 5f, step = 0.1f, unit = Unit.kFloatTwoFractions)]
        public float FlightPitch
        {
            get => m_flightPitch;
            set
            {
                m_flightPitch = NormalizePitchOffset(value);
                m_flightPitchMin = m_flightPitchMax = m_flightPitch;
                SoundTunerSystem.RequestSettingsRefresh();
            }
        }

        // Hidden properties read older settings files for migration.
        [SettingsUIHidden]
        public float FlightPitchMin { get => m_flightPitchMin; set => m_flightPitchMin = NormalizePitchOffset(value); }
        [SettingsUIHidden]
        public float FlightPitchMax { get => m_flightPitchMax; set => m_flightPitchMax = NormalizePitchOffset(value); }
        [SettingsUISection(FlightTab, FlightGroup)]
        [SettingsUISlider(min = 0f, max = 200f, step = 5f, unit = "integer")]
        public float FlightVolume
        {
            get => m_flightVolume;
            set { m_flightVolume = ClampValue(value, 0f, 200f); SoundTunerSystem.RequestVolumeRefresh(); }
        }

        [SettingsUISection(FlightTab, FlightGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetFlightSoundpackItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        public string SelectedFlightSoundpack
        {
            get => m_selectedFlightSoundpack;
            set
            {
                if (string.Equals(m_selectedFlightSoundpack, value, StringComparison.Ordinal)) return;
                m_selectedFlightSoundpack = value;
                if (!Mod.IsLoadingSettings) SetSubcategoryPacks("Flight", value);
                if (ReferenceEquals(Mod.Settings, this)) SoundTunerSystem.RequestSelectionUpdate();
            }
        }

        [SettingsUISection(FlightTab, FlightGroup)]
        [SettingsUIButton]
        public bool ApplyFlightSoundpack
        {
            get => false;
            set { if (value) ApplySelectedSoundpack("Flight", SelectedFlightSoundpack); }
        }

        [SettingsUISection(FlightTab, FlightGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetFlightAdvancedItems))]
        public string AirplanePack
        {
            get => m_airplanePack ?? SelectedFlightSoundpack;
            set { m_airplanePack = value; SoundTunerSystem.RequestReload(); }
        }

        [SettingsUISection(FlightTab, FlightGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetFlightAdvancedItems))]
        public string HelicopterPack
        {
            get => m_helicopterPack ?? SelectedFlightSoundpack;
            set { m_helicopterPack = value; SoundTunerSystem.RequestReload(); }
        }

        public DropdownItem<string>[] GetFlightSoundpackItems() => CreateSoundpackItems("Flight");
        public DropdownItem<string>[] GetFlightAdvancedItems() => AdvancedItems("Flight");
        // ==================================================
        // DEFAULTS AND MIGRATION
        // ==================================================

        public override void SetDefaults()
        {
            ResetEffectSelections();
            m_bulletTrainPitch = m_trainPitch = m_tramPitch = m_subwayPitch = m_carPitch = m_flightPitch = 0f;

            m_TramVvvfPattern = m_SubwayVvvfPattern = m_TrainVvvfPattern = m_BulletTrainVvvfPattern = null;

            m_enableTram = true;
            m_tramPitchMin = 0f;
            m_tramPitchMax = 0f;
            m_tramVolume = 100f;
            SelectedTramSoundpack = DefaultPackId;
            ClearSlotSelections("Tram");

            m_enableTrain = true;
            m_trainPitchMin = 0f;
            m_trainPitchMax = 0f;
            m_trainVolume = 100f;
            SelectedTrainSoundpack = DefaultPackId;
            ClearSlotSelections("Train");

            m_enableBulletTrain = true;
            m_bulletTrainPitchMin = 0f;
            m_bulletTrainPitchMax = 0f;
            m_bulletTrainVolume = 100f;
            SelectedBulletTrainSoundpack = DefaultPackId;
            ClearSlotSelections("BulletTrain");

            // Subway: Electric and Diesel vehicle groups.
            m_enableSubway = true;
            m_subwayPitchMin = 0f;
            m_subwayPitchMax = 0f;
            m_subwayVolume = 100f;
            SelectedSubwaySoundpack = DefaultPackId;
            ClearSlotSelections("Subway");

            m_enableFlight = true;
            m_flightPitchMin = m_flightPitchMax = 0f;
            m_flightVolume = 100f;
            SelectedFlightSoundpack = DefaultPackId;
            ClearSlotSelections("Flight");

            // Car
            m_enableCar = true;
            m_carPitchMin = 0f;
            m_carPitchMax = 0f;
            m_carVolume = 100f;
            SelectedCarSoundpack = DefaultPackId;

            PitchSettingsVersion = CurrentPitchSettingsVersion;
        }

        /// <summary>
        /// Migrates legacy pitch multipliers to the new musical interval scale.
        /// Call once immediately after loading saved settings.
        /// </summary>
        public void MigratePitchSettings()
        {
            if (PitchSettingsVersion >= CurrentPitchSettingsVersion) return;

            // Version 1 used a random range. Preserve its midpoint as the single offset.
            // Earlier versions used a different scale, so retain neutral pitch.
            if (PitchSettingsVersion == 1)
            {
                m_bulletTrainPitch = NormalizePitchOffset((m_bulletTrainPitchMin + m_bulletTrainPitchMax) * 0.5f);
                m_trainPitch = NormalizePitchOffset((m_trainPitchMin + m_trainPitchMax) * 0.5f);
                m_tramPitch = NormalizePitchOffset((m_tramPitchMin + m_tramPitchMax) * 0.5f);
                m_subwayPitch = NormalizePitchOffset((m_subwayPitchMin + m_subwayPitchMax) * 0.5f);
                m_carPitch = NormalizePitchOffset((m_carPitchMin + m_carPitchMax) * 0.5f);
                m_flightPitch = NormalizePitchOffset((m_flightPitchMin + m_flightPitchMax) * 0.5f);
            }
            else
            {
                m_bulletTrainPitch = m_trainPitch = m_tramPitch = m_subwayPitch = m_carPitch = m_flightPitch = 0f;
            }

            PitchSettingsVersion = CurrentPitchSettingsVersion;
            ApplyAndSave();
        }
        // ==================================================
        // APPLY SETTINGS
        // ==================================================

        public override void Apply()
        {
            base.Apply();

            // Pack setters already request selection/reload work. UI Apply also runs
            // for volume edits, which must not rescan sources or decode OGG again.
            SoundPlaybackHarmonyPatches.TraceSnapshot("settings-applied");
            if (SoundPlaybackHarmonyPatches.PlaybackTraceActive) Mod.log.Info("[Volume settings] liveInstance=" + ReferenceEquals(this, Mod.Settings) +
                " ui=" + VolumeSnapshot() + " live=" + (Mod.Settings == null ? "<null>" : Mod.Settings.VolumeSnapshot()));
            SoundTunerSystem.RequestVolumeRefresh();
        }
        private string VolumeSnapshot() => "Car=" + CarVolume + ",Tram=" + TramVolume + ",Subway=" + SubwayVolume +
            ",Train=" + TrainVolume + ",BulletTrain=" + BulletTrainVolume +
            ",Siren=" + SirenVolume + ",TrainArrival=" + TrainArrivalVolume + ",Building=" + BuildingVolume + ",StationAmbient=" + StationAmbientVolume;

        // ==================================================
        // PITCH HELPERS
        // ==================================================

        private static float NormalizePitchOffset(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return 0f;

            double clamped = Math.Max(
                -5.0,
                Math.Min(5.0, value));

            return (float)Math.Round(
                clamped,
                1,
                MidpointRounding.AwayFromZero);
        }

        private static float ClampValue(
            float value,
            float min,
            float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return min;

            return Math.Max(min, Math.Min(max, value));
        }

        public static bool TryGetPitchOffset(string audioKey, out float offset)
        {
            offset = 0f;
            return SoundpackCatalog.TryGetCategoryForAudioClipKey(audioKey, out string category)
                && TryGetPitchOffsetForCategory(category, out offset);
        }

        public static bool TryGetPitchOffsetForCategory(string category, out float offset)
        {
            offset = 0f;
            Setting setting = Mod.Settings;
            if (setting == null || string.IsNullOrWhiteSpace(category)) return false;
            if (category.Equals("Flight", StringComparison.OrdinalIgnoreCase)) offset = setting.FlightPitch;
            else if (category.Equals("Subway", StringComparison.OrdinalIgnoreCase)) offset = setting.SubwayPitch;
            else if (category.Equals("Tram", StringComparison.OrdinalIgnoreCase)) offset = setting.TramPitch;
            else if (category.Equals("Train", StringComparison.OrdinalIgnoreCase)) offset = setting.TrainPitch;
            else if (category.Equals("BulletTrain", StringComparison.OrdinalIgnoreCase)) offset = setting.BulletTrainPitch;
            else if (category.Equals("Car", StringComparison.OrdinalIgnoreCase)) offset = setting.CarPitch;
            else return false;
            return true;
        }

        // ==================================================        // VOLUME MULTIPLIER
        // ==================================================

        public static float GetVolumeMultiplier(string category)
        {
            Setting setting = Mod.Settings;

            if (setting == null ||
                string.IsNullOrWhiteSpace(category))
            {
                return 1f;
            }

            if (category.Equals("Flight", StringComparison.OrdinalIgnoreCase)) return setting.FlightVolume / 100f;

            if (category.Equals(
                "Subway",
                StringComparison.OrdinalIgnoreCase))
            {
                return setting.SubwayVolume / 100f;
            }

            if (category.Equals("Tram", StringComparison.OrdinalIgnoreCase))
                return setting.TramVolume / 100f;

            if (category.Equals("Train", StringComparison.OrdinalIgnoreCase))
                return setting.TrainVolume / 100f;

            if (category.Equals("BulletTrain", StringComparison.OrdinalIgnoreCase))
                return setting.BulletTrainVolume / 100f;

            if (category.Equals(
                "Car",
                StringComparison.OrdinalIgnoreCase))
            {
                return setting.CarVolume / 100f;
            }

            switch (category)
            {
                case "Siren": return setting.SirenVolume / 100f;
                case "TrainArrival": return setting.TrainArrivalVolume / 100f;
                case "Building": return setting.BuildingVolume / 100f;
                case "StationAmbient": return setting.StationAmbientVolume / 100f;
            }
            return 1f;
        }

        // ==================================================
        // RESTORE SELECTED SOUNDPACKS
        // ==================================================

        public int GetSoundpackListVersion() => SoundpackCatalog.GetVersion();

        // Called by the main-loop system. Publish the new catalog before reloading audio.
        public void RefreshSoundpacks(bool rescanCatalog = true)
        {
            if (rescanCatalog) SoundpackCatalog.Reload();
            else SoundpackCatalog.EnsureInitialized();
            VvvfPatternCatalog.Refresh();
            VehicleSoundSystem.RefreshAssetAudioRules();
            if (rescanCatalog) VehicleSoundSystem.ExportEffectTargets();
            bool selectionChanged = ReconcileEffectSelections();
            selectionChanged |= ReconcileParentSoundpack("Subway", ref m_selectedSubwaySoundpack);
            selectionChanged |= ReconcileParentSoundpack("Train", ref m_selectedTrainSoundpack);
            selectionChanged |= ReconcileParentSoundpack("BulletTrain", ref m_selectedBulletTrainSoundpack);
            selectionChanged |= ReconcileParentSoundpack("Tram", ref m_selectedTramSoundpack);
            selectionChanged |= ReconcileParentSoundpack("Flight", ref m_selectedFlightSoundpack);
            selectionChanged |= ReconcileParentSoundpack("Car", ref m_selectedCarSoundpack);
            foreach (AdvancedPackBinding binding in s_advancedPackBindings)
            {
                string selected = binding.Get(this);
                if (ReconcileSoundpack(binding.Category, ref selected))
                {
                    binding.Set(this, selected);
                    selectionChanged = true;
                }
            }
            RestoreSelectedSoundpacks();
            SoundpackCatalog.InvalidateSelectedRailRulePacks();
            VvvfAudioSynth.RefreshBindings();
            if (selectionChanged) ApplyAndSave();
            SoundTunerSystem.RequestReload();
        }

        private bool ReconcileParentSoundpack(string category, ref string selected)
        {
            string previous = selected;
            if (!ReconcileSoundpack(category, ref selected)) return false;
            foreach (var binding in s_advancedPackBindings)
                if (binding.Category == category && (!binding.HasValue(this)
                    || string.Equals(binding.Get(this), previous, StringComparison.OrdinalIgnoreCase))) binding.Set(this, null);
            return true;
        }

        private static bool ReconcileSoundpack(string category, ref string selected)
        {
            if (IsAssetOverridesSelection(selected)) { selected = DefaultPackId; return true; }
            if (string.IsNullOrWhiteSpace(selected) || string.Equals(selected, DefaultPackId, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrWhiteSpace(selected) && SoundpackCatalog.TryGetPack(category, selected, out var pack))
                return false;
            Mod.log.Info($"Removed/unavailable soundpack '{selected}' for '{category}'; restoring default game sounds.");
            selected = DefaultPackId;
            return true;
        }
        public void RestoreSelectedSoundpacks()
        {
            RestoreSelectedSoundpack(
                "Subway",
                SelectedSubwaySoundpack);

            RestoreSelectedSoundpack("Tram", SelectedTramSoundpack);

            RestoreSelectedSoundpack("Train", SelectedTrainSoundpack);
            RestoreSelectedSoundpack("BulletTrain", SelectedBulletTrainSoundpack);

            RestoreSelectedSoundpack("Flight", SelectedFlightSoundpack);

            RestoreSelectedSoundpack(
                "Car",
                SelectedCarSoundpack);
        }

        private static void RestoreSelectedSoundpack(
            string category,
            string packId)
        {
            if(string.Equals(category,"BulletTrain",StringComparison.OrdinalIgnoreCase))
            {
                if(!SoundpackMappingStore.ClearCategory(category))
                    Mod.DiagnosticWarning("Could not clear obsolete global BulletTrain mappings; owner-specific routing remains active.");
                return;
            }
            if (IsAssetOverridesSelection(packId)) { SoundpackMappingStore.ClearCategory(category); return; }
            if (string.IsNullOrWhiteSpace(packId) ||
                string.Equals(
                    packId.Trim(),
                    DefaultPackId,
                    StringComparison.OrdinalIgnoreCase))
            {
                SoundpackMappingStore.ClearCategory(category);
                return;
            }

            if (SoundpackMappingStore.ApplySoundpack(
                category,
                packId))
            {
                Mod.DiagnosticInfo(
                    string.Format(
                        "Restored selected soundpack '{0}' for '{1}'.",
                        packId,
                        category));
            }
            else
            {
                SoundpackMappingStore.ClearCategory(category);
                Mod.DiagnosticWarning(
                    string.Format(
                        "Could not restore selected soundpack '{0}' for '{1}'.",
                        packId,
                        category));
            }
        }

        // ==================================================
        // APPLY SELECTED SOUNDPACK
        // ==================================================

        private void ApplySelectedSoundpack(
            string category,
            string packId)
        {
            // Use Refresh to rescan files; selection uses the current catalog.
            if(string.Equals(category,"BulletTrain",StringComparison.OrdinalIgnoreCase))
            {
                if(!SoundpackMappingStore.ClearCategory(category))
                {
                    Mod.DiagnosticWarning("Could not clear global BulletTrain mappings; owner-specific routing was not reloaded.");
                    return;
                }
                SoundTunerSystem.RequestReload();
                ApplyAndSave();
                return;
            }

            bool applied;

            if (IsAssetOverridesSelection(packId)) applied = SoundpackMappingStore.ClearCategory(category);
            else if (string.IsNullOrWhiteSpace(packId) ||
                string.Equals(
                    packId.Trim(),
                    DefaultPackId,
                    StringComparison.OrdinalIgnoreCase))
            {
                applied = SoundpackMappingStore.ClearCategory(category);
            }
            else
            {
                applied = SoundpackMappingStore.ApplySoundpack(
                    category,
                    packId);
            }

            if (!applied)
            {
                Mod.DiagnosticWarning(
                    string.Format(
                        "Could not apply soundpack for '{0}'. Check the manifest and files.",
                        category));
                return;
            }

            Mod.log.Info(
                string.Format(
                    "Soundpack selection applied for '{0}'.",
                    category));

            ApplyAndSave();

            SoundVolumeHarmonyPatches.RefreshAll();
            SoundTunerSystem.RequestReload();
        }

        // ==================================================
        // DROPDOWN ITEMS
        // ==================================================

        [SettingsUISection(MainTab, SoundpackGroup)]
        public bool ShowAdvanced { get; set; }
        public bool HideAdvanced() => !ShowAdvanced;
        private string m_TrainElectronicEngine;
        [SettingsUISection(TrainTab, TrainGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetTrainAdvancedItems))]
        public string TrainElectronicEnginePack { get => m_TrainElectronicEngine ?? SelectedTrainSoundpack; set { m_TrainElectronicEngine = value; SoundTunerSystem.RequestReload(); } }

        private string m_TrainDieselEngine;
        [SettingsUISection(TrainTab, TrainGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetTrainAdvancedItems))]
        public string TrainDieselEnginePack { get => m_TrainDieselEngine ?? SelectedTrainSoundpack; set { m_TrainDieselEngine = value; SoundTunerSystem.RequestReload(); } }

        private string m_TrainWheelTruck;
        [SettingsUISection(TrainTab, TrainGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetTrainAdvancedItems))]
        public string TrainWheelTruckPack { get => m_TrainWheelTruck ?? SelectedTrainSoundpack; set { m_TrainWheelTruck = value; SoundTunerSystem.RequestReload(); } }

        private string m_BulletTrainElectronicEngine;
        [SettingsUISection(BulletTrainTab, BulletTrainGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetBulletTrainAdvancedItems))]
        public string BulletTrainElectronicEnginePack { get => m_BulletTrainElectronicEngine ?? SelectedBulletTrainSoundpack; set { m_BulletTrainElectronicEngine = value; SoundTunerSystem.RequestReload(); } }

        private string m_BulletTrainDieselEngine;
        [SettingsUISection(BulletTrainTab, BulletTrainGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetBulletTrainAdvancedItems))]
        public string BulletTrainDieselEnginePack { get => m_BulletTrainDieselEngine ?? SelectedBulletTrainSoundpack; set { m_BulletTrainDieselEngine = value; SoundTunerSystem.RequestReload(); } }

        private string m_BulletTrainWheelTruck;
        [SettingsUISection(BulletTrainTab, BulletTrainGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetBulletTrainAdvancedItems))]
        public string BulletTrainWheelTruckPack { get => m_BulletTrainWheelTruck ?? SelectedBulletTrainSoundpack; set { m_BulletTrainWheelTruck = value; SoundTunerSystem.RequestReload(); } }

        private string m_CarPassengerCar;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string CarPassengerCarPack { get => m_CarPassengerCar ?? SelectedCarSoundpack; set { m_CarPassengerCar = value; SoundTunerSystem.RequestReload(); } }
        private string m_CarBus;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string CarBusPack { get => m_CarBus ?? SelectedCarSoundpack; set { m_CarBus = value; SoundTunerSystem.RequestReload(); } }
        private string m_CarTruck;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string CarTruckPack { get => m_CarTruck ?? SelectedCarSoundpack; set { m_CarTruck = value; SoundTunerSystem.RequestReload(); } }
        // An unset slot follows its category's parent selection, so a pack chosen on the
        // parent selector applies to every slot until a slot is changed.
        private string m_TramEngine;
        [SettingsUISection(TramTab, TramGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetTramAdvancedItems))]
        public string TramEnginePack { get => m_TramEngine ?? SelectedTramSoundpack; set { m_TramEngine = value; SoundTunerSystem.RequestReload(); } }

        private string m_TramRolling;
        [SettingsUISection(TramTab, TramGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetTramAdvancedItems))]
        public string TramRollingPack { get => m_TramRolling ?? SelectedTramSoundpack; set { m_TramRolling = value; SoundTunerSystem.RequestReload(); } }

        private string m_SubwayElectric;
        [SettingsUISection(SubwayTab, SubwayGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetSubwayAdvancedItems))]
        public string SubwayElectricPack { get => m_SubwayElectric ?? SelectedSubwaySoundpack; set { m_SubwayElectric = value; SoundTunerSystem.RequestSelectionUpdate(); } }

        private string m_SubwayDiesel;
        [SettingsUISection(SubwayTab, SubwayGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetSubwayAdvancedItems))]
        public string SubwayDieselPack { get => m_SubwayDiesel ?? SelectedSubwaySoundpack; set { m_SubwayDiesel = value; SoundTunerSystem.RequestSelectionUpdate(); } }

        private string m_SubwayRolling;
        [SettingsUISection(SubwayTab, SubwayGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetSubwayAdvancedItems))]
        public string SubwayRollingPack { get => m_SubwayRolling ?? SelectedSubwaySoundpack; set { m_SubwayRolling = value; SoundTunerSystem.RequestSelectionUpdate(); } }

        private string m_classMotorbike;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassMotorbikePack { get => m_classMotorbike ?? SelectedCarSoundpack; set { m_classMotorbike = value; SoundTunerSystem.RequestReload(); } }
        private string m_classScooter;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassScooterPack { get => m_classScooter ?? SelectedCarSoundpack; set { m_classScooter = value; SoundTunerSystem.RequestReload(); } }
        private string m_classCityCar;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassCityCarPack { get => m_classCityCar ?? SelectedCarSoundpack; set { m_classCityCar = value; SoundTunerSystem.RequestReload(); } }
        private string m_classHatchback;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassHatchbackPack { get => m_classHatchback ?? SelectedCarSoundpack; set { m_classHatchback = value; SoundTunerSystem.RequestReload(); } }
        private string m_classMinivan;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassMinivanPack { get => m_classMinivan ?? SelectedCarSoundpack; set { m_classMinivan = value; SoundTunerSystem.RequestReload(); } }
        private string m_classSedan;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassSedanPack { get => m_classSedan ?? SelectedCarSoundpack; set { m_classSedan = value; SoundTunerSystem.RequestReload(); } }
        private string m_classSportsCar;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassSportsCarPack { get => m_classSportsCar ?? SelectedCarSoundpack; set { m_classSportsCar = value; SoundTunerSystem.RequestReload(); } }
        private string m_classPickup;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassPickupPack { get => m_classPickup ?? SelectedCarSoundpack; set { m_classPickup = value; SoundTunerSystem.RequestReload(); } }
        private string m_classSUV;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassSUVPack { get => m_classSUV ?? SelectedCarSoundpack; set { m_classSUV = value; SoundTunerSystem.RequestReload(); } }
        private string m_classMuscleCar;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassMuscleCarPack { get => m_classMuscleCar ?? SelectedCarSoundpack; set { m_classMuscleCar = value; SoundTunerSystem.RequestReload(); } }
        private string m_classVan;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassVanPack { get => m_classVan ?? SelectedCarSoundpack; set { m_classVan = value; SoundTunerSystem.RequestReload(); } }
        private string m_classBicycle;
        [SettingsUISection(CarTab, CarGroup)]
        [SettingsUIHideByCondition(typeof(Setting), nameof(HideAdvanced))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        [SettingsUIDropdown(typeof(Setting), nameof(GetCarAdvancedItems))]
        public string ClassBicyclePack { get => m_classBicycle ?? SelectedCarSoundpack; set { m_classBicycle = value; SoundTunerSystem.RequestReload(); } }
        public DropdownItem<string>[] GetCarAdvancedItems() => AdvancedItems("Car");
        public DropdownItem<string>[] GetTrainAdvancedItems() => AdvancedItems("Train");
        public DropdownItem<string>[] GetBulletTrainAdvancedItems() => AdvancedItems("BulletTrain");
        public DropdownItem<string>[] GetTramAdvancedItems() => AdvancedItems("Tram");
        public DropdownItem<string>[] GetSubwayAdvancedItems() => AdvancedItems("Subway");
        private sealed class AdvancedPackBinding
        {
            public string Category;
            public string Group;
            public Func<Setting,string> Get;
            public Action<Setting,string> Set;
            public Func<Setting,bool> HasValue;
        }
        private static readonly AdvancedPackBinding[] s_advancedPackBindings =
        {
            new AdvancedPackBinding { Category="Flight", Group="Flight/Airplane", Get=s=>s.AirplanePack, Set=(s,v)=>s.m_airplanePack=v , HasValue=s=>s.m_airplanePack!=null },
            new AdvancedPackBinding { Category="Flight", Group="Flight/Helicopter", Get=s=>s.HelicopterPack, Set=(s,v)=>s.m_helicopterPack=v , HasValue=s=>s.m_helicopterPack!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Motorbike", Get=s=>s.ClassMotorbikePack, Set=(s,v)=>s.m_classMotorbike=v , HasValue=s=>s.m_classMotorbike!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Scooter", Get=s=>s.ClassScooterPack, Set=(s,v)=>s.m_classScooter=v , HasValue=s=>s.m_classScooter!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/City Car", Get=s=>s.ClassCityCarPack, Set=(s,v)=>s.m_classCityCar=v , HasValue=s=>s.m_classCityCar!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Hatchback", Get=s=>s.ClassHatchbackPack, Set=(s,v)=>s.m_classHatchback=v , HasValue=s=>s.m_classHatchback!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Minivan", Get=s=>s.ClassMinivanPack, Set=(s,v)=>s.m_classMinivan=v , HasValue=s=>s.m_classMinivan!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Sedan", Get=s=>s.ClassSedanPack, Set=(s,v)=>s.m_classSedan=v , HasValue=s=>s.m_classSedan!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Sports Car", Get=s=>s.ClassSportsCarPack, Set=(s,v)=>s.m_classSportsCar=v , HasValue=s=>s.m_classSportsCar!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Pickup", Get=s=>s.ClassPickupPack, Set=(s,v)=>s.m_classPickup=v , HasValue=s=>s.m_classPickup!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/SUV", Get=s=>s.ClassSUVPack, Set=(s,v)=>s.m_classSUV=v , HasValue=s=>s.m_classSUV!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Muscle Car", Get=s=>s.ClassMuscleCarPack, Set=(s,v)=>s.m_classMuscleCar=v , HasValue=s=>s.m_classMuscleCar!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Van", Get=s=>s.ClassVanPack, Set=(s,v)=>s.m_classVan=v , HasValue=s=>s.m_classVan!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Bicycle", Get=s=>s.ClassBicyclePack, Set=(s,v)=>s.m_classBicycle=v , HasValue=s=>s.m_classBicycle!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/PassengerCar", Get=s=>s.CarPassengerCarPack, Set=(s,v)=>s.m_CarPassengerCar=v , HasValue=s=>s.m_CarPassengerCar!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Bus", Get=s=>s.CarBusPack, Set=(s,v)=>s.m_CarBus=v , HasValue=s=>s.m_CarBus!=null },
            new AdvancedPackBinding { Category="Car", Group="Car/Truck", Get=s=>s.CarTruckPack, Set=(s,v)=>s.m_CarTruck=v , HasValue=s=>s.m_CarTruck!=null },
            new AdvancedPackBinding { Category="Tram", Group="Tram/Engine", Get=s=>s.TramEnginePack, Set=(s,v)=>s.m_TramEngine=v , HasValue=s=>s.m_TramEngine!=null },
            new AdvancedPackBinding { Category="Tram", Group="Tram/Rolling", Get=s=>s.TramRollingPack, Set=(s,v)=>s.m_TramRolling=v , HasValue=s=>s.m_TramRolling!=null },
            new AdvancedPackBinding { Category="Train", Group="Train/ElectronicEngine", Get=s=>s.TrainElectronicEnginePack, Set=(s,v)=>s.m_TrainElectronicEngine=v, HasValue=s=>s.m_TrainElectronicEngine!=null },
            new AdvancedPackBinding { Category="Train", Group="Train/DieselEngine", Get=s=>s.TrainDieselEnginePack, Set=(s,v)=>s.m_TrainDieselEngine=v, HasValue=s=>s.m_TrainDieselEngine!=null },
            new AdvancedPackBinding { Category="Train", Group="Train/WheelTruck", Get=s=>s.TrainWheelTruckPack, Set=(s,v)=>s.m_TrainWheelTruck=v, HasValue=s=>s.m_TrainWheelTruck!=null },
            new AdvancedPackBinding { Category="BulletTrain", Group="BulletTrain/ElectronicEngine", Get=s=>s.BulletTrainElectronicEnginePack, Set=(s,v)=>s.m_BulletTrainElectronicEngine=v, HasValue=s=>s.m_BulletTrainElectronicEngine!=null },
            new AdvancedPackBinding { Category="BulletTrain", Group="BulletTrain/DieselEngine", Get=s=>s.BulletTrainDieselEnginePack, Set=(s,v)=>s.m_BulletTrainDieselEngine=v, HasValue=s=>s.m_BulletTrainDieselEngine!=null },
            new AdvancedPackBinding { Category="BulletTrain", Group="BulletTrain/WheelTruck", Get=s=>s.BulletTrainWheelTruckPack, Set=(s,v)=>s.m_BulletTrainWheelTruck=v, HasValue=s=>s.m_BulletTrainWheelTruck!=null },
            new AdvancedPackBinding { Category="Subway", Group="Subway/Electric", Get=s=>s.SubwayElectricPack, Set=(s,v)=>s.m_SubwayElectric=v, HasValue=s=>s.m_SubwayElectric!=null },
            new AdvancedPackBinding { Category="Subway", Group="Subway/Diesel", Get=s=>s.SubwayDieselPack, Set=(s,v)=>s.m_SubwayDiesel=v, HasValue=s=>s.m_SubwayDiesel!=null },
            new AdvancedPackBinding { Category="Subway", Group="Subway/Rolling", Get=s=>s.SubwayRollingPack, Set=(s,v)=>s.m_SubwayRolling=v, HasValue=s=>s.m_SubwayRolling!=null },
        };
        private static readonly Dictionary<string,AdvancedPackBinding> s_advancedPackBindingsByGroup =
            s_advancedPackBindings.ToDictionary(binding=>binding.Group,StringComparer.OrdinalIgnoreCase);
        internal IEnumerable<string> SelectedPacksForCategory(string category)
        {
            switch (category)
            {
                case "Car": yield return SelectedCarSoundpack; break;
                case "Flight": yield return SelectedFlightSoundpack; break;
                case "Train": yield return SelectedTrainSoundpack; break;
                case "BulletTrain": yield return SelectedBulletTrainSoundpack; break;
                case "Tram": yield return SelectedTramSoundpack; break;
                case "Subway": yield return SelectedSubwaySoundpack; break;
                default: yield break;
            }
            foreach (var binding in s_advancedPackBindings)
                if (binding.Category == category) yield return binding.Get(this);
        }

        private void SetSubcategoryPacks(string category, string value)
        {
            foreach (AdvancedPackBinding binding in s_advancedPackBindings)
                if (binding.Category == category) binding.Set(this, value);
        }

        // An unset slot selector follows its category's parent selection (see the slot getters).
        // Settings files that predate a slot therefore keep the parent pack on every slot
        // instead of silently dropping that slot to Default Game Sounds.
        private void ClearSlotSelections(string category) => SetSubcategoryPacks(category, null);
        private static DropdownItem<string>[] AdvancedItems(string category) => CreateSoundpackItems(category);
        internal string AdvancedPack(string group)
        {
            return group!=null && s_advancedPackBindingsByGroup.TryGetValue(group,out var binding)
                ? binding.Get(this) : DefaultPackId;
        }
        internal bool HasExplicitAdvancedPack(string group) =>
            group!=null && s_advancedPackBindingsByGroup.TryGetValue(group,out var binding)
                && binding.HasValue!=null && binding.HasValue(this);
        internal static bool IsSupportedAdvancedPackGroup(string category, string group) =>
            Array.Exists(s_advancedPackBindings, binding =>
                string.Equals(binding.Category, category, StringComparison.OrdinalIgnoreCase)
                && string.Equals(binding.Group, group, StringComparison.OrdinalIgnoreCase));
        private static bool IsAssetOverridesSelection(string packId) =>
            string.Equals(packId, AssetOverridesPackId, StringComparison.Ordinal);
        public DropdownItem<string>[] GetTramSoundpackItems() => CreateSoundpackItems("Tram");
        public DropdownItem<string>[] GetSubwaySoundpackItems() => CreateSoundpackItems("Subway");
        public DropdownItem<string>[] GetTrainSoundpackItems() => CreateSoundpackItems("Train");
        public DropdownItem<string>[] GetBulletTrainSoundpackItems() => CreateSoundpackItems("BulletTrain");
        public DropdownItem<string>[] GetCarSoundpackItems() => CreateSoundpackItems("Car");

        private static DropdownItem<string>[] CreateSoundpackItems(string category)
        {
            var items = new List<DropdownItem<string>>
            {
                new DropdownItem<string>
                {
                    value = DefaultPackId,
                    displayName =
                        LocalizedString.Value("Default Game Sounds")
                }
            };


            foreach (SoundpackCatalog.SoundpackInfo pack in SoundpackCatalog.GetPacks(category))
            {
                items.Add(new DropdownItem<string>
                {
                    value = pack.Id,
                    displayName =
                        LocalizedString.Value(pack.Name)
                });
            }

            return items.ToArray();
        }


        [SettingsUISection(EffectsTab, EffectsGroup)]
        [SettingsUIButton]
        public bool ExportEffectTargetList { set { if(value) VehicleSoundSystem.ExportEffectTargets(); } }
        [SettingsUISection(EffectsTab, EffectsGroup)]
        public string PlaybackTraceOwner { get; set; } = "";
        [SettingsUISection(EffectsTab, EffectsGroup)]
        [SettingsUIButton]
        public bool CapturePlaybackTrace { set { if(value) SoundPlaybackHarmonyPatches.StartPlaybackTrace(PlaybackTraceOwner); } }
        public const string AssetOverridesPackId = "__ASSET_OVERRIDES__";
        private static DropdownItem<string>[] CreateEffectPackItems(string category) =>
            CreateSoundpackItems(category);
        private string m_AssetAudioOwner="";
        private string m_AssetAudioSearch="";
        public int GetAssetAudioEditorVersion() => VehicleSoundSystem.GetAssetAudioEditorVersion();
        public int GetAssetAudioFilesVersion() => VehicleSoundSystem.GetAssetAudioFilesVersion();
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        public string AssetAudioSearch
        {
            get => m_AssetAudioSearch;
            set
            {
                string next=value??"";
                if(m_AssetAudioSearch==next) return;
                m_AssetAudioSearch=next;
                VehicleSoundSystem.InvalidateAssetAudioEditorOptions();
            }
        }
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetAssetAudioOwnerItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetAssetAudioEditorVersion))]
        public string AssetAudioOwner
        {
            get => m_AssetAudioOwner;
            set
            {
                string next=value??"";
                if(m_AssetAudioOwner==next) return;
                m_AssetAudioOwner=next;
                m_AssetAudioVvvfPattern=VehicleSoundSystem.GetAssetVvvfOverrideId(next);
                m_AssetAudioVvvfTraction=VehicleSoundSystem.GetAssetVvvfTractionSetting(next);
                VehicleSoundSystem.InvalidateAssetAudioEditorOptions();
            }
        }
        private string m_AssetAudioCategory="Auto";
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetAssetAudioCategoryItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetAssetAudioEditorVersion))]
        public string AssetAudioCategory
        {
            get => m_AssetAudioCategory;
            set
            {
                string next=value??"Auto";
                if(m_AssetAudioCategory==next) return;
                m_AssetAudioCategory=next;
                VehicleSoundSystem.InvalidateAssetAudioEditorOptions();
            }
        }
        private string m_AssetAudioSlot="__CATEGORY_ONLY__";
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetAssetAudioSlotItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetAssetAudioEditorVersion))]
        public string AssetAudioSlot
        {
            get => m_AssetAudioSlot;
            set
            {
                string next=value??"__CATEGORY_ONLY__";
                if(m_AssetAudioSlot==next) return;
                m_AssetAudioSlot=next;
                VehicleSoundSystem.InvalidateAssetAudioEditorOptions();
            }
        }
        private string m_AssetAudioVvvfTraction="Auto";
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetAssetVvvfTractionItems))]
        public string AssetAudioVvvfTraction
        {
            get => m_AssetAudioVvvfTraction;
            set => m_AssetAudioVvvfTraction=value??"Auto";
        }
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIButton]
        public bool SaveAssetVvvfTractionButton
        {
            set { if(value) VehicleSoundSystem.SaveAssetVvvfTraction(AssetAudioOwner,AssetAudioVvvfTraction); }
        }
        public DropdownItem<string>[] GetAssetVvvfTractionItems() => new[] {
            AssetAudioItem("Auto","Automatic (game traction or routed Subway motor)"),
            AssetAudioItem("Electric","Treat as electric for VVVF"),
            AssetAudioItem("NonElectric","Exclude from VVVF")
        };
        private string m_AssetAudioVvvfPattern;
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetAssetVvvfPatternItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetAssetVvvfPatternVersion))]
        public string AssetAudioVvvfPattern
        {
            get => m_AssetAudioVvvfPattern ?? FollowDefaultVvvfPattern;
            set => m_AssetAudioVvvfPattern=string.IsNullOrWhiteSpace(value) || value == FollowDefaultVvvfPattern ? null : VvvfPatternCatalog.NormalizeId(value);
        }
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIButton]
        public bool SaveAssetVvvfPatternButton
        {
            set { if(value) VehicleSoundSystem.SaveAssetVvvfPattern(AssetAudioOwner,AssetAudioVvvfPattern); }
        }        private string m_AssetAudioMode="FollowCategory";
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetAssetAudioModeItems))]
        public string AssetAudioMode { get => m_AssetAudioMode; set => m_AssetAudioMode=value??"FollowCategory"; }
        private string m_AssetAudioFile="";
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetAssetAudioFileItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetAssetAudioFilesVersion))]
        public string AssetAudioFile { get => m_AssetAudioFile; set => m_AssetAudioFile=value??""; }
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetAssetAudioEditorVersion))]
        public string AssetAudioStatus => VehicleSoundSystem.GetAssetAudioStatus(AssetAudioOwner,AssetAudioSlot);
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetAssetAudioEditorVersion))]
        public string AssetAudioInventoryStatus => VehicleSoundSystem.GetAssetAudioInventoryStatus();
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetAssetAudioFilesVersion))]
        public string AssetAudioFilesStatus => VehicleSoundSystem.GetAssetAudioFilesStatus();
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIButtonGroup(AssetAudioGroup)]
        [SettingsUIButton]
        public bool SaveAssetAudioRuleButton
        {
            set { if(value) VehicleSoundSystem.SaveAssetAudioRule(AssetAudioOwner,AssetAudioCategory,AssetAudioSlot,AssetAudioMode,AssetAudioFile); }
        }
        private string m_AssetAudioPackagePreview="No package preview";
        private int m_assetAudioPreviewVersion;
        public int GetAssetAudioPreviewVersion() => m_assetAudioPreviewVersion;
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetAssetAudioPreviewVersion))]
        public string AssetAudioPackagePreview => m_AssetAudioPackagePreview;
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIButtonGroup(AssetAudioGroup)]
        [SettingsUIButton]
        public bool PreviewAssetAudioPackageButton
        {
            set { if(value) { m_AssetAudioPackagePreview=VehicleSoundSystem.PreviewAssetAudioPackage(AssetAudioOwner); m_assetAudioPreviewVersion++; } }
        }
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIButtonGroup(AssetAudioGroup)]
        [SettingsUIButton]
        public bool ApplyAssetAudioPackageButton
        {
            set { if(value) VehicleSoundSystem.SaveAssetAudioRuleToPreviewedPackage(AssetAudioOwner,AssetAudioCategory,AssetAudioSlot,AssetAudioMode,AssetAudioFile); }
        }
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIButtonGroup(AssetAudioGroup)]
        [SettingsUIButton]
        public bool ClearAssetAudioRulesButton
        {
            set { if(value) VehicleSoundSystem.ClearAssetAudioRules(AssetAudioOwner); }
        }
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIButtonGroup(AssetAudioGroup)]
        [SettingsUIButton]
        public bool OpenAssetAudioFolderButton
        {
            set
            {
                if(!value) return;
                if (string.IsNullOrWhiteSpace(Mod.LocalSoundpacksPath)) return;
                try
                {
                    string path=Path.Combine(Mod.LocalSoundpacksPath,"Overrides");
                    Directory.CreateDirectory(path);
                    VehicleSoundSystem.RefreshAssetAudioFiles();
                    Process.Start(new ProcessStartInfo("explorer.exe","\"" + path + "\""){UseShellExecute=true});
                }
                catch (Exception ex) { Mod.DiagnosticWarning("Could not open asset audio folder: " + ex.Message); }
            }
        }
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIButtonGroup(AssetAudioGroup)]
        [SettingsUIButton]
        public bool RefreshAssetAudioFilesButton
        {
            set { if(value) VehicleSoundSystem.RefreshAssetAudioFiles(); }
        }
        [SettingsUISection(AssetAudioTab, AssetAudioGroup)]
        [SettingsUIButtonGroup(AssetAudioGroup)]
        [SettingsUIButton]
        public bool RefreshAssetAudioInventoryButton
        {
            set { if(value) VehicleSoundSystem.RequestAssetAudioInventoryRefresh(); }
        }
        public DropdownItem<string>[] GetAssetAudioOwnerItems()
        {
            var items=new List<DropdownItem<string>> { AssetAudioItem("","Select an asset") };
            items.AddRange(VehicleSoundSystem.GetAssetAudioOwners()
                .Where(owner=>string.IsNullOrWhiteSpace(AssetAudioSearch)
                    || owner.IndexOf(AssetAudioSearch,StringComparison.OrdinalIgnoreCase)>=0
                    || VehicleSoundSystem.GetAssetAudioOwnerLabel(owner).IndexOf(AssetAudioSearch,StringComparison.OrdinalIgnoreCase)>=0)
                .Select(owner=>
                AssetAudioItem(owner,VehicleSoundSystem.GetAssetAudioOwnerLabel(owner))));
            return items.ToArray();
        }
        public DropdownItem<string>[] GetAssetAudioCategoryItems()
        {
            var items=new List<DropdownItem<string>> { AssetAudioItem("Auto","Automatic classification") };
            items.AddRange(VehicleSoundSystem.GetAssetAudioCategories(AssetAudioOwner).Select(category=>AssetAudioItem(category,category)));
            return items.ToArray();
        }
        public DropdownItem<string>[] GetAssetAudioSlotItems()
        {
            var items=new List<DropdownItem<string>> { AssetAudioItem("__CATEGORY_ONLY__","Whole asset / category only") };
            items.AddRange(VehicleSoundSystem.GetAssetAudioSlots(AssetAudioOwner).Select(slot=>AssetAudioItem(slot,slot)));
            return items.ToArray();
        }
        public DropdownItem<string>[] GetAssetVvvfPatternItems()
        {
            var items = new List<DropdownItem<string>> { AssetAudioItem(FollowDefaultVvvfPattern, "Use category VVVF pattern") };
            items.AddRange(GetVvvfPatternItems());
            return items.ToArray();
        }

        public DropdownItem<string>[] GetCategoryVvvfPatternItems()
        {
            var items = new List<DropdownItem<string>> { AssetAudioItem(FollowDefaultVvvfPattern, "Use default VVVF pattern") };
            items.AddRange(GetVvvfPatternItems());
            return items.ToArray();
        }

        public int GetAssetVvvfPatternVersion() => unchecked(VvvfPatternCatalog.GetVersion() * 397 ^ VehicleSoundSystem.GetAssetAudioEditorVersion());
        public int GetVvvfPatternListVersion() => VvvfPatternCatalog.GetVersion();
        public DropdownItem<string>[] GetVvvfPatternItems() =>
            VvvfPatternCatalog.GetIds().Select(id=>AssetAudioItem(id,VvvfPatternCatalog.GetName(id))).ToArray();

        public DropdownItem<string>[] GetAssetAudioModeItems() => new[]
        {
            AssetAudioItem("FollowCategory","Follow category settings"),
            AssetAudioItem("CustomOgg","Use private OGG"),
            AssetAudioItem("GameOriginal","Use game original")
        };
        public DropdownItem<string>[] GetAssetAudioFileItems()
        {
            var items=new List<DropdownItem<string>> { AssetAudioItem("","Select an OGG") };
            items.AddRange(VehicleSoundSystem.GetAssetAudioFiles().Select(file=>AssetAudioItem(file,file)));
            return items.ToArray();
        }
        private static DropdownItem<string> AssetAudioItem(string value,string label) =>
            new DropdownItem<string> { value=value,displayName=LocalizedString.Value(label) };
        public const string EffectsGroup = "Effects";
        private string m_SirenPack = DefaultPackId;
        [SettingsUISection(EffectsTab, EffectsGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetSirenPackItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        public string SelectedSirenSoundpack
        {
            get => m_SirenPack;
            set { if(m_SirenPack == value) return; m_SirenPack = value; SoundTunerSystem.RequestReload(); SoundTunerSystem.RequestSettingsRefresh(); }
        }
        private float m_SirenVolume = 100f;
        [SettingsUISection(EffectsTab, EffectsGroup)]
        [SettingsUISlider(min = 0f, max = 200f, step = 5f, unit = "integer")]
        public float SirenVolume
        {
            get => m_SirenVolume;
            set { float next=ClampValue(value,0f,200f); if(m_SirenVolume==next) return; m_SirenVolume=next; SoundTunerSystem.RequestVolumeRefresh(); }
        }
        public DropdownItem<string>[] GetSirenPackItems() => CreateEffectPackItems("Siren");
        private string m_TrainArrivalPack = DefaultPackId;
        [SettingsUISection(EffectsTab, EffectsGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetTrainArrivalPackItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        public string SelectedTrainArrivalSoundpack
        {
            get => m_TrainArrivalPack;
            set { if(m_TrainArrivalPack == value) return; m_TrainArrivalPack = value; SoundTunerSystem.RequestReload(); SoundTunerSystem.RequestSettingsRefresh(); }
        }
        private float m_TrainArrivalVolume = 100f;
        [SettingsUISection(EffectsTab, EffectsGroup)]
        [SettingsUISlider(min = 0f, max = 200f, step = 5f, unit = "integer")]
        public float TrainArrivalVolume
        {
            get => m_TrainArrivalVolume;
            set { float next=ClampValue(value,0f,200f); if(m_TrainArrivalVolume==next) return; m_TrainArrivalVolume=next; SoundTunerSystem.RequestVolumeRefresh(); }
        }
        public DropdownItem<string>[] GetTrainArrivalPackItems() => CreateEffectPackItems("TrainArrival");
        private string m_BuildingPack = DefaultPackId;
        [SettingsUISection(EffectsTab, EffectsGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetBuildingPackItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        public string SelectedBuildingSoundpack
        {
            get => m_BuildingPack;
            set { if(m_BuildingPack == value) return; m_BuildingPack = value; SoundTunerSystem.RequestReload(); SoundTunerSystem.RequestSettingsRefresh(); }
        }
        private float m_BuildingVolume = 100f;
        [SettingsUISection(EffectsTab, EffectsGroup)]
        [SettingsUISlider(min = 0f, max = 200f, step = 5f, unit = "integer")]
        public float BuildingVolume
        {
            get => m_BuildingVolume;
            set { float next=ClampValue(value,0f,200f); if(m_BuildingVolume==next) return; m_BuildingVolume=next; SoundTunerSystem.RequestVolumeRefresh(); }
        }
        public DropdownItem<string>[] GetBuildingPackItems() => CreateEffectPackItems("Building");
        private string m_StationAmbientPack = DefaultPackId;
        [SettingsUISection(EffectsTab, EffectsGroup)]
        [SettingsUIDropdown(typeof(Setting), nameof(GetStationAmbientPackItems))]
        [SettingsUIValueVersion(typeof(Setting), nameof(GetSoundpackListVersion))]
        public string SelectedStationAmbientSoundpack
        {
            get => m_StationAmbientPack;
            set { if(m_StationAmbientPack == value) return; m_StationAmbientPack = value; SoundTunerSystem.RequestReload(); SoundTunerSystem.RequestSettingsRefresh(); }
        }
        private float m_StationAmbientVolume = 100f;
        [SettingsUISection(EffectsTab, EffectsGroup)]
        [SettingsUISlider(min = 0f, max = 200f, step = 5f, unit = "integer")]
        public float StationAmbientVolume
        {
            get => m_StationAmbientVolume;
            set { float next=ClampValue(value,0f,200f); if(m_StationAmbientVolume==next) return; m_StationAmbientVolume=next; SoundTunerSystem.RequestVolumeRefresh(); }
        }
        public DropdownItem<string>[] GetStationAmbientPackItems() => CreateEffectPackItems("StationAmbient");
        internal string EffectPack(string category)
        {
            switch(category)
            {
                case "Siren": return SelectedSirenSoundpack;
                case "TrainArrival": return SelectedTrainArrivalSoundpack;
                case "Building": return SelectedBuildingSoundpack;
                case "StationAmbient": return SelectedStationAmbientSoundpack;
                default: return DefaultPackId;
            }
        }
        private void ResetEffectSelections()
        {
            SelectedSirenSoundpack = DefaultPackId;
            SirenVolume = 100f;
            SelectedTrainArrivalSoundpack = DefaultPackId;
            TrainArrivalVolume = 100f;
            SelectedBuildingSoundpack = DefaultPackId;
            BuildingVolume = 100f;
            SelectedStationAmbientSoundpack = DefaultPackId;
            StationAmbientVolume = 100f;
        }
        private bool ReconcileEffectSelections()
        {
            bool changed = false;
            changed |= ReconcileSoundpack("Siren", ref m_SirenPack);
            changed |= ReconcileSoundpack("TrainArrival", ref m_TrainArrivalPack);
            changed |= ReconcileSoundpack("Building", ref m_BuildingPack);
            changed |= ReconcileSoundpack("StationAmbient", ref m_StationAmbientPack);
            return changed;
        }
    }
}
