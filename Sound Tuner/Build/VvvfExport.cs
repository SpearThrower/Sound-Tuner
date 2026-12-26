using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Sound_Tuner
{
    // Built into obj only. No Unity or game assemblies are loaded by the exporter.
    internal static partial class VvvfPatternCatalog
    {
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length != 1 && args.Length != 3)
                    throw new ArgumentException("Expected project JSON and optionally installed JSON and previous bundle.");
                bool deploy = args.Length == 3;
                string path = deploy ? args[1] : args[0];
                string original = File.Exists(path) ? File.ReadAllText(path) : null;
                JObject incoming = JObject.Parse(deploy ? File.ReadAllText(args[0]) : CreateDefaultDocument().ToString());
                var definitions = Index(incoming, true);
                JObject document = string.IsNullOrWhiteSpace(original)
                    ? new JObject { ["version"] = 1, ["patterns"] = new JArray() }
                    : JObject.Parse(original);
                var current = Index(document, false);
                string prior = deploy && File.Exists(args[2]) ? File.ReadAllText(args[2]) : null;
                var previous = string.IsNullOrWhiteSpace(prior) ? null : Index(JObject.Parse(prior), false);

                bool changed = false;
                foreach (var pair in definitions)
                {
                    if (!current.TryGetValue(pair.Key, out var profile))
                    {
                        ((JArray)document["patterns"]).Add(pair.Value.DeepClone());
                        changed = true;
                        continue;
                    }
                    // A local edit takes precedence over a changed bundle. Compare before copying Resources.
                    if (deploy && (previous == null || !previous.TryGetValue(pair.Key, out var old)
                        || !JToken.DeepEquals(profile, old))) continue;
                    var updated = (JObject)profile.DeepClone();
                    foreach (var field in pair.Value.Properties()) updated[field.Name] = field.Value.DeepClone();
                    if (pair.Value["decelerationPitchBands"] == null) updated.Remove("decelerationPitchBands");
                    if (JToken.DeepEquals(updated, profile)) continue;
                    profile.Replace(updated);
                    changed = true;
                }
                if (!deploy) Index(document, true);
                if (changed)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllText(temp, document.ToString() + Environment.NewLine);
                        if (original == null) File.Move(temp, path);
                        else
                        {
                            if (File.ReadAllText(path) != original) throw new IOException("Catalog changed during export.");
                            File.Replace(temp, path, path + ".bak");
                        }
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                    Console.WriteLine("Updated VVVF patterns in " + path);
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("VVVF catalog export failed: " + ex.Message);
                return 1;
            }
        }

        private static Dictionary<string, JObject> Index(JObject root, bool validate)
        {
            if ((int?)root["version"] != 1 || !(root["patterns"] is JArray patterns))
                throw new InvalidDataException("Expected a version 1 VVVF catalog.");
            var index = new Dictionary<string, JObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var token in patterns)
            {
                if (!(token is JObject profile) || string.IsNullOrWhiteSpace((string)profile["id"]))
                    throw new InvalidDataException("Missing VVVF pattern id.");
                string id = ((string)profile["id"]).Trim();
                if (index.ContainsKey(id)) throw new InvalidDataException("Duplicate VVVF pattern id " + id);
                if (validate && !IsRetiredPattern(id))
                {
                    if (string.IsNullOrWhiteSpace((string)profile["displayName"]))
                        throw new InvalidDataException("Missing displayName for " + id);
                    var braking = profile["decelerationPitchBands"];
                    if (!TryReadPitchBands(profile["pitchBands"], out _, out var error)
                        || (braking != null && braking.Type != JTokenType.Null && !TryReadPitchBands(braking, out _, out error)))
                        throw new InvalidDataException(id + " - " + error);
                }
                index.Add(id, profile);
            }
            return index;
        }
    }
}
