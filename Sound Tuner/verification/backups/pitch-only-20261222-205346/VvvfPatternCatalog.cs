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
        internal float CarrierHz;
        internal Point[] Acceleration;
        internal Point[] Deceleration;
        internal PitchBand[] PitchBands;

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

        internal struct SampledState
        {
            internal float FrequencyHz;
            internal float CarrierHz;
            internal int SyncPulses; // 0 = Asynchronous, >0 = Synchronous pulse count (18, 12, 9, 7, 5, 3, 1)
            internal float Modulation; // Modulation index (0.0 ~ 1.0+, >1.0 for overmodulation / 1-pulse)
        }

        // Normalize the selected curve to the original recording at 35 km/h.
        internal float PitchRatio(float speedKmh, float acceleration)
        {
            if (PitchBands != null && PitchBands.Length > 0)
            {
                float speed = float.IsNaN(speedKmh) || float.IsInfinity(speedKmh) ? 0f : Math.Max(0f, speedKmh);
                // Each band includes its start and excludes its end.
                for (int i = 0; i < PitchBands.Length; i++)
                    if (speed < PitchBands[i].EndKmh) return PitchBands[i].At(speed);
                return PitchBands[PitchBands.Length - 1].EndMultiplier;
            }
            float reference = Frequency(35f, acceleration);
            float current = Frequency(speedKmh, acceleration);
            if (float.IsNaN(reference) || float.IsInfinity(reference) || reference <= 0f
                || float.IsNaN(current) || float.IsInfinity(current)) return 1f;
            return Math.Max(0.01f, Math.Min(3f, current / reference));
        }

        internal void GetPitchBounds(out float minimum, out float maximum)
        {
            minimum = maximum = 1f;
            if (PitchBands != null && PitchBands.Length > 0)
            {
                foreach (var band in PitchBands)
                {
                    minimum = Math.Min(minimum, Math.Min(band.StartMultiplier, band.EndMultiplier));
                    maximum = Math.Max(maximum, Math.Max(band.StartMultiplier, band.EndMultiplier));
                }
                return;
            }
            foreach (var curve in new[] { Acceleration, Deceleration })
            {
                if (curve == null) continue;
                float reference = Evaluate(35f, ReferenceEquals(curve, Deceleration) ? -1f : 0f).FrequencyHz;
                if (reference <= 0f) continue;
                foreach (var point in curve)
                {
                    float ratio = Math.Max(0.01f, Math.Min(3f, point.FrequencyHz / reference));
                    minimum = Math.Min(minimum, ratio);
                    maximum = Math.Max(maximum, ratio);
                }
            }
        }
        internal float Frequency(float speedKmh, float acceleration)
        {
            return Evaluate(speedKmh, acceleration).FrequencyHz;
        }

        internal SampledState Evaluate(float speedKmh, float acceleration)
        {
            if (float.IsNaN(speedKmh) || float.IsInfinity(speedKmh)) speedKmh = 0f;
            else speedKmh = Math.Max(0f, Math.Min(400f, speedKmh));
            if (float.IsNaN(acceleration) || float.IsInfinity(acceleration)) acceleration = 0f;
            Point[] points = acceleration < -0.15f ? Deceleration : Acceleration;
            if (points == null || points.Length == 0)
            {
                return new SampledState
                {
                    FrequencyHz = 8f,
                    CarrierHz = CarrierHz > 0f ? CarrierHz : 400f,
                    SyncPulses = 0,
                    Modulation = 0.5f
                };
            }

            if (speedKmh <= points[0].SpeedKmh)
                return ToState(points[0], 0f, points[0]);

            for (int i = 1; i < points.Length; i++)
            {
                if (speedKmh > points[i].SpeedKmh) continue;
                Point low = points[i - 1];
                Point high = points[i];
                float range = high.SpeedKmh - low.SpeedKmh;
                float t = range <= 0f ? 0f : (speedKmh - low.SpeedKmh) / range;
                return ToState(low, t, high);
            }

            Point last = points[points.Length - 1];
            return ToState(last, 0f, last);
        }

        private SampledState ToState(Point low, float t, Point high)
        {
            float freq = low.FrequencyHz + (high.FrequencyHz - low.FrequencyHz) * t;
            float mod = low.Modulation + (high.Modulation - low.Modulation) * t;

            int syncPulses = low.SyncPulses;
            float lowCarrier = low.CarrierHz > 0f ? low.CarrierHz : CarrierHz;
            float highCarrier = high.CarrierHz > 0f ? high.CarrierHz : CarrierHz;
            // Interpolate asynchronous carrier points. Pulse-mode transitions remain discrete.
            float carrier = syncPulses > 0
                ? freq * syncPulses
                : lowCarrier + (high.SyncPulses == 0 ? (highCarrier - lowCarrier) * t : 0f);

            return new SampledState
            {
                FrequencyHz = freq,
                CarrierHz = carrier,
                SyncPulses = syncPulses,
                Modulation = mod
            };
        }

        internal struct Point
        {
            internal float SpeedKmh;
            internal float FrequencyHz;
            internal float CarrierHz;
            internal int SyncPulses;
            internal float Modulation;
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

        // Retired stock IDs may still occur in saved settings or older pattern files.
        internal static bool IsRetiredPattern(string id) =>
            string.Equals(id, "siemens-gto-keikyu", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, "siemens-gto-e501", StringComparison.OrdinalIgnoreCase);

        internal static string NormalizeId(string id) =>
            string.IsNullOrWhiteSpace(id) || IsRetiredPattern(id) ? "generic-pwm" : id;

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
            if (s_patterns.TryGetValue("generic-pwm", out pattern)) return pattern;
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
                        File.WriteAllText(FilePath, DefaultJson);
                    }
                    else if (string.IsNullOrWhiteSpace(File.ReadAllText(FilePath)))
                    {
                        // Empty user files are common after interrupted deployment; seed a valid
                        // default document before parsing so this is not logged as malformed JSON.
                        File.WriteAllText(FilePath, DefaultJson);
                    }
                    JObject root = JObject.Parse(File.ReadAllText(FilePath));
                    if ((int?)root["version"] != 1 || !(root["patterns"] is JArray array))
                        throw new InvalidDataException("VVVFPatterns.json must contain version 1 and a patterns array.");

                    foreach (JToken token in array)
                    {
                        if (!(token is JObject item)) continue;
                        try
                        {
                            string id = (string)item["id"];
                            string name = (string)item["displayName"];
                            float carrier = (float?)item["carrierHz"] ?? 400f;
                            if (IsRetiredPattern(id)) continue;
                            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)
                                || !IsFinite(carrier) || carrier < 80f || carrier > 8000f)
                            {
                                Mod.DiagnosticWarning("Skipping VVVF pattern with invalid id, displayName, or carrierHz.");
                                continue;
                            }

                            VvvfPattern.Point[] acceleration = null, deceleration = null;
                            VvvfPattern.PitchBand[] pitchBands = null;
                            if (item["pitchBands"] != null)
                            {
                                if (!TryReadPitchBands(item["pitchBands"], out pitchBands, out string bandError))
                                {
                                    Mod.DiagnosticWarning("Skipping VVVF pattern '" + id + "': " + bandError);
                                    continue;
                                }
                            }
                            else
                            {
                                bool validAcceleration = TryReadCurve(item["acceleration"], carrier,
                                    out acceleration, out string accelerationError);
                                bool validDeceleration = TryReadCurve(item["deceleration"], carrier,
                                    out deceleration, out string decelerationError);
                                if (!validAcceleration || !validDeceleration)
                                {
                                    Mod.DiagnosticWarning("Skipping VVVF pattern '" + id + "': " +
                                        (!validAcceleration ? accelerationError : decelerationError) + ".");
                                    continue;
                                }
                            }
                            var pattern = new VvvfPattern
                            {
                                Id = id.Trim(),
                                DisplayName = name.Trim(),
                                CarrierHz = carrier,
                                Acceleration = acceleration,
                                Deceleration = deceleration,
                                PitchBands = pitchBands
                            };
                            UpgradeStockHyundai(pattern);
                            s_patterns[pattern.Id] = pattern;
                        }
                        catch (Exception patternError)
                        {
                            Mod.DiagnosticWarning("Skipping malformed VVVF pattern entry: " + patternError.GetBaseException().Message);
                        }
                    }

                    if (!s_patterns.ContainsKey("generic-pwm"))
                        s_patterns["generic-pwm"] = CreateDefault();
                    if (!s_patterns.ContainsKey("hyundai-rotem-igbt"))
                        s_patterns["hyundai-rotem-igbt"] = CreateHyundaiRotem();

                    if (s_patterns.Count == 0) throw new InvalidDataException("No valid VVVF patterns were found.");
                }
                catch (Exception ex)
                {
                    Mod.DiagnosticWarning("VVVF pattern catalog is invalid; using built-in patterns: " + ex.Message);
                    s_patterns.Clear();
                    s_patterns["generic-pwm"] = CreateDefault();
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
                || pattern.PitchBands == null || pattern.PitchBands.Length != 4) return;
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
        private static bool TryReadCurve(JToken token, float defaultCarrier,
            out VvvfPattern.Point[] points, out string error)
        {
            points = Array.Empty<VvvfPattern.Point>();
            error = null;
            if (!(token is JArray array))
            {
                error = "curve must be an array";
                return false;
            }

            var result = new List<VvvfPattern.Point>(array.Count);
            foreach (JToken curveToken in array)
            {
                if (!(curveToken is JObject item))
                {
                    error = "curve entries must be objects";
                    return false;
                }

                float speed = (float?)item["speedKmh"] ?? -1f;
                float hz = (float?)item["frequencyHz"] ?? -1f;
                float carrier = (float?)item["carrierHz"] ?? defaultCarrier;
                int syncPulses = (int?)item["syncPulses"] ?? 0;
                float modulation = (float?)item["modulation"] ?? 0.85f;

                if (!IsFinite(speed) || speed < 0f || speed > 400f
                    || !IsFinite(hz) || hz < 0.5f || hz > 250f
                    || !IsFinite(carrier) || carrier < 0f || carrier > 8000f
                    || !IsFinite(modulation) || modulation < 0f || modulation > 1.35f
                    || (syncPulses != 0 && syncPulses != 1 && syncPulses != 3 && syncPulses != 5
                        && syncPulses != 7 && syncPulses != 9 && syncPulses != 12 && syncPulses != 18))
                {
                    error = "curve point is outside supported speed/frequency/carrier/pulse/modulation ranges";
                    return false;
                }

                result.Add(new VvvfPattern.Point
                {
                    SpeedKmh = speed,
                    FrequencyHz = hz,
                    CarrierHz = carrier,
                    SyncPulses = syncPulses,
                    Modulation = modulation
                });
            }

            result.Sort((a, b) => a.SpeedKmh.CompareTo(b.SpeedKmh));
            if (result.Count < 2)
            {
                error = "curve needs at least two valid points";
                return false;
            }
            for (int i = 1; i < result.Count; i++)
            {
                if (result[i].SpeedKmh <= result[i - 1].SpeedKmh)
                {
                    error = "speedKmh values must be unique and strictly increasing";
                    return false;
                }
            }

            points = result.ToArray();
            return true;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static VvvfPattern CreateHyundaiRotem() => new VvvfPattern
        {
            Id = "hyundai-rotem-igbt",
            DisplayName = "Hyundai Rotem IGBT",
            CarrierHz = 400f,
            PitchBands = new[]
            {
                new VvvfPattern.PitchBand { StartKmh = 0f, EndKmh = 30f, StartMultiplier = 0.8f, EndMultiplier = 0.8f },
                new VvvfPattern.PitchBand { StartKmh = 30f, EndKmh = 70f, StartMultiplier = 0.5f, EndMultiplier = 1.2f },
                new VvvfPattern.PitchBand { StartKmh = 70f, EndKmh = 200f, StartMultiplier = 1f, EndMultiplier = 1.5f },
                new VvvfPattern.PitchBand { StartKmh = 200f, EndKmh = float.PositiveInfinity, StartMultiplier = 1.5f, EndMultiplier = 1.5f }
            }
        };
        private static VvvfPattern CreateDefault() => new VvvfPattern
        {
            Id = "generic-pwm",
            DisplayName = "Generic PWM",
            CarrierHz = 1250f,
            Acceleration = new[]
            {
                new VvvfPattern.Point { SpeedKmh = 0, FrequencyHz = 7, CarrierHz = 1250f, SyncPulses = 0, Modulation = 0.2f },
                new VvvfPattern.Point { SpeedKmh = 120, FrequencyHz = 95, CarrierHz = 1250f, SyncPulses = 0, Modulation = 0.9f }
            },
            Deceleration = new[]
            {
                new VvvfPattern.Point { SpeedKmh = 0, FrequencyHz = 5, CarrierHz = 1250f, SyncPulses = 0, Modulation = 0.2f },
                new VvvfPattern.Point { SpeedKmh = 120, FrequencyHz = 80, CarrierHz = 1250f, SyncPulses = 0, Modulation = 0.9f }
            }
        };

        private const string DefaultJson = @"{
  ""version"": 1,
  ""patterns"": [
    {
      ""id"": ""generic-pwm"",
      ""displayName"": ""Generic PWM"",
      ""carrierHz"": 1250,
      ""acceleration"": [
        {
          ""speedKmh"": 0,
          ""frequencyHz"": 7
        },
        {
          ""speedKmh"": 120,
          ""frequencyHz"": 95
        }
      ],
      ""deceleration"": [
        {
          ""speedKmh"": 0,
          ""frequencyHz"": 5
        },
        {
          ""speedKmh"": 120,
          ""frequencyHz"": 80
        }
      ]
    },
    {
      ""id"": ""hyundai-rotem-igbt"",
      ""displayName"": ""Hyundai Rotem IGBT"",
      ""pitchBands"": [
        {
          ""startKmh"": 0,
          ""endKmh"": 30,
          ""startMultiplier"": 0.8,
          ""endMultiplier"": 0.8
        },
        {
          ""startKmh"": 30,
          ""endKmh"": 70,
          ""startMultiplier"": 0.5,
          ""endMultiplier"": 1.2
        },
        {
          ""startKmh"": 70,
          ""endKmh"": 200,
          ""startMultiplier"": 1.0,
          ""endMultiplier"": 1.5
        },
        {
          ""startKmh"": 200,
          ""startMultiplier"": 1.5,
          ""endMultiplier"": 1.5
        }
      ]
    }
  ]
}";
    }
}
