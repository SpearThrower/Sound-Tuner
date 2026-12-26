using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace Sound_Tuner
{
    /// <summary>
    /// Discovers soundpacks in the Sound Tuner installation and in subscribed
    /// Paradox Mods. External soundpack mods use the flat layout:
    ///   <subscribed mod root>/<pack folder>/manifest.json
    /// The Sound Tuner project itself keeps local development packs under:
    ///   <Sound Tuner root>/Soundpacks/<pack folder>/manifest.json
    /// </summary>
    internal static class SoundpackCatalog
    {

        private const string SoundpacksFolderName = "Soundpacks";
        private const string ManifestFileName = "manifest.json";
        private const int SupportedManifestVersion = 1;

        private static readonly object s_lock = new object();
        private static readonly List<SoundpackInfo> s_packs = new List<SoundpackInfo>();
        private static readonly Dictionary<string,SoundpackInfo> s_packsById = new Dictionary<string,SoundpackInfo>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> s_validSoundFiles =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private struct AssetRuleIdentityIssue : IEquatable<AssetRuleIdentityIssue>
        {
            internal string PackId;
            internal string Owner;
            internal string RulePrefab;
            internal bool Ambiguous;

            public bool Equals(AssetRuleIdentityIssue other) =>
                string.Equals(PackId,other.PackId,StringComparison.Ordinal)
                && string.Equals(Owner,other.Owner,StringComparison.Ordinal)
                && Ambiguous==other.Ambiguous
                && (Ambiguous || string.Equals(RulePrefab,other.RulePrefab,StringComparison.Ordinal));

            public override bool Equals(object obj) => obj is AssetRuleIdentityIssue other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash=PackId==null?0:StringComparer.Ordinal.GetHashCode(PackId);
                    hash=hash*31+(Owner==null?0:StringComparer.Ordinal.GetHashCode(Owner));
                    hash=hash*31+Ambiguous.GetHashCode();
                    return Ambiguous || RulePrefab==null?hash:hash*31+StringComparer.Ordinal.GetHashCode(RulePrefab);
                }
            }
        }
        private static readonly HashSet<AssetRuleIdentityIssue> s_reportedAssetRuleIdentityIssues =
            new HashSet<AssetRuleIdentityIssue>();
        private struct SelectedAssetRuleConflict : IEquatable<SelectedAssetRuleConflict>
        {
            internal string Owner;
            internal string Identity;
            internal string SelectedPack;
            internal string ConflictingPack;

            public bool Equals(SelectedAssetRuleConflict other) =>
                string.Equals(Owner,other.Owner,StringComparison.Ordinal)
                && string.Equals(Identity,other.Identity,StringComparison.Ordinal)
                && string.Equals(SelectedPack,other.SelectedPack,StringComparison.Ordinal)
                && string.Equals(ConflictingPack,other.ConflictingPack,StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is SelectedAssetRuleConflict other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash=Owner==null?0:StringComparer.Ordinal.GetHashCode(Owner);
                    hash=hash*31+(Identity==null?0:StringComparer.Ordinal.GetHashCode(Identity));
                    hash=hash*31+(SelectedPack==null?0:StringComparer.Ordinal.GetHashCode(SelectedPack));
                    return hash*31+(ConflictingPack==null?0:StringComparer.Ordinal.GetHashCode(ConflictingPack));
                }
            }
        }
        private static readonly HashSet<SelectedAssetRuleConflict> s_reportedSelectedAssetRuleConflicts =
            new HashSet<SelectedAssetRuleConflict>();
        private sealed class SelectedRailRulePack
        {
            internal SoundpackInfo Pack;
            internal HashSet<string> Categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        private static SelectedRailRulePack[] s_selectedRailRulePacks = Array.Empty<SelectedRailRulePack>();
        private static bool s_selectedRailRulePacksDirty = true;
        private static bool s_loaded;
        private static int s_version;
        private static Dictionary<string, string> s_packSignatures =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static int GetVersion()
        {
            EnsureLoaded();
            lock (s_lock) return s_version;
        }

        private static void PublishScanUnsafe()
        {
            var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (SoundpackInfo pack in s_packs)
            {
                var signature = new StringBuilder(pack.Name);
                foreach (SoundpackEntry entry in pack.Mappings.OrderBy(item => item.AudioKey, StringComparer.OrdinalIgnoreCase))
                {
                    signature.Append('|').Append(entry.Category).Append('|').Append(entry.AudioKey).Append('|').Append(entry.Slot).Append('|').Append(entry.RelativePath);
                    try
                    {
                        var file = new FileInfo(entry.RelativePath);
                        signature.Append('|').Append(file.Length).Append('|').Append(file.LastWriteTimeUtc.Ticks);
                    }
                    catch (IOException) { signature.Append("|unavailable"); }
                    catch (UnauthorizedAccessException) { signature.Append("|inaccessible"); }
                }
                foreach (SoundpackSlotDeclaration declaration in pack.SlotDeclarations
                    .OrderBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.AudioKey, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.VehicleTarget, StringComparer.OrdinalIgnoreCase))
                    signature.Append('|').Append(declaration.Category).Append('|').Append(declaration.VehicleTarget)
                        .Append('|').Append(declaration.AudioKey).Append('|').Append(declaration.Slot);
                foreach(AssetAudioRule rule in pack.AssetRules??new List<AssetAudioRule>())
                {
                    signature.Append('|').Append(rule.SourceKind).Append('|').Append(rule.SubscriptionId).Append('|')
                        .Append(rule.AssetId).Append('|').Append(rule.PrefabName).Append('|').Append(rule.AudioCategory);
                    foreach(var slot in rule.Slots.OrderBy(item=>item.Key,StringComparer.OrdinalIgnoreCase))
                    {
                        signature.Append('|').Append(slot.Key).Append('|').Append(slot.Value.Mode).Append('|').Append(slot.Value.File);
                        if(slot.Value.Mode=="CustomOgg")
                        {
                            try { var file=new FileInfo(slot.Value.File); signature.Append('|').Append(file.Length).Append('|').Append(file.LastWriteTimeUtc.Ticks); }
                            catch(IOException) { signature.Append("|unavailable"); }
                            catch(UnauthorizedAccessException) { signature.Append("|inaccessible"); }
                        }
                    }
                }
                current[pack.Id] = signature.ToString();
            }
            int added = current.Keys.Count(id => !s_packSignatures.ContainsKey(id));
            int removed = s_packSignatures.Keys.Count(id => !current.ContainsKey(id));
            int updated = current.Count(item => s_packSignatures.TryGetValue(item.Key, out string old) && old != item.Value);
            s_packSignatures = current;
            unchecked { s_version++; }
            Mod.DiagnosticInfo($"Soundpack refresh: {added} added, {removed} removed, {updated} updated. List version {s_version}.");
        }

        // Exact AudioClip names exposed by Sound Tuner. These are AudioClip keys,
        // not EffectPrefab names.
        private static readonly Dictionary<string, string[]> s_audioKeysByCategory =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["Siren"] = Array.Empty<string>(),
                ["TrainArrival"] = Array.Empty<string>(),
                ["Building"] = Array.Empty<string>(),
                ["StationAmbient"] = Array.Empty<string>(),
                ["Train"] = TrainSoundRouting.GetAudioKeys(),
                ["BulletTrain"] = TrainSoundRouting.GetAudioKeys(),
                ["Subway"] = new[]
                {
                    "public_transportation_subway_car_loop",
                    "public_transportation_subway_engine_loop"
                },
                ["Tram"] = new[]
                {
                    "public_transportation_tram_car_loop",
                    "public_transportation_tram_engine_loop"
                },
                // Aircraft clip identifiers are discovered from their owning prefabs.
                ["Flight"] = Array.Empty<string>(),
                ["Car"] = new[]
                {
                    "private_vehicles_car1_loop",
                    "private_vehicles_car2-4_loop",
                    "private_vehicles_car5-6_loop",
                    "private_vehicles_car7_loop",
                    "private_vehicles_car_8_heavy_loop"
                }
            };
        private static readonly Dictionary<string,string> s_categoryByAudioKey = BuildAudioKeyIndex();

        private static Dictionary<string,string> BuildAudioKeyIndex()
        {
            var index=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var category in s_audioKeysByCategory)
            {
                if(category.Key.Equals("BulletTrain",StringComparison.OrdinalIgnoreCase)) continue;
                foreach(string key in category.Value)
                    if(!index.ContainsKey(key)) index.Add(key,category.Key);
            }
            return index;
        }

        internal sealed class SoundpackInfo
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string SourceName { get; set; }
            public HashSet<string> SharedCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> SharedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> ResolvedSharedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, Dictionary<string, SoundpackEntry>> MappingIndex =
                new Dictionary<string, Dictionary<string, SoundpackEntry>>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> DeclaredTargetFiles = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string,List<AssetAudioRule>> AssetRulesByPrefab =
                new Dictionary<string,List<AssetAudioRule>>(StringComparer.Ordinal);
            public Dictionary<string,List<AssetAudioRule>> AssetRulesByIdentity =
                new Dictionary<string,List<AssetAudioRule>>(StringComparer.Ordinal);
            public string DirectoryPath { get; set; }
            public string VvvfPath { get; set; }
            public string VvvfScope { get; set; }
            public string SourceRoot { get; set; }
            public List<SoundpackEntry> Mappings { get; set; }
            public List<SoundpackSlotDeclaration> SlotDeclarations { get; set; }
            public List<AssetAudioRule> AssetRules { get; set; }
        }

        internal static bool TryGetMapping(SoundpackInfo pack, string category, string audioKey, out SoundpackEntry mapping)
        {
            mapping = null;
            return pack != null
                && pack.MappingIndex.TryGetValue(category ?? "", out var mappings)
                && mappings.TryGetValue(audioKey ?? "", out mapping);
        }

        internal static bool TryGetDeclaredTargetMapping(
            SoundpackInfo pack, string category, string owner, string audioKey, out string file)
        {
            file = null;
            return pack != null && pack.DeclaredTargetFiles.TryGetValue(
                DeclaredTargetMappingKey(category, owner, audioKey), out file);
        }

        private static string DeclaredTargetMappingKey(string category, string owner, string audioKey)
        {
            category = category ?? "";
            owner = owner ?? "";
            audioKey = audioKey ?? "";
            return category.Length + ":" + category.ToUpperInvariant()
                + owner.Length + ":" + owner
                + audioKey.Length + ":" + audioKey.ToUpperInvariant();
        }

        internal static string AssetRuleIdentityKey(string sourceKind,string subscriptionId,string assetId)
        {
            sourceKind=sourceKind??"";
            subscriptionId=subscriptionId??"";
            assetId=assetId??"";
            return sourceKind.Length+":"+sourceKind.ToUpperInvariant()
                +subscriptionId.Length+":"+subscriptionId.ToUpperInvariant()
                +assetId.Length+":"+assetId.ToUpperInvariant();
        }

        internal sealed class AssetAudioRule
        {
            public string SourceKind { get; set; }
            public string SubscriptionId { get; set; }
            public string AssetId { get; set; }
            public string PrefabName { get; set; }
            public string AudioCategory { get; set; }
            public Dictionary<string,AssetAudioSlotRule> Slots { get; set; }
        }

        internal sealed class AssetAudioSlotRule
        {
            public string Mode { get; set; }
            public string File { get; set; }
        }

        internal static SoundpackInfo[] GetVvvfPacks()
        {
            EnsureLoaded();
            lock (s_lock) return s_packs.Where(pack => pack.VvvfPath != null).ToArray();
        }

        internal static SoundpackInfo[] GetAssetRulePacks()
        {
            EnsureLoaded();
            lock(s_lock)
                return s_packs.Where(pack=>pack.AssetRules!=null && pack.AssetRules.Count>0)
                    .OrderBy(pack=>pack.Name,StringComparer.OrdinalIgnoreCase).ToArray();
        }

        internal static bool TryGetSelectedRailAssetRule(string owner,string sourceKind,string subscriptionId,string assetId,
            out string category,out AssetAudioSlotRule slotRule,string slotKey)
        {
            return TryGetSelectedRailAssetRule(owner,sourceKind,subscriptionId,assetId,
                out category,out slotRule,out _,slotKey,null);
        }

        internal static bool TryGetSelectedRailAssetRule(string owner,string sourceKind,string subscriptionId,string assetId,
            out string category,out AssetAudioSlotRule slotRule,out string matchedPackId,string slotKey,string identityKey=null)
        {
            category=null; slotRule=null; matchedPackId=null;
            SelectedRailRulePack[] packs=GetSelectedRailRulePacks();
            AssetAudioRule selectedRule=null;
            string conflictingPackId=null;
            string identity=identityKey??AssetRuleIdentityKey(sourceKind,subscriptionId,assetId);
            foreach(SelectedRailRulePack selectedPack in packs)
            {
                SoundpackInfo pack=selectedPack.Pack;
                AssetAudioRule rule=FindAssetRule(pack,owner,sourceKind,subscriptionId,assetId,identity);
                if(rule!=null && !string.IsNullOrWhiteSpace(rule.AudioCategory)
                    && !selectedPack.Categories.Contains(rule.AudioCategory)) rule=null;
                if(rule==null) continue;
                if(selectedRule==null)
                {
                    selectedRule=rule;
                    matchedPackId=pack.Id;
                }
                else if(!AreEquivalentAssetRules(selectedRule,rule))
                {
                    conflictingPackId=pack.Id;
                    break;
                }
            }
            if(conflictingPackId!=null)
            {
                ReportSelectedAssetRuleConflict(owner,identity,matchedPackId,conflictingPackId);
                category=null; slotRule=null; matchedPackId=null;
                return false;
            }
            if(selectedRule==null) return false;
            category=selectedRule.AudioCategory;
            if(!string.IsNullOrEmpty(slotKey) && selectedRule.Slots!=null)
                selectedRule.Slots.TryGetValue(slotKey,out slotRule);
            return true;
        }

        private static SelectedRailRulePack[] GetSelectedRailRulePacks()
        {
            EnsureLoaded();
            lock(s_lock)
            {
                if(!s_selectedRailRulePacksDirty) return s_selectedRailRulePacks;
                var selected=new Dictionary<string,SelectedRailRulePack>(StringComparer.OrdinalIgnoreCase);
                Setting settings=Mod.Settings;
                if(settings!=null)
                {
                    AddSelectedRailRulePack("Tram",settings.SelectedTramSoundpack,selected);
                    AddSelectedRailRulePack("Tram",settings.TramEnginePack,selected);
                    AddSelectedRailRulePack("Tram",settings.TramRollingPack,selected);
                    AddSelectedRailRulePack("Train",settings.SelectedTrainSoundpack,selected);
                    AddSelectedRailRulePack("Train",settings.TrainElectronicEnginePack,selected);
                    AddSelectedRailRulePack("Train",settings.TrainDieselEnginePack,selected);
                    AddSelectedRailRulePack("Train",settings.TrainWheelTruckPack,selected);
                    AddSelectedRailRulePack("BulletTrain",settings.SelectedBulletTrainSoundpack,selected);
                    AddSelectedRailRulePack("BulletTrain",settings.BulletTrainElectronicEnginePack,selected);
                    AddSelectedRailRulePack("BulletTrain",settings.BulletTrainDieselEnginePack,selected);
                    AddSelectedRailRulePack("BulletTrain",settings.BulletTrainWheelTruckPack,selected);
                    AddSelectedRailRulePack("Subway",settings.SelectedSubwaySoundpack,selected);
                    AddSelectedRailRulePack("Subway",settings.SubwayElectricPack,selected);
                    AddSelectedRailRulePack("Subway",settings.SubwayDieselPack,selected);
                    AddSelectedRailRulePack("Subway",settings.SubwayRollingPack,selected);
                }
                s_selectedRailRulePacks=selected.Values.ToArray();
                s_selectedRailRulePacksDirty=false;
                return s_selectedRailRulePacks;
            }
        }

        private static void AddSelectedRailRulePack(string category,string packId,
            Dictionary<string,SelectedRailRulePack> selected)
        {
            if(string.IsNullOrWhiteSpace(packId) || packId==Setting.DefaultPackId
                || !s_packsById.TryGetValue(packId.Trim(),out var pack)
                || !SupportsCategory(pack,category) || pack.AssetRules==null || pack.AssetRules.Count==0) return;
            if(!selected.TryGetValue(pack.Id,out var selectedPack))
                selected.Add(pack.Id,selectedPack=new SelectedRailRulePack{Pack=pack});
            selectedPack.Categories.Add(category);
        }

        private static bool SupportsCategory(SoundpackInfo pack,string category) =>
            pack.SharedCategories.Contains(category) || pack.Mappings.Any(mapping=>
                mapping.Category.Equals(category,StringComparison.OrdinalIgnoreCase))
            || IsRailRuleCategory(category) && pack.AssetRules.Any(rule=>string.Equals(rule.AudioCategory,category,StringComparison.OrdinalIgnoreCase));

        private static bool IsRailRuleCategory(string category) => category == "Train" || category == "BulletTrain" || category == "Subway" || category == "Tram";

        internal static void InvalidateSelectedRailRulePacks()
        {
            lock(s_lock) s_selectedRailRulePacksDirty=true;
        }

        private static AssetAudioRule FindAssetRule(SoundpackInfo pack,string owner,string sourceKind,
            string subscriptionId,string assetId,string identityKey)
        {
            AssetAudioRule rule=null;
            if(pack.AssetRulesByPrefab.TryGetValue(owner??"",out var candidates))
                foreach(AssetAudioRule candidate in candidates)
                    if(string.Equals(candidate.PrefabName,owner,StringComparison.Ordinal)
                        && string.Equals(candidate.SourceKind,sourceKind,StringComparison.Ordinal)
                        && (string.IsNullOrEmpty(candidate.SubscriptionId)
                            || string.Equals(candidate.SubscriptionId,subscriptionId,StringComparison.OrdinalIgnoreCase))
                        && (string.IsNullOrEmpty(candidate.AssetId)
                            || string.Equals(candidate.AssetId,assetId,StringComparison.OrdinalIgnoreCase)))
                    {
                        rule=candidate;
                        break;
                    }
            if(rule==null && !string.IsNullOrWhiteSpace(assetId)
                && pack.AssetRulesByIdentity.TryGetValue(identityKey,out var identityCandidates))
            {
                if(identityCandidates.Count==1
                    && VehicleSoundSystem.HasUniqueAssetIdentity(owner,identityKey))
                {
                    rule=identityCandidates[0];
                    ReportAssetRuleIdentityIssue(pack.Id,owner,rule.PrefabName,false);
                }
                else ReportAssetRuleIdentityIssue(pack.Id,owner,identityCandidates);
            }
            return rule;
        }

        private static bool AreEquivalentAssetRules(AssetAudioRule left,AssetAudioRule right)
        {
            if (!string.Equals(left.AudioCategory,right.AudioCategory,StringComparison.OrdinalIgnoreCase)) return false;
            bool Matches(AssetAudioRule a, AssetAudioRule b)
            {
                if (a.Slots == null) return true;
                foreach (var pair in a.Slots)
                {
                    if (pair.Value.Mode == "FollowCategory") continue;
                    if (b.Slots == null || !b.Slots.TryGetValue(pair.Key,out var other)
                        || !string.Equals(pair.Value.Mode,other.Mode,StringComparison.Ordinal)
                        || !string.Equals(pair.Value.File,other.File,StringComparison.OrdinalIgnoreCase)) return false;
                }
                return true;
            }
            return Matches(left,right) && Matches(right,left);
        }

        private static void ReportSelectedAssetRuleConflict(string owner,string identity,string selectedPack,string conflictingPack)
        {
            var key=new SelectedAssetRuleConflict
            {
                Owner=owner,Identity=identity,SelectedPack=selectedPack,ConflictingPack=conflictingPack
            };
            lock(s_lock)
                if(!s_reportedSelectedAssetRuleConflicts.Add(key)) return;
            Mod.DiagnosticWarning("Conflicting selected soundpack assetRules; no manifest rule was applied: owner="+
                owner+" identity="+identity+" packs="+selectedPack+","+conflictingPack);
        }

        internal static void ReportAssetRuleIdentityIssue(string packId,string owner,string rulePrefab,bool ambiguous)
        {
            var key=new AssetRuleIdentityIssue
            {
                PackId=packId,Owner=owner,RulePrefab=rulePrefab,Ambiguous=ambiguous
            };
            lock(s_lock)
                if(!s_reportedAssetRuleIdentityIssues.Add(key)) return;
            Mod.DiagnosticWarning(ambiguous
                ? "Manifest asset rule identity is ambiguous; no category override was applied: pack="+packId+" owner="+owner+" candidates="+rulePrefab
                : "Manifest asset rule matched a unique subscription/asset identity despite a prefab-name mismatch: pack="+packId+" owner="+owner+" rulePrefab="+rulePrefab);
        }

        internal static void ReportAssetRuleIdentityIssue(string packId,string owner,IList<AssetAudioRule> candidates)
        {
            var key=new AssetRuleIdentityIssue { PackId=packId,Owner=owner,Ambiguous=true };
            lock(s_lock)
                if(!s_reportedAssetRuleIdentityIssues.Add(key)) return;
            Mod.DiagnosticWarning("Manifest asset rule identity is ambiguous; no category override was applied: pack="+
                packId+" owner="+owner+" candidates="+string.Join(",",candidates.Select(item=>item.PrefabName)));
        }

        internal static void ReportAssetRuleIdentityIssue(string packId,string owner,string firstPrefab,string secondPrefab)
        {
            var key=new AssetRuleIdentityIssue { PackId=packId,Owner=owner,Ambiguous=true };
            lock(s_lock)
                if(!s_reportedAssetRuleIdentityIssues.Add(key)) return;
            Mod.DiagnosticWarning("Manifest asset rule identity is ambiguous; no category override was applied: pack="+
                packId+" owner="+owner+" candidates="+firstPrefab+","+secondPrefab);
        }

        private static bool TryGetAnyPack(string packId,out SoundpackInfo pack)
        {
            pack=null;
            if(string.IsNullOrWhiteSpace(packId)) return false;
            EnsureLoaded();
            string normalizedId=packId.Trim();
            lock(s_lock)
            {
                return s_packsById.TryGetValue(normalizedId,out pack);
            }
        }

        internal sealed class SoundpackEntry
        {
            public string Category { get; set; }
            public string AudioKey { get; set; }
            public string VehicleTarget { get; set; }
            public string Slot { get; set; }
            // Noncanonical category/clip pairs are materialized only for observed owners.
            public bool RequiresObservedOwner { get; set; }

            // For new soundpacks this is the canonical absolute OGG path.
            // The property name is retained to keep existing callers compatible.
            public string RelativePath { get; set; }
        }

        internal sealed class SoundpackSlotDeclaration
        {
            public string Category { get; set; }
            public string AudioKey { get; set; }
            public string VehicleTarget { get; set; }
            public string Slot { get; set; }
        }

        private sealed class SoundpackSource
        {
            // Directory whose immediate child folders are candidate soundpacks.
            public string PackParentDirectory { get; set; }
            public string StableId { get; set; }
            public string DisplayName { get; set; }
            public bool IsPrimary { get; set; }
        }

        public static bool IsKnownCategory(string category)
        {
            return !string.IsNullOrWhiteSpace(category)
                && s_audioKeysByCategory.ContainsKey(category.Trim());
        }

        public static string[] GetSupportedCategories()
        {
            return s_audioKeysByCategory.Keys.ToArray();
        }

        public static string[] GetSupportedAudioKeys(string category)
        {
            if (string.IsNullOrWhiteSpace(category)
                || !s_audioKeysByCategory.TryGetValue(category.Trim(), out string[] keys))
            {
                return Array.Empty<string>();
            }

            return keys.ToArray();
        }

        internal static string KnownVehicleSoundSlot(string category, string audioKey)
        {
            if (string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(audioKey)
                || !(category.Equals("Subway", StringComparison.OrdinalIgnoreCase)
                    || category.Equals("Tram", StringComparison.OrdinalIgnoreCase)
                    || category.Equals("Train", StringComparison.OrdinalIgnoreCase)
                    || category.Equals("BulletTrain", StringComparison.OrdinalIgnoreCase)))
                return null;

            string key = audioKey.Trim();
            if (category.Equals("Train", StringComparison.OrdinalIgnoreCase)
                || category.Equals("BulletTrain", StringComparison.OrdinalIgnoreCase))
                return TrainSoundRouting.GetSlot(key);
            if (key.IndexOf("engine", StringComparison.OrdinalIgnoreCase) >= 0
                || key.IndexOf("motor", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Engine";
            if (key.IndexOf("rolling", StringComparison.OrdinalIgnoreCase) >= 0
                || key.IndexOf("carriage", StringComparison.OrdinalIgnoreCase) >= 0
                || key.Equals("public_transportation_subway_car_loop", StringComparison.OrdinalIgnoreCase)
                || key.Equals("public_transportation_tram_car_loop", StringComparison.OrdinalIgnoreCase))
                return "Rolling";
            return null;
        }

        private static int SharedGroupPriority(KeyValuePair<string,string> shared)
        {
            string[] parts=shared.Key.Split('/');
            string[] groups;
            return parts.Length==2 && TryNormalizeSharedGroups(parts[0],parts[1],out groups)
                && groups.Length==1 && string.Equals(shared.Key,groups[0],StringComparison.OrdinalIgnoreCase)?0:1;
        }

        private static readonly string[] s_tramGroups = { "Engine", "Rolling" };
        private static readonly string[] s_subwayGroups = { "Electric", "Diesel", "Rolling" };
        private static readonly string[] s_trainGroups = { "ElectronicEngine", "DieselEngine", "WheelTruck" };

        private static bool TryNormalizeSharedGroups(string category,string group,out string[] normalizedGroups)
        {
            normalizedGroups=Array.Empty<string>();
            string normalizedCategory=NormalizeCategory(category);
            if(normalizedCategory==null || string.IsNullOrWhiteSpace(group)) return false;
            group=group.Trim();

            if(normalizedCategory.Equals("Subway",StringComparison.OrdinalIgnoreCase))
            {
                if(group.Equals("Engine",StringComparison.OrdinalIgnoreCase))
                {
                    normalizedGroups=new[]{"Subway/Electric","Subway/Diesel"};
                    return true;
                }
                if(group.Equals("ElectricEngine",StringComparison.OrdinalIgnoreCase)) group="Electric";
                else if(group.Equals("DieselEngine",StringComparison.OrdinalIgnoreCase)) group="Diesel";
                string canonical=Array.Find(s_subwayGroups,name=>name.Equals(group,StringComparison.OrdinalIgnoreCase));
                if(canonical==null) return false;
                normalizedGroups=new[]{"Subway/"+canonical};
                return true;
            }
            if(normalizedCategory.Equals("Tram",StringComparison.OrdinalIgnoreCase))
            {
                if(group.Equals("TramEngine",StringComparison.OrdinalIgnoreCase)) group="Engine";
                else if(group.Equals("TramRolling",StringComparison.OrdinalIgnoreCase)) group="Rolling";
                string canonical=Array.Find(s_tramGroups,name=>name.Equals(group,StringComparison.OrdinalIgnoreCase));
                if(canonical==null) return false;
                normalizedGroups=new[]{"Tram/"+canonical};
                return true;
            }
            if(normalizedCategory.Equals("Train",StringComparison.OrdinalIgnoreCase)
                || normalizedCategory.Equals("BulletTrain",StringComparison.OrdinalIgnoreCase))
            {
                string canonical=Array.Find(s_trainGroups,name=>name.Equals(group,StringComparison.OrdinalIgnoreCase));
                if(canonical==null) return false;
                normalizedGroups=new[]{normalizedCategory+"/"+canonical};
                return true;
            }
            string key=normalizedCategory+"/"+group;
            if(Setting.IsSupportedAdvancedPackGroup(normalizedCategory,key))
            {
                normalizedGroups=new[]{key};
                return true;
            }
            if(!normalizedCategory.Equals("Car",StringComparison.OrdinalIgnoreCase))
            {
                normalizedGroups=new[]{key};
                return true;
            }
            return false;
        }

        internal static bool TryGetDeclaredVehicleSoundSlot(
            string category, string owner, string audioKey, out string slot, out bool conflict)
        {
            slot = null;
            conflict = false;
            if (Mod.Settings == null || string.IsNullOrWhiteSpace(category)
                || string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(audioKey)) return false;
            EnsureLoaded();
            lock (s_lock)
            {
                bool hasOwnerDeclaration = false;
                var selected = new List<SoundpackInfo>();
                foreach (string id in Mod.Settings.SelectedPacksForCategory(category))
                    if (!string.IsNullOrWhiteSpace(id) && s_packsById.TryGetValue(id.Trim(),out var pack)
                        && !selected.Contains(pack)) selected.Add(pack);
                foreach (var pack in selected)
                    foreach (var item in pack.SlotDeclarations)
                        if (string.Equals(item.Category,category,StringComparison.OrdinalIgnoreCase)
                            && string.Equals(item.AudioKey,audioKey,StringComparison.OrdinalIgnoreCase)
                            && string.Equals(item.VehicleTarget,owner,StringComparison.OrdinalIgnoreCase))
                            hasOwnerDeclaration = true;
                foreach (var pack in selected)
                    foreach (var item in pack.SlotDeclarations)
                    {
                        bool targetMatches = hasOwnerDeclaration
                            ? string.Equals(item.VehicleTarget,owner,StringComparison.OrdinalIgnoreCase) : item.VehicleTarget == null;
                        if (!targetMatches || !string.Equals(item.Category,category,StringComparison.OrdinalIgnoreCase)
                            || !string.Equals(item.AudioKey,audioKey,StringComparison.OrdinalIgnoreCase)) continue;
                        if (slot == null) slot = item.Slot;
                        else if (!slot.Equals(item.Slot,StringComparison.OrdinalIgnoreCase)) conflict = true;
                    }
                return slot != null && !conflict;
            }
        }

        public static string[] GetAllSupportedAudioKeys()
        {
            return s_audioKeysByCategory.Values.SelectMany(keys => keys)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static bool IsSupportedAudioKey(string category, string audioKey)
        {
            if (string.IsNullOrWhiteSpace(audioKey))
                return false;

            return GetSupportedAudioKeys(category).Any(
                key => key.Equals(audioKey.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsSupportedAudioKey(string audioKey)
        {
            if (string.IsNullOrWhiteSpace(audioKey))
                return false;

            string trimmed = audioKey.Trim();
            return s_audioKeysByCategory.Values
                .SelectMany(keys => keys)
                .Any(key => key.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        }

        private static readonly Dictionary<string,string> s_discoveredClips = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal static void RecordDiscoveredClip(string key,string category) { lock (s_lock) s_discoveredClips[key] = category; }
        internal static void ClearDiscoveredClips() { lock (s_lock) s_discoveredClips.Clear(); }
        public static bool TryGetCategoryForAudioClipKey(string audioClipKey, out string category)
        {
            category = null;
            if (string.IsNullOrWhiteSpace(audioClipKey))
                return false;

            string trimmed = audioClipKey.Trim();

            lock (s_lock) return s_categoryByAudioKey.TryGetValue(trimmed,out category)
                || s_discoveredClips.TryGetValue(trimmed,out category);
        }

        internal static bool TryGetSupportedAudioKeyCategory(string audioKey,out string category)
        {
            category=null;
            return !string.IsNullOrWhiteSpace(audioKey)
                && s_categoryByAudioKey.TryGetValue(audioKey.Trim(),out category);
        }

        // When audioKey is omitted, exactly one canonical OGG basename is accepted
        // for each supported sound slot. Matching is case-insensitive, but separators
        // and alternate aliases are not normalized.
        private static readonly Dictionary<string, string> s_fileNameMappings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Tram|tram_engine"] = "public_transportation_tram_engine_loop",
                ["Tram|tram-engine"] = "public_transportation_tram_engine_loop",
                ["Tram|tram_rolling"] = "public_transportation_tram_car_loop",
                ["Tram|tram-rolling"] = "public_transportation_tram_car_loop",
                ["Tram|tram_carriage_rolling"] = "public_transportation_tram_car_loop",

                ["Train|train_engine_loop1"] = "public_transportation_train_engine_loop1",
                ["Train|train-engine-loop1"] = "public_transportation_train_engine_loop1",
                ["Train|train_engine_loop2"] = "public_transportation_train_engine_loop2",
                ["Train|train-engine-loop2"] = "public_transportation_train_engine_loop2",
                ["Train|train_rolling"] = "public_transportation_train_car_loop",
                ["Train|train-rolling"] = "public_transportation_train_car_loop",


                // SUBWAY
                ["Subway|subway_motor"] = "public_transportation_subway_engine_loop",
                ["Subway|subway_carriage_rolling"] = "public_transportation_subway_car_loop",

                // ROAD VEHICLES
                ["Car|car_group_1"] = "private_vehicles_car1_loop",
                ["Car|car_group_2_to_4"] = "private_vehicles_car2-4_loop",
                ["Car|car_group_5_to_6"] = "private_vehicles_car5-6_loop",
                ["Car|car_group_7"] = "private_vehicles_car7_loop",
                ["Car|car_group_8_heavy"] = "private_vehicles_car_8_heavy_loop"
            };

        public static bool TryInferAudioKeyFromFileName(
            string category,
            string filePath,
            out string audioKey)
        {
            audioKey = null;
            string normalizedCategory = NormalizeCategory(category);
            if (normalizedCategory == null || string.IsNullOrWhiteSpace(filePath))
                return false;

            string baseName = Path.GetFileNameWithoutExtension(filePath.Trim());
            if (string.IsNullOrWhiteSpace(baseName))
                return false;

            return s_fileNameMappings.TryGetValue(
                normalizedCategory + "|" + baseName,
                out audioKey);
        }

        public static SoundpackInfo[] GetPacks(string category)
        {
            if (!IsKnownCategory(category))
                return Array.Empty<SoundpackInfo>();

            EnsureLoaded();

            lock (s_lock)
            {
                return s_packs
                    .Where(pack => SupportsCategory(pack, category))
                    .OrderBy(pack => pack.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(pack => pack.Id, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }

        public static bool TryGetPack(
            string category,
            string packId,
            out SoundpackInfo pack)
        {
            pack = null;

            if (!IsKnownCategory(category) || string.IsNullOrWhiteSpace(packId))
                return false;

            EnsureLoaded();

            lock (s_lock)
            {
                s_packsById.TryGetValue(packId.Trim(),out pack);

                return pack != null && SupportsCategory(pack, category);
            }
        }

        internal static bool TryResolvePackFile(string file,string category,string packDirectory,out string fullPath)
        {
            fullPath=null;
            if(string.IsNullOrWhiteSpace(packDirectory)) return false;
            try
            {
                string root=EnsureTrailingSeparator(Path.GetFullPath(packDirectory));
                return TryResolveSoundFile(file,category,root,out fullPath);
            }
            catch(IOException) { return false; }
            catch(UnauthorizedAccessException) { return false; }
            catch(ArgumentException) { return false; }
        }

        /// <summary>
        /// True only for OGG paths referenced by a currently discovered manifest.
        /// This prevents saved mappings from loading arbitrary files outside a pack.
        /// </summary>
        public static bool IsAvailableSoundFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return false;

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(filePath);
            }
            catch
            {
                return false;
            }

            EnsureLoaded();
            lock (s_lock)
                return s_validSoundFiles.Contains(fullPath) && File.Exists(fullPath);
        }

        /// <summary>
        /// Forces a fresh scan of all local and subscribed soundpack directories.
        /// </summary>
        public static void EnsureInitialized() => EnsureLoaded();

        public static void Reload()
        {
            lock (s_lock)
            {
                s_loaded = false;
                s_selectedRailRulePacksDirty=true;
                s_packs.Clear();
                s_packsById.Clear();
                s_validSoundFiles.Clear();
                s_reportedAssetRuleIdentityIssues.Clear();
                s_reportedSelectedAssetRuleConflicts.Clear();
            }

            EnsureLoaded();
            VehicleSoundSystem.InvalidateVehicleSlotRoles();
        }

        private static void EnsureLoaded()
        {
            lock (s_lock)
            {
                if (s_loaded)
                    return;

                s_loaded = true;
                s_packs.Clear();
                s_packsById.Clear();
                s_validSoundFiles.Clear();

                List<SoundpackSource> sources = GetSoundpackSources();
                HashSet<string> seenPackIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (SoundpackSource source in sources)
                {
                    if (string.IsNullOrWhiteSpace(source.PackParentDirectory)
                        || !Directory.Exists(source.PackParentDirectory))
                    {
                        continue;
                    }

                    string[] packDirectories;
                    try
                    {
                        packDirectories = Directory.GetDirectories(source.PackParentDirectory);
                    }
                    catch (Exception exception)
                    {
                        Mod.DiagnosticWarning(
                            $"Could not enumerate soundpacks in '{source.PackParentDirectory}': " +
                            exception.Message);
                        continue;
                    }

                    foreach (string directory in packDirectories)
                    {
                        if (!TryLoadPack(directory, source, out SoundpackInfo pack))
                            continue;

                        if (!seenPackIds.Add(pack.Id))
                        {
                            Mod.DiagnosticWarning(
                                $"Duplicate soundpack ID '{pack.Id}' was skipped " +
                                $"(source: {source.DisplayName}).");
                            continue;
                        }

                        s_packs.Add(pack);
                        s_packsById.Add(pack.Id,pack);
                        foreach (SoundpackEntry entry in pack.Mappings)
                            s_validSoundFiles.Add(Path.GetFullPath(entry.RelativePath));
                        foreach (string file in pack.ResolvedSharedFiles.Values) s_validSoundFiles.Add(Path.GetFullPath(file));
                        foreach (var rule in pack.AssetRules)
                            foreach (var slot in rule.Slots.Values)
                                if (slot.Mode == "CustomOgg" && slot.File != null) s_validSoundFiles.Add(Path.GetFullPath(slot.File));

                        Mod.DiagnosticInfo(
                            $"Loaded soundpack: {pack.Name} ({pack.Id}) from {source.DisplayName}.");
                    }
                }
                PublishScanUnsafe();


                Mod.DiagnosticInfo(
                    $"Soundpack catalog loaded. Found {s_packs.Count} pack(s) " +
                    $"and {s_validSoundFiles.Count} referenced OGG file(s).");
            }
        }

        private static List<SoundpackSource> GetSoundpackSources()
        {
            var sources = new List<SoundpackSource>();
            var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Sound Tuner's own local/development packs:
            // <Sound Tuner mod root>/Soundpacks/<pack folder>/manifest.json
            AddPackSource(
                sources,
                seenRoots,
                Mod.LocalSoundpacksPath,
                "local",
                "Sound Tuner",
                true);

            // Also retain packs bundled with the executable/development install.
            // Deduplication handles the usual case where these paths are identical.
            AddPackSource(sources, seenRoots, Mod.SoundpacksPath,
                "installation-local", "Sound Tuner installation", true);

            // Paradox Mods subscription cache:
            // <pdx_mods>/<subscription folder>/<pack folder>/manifest.json
            string subscribedRoot = GetSubscribedModsPath();
            Mod.DiagnosticInfo(
                $"[SoundpackCatalog] PDX Mods cache path: '{subscribedRoot ?? "<unavailable>"}' " +
                $"(exists: {!string.IsNullOrWhiteSpace(subscribedRoot) && Directory.Exists(subscribedRoot)}).");

            if (!string.IsNullOrWhiteSpace(subscribedRoot)
                && Directory.Exists(subscribedRoot))
            {
                AddPackSource(sources, seenRoots, subscribedRoot, "pdx-root", "PDX cache root", false);
                string[] subscribedModDirectories;
                try
                {
                    subscribedModDirectories = Directory.GetDirectories(subscribedRoot);
                }
                catch (Exception exception)
                {
                    Mod.DiagnosticWarning(
                        $"Could not enumerate subscribed mod folders in '{subscribedRoot}': " +
                        exception.Message);
                    subscribedModDirectories = Array.Empty<string>();
                }

                Mod.DiagnosticInfo(
                    $"[SoundpackCatalog] Found {subscribedModDirectories.Length} subscribed mod folder(s).");

                foreach (string modDirectory in subscribedModDirectories)
                {
                    string directoryName = Path.GetFileName(
                        modDirectory.TrimEnd(
                            Path.DirectorySeparatorChar,
                            Path.AltDirectorySeparatorChar));

                    string stableId =
                        "subscribed:" + GetStableSubscriptionId(directoryName);
                    string displayName = "subscribed mod " + directoryName;

                    // New flat layout: <mod folder>/<soundpack name>/manifest.json
                    AddPackSource(
                        sources,
                        seenRoots,
                        modDirectory,
                        stableId,
                        displayName,
                        false);

                    // Backward compatibility with nested layout:
                    // <mod folder>/Soundpacks/<soundpack name>/manifest.json
                    AddPackSource(sources, seenRoots, Path.Combine(modDirectory, "Sounds", SoundpacksFolderName),
                        stableId, displayName + " (Sounds/Soundpacks)", false);
                    string nestedSoundpacks = Path.Combine(
                        modDirectory,
                        SoundpacksFolderName);
                    AddPackSource(
                        sources,
                        seenRoots,
                        nestedSoundpacks,
                        stableId,
                        displayName + " (legacy Soundpacks folder)",
                        false);
                }
            }


            return sources;
        }

        private static void AddPackSource(
            List<SoundpackSource> sources,
            HashSet<string> seenRoots,
            string packParentDirectory,
            string stableId,
            string displayName,
            bool isPrimary)
        {
            if (string.IsNullOrWhiteSpace(packParentDirectory))
                return;

            try
            {
                string fullParent = Path.GetFullPath(packParentDirectory);
                if (!seenRoots.Add(fullParent))
                    return;

                if (!Directory.Exists(fullParent))
                    return;

                sources.Add(new SoundpackSource
                {
                    PackParentDirectory = EnsureTrailingSeparator(fullParent),
                    StableId = stableId,
                    DisplayName = displayName,
                    IsPrimary = isPrimary
                });
            }
            catch (Exception exception)
            {
                Mod.DiagnosticWarning(
                    $"Ignoring invalid soundpack source '{packParentDirectory}': " +
                    exception.Message);
            }
        }

        private static string GetSubscribedModsPath()
        {
            return Mod.SubscribedModsPath;
        }

        private static string GetStableSubscriptionId(string directoryName)
        {
            if (string.IsNullOrWhiteSpace(directoryName))
                return "unknown";

            int underscore = directoryName.IndexOf('_');
            if (underscore > 0)
            {
                string prefix = directoryName.Substring(0, underscore);
                if (prefix.All(char.IsDigit))
                    return prefix;
            }

            return directoryName.Trim();
        }

        private static readonly KeyValuePair<string, string>[] s_tramFiles =
        {
            new KeyValuePair<string, string>("Tram/Engine", "Tram/tram-engine.ogg"),
            new KeyValuePair<string, string>("Tram/Rolling", "Tram/tram-rolling.ogg")
        };

        private static bool HasDeclaredSharedGroup(Dictionary<string,string> sharedFiles,string targetGroup)
        {
            if(sharedFiles==null) return false;
            foreach(var shared in sharedFiles)
            {
                string[] parts=shared.Key.Split('/');
                string category=parts.Length==2?NormalizeCategory(parts[0]):null;
                if(parts.Length==2 && category!=null
                    && TryNormalizeSharedGroups(category,parts[1],out string[] groups)
                    && groups.Contains(targetGroup,StringComparer.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool TryLoadPack(
            string directory,
            SoundpackSource source,
            out SoundpackInfo pack)
        {
            pack = null;

            try
            {
                string manifestPath = Path.Combine(directory, ManifestFileName);
                if (!File.Exists(manifestPath))
                    return false;

                ManifestDocument document;

                string manifestJson = File.ReadAllText(manifestPath, Encoding.UTF8);
                manifestJson = Regex.Replace(
                    manifestJson,
                    "(\"version\"\\s*:\\s*)\"([0-9]+)\"",
                    "$1$2",
                    RegexOptions.IgnoreCase);

                byte[] manifestBytes = Encoding.UTF8.GetBytes(manifestJson);
                using (MemoryStream stream = new MemoryStream(manifestBytes))
                {
                    document = (ManifestDocument)new DataContractJsonSerializer(
                        typeof(ManifestDocument), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }).ReadObject(stream);
                }

                if (document?.Version == 2)
                {
                    // Version 2 has one filename per game clip. Only present files participate.
                    if (document.Mappings == null) document.Mappings = new List<ManifestMapping>();
                    foreach (var slot in s_fileNameMappings)
                    {
                        string[] parts = slot.Key.Split('|');
                        string category = parts[0];
                        string filename = parts[1] + ".ogg";
                        if (File.Exists(Path.Combine(directory, category, filename)))
                            document.Mappings.Add(new ManifestMapping { Category = category, File = filename, AudioKey = slot.Value });
                    }
                }

                // A manifest may carry only motor profiles. Audio categories still require valid audio.
                string vvvfPath = Path.Combine(directory, "VVVFPattern.json");
                if (!File.Exists(vvvfPath))
                {
                    vvvfPath = Path.Combine(directory, "VVVFPatterns.json");
                    if (!File.Exists(vvvfPath)) vvvfPath = null;
                }

                if (document == null
                    || (document.Version != SupportedManifestVersion && document.Version != 2)
                    || (document.Mappings == null && document.SharedFiles == null && document.AssetRules == null && vvvfPath == null))
                {
                    Mod.DiagnosticWarning($"Invalid or unsupported manifest: {manifestPath}");
                    return false;
                }

                string packRoot = EnsureTrailingSeparator(Path.GetFullPath(directory));
                string packFolderName = new DirectoryInfo(directory).Name;
                string packName = string.IsNullOrWhiteSpace(document.Name)
                    ? packFolderName
                    : document.Name.Trim();

                if (string.IsNullOrWhiteSpace(packFolderName) || string.IsNullOrWhiteSpace(packName))
                    return false;

                string packId;
                if (source.IsPrimary
                    || string.Equals(source.StableId, "legacy-local", StringComparison.OrdinalIgnoreCase))
                {
                    packId = packFolderName;
                }
                else
                {
                    string relativePackFolder = directory.Substring(source.PackParentDirectory.Length)
                        .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    packId = source.StableId + ":" + relativePackFolder.Replace('\\', '/');
                }

                var mappings = new List<SoundpackEntry>();
                var slotDeclarations = new List<SoundpackSlotDeclaration>();
                var assetRules = ParseAssetAudioRules(document.AssetRules,packName,packRoot);
                var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var declaredTargetFiles = new Dictionary<string, string>(StringComparer.Ordinal);
                var sharedCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var sharedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var resolvedSharedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                foreach (ManifestMapping item in document.Mappings ?? new List<ManifestMapping>())
                {
                    if (item == null || item.Enabled == false || string.IsNullOrWhiteSpace(item.Category)
                        || string.IsNullOrWhiteSpace(item.Target) || string.IsNullOrWhiteSpace(item.AudioKey))
                        continue;

                    string declaredCategory=NormalizeCategory(item.Category);
                    if (declaredCategory == null) continue;
                    string declarationKey = DeclaredTargetMappingKey(declaredCategory, item.Target, item.AudioKey.Trim());
                    if (!declaredTargetFiles.ContainsKey(declarationKey))
                        declaredTargetFiles.Add(declarationKey, item.File);
                }

                foreach (ManifestMapping item in document.Mappings ?? new List<ManifestMapping>())
                {
                    if (item == null || item.Enabled == false)
                        continue;

                    string category = NormalizeCategory(item.Category);
                    if (category == null && string.IsNullOrWhiteSpace(item.Category))
                        category = InferCategoryFromFilePath(item.File);

                    if (category == null)
                    {
                        Mod.DiagnosticWarning(
                            $"Invalid/missing category '{item.Category}' in '{packName}': target={item.Target}, file={item.File}. Specify a supported category explicitly.");
                        continue;
                    }

                    string originalAudioKey = string.IsNullOrWhiteSpace(item.AudioKey)
                        ? null
                        : item.AudioKey.Trim();
                    if (string.IsNullOrWhiteSpace(originalAudioKey) && !IsEffectCategory(category)
                        && !TryInferAudioKeyFromFileName(category, item.File, out originalAudioKey))
                    {
                        if (!string.IsNullOrWhiteSpace(item.Slot))
                            Mod.DiagnosticWarning($"Could not register slot declaration for '{item.AudioKey}' in '{packName}': add an audioKey.");
                    }
                    string declaredSlot = null;
                    if (!string.IsNullOrWhiteSpace(item.Slot))
                    {
                        bool validSlot = (category == "Tram" || category == "Subway")
                                && (item.Slot.Equals("Engine", StringComparison.OrdinalIgnoreCase)
                                    || item.Slot.Equals("Rolling", StringComparison.OrdinalIgnoreCase))
                            || (category == "Train" || category == "BulletTrain") && (item.Slot.Equals("EngineLoop1", StringComparison.OrdinalIgnoreCase)
                                || item.Slot.Equals("EngineLoop2", StringComparison.OrdinalIgnoreCase)
                                || item.Slot.Equals("Rolling", StringComparison.OrdinalIgnoreCase));
                        if (!validSlot)
                        {
                            Mod.DiagnosticWarning($"Invalid rail slot '{item.Slot}' in '{packName}': category={category}, clip={originalAudioKey}.");
                            continue;
                        }

                        declaredSlot = item.Slot.Equals("Engine", StringComparison.OrdinalIgnoreCase)
                            ? "Engine"
                            : item.Slot.Equals("Rolling", StringComparison.OrdinalIgnoreCase)
                                ? "Rolling"
                                : item.Slot;
                    }

                    string audioKey = originalAudioKey;
                    if (string.IsNullOrWhiteSpace(audioKey) && !IsEffectCategory(category))
                    {
                        if (!TryInferAudioKeyFromFileName(category, item.File, out audioKey))
                        {
                            Mod.DiagnosticWarning(
                                $"Could not infer sound type from '{item.File}' for '{category}' in '{packName}'. " +
                                "Add an explicit audioKey or use one of the documented canonical filenames.");
                            continue;
                        }

                        if (Mod.DiagnosticsEnabled) Mod.log.Info(
                            $"[Soundpack filename mapping] {category}/{Path.GetFileName(item.File)} -> {audioKey}");
                    }

                    string knownSlot=KnownVehicleSoundSlot(category,audioKey);
                    if(!string.IsNullOrWhiteSpace(declaredSlot) && knownSlot!=null
                        && !declaredSlot.Equals(knownSlot,StringComparison.OrdinalIgnoreCase))
                    {
                        Mod.DiagnosticWarning($"Rail slot '{declaredSlot}' does not match original clip '{audioKey}' in '{packName}'.");
                        continue;
                    }
                    if(!string.IsNullOrWhiteSpace(declaredSlot) && !string.IsNullOrWhiteSpace(originalAudioKey)
                        && originalAudioKey!="*" && originalAudioKey.IndexOfAny(new[]{'/','\\'})<0
                        && (string.IsNullOrWhiteSpace(item.Target) || item.Target==item.Target.Trim() && item.Target!="*"))
                        slotDeclarations.Add(new SoundpackSlotDeclaration
                        {
                            Category=category,AudioKey=originalAudioKey,
                            VehicleTarget=string.IsNullOrWhiteSpace(item.Target)?null:item.Target,Slot=declaredSlot
                        });

                    if(!string.IsNullOrWhiteSpace(item.Group))
                    {
                        bool tramEngine=item.Group.Equals("Engine",StringComparison.OrdinalIgnoreCase)
                            || item.Group.Equals("TramEngine",StringComparison.OrdinalIgnoreCase);
                        bool tramRolling=item.Group.Equals("Rolling",StringComparison.OrdinalIgnoreCase)
                            || item.Group.Equals("TramRolling",StringComparison.OrdinalIgnoreCase);
                        bool tramGroup=category=="Tram" && (tramEngine || tramRolling);
                        string expectedSlot=tramEngine?"Engine":"Rolling";
                        string expectedAudioKey=tramEngine
                            ?"public_transportation_tram_engine_loop":"public_transportation_tram_car_loop";
                        string normalizedGroup="Tram/"+(tramEngine?"Engine":"Rolling");
                        if (!tramGroup || declaredSlot!=expectedSlot || string.IsNullOrWhiteSpace(audioKey)
                            || !string.Equals(item.Target,null,StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(item.Target)
                            || !string.IsNullOrWhiteSpace(item.Event) || !string.IsNullOrWhiteSpace(item.Scope))
                        {
                            Mod.DiagnosticWarning($"Invalid rail group mapping in '{packName}': category={category}, audioKey={audioKey}, slot={declaredSlot}, group={item.Group}.");
                            continue;
                        }
                        if(KnownVehicleSoundSlot(category,audioKey)!=expectedSlot
                            || !audioKey.Equals(expectedAudioKey,StringComparison.OrdinalIgnoreCase))
                        {
                            Mod.DiagnosticWarning($"Rail group mapping in '{packName}' requires its matching vanilla audioKey: group={item.Group}, audioKey={audioKey}.");
                            continue;
                        }
                        if(!TryResolveSoundFile(item.File,category,packRoot,out string groupFile))
                        {
                            Mod.DiagnosticWarning($"Missing/invalid rail group file '{item.File}' in '{packName}': group={normalizedGroup}.");
                            continue;
                        }
                        if(resolvedSharedFiles.ContainsKey(normalizedGroup))
                        {
                            Mod.DiagnosticWarning($"Duplicate rail group mapping '{normalizedGroup}' in '{packName}'.");
                            continue;
                        }
                        sharedCategories.Add(category);
                        sharedGroups.Add(normalizedGroup);
                        resolvedSharedFiles[normalizedGroup]=groupFile;
                        continue;
                    }

                    if (!TryResolveSoundFile(
                        item.File,
                        category,
                        packRoot,
                        out string fullFilePath, IsEffectCategory(category) && !string.IsNullOrEmpty(item.Event)))
                    {
                        Mod.DiagnosticWarning(
                            $"Missing/invalid sound file '{item.File}' in '{packName}': category={category}, target={item.Target}, clip={item.AudioKey}, event={item.Event}.");
                        continue;
                    }

                    if (IsEffectCategory(category))
                    {
                        if (!(string.IsNullOrEmpty(item.Scope) ? TryEffectKey(category, item.Target, item.AudioKey, item.Event, out audioKey) : TryScopedEventKey(category,item.Scope,item.Target,item.AudioKey,item.Event,out audioKey)))
                        { Mod.DiagnosticWarning($"Invalid effect mapping in {packName}: category={category}, target={item.Target}, clip={item.AudioKey}, event={item.Event}, file={item.File}"); continue; }
                    }
                    else if (!string.IsNullOrWhiteSpace(item.Target))
                    {
                        if(item.Target!=item.Target.Trim() || item.Target=="*" || string.IsNullOrWhiteSpace(item.AudioKey) || !string.IsNullOrEmpty(item.Event) || !string.IsNullOrEmpty(item.Scope))
                        { Mod.DiagnosticWarning("Invalid targeted vehicle mapping in "+packName); continue; }
                        audioKey=VehicleSoundSystem.Key(item.Target,audioKey);
                    }
                    else if (!IsSupportedAudioKey(category, audioKey))
                    {
                        if(string.IsNullOrWhiteSpace(audioKey) || audioKey=="*" || audioKey.IndexOfAny(new[]{'/', '\\'})>=0)
                        { Mod.DiagnosticWarning($"Invalid original audioKey '{audioKey}' for '{category}' in '{packName}'."); continue; }
                        if (Mod.DiagnosticsEnabled) Mod.log.Info($"Owner-scoped mapping retained in '{packName}': category={category}, original={audioKey}, file={fullFilePath}. Requires discovery on a matching vehicle.");
                    }

                    string uniqueKey = category + "|" + audioKey;
                    if (!seenKeys.Add(uniqueKey))
                    {
                        Mod.DiagnosticWarning($"Duplicate audio mapping '{audioKey}' in '{packName}'.");
                        continue;
                    }

                    mappings.Add(new SoundpackEntry
                    {
                        Category = category,
                        AudioKey = audioKey,
                        VehicleTarget = IsEffectCategory(category) ? null : item.Target,
                        Slot = KnownVehicleSoundSlot(category, originalAudioKey) ?? declaredSlot,
                        RequiresObservedOwner = !IsEffectCategory(category) && !IsSupportedAudioKey(category,audioKey),
                        RelativePath = fullFilePath
                    });
                }

                var nativeArrivalTargets = new HashSet<string>(mappings.Where(m => m.Category == "TrainArrival" && m.AudioKey.Contains("/clip/")).Select(m => m.AudioKey.Substring(0, m.AudioKey.LastIndexOf("/clip/", StringComparison.Ordinal))), StringComparer.OrdinalIgnoreCase);
                int conflictingArrivalEvents = mappings.RemoveAll(m => m.Category == "TrainArrival" && m.AudioKey.EndsWith("/event/Arrived", StringComparison.Ordinal) && nativeArrivalTargets.Contains(m.AudioKey.Substring(0,m.AudioKey.Length-"/event/Arrived".Length)));
                if (conflictingArrivalEvents > 0) Mod.DiagnosticWarning("Ignored arrival events in " + packName + ": native clip replacements take precedence for the same target.");
                if (document.SharedFiles != null)
                    foreach (var shared in document.SharedFiles.OrderBy(SharedGroupPriority)
                        .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
                    {
                        var parts = shared.Key.Split('/');
                        string[] normalizedGroups=Array.Empty<string>();
                        string sharedFile=null;
                        string normalizedCategory=parts.Length==2?NormalizeCategory(parts[0]):null;
                        if (parts.Length == 2 && normalizedCategory!=null
                            && TryNormalizeSharedGroups(normalizedCategory, parts[1], out normalizedGroups)
                            && TryResolveSoundFile(shared.Value,normalizedCategory,packRoot,out sharedFile))
                        {
                            foreach (string normalizedGroup in normalizedGroups)
                            {
                                if (resolvedSharedFiles.ContainsKey(normalizedGroup))
                                {
                                    Mod.DiagnosticWarning("Duplicate shared sound group after normalization in '"+packName+"': "+shared.Key+" -> "+normalizedGroup);
                                    continue;
                                }
                                sharedCategories.Add(normalizedGroup.Substring(0,normalizedGroup.IndexOf('/')));
                                sharedGroups.Add(normalizedGroup);
                                resolvedSharedFiles[normalizedGroup] = sharedFile;
                            }
                        }
                        else Mod.DiagnosticWarning("Unavailable shared sound in '"+packName+"': "+shared.Key+" -> "+shared.Value
                            +". Valid groups: Tram = Engine, Rolling; Subway = Electric, Diesel, Rolling, Engine; Train/BulletTrain = ElectronicEngine, DieselEngine, WheelTruck.");
                    }
                foreach (KeyValuePair<string,string> convention in s_tramFiles)
                {
                    if (resolvedSharedFiles.ContainsKey(convention.Key)
                        || HasDeclaredSharedGroup(document.SharedFiles,convention.Key)
                        || !TryResolveSoundFile(convention.Value,"Tram",packRoot,out string conventionFile))
                        continue;
                    sharedCategories.Add("Tram");
                    sharedGroups.Add(convention.Key);
                    resolvedSharedFiles[convention.Key]=conventionFile;
                }
                if (mappings.Count == 0 && sharedCategories.Count == 0 && assetRules.Count == 0 && vvvfPath == null)
                {
                    Mod.DiagnosticWarning($"Soundpack '{packName}' contains no valid mappings.");
                    return false;
                }

                pack = new SoundpackInfo
                {
                    Id = packId,
                    Name = packName,
                    SourceName = source.DisplayName,
                    SharedCategories = sharedCategories,
                    SharedGroups = sharedGroups,
                    ResolvedSharedFiles = resolvedSharedFiles,
                    DeclaredTargetFiles = declaredTargetFiles,
                    DirectoryPath = directory,
                    VvvfPath = vvvfPath,
                    // Direct PDX folders include a changing version suffix. Keep existing audio IDs intact.
                    VvvfScope = source.StableId == "pdx-root" ? "pdx-root:" + GetStableSubscriptionId(packFolderName) : packId,
                    SourceRoot = source.PackParentDirectory,
                    Mappings = mappings,
                    SlotDeclarations = slotDeclarations,
                    AssetRules = assetRules
                };

                foreach (SoundpackEntry mapping in mappings)
                {
                    if (!pack.MappingIndex.TryGetValue(mapping.Category, out var categoryMappings))
                        pack.MappingIndex[mapping.Category] = categoryMappings =
                            new Dictionary<string, SoundpackEntry>(StringComparer.OrdinalIgnoreCase);
                    if (!categoryMappings.ContainsKey(mapping.AudioKey))
                        categoryMappings.Add(mapping.AudioKey, mapping);
                }
                foreach(AssetAudioRule rule in assetRules)
                {
                    if(!pack.AssetRulesByPrefab.TryGetValue(rule.PrefabName,out var rulesForPrefab))
                        pack.AssetRulesByPrefab.Add(rule.PrefabName,rulesForPrefab=new List<AssetAudioRule>());
                    rulesForPrefab.Add(rule);
                    if(!string.IsNullOrWhiteSpace(rule.AssetId))
                    {
                        string identity=AssetRuleIdentityKey(rule.SourceKind,rule.SubscriptionId,rule.AssetId);
                        if(!pack.AssetRulesByIdentity.TryGetValue(identity,out var identityRules))
                            pack.AssetRulesByIdentity.Add(identity,identityRules=new List<AssetAudioRule>());
                        identityRules.Add(rule);
                    }
                }
                return true;
            }
            catch (Exception exception)
            {
                Mod.DiagnosticWarning($"Could not load soundpack '{directory}': {exception.Message}");
                return false;
            }
        }

        private static List<AssetAudioRule> ParseAssetAudioRules(
            List<ManifestAssetRule> manifestRules,string packName,string packRoot)
        {
            var result=new List<AssetAudioRule>();
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(ManifestAssetRule manifestRule in manifestRules??new List<ManifestAssetRule>())
            {
                if(manifestRule==null || string.IsNullOrWhiteSpace(manifestRule.PrefabName)
                    || manifestRule.PrefabName!=manifestRule.PrefabName.Trim()
                    || !(manifestRule.SourceKind=="Subscribed" || manifestRule.SourceKind=="Builtin")
                    || manifestRule.SourceKind=="Subscribed" && string.IsNullOrWhiteSpace(manifestRule.SubscriptionId)
                    || manifestRule.SourceKind=="Builtin" && string.IsNullOrWhiteSpace(manifestRule.AssetId))
                {
                    Mod.DiagnosticWarning("Invalid assetRules identity in '"+packName+"'.");
                    continue;
                }
                if(!string.IsNullOrWhiteSpace(manifestRule.AudioCategory)
                    && !IsKnownCategory(manifestRule.AudioCategory))
                {
                    Mod.DiagnosticWarning("Invalid assetRules category in '"+packName+"': "+manifestRule.AudioCategory);
                    continue;
                }
                string identity=manifestRule.SourceKind+"|"+manifestRule.SubscriptionId+"|"+manifestRule.AssetId+"|"+manifestRule.PrefabName;
                if(!seen.Add(identity))
                {
                    Mod.DiagnosticWarning("Duplicate assetRules identity in '"+packName+"': "+manifestRule.PrefabName);
                    continue;
                }
                var slots=new Dictionary<string,AssetAudioSlotRule>(StringComparer.OrdinalIgnoreCase);
                foreach(var pair in manifestRule.Slots??new Dictionary<string,ManifestAssetSlotRule>())
                {
                    ManifestAssetSlotRule slot=pair.Value;
                    if(string.IsNullOrWhiteSpace(pair.Key) || pair.Key!=pair.Key.Trim() || slot==null
                        || !(slot.Mode=="FollowCategory" || slot.Mode=="GameOriginal" || slot.Mode=="CustomOgg"))
                    {
                        Mod.DiagnosticWarning("Invalid assetRules slot in '"+packName+"': "+pair.Key);
                        continue;
                    }
                    string resolved=null;
                    if(slot.Mode=="CustomOgg")
                    {
                        if(!TryResolveAssetRuleFile(slot.File,packRoot,out resolved))
                        {
                            Mod.DiagnosticWarning("Missing/invalid assetRules OGG in '"+packName+"': "+slot.File);
                            continue;
                        }
                    }
                    if(!slots.ContainsKey(pair.Key))
                        slots.Add(pair.Key,new AssetAudioSlotRule{Mode=slot.Mode,File=resolved});
                }
                result.Add(new AssetAudioRule { SourceKind=manifestRule.SourceKind,SubscriptionId=manifestRule.SubscriptionId,
                    AssetId=manifestRule.AssetId,PrefabName=manifestRule.PrefabName,AudioCategory=NormalizeCategory(manifestRule.AudioCategory),Slots=slots });
            }
            return result;
        }

        private static bool TryResolveAssetRuleFile(string file,string packRoot,out string fullPath)
        {
            return TryResolveSoundFile(file, "", packRoot, out fullPath, true);
        }

        private static bool TryResolveSoundFile(
            string file,
            string category,
            string packRoot,
            out string fullFilePath, bool eventPath = false)
        {
            fullFilePath = null;

            if (string.IsNullOrWhiteSpace(file))
                return false;

            string candidate = file.Trim().Replace('\\', '/');
            // Legacy bare filenames remain relative to their category directory.
            // Explicit paths are relative to the pack, independent of the sound category.
            if (candidate.StartsWith("/", StringComparison.Ordinal) || Path.IsPathRooted(candidate)
                || !Path.GetExtension(candidate).Equals(".ogg", StringComparison.OrdinalIgnoreCase)) return false;
            string[] parts = candidate.Split('/');
            if (parts.Any(part => string.IsNullOrWhiteSpace(part) || part == "." || part == ".."
                || part.EndsWith(" ", StringComparison.Ordinal) || part.EndsWith(".", StringComparison.Ordinal)
                || part.IndexOfAny(new[] { ':', '*', '?', '\"', '<', '>', '|' }) >= 0
                || part.Any(char.IsControl))) return false;
            string fullPath;
            try
            {
                string root = EnsureTrailingSeparator(Path.GetFullPath(packRoot));
                fullPath = Path.GetFullPath(Path.Combine(root,
                    parts.Length == 1 && !(eventPath && File.Exists(Path.Combine(root,candidate))) ? category + "/" + candidate : candidate));
                if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath)) return false;
                // Do not allow junctions/symlinks inside the pack to escape containment.
                for (string current = fullPath; current.Length > root.TrimEnd(Path.DirectorySeparatorChar).Length;
                    current = Path.GetDirectoryName(current))
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
            }
            catch { return false; }

            fullFilePath = fullPath;
            return true;
        }

        private static string InferCategoryFromFilePath(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return null;

            string normalized = filePath.Trim().Replace('\\', '/');
            int separator = normalized.IndexOf('/');
            if (separator <= 0)
                return null;

            return NormalizeCategory(normalized.Substring(0, separator));
        }

        private static string NormalizeCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category))
                return null;

            foreach (string supported in GetSupportedCategories())
            {
                if (supported.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase))
                    return supported;
            }

            return null;
        }

        private static string EnsureTrailingSeparator(string path)
        {
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
        }

        [DataContract]
        private sealed class ManifestDocument
        {
            [DataMember(Name = "name")]
            public string Name { get; set; }

            [DataMember(Name = "version")]
            public int Version { get; set; }

            [DataMember(Name = "sharedFiles")] public Dictionary<string,string> SharedFiles {get;set;}
            [DataMember(Name = "assetRules", EmitDefaultValue = false)] public List<ManifestAssetRule> AssetRules {get;set;}
            [DataMember(Name = "mappings")]
            public List<ManifestMapping> Mappings { get; set; }
        }

        [DataContract]
        private sealed class ManifestAssetRule
        {
            [DataMember(Name = "sourceKind")] public string SourceKind {get;set;}
            [DataMember(Name = "subscriptionId", EmitDefaultValue = false)] public string SubscriptionId {get;set;}
            [DataMember(Name = "assetId", EmitDefaultValue = false)] public string AssetId {get;set;}
            [DataMember(Name = "prefabName")] public string PrefabName {get;set;}
            [DataMember(Name = "audioCategory", EmitDefaultValue = false)] public string AudioCategory {get;set;}
            [DataMember(Name = "slots", EmitDefaultValue = false)] public Dictionary<string,ManifestAssetSlotRule> Slots {get;set;}
        }

        [DataContract]
        private sealed class ManifestAssetSlotRule
        {
            [DataMember(Name = "mode")] public string Mode {get;set;}
            [DataMember(Name = "file", EmitDefaultValue = false)] public string File {get;set;}
        }

        [DataContract]
        private sealed class ManifestMapping
        {
            [DataMember(Name = "enabled", EmitDefaultValue = false)] public bool? Enabled { get; set; }
            [DataMember(Name = "category", EmitDefaultValue = false)]
            public string Category { get; set; }

            [DataMember(Name = "audioKey", EmitDefaultValue = false)]
            public string AudioKey { get; set; }

            [DataMember(Name = "scope", EmitDefaultValue = false)] public string Scope { get; set; }
            [DataMember(Name = "target", EmitDefaultValue = false)] public string Target { get; set; }
            [DataMember(Name = "slot", EmitDefaultValue = false)] public string Slot { get; set; }
            [DataMember(Name = "group", EmitDefaultValue = false)] public string Group { get; set; }
            [DataMember(Name = "event", EmitDefaultValue = false)] public string Event { get; set; }
            [DataMember(Name = "file")]
            public string File { get; set; }
        }


        internal static readonly string[] EffectCategories = { "Siren", "TrainArrival", "Building", "StationAmbient" };
        internal static bool IsNativeArrival(string owner,string clip)
        {
            string key=EffectKey("TrainArrival",owner,clip);
            string selected=Mod.Settings?.EffectPack("TrainArrival");
            return TryGetPack("TrainArrival",selected,out var pack) && pack.Mappings.Any(m=>m.AudioKey.Equals(key,StringComparison.OrdinalIgnoreCase));
        }
        internal static bool IsEffectCategory(string value) => Array.IndexOf(EffectCategories, value) >= 0;
        // Length-delimited identity avoids collisions; never resolve an owner-specific effect by clip alone.
        internal static string EffectKey(string category, string target, string clip, bool arrival = false) =>
            "effect/" + category + "/" + target.Length + "/" + target + "/" + (arrival ? "event/" : "clip/") + clip;
        internal static string CommonArrivalKey(string ev) => "effect/TrainArrival/scope/TrainStations/event/" + ev;
        internal static bool IsArrivalEvent(string ev) => ev == "Arrived" || ev == "Approaching";
        internal static bool TryScopedEventKey(string category,string scope,string target,string clip,string ev,out string key)
        {
            key=null;
            if(category!="TrainArrival" || scope!="TrainStations" || !string.IsNullOrEmpty(target)
                || !string.IsNullOrEmpty(clip) || !IsArrivalEvent(ev)) return false;
            key=CommonArrivalKey(ev); return true;
        }
        internal static bool TryEffectKey(string category, string target, string clip, string ev, out string key)
        {
            key = null;
            if (!IsEffectCategory(category) || string.IsNullOrWhiteSpace(target) || target != target.Trim() || target == "*") return false;
            bool arrival = !string.IsNullOrEmpty(ev);
            if (arrival ? category != "TrainArrival" || !IsArrivalEvent(ev) || !string.IsNullOrEmpty(clip) : string.IsNullOrWhiteSpace(clip)) return false;
            key = EffectKey(category, target, arrival ? ev : clip, arrival);
            return true;
        }
    }
}
