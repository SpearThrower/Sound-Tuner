using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Sound_Tuner
{
    internal static class SoundpackMappingStore
    {

        private const string FileName = "SoundpackMappings.json";
        private static readonly object s_lock = new object();

        // Keys are AudioClip names, e.g. public_transportation_train_car_loop.
        private static readonly Dictionary<string, string> s_mappings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, CategoryState> s_categoryStates =
            new Dictionary<string, CategoryState>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> s_reportedCategoryMismatches =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool s_loaded;
        private static bool s_saveBlocked;

        /// <summary>
        /// Forces SoundpackMappings.json to be re-read from disk on next access.
        /// </summary>
        public static void Reload()
        {
            lock (s_lock)
            {
                s_loaded = false;
                s_saveBlocked = false;
                s_mappings.Clear();
                s_categoryStates.Clear();
                s_reportedCategoryMismatches.Clear();
            }

            EnsureLoaded();
        }

        public static bool ApplySoundpack(string category, string packId)
        {
            if (string.Equals(category, "BulletTrain", StringComparison.OrdinalIgnoreCase))
            {
                Mod.DiagnosticWarning("BulletTrain mappings are owner-specific and cannot be applied as global AudioClip replacements.");
                return false;
            }
            if (!SoundpackCatalog.IsKnownCategory(category))
            {
                Mod.DiagnosticWarning($"Unknown soundpack category: {category}");
                return false;
            }

            if (!SoundpackCatalog.TryGetPack(category, packId, out SoundpackCatalog.SoundpackInfo pack))
            {
                Mod.DiagnosticWarning($"Soundpack '{packId}' is not available for '{category}'.");
                return false;
            }

            SoundpackCatalog.SoundpackEntry[] entries = pack.Mappings
                .Where(item => item.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (entries.Length == 0 && (pack.SharedCategories.Contains(category)
                || pack.AssetRules.Any(rule => string.Equals(rule.AudioCategory, category, StringComparison.OrdinalIgnoreCase)))) return ClearCategory(category);
            if (entries.Length == 0)
            {
                Mod.DiagnosticWarning($"Soundpack '{pack.Name}' has no '{category}' mappings.");
                return false;
            }

            var staged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (SoundpackCatalog.SoundpackEntry entry in entries)
            {
                // Exact-owner entries are applied by LoadPackVehicles, against that
                // owner's discovered clips and selected subcategory. Never promote them
                // into the global map or reject the category's common entries.
                if (!string.IsNullOrEmpty(entry.VehicleTarget) || entry.RequiresObservedOwner) continue;
                if (!SoundpackCatalog.IsSupportedAudioKey(category, entry.AudioKey))
                {
                    Mod.DiagnosticError($"Unsupported AudioClip key '{entry.AudioKey}' for '{category}'.");
                    return false;
                }

                if (!TryNormalizeSoundFile(entry.RelativePath, out string normalizedPath))
                {
                    Mod.DiagnosticError($"Invalid/missing sound file: {entry.RelativePath}");
                    return false;
                }

                if (staged.ContainsKey(entry.AudioKey))
                {
                    Mod.DiagnosticError($"Duplicate AudioClip key '{entry.AudioKey}' in '{pack.Name}'.");
                    return false;
                }

                staged.Add(entry.AudioKey, normalizedPath);
            }

            EnsureLoaded();

            lock (s_lock)
            {
                if (s_categoryStates.TryGetValue(category, out CategoryState current) && current.PackId == pack.Id
                    && current.AudioKeys != null && current.AudioKeys.Count == staged.Count && current.AudioKeys.All(key => staged.ContainsKey(key))
                    && staged.All(item => s_mappings.TryGetValue(item.Key, out string value) && value == item.Value)) return true;

                Dictionary<string, string> oldMappings =
                    new Dictionary<string, string>(s_mappings, StringComparer.OrdinalIgnoreCase);
                Dictionary<string, CategoryState> oldStates = CloneCategoryStates();

                RemoveCategoryMappingsUnsafe(category);

                foreach (KeyValuePair<string, string> item in staged)
                    s_mappings[item.Key] = item.Value;

                s_categoryStates[category] = new CategoryState
                {
                    PackId = pack.Id,
                    AudioKeys = staged.Keys.ToList()
                };

                if (!SaveUnsafe())
                {
                    RestoreState(oldMappings, oldStates);
                    Mod.DiagnosticError($"Could not save soundpack '{pack.Name}'.");
                    return false;
                }

                Mod.DiagnosticInfo($"Applied soundpack '{pack.Name}' to '{category}'.");
                Mod.DiagnosticInfo($"Applied {staged.Count} AudioClip mapping(s).");
                if (Mod.DiagnosticsEnabled) foreach (KeyValuePair<string, string> item in staged)
                    Mod.DiagnosticInfo($"[Sound Tuner Mapping] {item.Key} -> {item.Value}");

                return true;
            }
        }

        public static bool ClearCategory(string category)
        {
            if (!SoundpackCatalog.IsKnownCategory(category))
                return false;

            EnsureLoaded();

            lock (s_lock)
            {
                Dictionary<string, string> oldMappings =
                    new Dictionary<string, string>(s_mappings, StringComparer.OrdinalIgnoreCase);
                Dictionary<string, CategoryState> oldStates = CloneCategoryStates();

                if (!s_categoryStates.ContainsKey(category) && !SoundpackCatalog.GetSupportedAudioKeys(category).Any(key => s_mappings.ContainsKey(key))) return true;
                RemoveCategoryMappingsUnsafe(category);
                s_categoryStates.Remove(category);

                if (!SaveUnsafe())
                {
                    RestoreState(oldMappings, oldStates);
                    return false;
                }

                Mod.DiagnosticInfo($"Restored default game sounds for '{category}'.");
                return true;
            }
        }

        // SoundTunerSystem must pass the AudioClip name to this method.
        public static bool TryGet(string audioKey, out string relativePath)
        {
            relativePath = string.Empty;

            if (string.IsNullOrWhiteSpace(audioKey))
                return false;

            EnsureLoaded();

            lock (s_lock)
            {
                string key = audioKey.Trim();
                if (!s_mappings.TryGetValue(key, out string value) || string.IsNullOrWhiteSpace(value)) return false;
                if (IsCategoryCompatibleGlobalMappingUnsafe(key, out string expectedCategory, out string recordedCategory))
                {
                    relativePath = value;
                    return true;
                }
                string diagnostic = key + "|" + recordedCategory;
                if (s_reportedCategoryMismatches.Add(diagnostic))
                    Mod.DiagnosticWarning("Ignoring global audio mapping with incompatible category provenance: audioKey=" + audioKey +
                        " recordedCategory=" + recordedCategory + " expectedCategory=" + expectedCategory);

                return false;
            }
        }

        private static bool IsCategoryCompatibleGlobalMappingUnsafe(string audioKey, out string expectedCategory, out string recordedCategory)
        {
            expectedCategory = null;
            recordedCategory = null;
            if (!SoundpackCatalog.TryGetSupportedAudioKeyCategory(audioKey, out expectedCategory)) return true;
            bool categoryRecorded = false;
            foreach (KeyValuePair<string, CategoryState> pair in s_categoryStates)
            {
                if (pair.Value?.AudioKeys == null || !pair.Value.AudioKeys.Contains(audioKey, StringComparer.OrdinalIgnoreCase)) continue;
                categoryRecorded = true;
                if (!pair.Key.Equals(expectedCategory, StringComparison.OrdinalIgnoreCase))
                {
                    recordedCategory = pair.Key;
                    return false;
                }
            }
            if (!categoryRecorded) recordedCategory = "unknown";
            return categoryRecorded;
        }

        /// <summary>
        /// Returns the unique files referenced by the currently active soundpack mappings.
        /// The returned paths are absolute so they can point into subscribed mod folders.
        /// </summary>
        public static string[] GetMappedSoundFiles()
        {
            EnsureLoaded();

            lock (s_lock)
            {
                return s_mappings.Values
                    .Where(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }

        // Kept for compatibility with older callers; the key is now an AudioClip name.
        public static bool Set(string audioKey, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(audioKey)
                || !TryNormalizeSoundFile(relativePath, out string normalizedPath))
            {
                return false;
            }

            EnsureLoaded();
            lock (s_lock)
            {
                var oldMappings = new Dictionary<string, string>(s_mappings, StringComparer.OrdinalIgnoreCase);
                var oldStates = CloneCategoryStates();
                string key = audioKey.Trim();
                s_mappings[key] = normalizedPath;
                if (SoundpackCatalog.TryGetSupportedAudioKeyCategory(key, out string category))
                {
                    if (!s_categoryStates.TryGetValue(category, out var state))
                        s_categoryStates[category] = state = new CategoryState { AudioKeys = new List<string>() };
                    if (state.AudioKeys == null) state.AudioKeys = new List<string>();
                    if (!state.AudioKeys.Contains(key, StringComparer.OrdinalIgnoreCase)) state.AudioKeys.Add(key);
                }
                if (SaveUnsafe()) return true;
                RestoreState(oldMappings, oldStates);
                return false;
            }
        }

        private static void RemoveCategoryMappingsUnsafe(string category)
        {
            if (s_categoryStates.TryGetValue(category, out CategoryState previous)
                && previous.AudioKeys != null)
            {
                foreach (string key in previous.AudioKeys)
                {
                    if (!string.IsNullOrWhiteSpace(key))
                        s_mappings.Remove(key);
                }
            }

            // Remove all known keys for the category, including stale keys from older packs.
            foreach (string key in SoundpackCatalog.GetSupportedAudioKeys(category))
                s_mappings.Remove(key);
        }

        private static void EnsureLoaded()
        {
            lock (s_lock)
            {
                if (s_loaded)
                    return;

                s_loaded = true;
                string path = GetStorePath();
                bool migrate = false;
                if (path != null && !File.Exists(path) && !string.IsNullOrWhiteSpace(Mod.ModInstallPath))
                {
                    string legacy = Path.Combine(Mod.ModInstallPath, FileName);
                    if (File.Exists(legacy)) { path = legacy; migrate = true; }
                }
                if (path == null || !File.Exists(path)) return;

                try
                {
                    using (FileStream stream = File.OpenRead(path))
                    {
                        MappingDocument document = (MappingDocument)new DataContractJsonSerializer(
                            typeof(MappingDocument)).ReadObject(stream);

                        if (document == null) throw new InvalidDataException("Empty mapping document.");

                        if (document.Mappings != null)
                        {
                            foreach (SoundpackMapping item in document.Mappings)
                            {
                                if (item == null)
                                    continue;

                                // Read the new audioKey field or the legacy prefabName field.
                                string key = !string.IsNullOrWhiteSpace(item.AudioKey)
                                    ? item.AudioKey
                                    : item.PrefabName;

                                if (string.IsNullOrWhiteSpace(key)
                                    || !TryNormalizeSoundFile(item.SoundFile, out string normalized))
                                {
                                    continue;
                                }

                                s_mappings[key.Trim()] = normalized;
                            }
                        }

                        if (document.Categories != null)
                        {
                            foreach (CategoryMappingRecord item in document.Categories)
                            {
                                if (item == null || !SoundpackCatalog.IsKnownCategory(item.Category))
                                    continue;

                                s_categoryStates[item.Category] = new CategoryState
                                {
                                    PackId = item.PackId,
                                    AudioKeys = item.AudioKeys ?? new List<string>()
                                };
                            }
                        }
                    }
                    if (migrate) SaveUnsafe();
                }
                catch (Exception exception)
                {
                    s_saveBlocked = true;
                    s_mappings.Clear();
                    s_categoryStates.Clear();
                    Mod.DiagnosticWarning($"Could not load soundpack mappings; saving is blocked until reload: {exception.Message}");
                }
            }
        }

        private static bool SaveUnsafe()
        {
            string path = GetStorePath();
            if (path == null || s_saveBlocked) return false;
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (string.IsNullOrWhiteSpace(directory))
                    return false;

                Directory.CreateDirectory(directory);

                MappingDocument document = new MappingDocument
                {
                    Mappings = s_mappings
                        .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(item => new SoundpackMapping
                        {
                            AudioKey = item.Key,
                            SoundFile = item.Value
                        })
                        .ToList(),
                    Categories = s_categoryStates
                        .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(item => new CategoryMappingRecord
                        {
                            Category = item.Key,
                            PackId = item.Value.PackId,
                            AudioKeys = item.Value.AudioKeys ?? new List<string>()
                        })
                        .ToList()
                };

                using (FileStream stream = File.Create(temporary))
                {
                    new DataContractJsonSerializer(typeof(MappingDocument)).WriteObject(stream, document);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                return true;
            }
            catch (Exception exception)
            {
                Mod.DiagnosticError($"Could not save soundpack mappings: {exception.Message}");
                return false;
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    try { File.Delete(temporary); } catch (IOException) { }
                }
            }
        }

        private static Dictionary<string, CategoryState> CloneCategoryStates()
        {
            var clone = new Dictionary<string, CategoryState>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, CategoryState> item in s_categoryStates)
            {
                clone[item.Key] = new CategoryState
                {
                    PackId = item.Value.PackId,
                    AudioKeys = item.Value.AudioKeys == null
                        ? new List<string>()
                        : new List<string>(item.Value.AudioKeys)
                };
            }

            return clone;
        }

        private static void RestoreState(
            Dictionary<string, string> mappings,
            Dictionary<string, CategoryState> states)
        {
            s_mappings.Clear();
            foreach (KeyValuePair<string, string> item in mappings)
                s_mappings[item.Key] = item.Value;

            s_categoryStates.Clear();
            foreach (KeyValuePair<string, CategoryState> item in states)
                s_categoryStates[item.Key] = item.Value;
        }

        private static bool TryNormalizeSoundFile(string value, out string normalizedPath)
        {
            normalizedPath = null;

            if (string.IsNullOrWhiteSpace(value))
                return false;

            string candidate = value.Trim();
            if (!Path.GetExtension(candidate).Equals(".ogg", StringComparison.OrdinalIgnoreCase))
                return false;

            try
            {
                if (!Path.IsPathRooted(candidate))
                    return false;

                string fullPath = Path.GetFullPath(candidate);
                if (!File.Exists(fullPath) || !SoundpackCatalog.IsAvailableSoundFile(fullPath))
                    return false;

                normalizedPath = fullPath;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string GetStorePath()
        {
            return Path.Combine(Mod.LocalSoundpacksPath, FileName);
        }

        private sealed class CategoryState
        {
            public string PackId { get; set; }
            public List<string> AudioKeys { get; set; }
        }

        [DataContract]
        private sealed class MappingDocument
        {
            [DataMember(Name = "mappings")]
            public List<SoundpackMapping> Mappings { get; set; }

            [DataMember(Name = "categories")]
            public List<CategoryMappingRecord> Categories { get; set; }
        }

        [DataContract]
        private sealed class SoundpackMapping
        {
            [DataMember(Name = "audioKey", EmitDefaultValue = false)]
            public string AudioKey { get; set; }

            [DataMember(Name = "prefabName", EmitDefaultValue = false)]
            public string PrefabName { get; set; }

            [DataMember(Name = "soundFile")]
            public string SoundFile { get; set; }
        }

        [DataContract]
        private sealed class CategoryMappingRecord
        {
            [DataMember(Name = "category")]
            public string Category { get; set; }

            [DataMember(Name = "packId")]
            public string PackId { get; set; }

            [DataMember(Name = "audioKeys")]
            public List<string> AudioKeys { get; set; }
        }


        internal static void AddEffectMappings(Dictionary<string, string> target)
        {
            foreach (string category in SoundpackCatalog.EffectCategories)
            {
                string selected = Mod.Settings?.EffectPack(category);
                if (string.IsNullOrEmpty(selected) || selected == Setting.DefaultPackId ||
                    !SoundpackCatalog.TryGetPack(category, selected, out var pack)) continue;
                foreach (var entry in pack.Mappings)
                    if (entry.Category == category && TryNormalizeSoundFile(entry.RelativePath, out string file))
                        target[entry.AudioKey] = file;
            }
            VehicleSoundSystem.AddAssetAudioEffectMappings(target);
            // AssetOverrides is a discovery reference; only explicit AssetAudioRules are applied.
        }
    }
}