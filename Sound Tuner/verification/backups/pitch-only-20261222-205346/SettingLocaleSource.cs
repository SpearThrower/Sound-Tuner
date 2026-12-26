
using System.Collections.Generic;
using Colossal;

namespace Sound_Tuner
{
    public class SettingLocaleSource : IDictionarySource
    {
        private readonly Setting m_setting;

        public SettingLocaleSource(Setting setting)
        {
            m_setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(
            IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts)
        {
            foreach (var entry in EffectEntries()) yield return entry;
            yield return new KeyValuePair<string, string>(
                m_setting.GetSettingsLocaleID(),
                "Sound Tuner");

            yield return new KeyValuePair<string, string>(
                m_setting.GetOptionTabLocaleID(Setting.MainTab),
                "Sound Tuner");

            foreach (var tab in new[]
            {
                new KeyValuePair<string, string>(Setting.TrainTab, "Train"),
                new KeyValuePair<string, string>(Setting.BulletTrainTab, "Bullet Train"),
                new KeyValuePair<string, string>(Setting.TramTab, "Tram"),
                new KeyValuePair<string, string>(Setting.SubwayTab, "Subway"),
                new KeyValuePair<string, string>(Setting.CarTab, "Car"),
                new KeyValuePair<string, string>(Setting.FlightTab, "Flight"),
                new KeyValuePair<string, string>(Setting.EffectsTab, "Effects"),
                new KeyValuePair<string, string>(Setting.AssetAudioTab, "Asset Audio")
            })
                yield return new KeyValuePair<string, string>(m_setting.GetOptionTabLocaleID(tab.Key), tab.Value);

            yield return new KeyValuePair<string, string>(
                m_setting.GetOptionGroupLocaleID(Setting.SoundpackGroup),
                "Soundpack");

            yield return new KeyValuePair<string, string>(m_setting.GetOptionGroupLocaleID(Setting.TrainGroup), "Train");
            yield return new KeyValuePair<string, string>(m_setting.GetOptionGroupLocaleID(Setting.BulletTrainGroup), "Bullet Train");
            yield return new KeyValuePair<string, string>(
                m_setting.GetOptionGroupLocaleID(Setting.TramGroup),
                "Tram");

            yield return new KeyValuePair<string, string>(
                m_setting.GetOptionGroupLocaleID(Setting.SubwayGroup),
                "Subway");

            yield return new KeyValuePair<string, string>(
                m_setting.GetOptionGroupLocaleID(Setting.CarGroup),
                "Car");
            yield return new KeyValuePair<string, string>(
                m_setting.GetOptionGroupLocaleID(Setting.AssetAudioGroup),
                "Asset Audio");

            yield return new KeyValuePair<string, string>(m_setting.GetOptionGroupLocaleID(Setting.FlightGroup), "Flight");

            foreach(var item in Option(nameof(Setting.EnableVvvfBeta), "VVVF Beta (Experimental)", "Apply the selected speed-dependent pitch pattern to electric train, tram, and subway engine recordings. The original pitch is the reference at 35 km/h.")) yield return item;
            foreach(var item in Option(nameof(Setting.DefaultVvvfPatternId), "Default VVVF Pattern", "Fallback pattern for categories set to use the default VVVF pattern.")) yield return item;
            foreach(var item in Option(nameof(Setting.TramVvvfPattern), "VVVF Pattern", "Select the tram electric motor pattern. Individual asset patterns take priority.")) yield return item;
            foreach(var item in Option(nameof(Setting.SubwayVvvfPattern), "VVVF Pattern", "Select the subway electric motor pattern. Individual asset patterns take priority.")) yield return item;
            foreach(var item in Option(nameof(Setting.TrainVvvfPattern), "VVVF Pattern", "Select the train electric motor pattern. Individual asset patterns take priority.")) yield return item;
            foreach(var item in Option(nameof(Setting.BulletTrainVvvfPattern), "VVVF Pattern", "Select the bullet train electric motor pattern. Individual asset patterns take priority.")) yield return item;
            foreach(var item in Option(nameof(Setting.EnableVvvfDiagnostics), "Diagnostic Logging", "Log warnings, errors, asset and playback details, and VVVF status for troubleshooting.")) yield return item;
            foreach(var item in Option(nameof(Setting.ShowAdvanced), "show advanced", "Show soundpack choices for individual vehicle sound slots.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioOwner), "Asset", "Choose a discovered asset or an active subscribed asset from AssetOverrides.json.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioSearch), "Search Assets", "Filter assets by prefab name or subscription identity.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioCategory), "Audio Category", "Override only Sound Tuner's audio category; BulletTrain is available only through matching selected-pack manifest rules and affects Train sound keys only.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioSlot), "Sound Slot", "Choose a discovered original clip or effect/event. A whole-asset rule changes category only.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioVvvfPattern), "VVVF Pattern", "Choose a motor pattern for this asset or use its category pattern.")) yield return item;
            foreach(var item in Option(nameof(Setting.SaveAssetVvvfPatternButton), "Save VVVF Pattern", "Save the selected motor pattern or restore category inheritance for this asset.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioMode), "Slot Rule", "Follow category settings, use a private OGG, or explicitly keep this slot on the game original.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioFile), "Private OGG", "Select a validated OGG under Soundpacks/Overrides. The relative path is stored in AssetAudioRules.json.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioFilesStatus), "Private OGG Folder Status", "Shows the scanned Overrides folder and whether its OGG files are available.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioStatus), "Current Rule", "Shows detected and effective categories, the selected-pack manifest rule source, and the current slot override.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioInventoryStatus), "Asset Inventory", "Shows live discovery status and the active subscribed references loaded from AssetOverrides.json.")) yield return item;
            foreach(var item in Option(nameof(Setting.RefreshAssetAudioInventoryButton), "Refresh Asset Inventory", "Queue one vehicle-prefab scan after the game world is ready. This does not refresh private OGG files.")) yield return item;
            foreach(var item in Option(nameof(Setting.SaveAssetAudioRuleButton), "Save and Apply", "Atomically save the personal rule and reload affected audio.")) yield return item;
            foreach(var item in Option(nameof(Setting.AssetAudioPackagePreview), "Package Preview", "Shows the exact discovered assets and count that a package operation will affect.")) yield return item;
            foreach(var item in Option(nameof(Setting.PreviewAssetAudioPackageButton), "Preview Subscription Assets", "Prepare a package-level action for the selected confirmed subscription. Preview again if discovery changes.")) yield return item;
            foreach(var item in Option(nameof(Setting.ApplyAssetAudioPackageButton), "Apply to Previewed Subscription", "Apply the current editor rule to the exact package assets shown in the preview.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClearAssetAudioRulesButton), "Clear Personal Rules", "Remove all personal category and slot rules for the selected asset; enabled pack rules may apply again.")) yield return item;
            foreach(var item in Option(nameof(Setting.OpenAssetAudioFolderButton), "Open Private OGG Folder", "Open Soundpacks/Overrides to add OGG files for the editor.")) yield return item;
            foreach(var item in Option(nameof(Setting.RefreshAssetAudioFilesButton), "Refresh Private OGG List", "Rescan Soundpacks/Overrides after adding, replacing, or removing OGG files.")) yield return item;
            foreach(var item in Option(nameof(Setting.EnableFlight), "Enable", "Enable custom aircraft sounds.")) yield return item;
            foreach(var item in Option(nameof(Setting.FlightPitchMin), "Minimum Pitch Offset", "Minimum pitch offset for aircraft sounds.")) yield return item;
            foreach(var item in Option(nameof(Setting.FlightPitchMax), "Maximum Pitch Offset", "Maximum pitch offset for aircraft sounds.")) yield return item;
            foreach(var item in Option(nameof(Setting.FlightVolume), "Volume", "Set aircraft volume from 0 to 200%; 100% is the game level.")) yield return item;
            foreach(var item in Option(nameof(Setting.SelectedFlightSoundpack), "Flight Soundpack", "Select a pack with Flight mappings, or Default Game Sounds.")) yield return item;
            foreach(var item in Option(nameof(Setting.ApplyFlightSoundpack), "Apply Flight Soundpack", "Apply the selected aircraft soundpack.")) yield return item;
            foreach(var item in Option(nameof(Setting.AirplanePack), "Airplane", "Choose a pack for airplanes.")) yield return item;
            foreach(var item in Option(nameof(Setting.HelicopterPack), "Helicopter", "Choose a pack for helicopters.")) yield return item;
            foreach(var item in Option(nameof(Setting.CarPassengerCarPack), "PassengerCar", "Choose the soundpack for this vehicle group.")) yield return item;
            foreach(var item in Option(nameof(Setting.CarBusPack), "Bus", "Choose the soundpack for this vehicle group.")) yield return item;
            foreach(var item in Option(nameof(Setting.CarTruckPack), "Truck", "Choose the soundpack for this vehicle group.")) yield return item;
            foreach(var item in Option(nameof(Setting.TrainElectronicEnginePack), "Electronic Engine", "Choose a soundpack for public_transportation_train_engine_loop1.")) yield return item;
            foreach(var item in Option(nameof(Setting.TrainDieselEnginePack), "Diesel Engine", "Choose a soundpack for public_transportation_train_engine_loop2.")) yield return item;
            foreach(var item in Option(nameof(Setting.TrainWheelTruckPack), "Wheel Truck", "Choose a soundpack for public_transportation_train_car_loop.")) yield return item;
            foreach(var item in Option(nameof(Setting.EnableTrain), "Enable", "Enable custom sounds for Train assets.")) yield return item;
            foreach(var item in Option(nameof(Setting.TrainPitchMin), "Minimum Pitch Offset", "Minimum musical pitch offset for Train sounds.")) yield return item;
            foreach(var item in Option(nameof(Setting.TrainPitchMax), "Maximum Pitch Offset", "Maximum musical pitch offset for Train sounds.")) yield return item;
            foreach(var item in Option(nameof(Setting.TrainVolume), "Volume", "Set Train volume from 0 to 200; 100 is the original level.")) yield return item;
            foreach(var item in Option(nameof(Setting.SelectedTrainSoundpack), "Train Soundpack", "Select a soundpack for Train assets; each observed Train clip uses its matching key slot.")) yield return item;
            foreach(var item in Option(nameof(Setting.ApplyTrainSoundpack), "Apply Train Soundpack", "Apply the selected Train soundpack.")) yield return item;
            foreach(var item in Option(nameof(Setting.EnableBulletTrain), "Enable", "Enable Bullet Train sound overrides for assets explicitly designated as BulletTrain in a selected pack manifest. Unmatched assets continue to use Train.")) yield return item;
            foreach(var item in Option(nameof(Setting.BulletTrainPitchMin), "Minimum Pitch Offset", "Minimum musical pitch offset for explicitly designated Bullet Train assets.")) yield return item;
            foreach(var item in Option(nameof(Setting.BulletTrainPitchMax), "Maximum Pitch Offset", "Maximum musical pitch offset for explicitly designated Bullet Train assets.")) yield return item;
            foreach(var item in Option(nameof(Setting.BulletTrainVolume), "Volume", "Set Bullet Train volume from 0 to 200; 100 is the original level.")) yield return item;
            foreach(var item in Option(nameof(Setting.SelectedBulletTrainSoundpack), "Bullet Train Soundpack", "Select a soundpack whose manifest explicitly identifies BulletTrain assets. Bullet Train clips take priority; missing mappings fall back to Train.")) yield return item;
            foreach(var item in Option(nameof(Setting.ApplyBulletTrainSoundpack), "Apply Bullet Train Soundpack", "Reload owner-specific Bullet Train mappings without applying them to other Train assets.")) yield return item;
            foreach(var item in Option(nameof(Setting.BulletTrainElectronicEnginePack), "Electronic Engine", "Choose a Bullet Train soundpack for public_transportation_train_engine_loop1.")) yield return item;
            foreach(var item in Option(nameof(Setting.BulletTrainDieselEnginePack), "Diesel Engine", "Choose a Bullet Train soundpack for public_transportation_train_engine_loop2.")) yield return item;
            foreach(var item in Option(nameof(Setting.BulletTrainWheelTruckPack), "Wheel Truck", "Choose a Bullet Train soundpack for public_transportation_train_car_loop.")) yield return item;
            foreach(var item in Option(nameof(Setting.TramEnginePack), "Tram Engine", "Choose the soundpack for the native tram engine clip.")) yield return item;
            foreach(var item in Option(nameof(Setting.TramRollingPack), "Tram Rolling", "Choose the soundpack for the native tram rolling clip.")) yield return item;
            foreach(var item in Option(nameof(Setting.SubwayElectricPack), "Electric Subway", "Choose the soundpack for electric Subway vehicles.")) yield return item;
            foreach(var item in Option(nameof(Setting.SubwayDieselPack), "Diesel Subway", "Choose the soundpack for fuel-powered Subway vehicles.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassMotorbikePack), "Motorbike", "Choose a soundpack for the Motorbike class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassScooterPack), "Scooter", "Choose a soundpack for the Scooter class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassCityCarPack), "City Car", "Choose a soundpack for the City Car class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassHatchbackPack), "Hatchback", "Choose a soundpack for the Hatchback class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassMinivanPack), "Minivan", "Choose a soundpack for the Minivan class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassSedanPack), "Sedan", "Choose a soundpack for the Sedan class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassSportsCarPack), "Sports Car", "Choose a soundpack for the Sports Car class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassPickupPack), "Pickup", "Choose a soundpack for the Pickup class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassSUVPack), "SUV", "Choose a soundpack for the SUV class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassMuscleCarPack), "Muscle Car", "Choose a soundpack for the Muscle Car class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassVanPack), "Van", "Choose a soundpack for the Van class.")) yield return item;
            foreach(var item in Option(nameof(Setting.ClassBicyclePack), "Bicycle", "Choose a soundpack for the Bicycle class.")) yield return item;
            // Soundpack
            foreach (var entry in Option(
                nameof(Setting.OpenSoundsFolder),
                "open local folder",
                "Open the local Sound Tuner/Soundpacks folder in Windows Explorer."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.ReloadSounds),
                "refresh soundpacks",
                "Rescan the active local and downloaded soundpacks. Changed OGGs reload; removed files return to game-original audio. This does not copy files from the project folder into the game's Mods folder."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.LogSupportedAudioKeys),
                "Log Supported Audio Keys",
                "Write supported soundpack audio keys to the game log."))
                yield return entry;

