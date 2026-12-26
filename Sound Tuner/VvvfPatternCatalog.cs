using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Sound_Tuner
{
    internal sealed class VvvfPattern
    {
        internal string Id;
        internal string DisplayName;
        internal PitchBand[] PitchBands;
        internal PitchBand[] DecelerationPitchBands = null;

        internal struct PitchBand
        {
            internal float StartKmh, EndKmh, StartMultiplier, EndMultiplier;
        }

        internal void GetPitchBounds(out float minimum, out float maximum)
        {
            minimum = maximum = PitchBands != null && PitchBands.Length != 0 ? PitchBands[0].StartMultiplier : 1f;
            foreach (var bands in new[] { PitchBands, DecelerationPitchBands })
            {
                if (bands == null) continue;
                foreach (var band in bands)
                {
                    minimum = Math.Min(minimum, Math.Min(band.StartMultiplier, band.EndMultiplier));
                    maximum = Math.Max(maximum, Math.Max(band.StartMultiplier, band.EndMultiplier));
                }
            }
        }
    }

    internal static partial class VvvfPatternCatalog
    {
#if !VVVF_EXPORT
        private static readonly Dictionary<string, VvvfPattern> s_patterns =
            new Dictionary<string, VvvfPattern>(StringComparer.OrdinalIgnoreCase);
        private static volatile bool s_loaded;
        private static int s_version;
        private static readonly object s_lock = new object();
        private static string FilePath => Path.Combine(Mod.LocalSoundpacksPath, "VVVFPatterns.json");
        private static string BundledPath => string.IsNullOrWhiteSpace(Mod.ModInstallPath)
            ? null : Path.Combine(Mod.ModInstallPath, "Resources", "SoundTuner.VVVFPatterns.json");

        // User definitions take precedence over bundled definitions with the same ID.
        internal static void MergeBundledPatterns(JArray userPatterns, JArray bundledPatterns)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JToken token in userPatterns)
                if (token is JObject item && !string.IsNullOrWhiteSpace((string)item["id"]))
                    ids.Add(((string)item["id"]).Trim());
            foreach (JToken token in bundledPatterns)
                if (token is JObject item && !string.IsNullOrWhiteSpace((string)item["id"])
                    && !IsRetiredPattern(((string)item["id"]).Trim()) && ids.Add(((string)item["id"]).Trim()))
                    userPatterns.Add(item.DeepClone());
        }

        private static bool AddBundledPatterns(JArray userPatterns)
        {
            string path = BundledPath;
            if (path == null || !File.Exists(path)) return false;
            try
            {
                JObject bundled = JObject.Parse(File.ReadAllText(path));
                if ((int?)bundled["version"] != 1 || !(bundled["patterns"] is JArray patterns)) return false;
                var valid = new JArray();
                foreach (JToken token in patterns)
                {
                    if (!(token is JObject item) || string.IsNullOrWhiteSpace((string)item["id"])
                        || string.IsNullOrWhiteSpace((string)item["displayName"])
                        || !TryReadPitchBands(item["pitchBands"], out _, out _)) continue;
                    if (item["decelerationPitchBands"] != null && item["decelerationPitchBands"].Type != JTokenType.Null
                        && !TryReadPitchBands(item["decelerationPitchBands"], out _, out _)) continue;
                    valid.Add(item.DeepClone());
                }
                int count = userPatterns.Count;
                MergeBundledPatterns(userPatterns, valid);
                return userPatterns.Count != count;
            }
            catch (Exception ex)
            {
                Mod.DiagnosticWarning("Bundled VVVF patterns could not be read: " + ex.Message);
                return false;
            }
        }

        private static void SaveMergedPatterns(JObject root, string originalText)
        {
            string temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                // Leave a concurrently edited file untouched.
                if (File.ReadAllText(FilePath) != originalText) return;
                File.WriteAllText(temp, root.ToString());
                File.Replace(temp, FilePath, FilePath + ".bak");
            }
            catch (Exception ex)
            {
                Mod.DiagnosticWarning("Merged VVVF patterns could not be saved: " + ex.Message);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
            }
        }

        internal static string NormalizeId(string id)
        {
            string normalized = id?.Trim();
            return string.IsNullOrEmpty(normalized) || IsRetiredPattern(normalized) ? "hyundai-rotem-igbt" : normalized;
        }

        internal static int GetVersion()
        {
            lock (s_lock) { EnsureLoaded(); return s_version; }
        }

        internal static string[] GetIds()
        {
            lock (s_lock)
            {
                EnsureLoaded();
                var ids = new List<string>(s_patterns.Keys);
                ids.Sort(StringComparer.OrdinalIgnoreCase);
                return ids.ToArray();
            }
        }

        internal static string GetName(string id)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                return s_patterns.TryGetValue(id ?? "", out var pattern) ? pattern.DisplayName : id;
            }
        }

        internal static VvvfPattern Get(string id)
        {
            lock (s_lock)
            {
                EnsureLoaded();
                if (s_patterns.TryGetValue(id ?? "", out var pattern)) return pattern;
                if (s_patterns.TryGetValue("hyundai-rotem-igbt", out pattern)) return pattern;
                foreach (var item in s_patterns.Values) return item;
                return null;
            }
        }

        internal static void Refresh()
        {
            lock (s_lock)
            {
                s_loaded = false;
                s_patterns.Clear();
                unchecked { s_version++; }
            }
            EnsureLoaded();
        }

        private static void EnsureLoaded()
        {
            if (s_loaded) return;
            lock (s_lock)
            {
                if (s_loaded) return;
                try
                {
                    Directory.CreateDirectory(Mod.LocalSoundpacksPath);
                    string originalText = File.Exists(FilePath) ? File.ReadAllText(FilePath) : null;
                    if (string.IsNullOrWhiteSpace(originalText))
                    {
                        string bundle = BundledPath;
                        originalText = File.Exists(bundle) ? File.ReadAllText(bundle) : null;
                        if (string.IsNullOrWhiteSpace(originalText)) originalText = CreateDefaultDocument().ToString();
                        File.WriteAllText(FilePath, originalText);
                    }
                    JObject root = JObject.Parse(originalText);
                    if ((int?)root["version"] != 1 || !(root["patterns"] is JArray array))
                        throw new InvalidDataException("VVVFPatterns.json must contain version 1 and a patterns array.");

                    if (AddBundledPatterns(array)) SaveMergedPatterns(root, originalText);
                    RegisterProfiles(array, FilePath);
                }
                catch (Exception ex)
                {
                    Mod.DiagnosticWarning("VVVF pattern catalog is invalid; using built-in patterns: " + ex.Message);
                    s_patterns.Clear();
                }
                foreach (var pattern in CreateDefaults())
                    if (!s_patterns.ContainsKey(pattern.Id)) s_patterns.Add(pattern.Id, pattern);
                LoadPackProfiles();
                s_loaded = true;
            }
        }

        private static void LoadPackProfiles()
        {
            // Use the audio catalog's deduplicated local and PDX roots. Never copy pack data to the user file.
            var packs = SoundpackCatalog.GetVvvfPacks();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pack in packs)
                if (!names.Add(pack.Name)) ambiguous.Add(pack.Name);

            foreach (var pack in packs)
            {
                try
                {
                    var root = JObject.Parse(File.ReadAllText(pack.VvvfPath));
                    if ((int?)root["version"] != 1 || !(root["patterns"] is JArray profiles))
                        throw new InvalidDataException("Expected version 1 and a patterns array.");
                    var label = ambiguous.Contains(pack.Name) ? pack.Name + " / " + pack.VvvfScope : pack.Name;
                    RegisterProfiles(profiles, pack.VvvfPath, "pack/" + pack.VvvfScope + "/", label);
                }
                catch (Exception ex)
                {
                    Mod.DiagnosticWarning("Skipping VVVF file '" + pack.VvvfPath + "': " + ex.GetBaseException().Message);
                }
            }
        }

        private static void RegisterProfiles(JArray profiles, string path, string prefix = null, string label = null)
        {
            foreach (JToken token in profiles)
            {
                if (!(token is JObject item)) continue;
                try
                {
                    string id = ((string)item["id"])?.Trim();
                    string name = ((string)item["displayName"])?.Trim();
                    if (IsRetiredPattern(id)) continue;
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name))
                        throw new InvalidDataException("Missing id or displayName.");
                    var braking = item["decelerationPitchBands"];
                    VvvfPattern.PitchBand[] decelerationBands = null;
                    if (!TryReadPitchBands(item["pitchBands"], out var bands, out var error)
                        || (braking != null && braking.Type != JTokenType.Null
                            && !TryReadPitchBands(braking, out decelerationBands, out error)))
                        throw new InvalidDataException(id + " - " + error);

                    if (prefix != null)
                    {
                        id = prefix + id;
                        if (s_patterns.ContainsKey(id))
                        {
                            Mod.DiagnosticWarning("Duplicate VVVF pattern '" + id + "' in " + path);
                            continue;
                        }
                        name += " [" + label + "]";
                    }
                    s_patterns[id] = new VvvfPattern
                    {
                        Id = id, DisplayName = name,
                        PitchBands = bands, DecelerationPitchBands = decelerationBands
                    };
                }
                catch (Exception ex)
                {
                    Mod.DiagnosticWarning("Skipping VVVF pattern in '" + path + "': " + ex.GetBaseException().Message);
                }
            }
        }

