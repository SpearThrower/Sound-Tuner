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
        internal PitchBand[] DecelerationPitchBands;

        internal struct PitchBand
        {
            internal float StartKmh, EndKmh, StartMultiplier, EndMultiplier;

            internal float At(float speed)
            {
                if (float.IsPositiveInfinity(EndKmh)) return StartMultiplier;
                float t = Math.Max(0f, Math.Min(1f, (speed - StartKmh) / (EndKmh - StartKmh)));
                return StartMultiplier + (EndMultiplier - StartMultiplier) * t;
            }
        }

        internal float PitchRatio(float speedKmh, float acceleration)
        {
            PitchBand[] bands = acceleration < -0.15f && DecelerationPitchBands != null
                ? DecelerationPitchBands : PitchBands;
            if (bands == null || bands.Length == 0) return 1f;
            float speed = float.IsNaN(speedKmh) || float.IsInfinity(speedKmh) ? 0f : Math.Max(0f, speedKmh);
            for (int i = 0; i < bands.Length; i++)
                if (speed < bands[i].EndKmh) return bands[i].At(speed);
            return bands[bands.Length - 1].EndMultiplier;
        }

        internal void GetPitchBounds(out float minimum, out float maximum)
        {
            minimum = maximum = 1f;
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

    internal static class VvvfPatternCatalog
    {
        private static readonly Dictionary<string, VvvfPattern> s_patterns =
            new Dictionary<string, VvvfPattern>(StringComparer.OrdinalIgnoreCase);
        private static bool s_loaded;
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
                    && ids.Add(((string)item["id"]).Trim()))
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
                    if (item["decelerationPitchBands"] != null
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
                File.Replace(temp, FilePath, FilePath + "." + Guid.NewGuid().ToString("N") + ".bak");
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

        // Retired stock IDs may still occur in saved settings or older pattern files.
        internal static bool IsRetiredPattern(string id) =>
            string.Equals(id, "siemens-gto-keikyu", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "siemens-gto-e501", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "generic-pwm", StringComparison.OrdinalIgnoreCase);

        internal static string NormalizeId(string id) =>
            string.IsNullOrWhiteSpace(id) || IsRetiredPattern(id) ? "hyundai-rotem-igbt" : id;

        internal static int GetVersion()
        {
            EnsureLoaded();
            return s_version;
        }

        internal static string[] GetIds()
        {
            EnsureLoaded();
            var ids = new List<string>(s_patterns.Keys);
            ids.Sort(StringComparer.OrdinalIgnoreCase);
            return ids.ToArray();
        }

        internal static string GetName(string id)
        {
            EnsureLoaded();
            return s_patterns.TryGetValue(id ?? "", out var pattern) ? pattern.DisplayName : id;
        }

        internal static VvvfPattern Get(string id)
        {
            EnsureLoaded();
            if (s_patterns.TryGetValue(id ?? "", out var pattern)) return pattern;
            if (s_patterns.TryGetValue("hyundai-rotem-igbt", out pattern)) return pattern;
            foreach (var item in s_patterns.Values) return item;
            return null;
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
                    if (!File.Exists(FilePath))
                    {
                        if (BundledPath != null && File.Exists(BundledPath)) File.Copy(BundledPath, FilePath, true);
                        else File.WriteAllText(FilePath, DefaultJson);
                    }
                    else if (string.IsNullOrWhiteSpace(File.ReadAllText(FilePath)))
                    {
                        // Empty user files are common after interrupted deployment; seed a valid
                        // default document before parsing so this is not logged as malformed JSON.
                        if (BundledPath != null && File.Exists(BundledPath)) File.Copy(BundledPath, FilePath, true);
                        else File.WriteAllText(FilePath, DefaultJson);
                    }
                    string originalText = File.ReadAllText(FilePath);
                    JObject root = JObject.Parse(originalText);
                    if ((int?)root["version"] != 1 || !(root["patterns"] is JArray array))
                        throw new InvalidDataException("VVVFPatterns.json must contain version 1 and a patterns array.");

                    if (AddBundledPatterns(array)) SaveMergedPatterns(root, originalText);
                    foreach (JToken token in array)
                    {
                        if (!(token is JObject item)) continue;
                        try
                        {
                            string id = (string)item["id"];
                            string name = (string)item["displayName"];
                            if (IsRetiredPattern(id)) continue;
                            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
                            {
                                Mod.DiagnosticWarning("Skipping VVVF pattern with invalid id or displayName.");
                                continue;
                            }
                            if (!TryReadPitchBands(item["pitchBands"], out var bands, out string error))
                            {
                                Mod.DiagnosticWarning("Skipping VVVF pattern '" + id + "': " + error);
                                continue;
                            }
                            VvvfPattern.PitchBand[] decelerationBands = null;
                            if (item["decelerationPitchBands"] != null
                                && !TryReadPitchBands(item["decelerationPitchBands"], out decelerationBands, out error))
                            {
                                Mod.DiagnosticWarning("Skipping VVVF pattern '" + id + "': " + error);
                                continue;
                            }
                            var pattern = new VvvfPattern
                            {
                                Id = id.Trim(), DisplayName = name.Trim(),
                                PitchBands = bands, DecelerationPitchBands = decelerationBands
                            };
                            UpgradeStockHyundai(pattern);
                            s_patterns[pattern.Id] = pattern;
                        }
                        catch (Exception patternError)
                        {
                            Mod.DiagnosticWarning("Skipping malformed VVVF pattern entry: " + patternError.GetBaseException().Message);
                        }
                    }

                    if (!s_patterns.ContainsKey("hyundai-rotem-igbt"))
                        s_patterns["hyundai-rotem-igbt"] = CreateHyundaiRotem();

                    if (s_patterns.Count == 0) throw new InvalidDataException("No valid VVVF patterns were found.");
                }
                catch (Exception ex)
                {
                    Mod.DiagnosticWarning("VVVF pattern catalog is invalid; using built-in patterns: " + ex.Message);
                    s_patterns.Clear();
                    s_patterns["hyundai-rotem-igbt"] = CreateHyundaiRotem();
                }
                s_loaded = true;
            }
        }

        // Calibrate stock Rotem thresholds for the reported 50/100 km/h plateau.
        // Upgrade only the exact stock values, without modifying the user's JSON.
        private static void UpgradeStockHyundai(VvvfPattern pattern)
        {
            if (pattern.Id != "hyundai-rotem-igbt" || pattern.DisplayName != "Hyundai Rotem IGBT"
                || pattern.DecelerationPitchBands != null || pattern.PitchBands == null || pattern.PitchBands.Length != 4) return;
            var b = pattern.PitchBands;
            if (b[0].StartKmh == 0f && b[0].EndKmh == 15f && b[0].StartMultiplier == 0.8f && b[0].EndMultiplier == 0.8f
                && b[1].StartKmh == 15f && b[1].EndKmh == 35f && b[1].StartMultiplier == 0.5f && b[1].EndMultiplier == 1.2f
                && b[2].StartKmh == 35f && b[2].EndKmh == 100f && b[2].StartMultiplier == 1f && b[2].EndMultiplier == 1.5f
                && b[3].StartKmh == 100f && float.IsPositiveInfinity(b[3].EndKmh)
                && b[3].StartMultiplier == 1.5f && b[3].EndMultiplier == 1.5f)
                pattern.PitchBands = CreateHyundaiRotem().PitchBands;
        }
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

        private static VvvfPattern CreateHyundaiRotem() => new VvvfPattern
        {
            Id = "hyundai-rotem-igbt",
            DisplayName = "Hyundai Rotem IGBT",
            PitchBands = new[]
            {
                new VvvfPattern.PitchBand { StartKmh = 0f, EndKmh = 30f, StartMultiplier = 0.8f, EndMultiplier = 0.8f },
                new VvvfPattern.PitchBand { StartKmh = 30f, EndKmh = 70f, StartMultiplier = 0.5f, EndMultiplier = 1.2f },
                new VvvfPattern.PitchBand { StartKmh = 70f, EndKmh = 200f, StartMultiplier = 1f, EndMultiplier = 1.5f },
                new VvvfPattern.PitchBand { StartKmh = 200f, EndKmh = float.PositiveInfinity, StartMultiplier = 1.5f, EndMultiplier = 1.5f }
            }
        };
        private const string DefaultJson = @"{
  ""version"": 1,
  ""patterns"": [
    {
      ""id"": ""hyundai-rotem-igbt"",
      ""displayName"": ""Hyundai Rotem IGBT"",
      ""pitchBands"": [
        {
          ""startKmh"": 0,
          ""endKmh"": 40,
          ""startMultiplier"": 0.75,
          ""endMultiplier"": 0.8
        },
        {
          ""startKmh"": 40,
          ""endKmh"": 100,
          ""startMultiplier"": 0.5,
          ""endMultiplier"": 1.2
        },
        {
          ""startKmh"": 100,
          ""endKmh"": 200,
          ""startMultiplier"": 1.0,
          ""endMultiplier"": 1.7
        },
        {
          ""startKmh"": 200,
          ""startMultiplier"": 1.7,
          ""endMultiplier"": 1.7
        }
      ]
    }
  ]
}";
    }
}