            // Subway
            foreach (var entry in Option(
                nameof(Setting.EnableSubway),
                "Enable",
                "Enable custom subway sounds."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.SubwayPitchMin),
                "Minimum Pitch Offset",
                "Minimum musical pitch offset. 1.0 equals C to E (a major third); 0.1 equals 0.4 semitone."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.SubwayPitchMax),
                "Maximum Pitch Offset",
                "Maximum musical pitch offset. 1.0 equals C to E (a major third); 0.1 equals 0.4 semitone."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.SubwayVolume),
                "Volume",
                "Set subway volume from 0 to 200; 100 is the original level. Values above 100 are capped by the AudioSource volume limit."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.SelectedSubwaySoundpack),
                "Subway Soundpack",
                "Select a soundpack to replace subway audio."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.ApplySubwaySoundpack),
                "Apply Subway Soundpack",
                "Apply the selected subway soundpack."))
                yield return entry;

            // Tram
            foreach (var entry in Option(nameof(Setting.EnableTram), "Enable", "Enable custom tram sounds independently from Subway.")) yield return entry;
            foreach (var entry in Option(nameof(Setting.TramPitchMin), "Minimum Pitch Offset", "Minimum musical pitch offset for tram sounds.")) yield return entry;
            foreach (var entry in Option(nameof(Setting.TramPitchMax), "Maximum Pitch Offset", "Maximum musical pitch offset for tram sounds.")) yield return entry;
            foreach (var entry in Option(nameof(Setting.TramVolume), "Volume", "Set tram volume from 0 to 200; 100 is the original level.")) yield return entry;
            foreach (var entry in Option(nameof(Setting.SelectedTramSoundpack), "Tram Soundpack", "Select a soundpack for the native tram engine and rolling clips.")) yield return entry;
            foreach (var entry in Option(nameof(Setting.ApplyTramSoundpack), "Apply Tram Soundpack", "Apply the selected Tram soundpack.")) yield return entry;

            // Car
            foreach (var entry in Option(
                nameof(Setting.EnableCar),
                "Enable",
                "Enable custom car sounds."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.CarPitchMin),
                "Minimum Pitch Offset",
                "Minimum musical pitch offset. 1.0 equals C to E (a major third); 0.1 equals 0.4 semitone."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.CarPitchMax),
                "Maximum Pitch Offset",
                "Maximum musical pitch offset. 1.0 equals C to E (a major third); 0.1 equals 0.4 semitone."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.CarVolume),
                "Volume",
                "Set car volume from 0 to 200; 100 is the original level. Values above 100 are capped by the AudioSource volume limit."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.SelectedCarSoundpack),
                "Car Soundpack",
                "Select a soundpack to replace car audio."))
                yield return entry;

            foreach (var entry in Option(
                nameof(Setting.ApplyCarSoundpack),
                "Apply Car Soundpack",
                "Apply the selected car soundpack."))
                yield return entry;
        }

        private IEnumerable<KeyValuePair<string, string>> Option(
            string optionName,
            string label,
            string description)
        {
            yield return new KeyValuePair<string, string>(
                m_setting.GetOptionLabelLocaleID(optionName),
                label);

            yield return new KeyValuePair<string, string>(
                m_setting.GetOptionDescLocaleID(optionName),
                description);
        }

        private IEnumerable<KeyValuePair<string,string>> EffectEntries()
        {
            foreach(var entry in Option(nameof(Setting.PlaybackTraceOwner),"Playback trace owner filter","Optional prefab-name filter; empty includes all owners. Does not change playback.")) yield return entry;
            foreach(var entry in Option(nameof(Setting.CapturePlaybackTrace),"Capture playback trace","Capture up to 16 sources and 256 records for 10 seconds. Reproduce near the affected vehicle; results are written to the mod log.")) yield return entry;
            foreach(string category in new[]{"Siren","TrainArrival","Building","StationAmbient"})
                foreach(var entry in Option(category+"Volume","Volume","Adjust original and custom sounds: 0% mutes, 100% uses the base volume, and 200% applies a 2x multiplier capped by the AudioSource volume limit. Pitch is unchanged.")) yield return entry;
            yield return new KeyValuePair<string,string>(m_setting.GetOptionGroupLocaleID(Setting.EffectsGroup),"Effects");
            foreach(var entry in Option(nameof(Setting.ExportEffectTargetList),"Update asset override list","After loading a city, updates Soundpacks/AssetOverrides.json. This reference list contains discovered assets and original clips. Configure playback in a soundpack manifest; paths in this list are not applied automatically.")) yield return entry;
            foreach(var entry in Option(nameof(Setting.SelectedSirenSoundpack),"Vehicle Sirens","Select a soundpack independently of vehicle running sounds. Default Game Sounds restores original audio.")) yield return entry;
            foreach(var entry in Option(nameof(Setting.SelectedTrainArrivalSoundpack),"Train Arrival Jingles","Select a soundpack independently of vehicle running sounds. Default Game Sounds restores original audio.")) yield return entry;
            foreach(var entry in Option(nameof(Setting.SelectedBuildingSoundpack),"Building Effects","Select a soundpack independently of vehicle running sounds. Default Game Sounds restores original audio.")) yield return entry;
            foreach(var entry in Option(nameof(Setting.SelectedStationAmbientSoundpack),"Station Ambience","Select a soundpack independently of vehicle running sounds. Default Game Sounds restores original audio.")) yield return entry;
        }

        public void Unload() { }
    }
}