#endif
        internal static bool IsRetiredPattern(string id) =>
            string.Equals(id, "siemens-gto-keikyu", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "siemens-gto-e501", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "generic-pwm", StringComparison.OrdinalIgnoreCase);

        private static bool TryReadPitchBands(JToken token, out VvvfPattern.PitchBand[] bands, out string error)
        {
            bands = null;
            error = "pitchBands must be contiguous, start at 0, and end with an open band";
            if (!(token is JArray array) || array.Count == 0) return false;
            var result = new VvvfPattern.PitchBand[array.Count];
            float expectedStart = 0f;
            for (int i = 0; i < array.Count; i++)
            {
                if (!(array[i] is JObject item)) return false;
                float start = (float?)item["startKmh"] ?? -1f;
                bool open = item["endKmh"] == null || item["endKmh"].Type == JTokenType.Null;
                float end = open ? float.PositiveInfinity : (float)item["endKmh"];
                float from = (float?)item["startMultiplier"] ?? 0f;
                float to = (float?)item["endMultiplier"] ?? from;
                if (item["steps"] != null && (item["steps"].Type != JTokenType.Integer || (int)item["steps"] != 0))
                {
                    error = "Stepped pitch bands are no longer supported";
                    return false;
                }
                if (!IsFinite(start) || start != expectedStart || start < 0f || start > 400f
                    || (open != (i == array.Count - 1))
                    || (!open && (!IsFinite(end) || end <= start || end > 400f))
                    || !IsFinite(from) || !IsFinite(to) || from < 0.01f || from > 3f || to < 0.01f || to > 3f
                    || (open && from != to)) return false;
                result[i] = new VvvfPattern.PitchBand
                {
                    StartKmh = start, EndKmh = end, StartMultiplier = from, EndMultiplier = to
                };
                expectedStart = end;
            }
            bands = result;
            error = null;
            return true;
        }
        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        // Edit the built-in profiles here. The build and first-run recovery use the same objects.
        private static VvvfPattern[] CreateDefaults() => new[] { CreateHyundaiRotem(), CreateToshiba() };

        private static VvvfPattern.PitchBand Band(float start, float end, float from, float to) =>
            new VvvfPattern.PitchBand { StartKmh = start, EndKmh = end, StartMultiplier = from, EndMultiplier = to };

        private static VvvfPattern CreateHyundaiRotem() => new VvvfPattern
        {
            Id = "hyundai-rotem-igbt",
            DisplayName = "Hyundai Rotem IGBT",
            PitchBands = new[]
            {
                Band(0, 45, 1.0f, 1.0f),
                Band(45, 65, 1.0f, 1.2f),
                Band(65, 85, 1.2f, 1.2f),
                Band(85, 205, 1.0f, 1.7f),
                Band(205, float.PositiveInfinity, 1.7f, 1.7f)
            }
        };

        private static VvvfPattern CreateToshiba() => new VvvfPattern
        {
            Id = "toshiba-igbt",
            DisplayName = "Toshiba IGBT",
            PitchBands = new[]
            {
                Band(0, 35, 0.4f, 0.4f),
                Band(35, 65, 0.4f, 0.7f),
                Band(65, 125, 0.65f, 1.2f),
                Band(125, 205, 1.2f, 1.7f),
                Band(205, float.PositiveInfinity, 1.7f, 1.7f)
            }
        };

        internal static JObject CreateDefaultDocument()
        {
            var patterns = new JArray();
            foreach (var pattern in CreateDefaults())
            {
                var item = new JObject
                {
                    ["id"] = pattern.Id, ["displayName"] = pattern.DisplayName,
                    ["pitchBands"] = WriteBands(pattern.PitchBands)
                };
                if (pattern.DecelerationPitchBands != null)
                    item["decelerationPitchBands"] = WriteBands(pattern.DecelerationPitchBands);
                patterns.Add(item);
            }
            return new JObject { ["version"] = 1, ["patterns"] = patterns };
        }

        private static JToken Speed(float kmh) => (int)kmh == kmh ? (JToken)(int)kmh : kmh;

        private static JArray WriteBands(VvvfPattern.PitchBand[] bands)
        {
            var array = new JArray();
            foreach (var band in bands)
            {
                var item = new JObject { ["startKmh"] = Speed(band.StartKmh) };
                if (!float.IsPositiveInfinity(band.EndKmh))
                    item["endKmh"] = Speed(band.EndKmh);
                item["startMultiplier"] = band.StartMultiplier;
                item["endMultiplier"] = band.EndMultiplier;
                array.Add(item);
            }
            return array;
        }
    }
}
