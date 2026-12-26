using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Sound_Tuner { public partial class VehicleSoundSystem {

        private static readonly char[] AudioKeySeparators = { '_', '-', '.', '/', '\\', ' ' };

        private static string NormalizeVvvfCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category)) return string.Empty;
            string normalized = category.Trim().Replace(" ", string.Empty);
            int slash = normalized.IndexOf('/');
            if (slash > 0) normalized = normalized.Substring(0, slash);
            return normalized;
        }

        internal static bool IsVvvfSupportedCategory(string category)
        {
            string normalized = NormalizeVvvfCategory(category);
            return string.Equals(normalized, "Train", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "Subway", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "Tram", StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalized, "BulletTrain", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsRollingGroupCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category)) return false;
            string[] parts = category.Split(AudioKeySeparators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.Equals(part, "Rolling", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "WheelTruck", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "Wheel", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "Bogie", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "Brake", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(part, "Braking", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string StripTrailingDigits(string token)
        {
            if (string.IsNullOrEmpty(token)) return string.Empty;
            int end = token.Length;
            while (end > 0 && char.IsDigit(token[end - 1]))
                end--;
            return end == token.Length ? token : token.Substring(0, end);
        }

        internal static bool IsVvvfRollingAudioKey(string audioKey)
        {
            if (string.IsNullOrWhiteSpace(audioKey)) return false;
            string[] rawParts = audioKey.Split(AudioKeySeparators, StringSplitOptions.RemoveEmptyEntries);
            string prev = string.Empty;
            for (int i = 0; i < rawParts.Length; i++)
            {
                string token = StripTrailingDigits(rawParts[i]).ToLowerInvariant();
                if (token.Length == 0) continue;

                if (token == "rolling" || token == "roll" || token == "wheel" || token == "wheels"
                    || token == "wheeltruck" || token == "bogie" || token == "bogies"
                    || token == "flange" || token == "railjoint" || token == "trackjoint" || token == "clack")
                    return true;

                // public_transportation_train_car_loop, public_transportation_subway_car_loop 등 대차 롤링 키 차단
                if (token == "loop" && (prev == "car" || prev == "cars" || prev == "carriage" || prev == "coach" || prev == "trailer"))
                    return true;

                prev = token;
            }
            return false;
        }

        private static bool IsNonTractionAudioKey(string audioKey)
        {
            if (string.IsNullOrWhiteSpace(audioKey)) return false;
            string[] rawParts = audioKey.Split(AudioKeySeparators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rawParts.Length; i++)
            {
                string token = StripTrailingDigits(rawParts[i]).ToLowerInvariant();
                if (token == "horn" || token == "horns" || token == "bell" || token == "bells"
                    || token == "whistle" || token == "door" || token == "doors"
                    || token == "brake" || token == "brakes" || token == "braking"
                    || token == "siren" || token == "sirens" || token == "arrival" || token == "arriving"
                    || token == "announcement" || token == "chime" || token == "squeal"
                    || token == "compressor" || token == "pantograph" || token == "beep"
                    || token == "buzzer" || token == "alarm")
                    return true;
            }
            return false;
        }

        internal static bool IsVvvfEngineOrMotorAudioKey(string audioKey)
        {
            if (string.IsNullOrWhiteSpace(audioKey)) return false;
            string[] rawParts = audioKey.Split(AudioKeySeparators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < rawParts.Length; i++)
            {
                string token = StripTrailingDigits(rawParts[i]).ToLowerInvariant();
                if (token == "engine" || token == "engines" || token == "motor" || token == "motors")
                    return true;
            }
            return false;
        }

        // Only a verified category rule can route a rail vehicle's observed Subway motor.
        // A matching filename, a targeted OGG or a synthetic fallback alone is insufficient.
        private static bool UsesRoutedSubwayMotor(Slot slot, string owner, string category, string audioKey)
        {
            if (slot == null || !string.Equals(category, "Subway", StringComparison.OrdinalIgnoreCase)
                || string.Equals(slot.DetectedCategory, category, StringComparison.OrdinalIgnoreCase)
                || !IsRailAudioCategory(slot.DetectedCategory)
                || !string.Equals(audioKey, GetStandardElectricEngineKey(category), StringComparison.OrdinalIgnoreCase)
                || !slot.Clips.Contains(audioKey, StringComparer.OrdinalIgnoreCase)) return false;

            var route = ResolveAudioCategory(owner, slot.DetectedCategory, audioKey, false);
            return route.IsExplicit && string.Equals(route.Category, category, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 네이티브 풀 소스와 fallback 소스가 공통으로 사용하는 단일 VVVF 적격 판정 게이트.
        /// 범위: Train, Subway, Tram, BulletTrain / 롤링 제외 / engine·motor 중 전기 견인만 허용.
        /// </summary>
        internal static string EvaluateVvvfEligibility(string owner, string category, string audioKey, bool verifiedElectricTraction,
            out string tractionSource)
        {
            tractionSource = "not-applicable";
            if (string.IsNullOrWhiteSpace(owner)) return "owner-missing";
            if (string.IsNullOrWhiteSpace(audioKey)) return "audio-key-missing";
            if (!IsVvvfSupportedCategory(category)) return "category-out-of-scope";
            if (IsRollingGroupCategory(category)) return "rolling-group-excluded";
            if (IsVvvfRollingAudioKey(audioKey)) return "rolling-excluded";
            if (IsNonTractionAudioKey(audioKey)) return "non-traction-excluded";
            if (!IsVvvfEngineOrMotorAudioKey(audioKey)) return "key-not-engine-or-motor";
            bool? manual = GetAssetVvvfTractionOverride(owner);
            if (manual.HasValue)
            {
                tractionSource = manual.Value ? "asset-electric" : "asset-excluded";
                return manual.Value ? "eligible" : "asset-excluded";
            }
            inventory.TryGetValue(owner, out var slot);
            if (verifiedElectricTraction || slot?.ElectricTraction == true)
                tractionSource = "game-electric";
            else if (UsesRoutedSubwayMotor(slot, owner, category, audioKey))
                tractionSource = "subway-electric-route";
            else
            {
                tractionSource = "unconfirmed";
                return "electric-traction-not-confirmed";
            }
            return "eligible";
        }

        internal static string CategoryForTrackType(Game.Net.TrackTypes trackType) =>
            trackType==Game.Net.TrackTypes.Train ? "Train":
            trackType==Game.Net.TrackTypes.Tram ? "Tram":
            trackType==Game.Net.TrackTypes.Subway ? "Subway":"Other";

        [DataContract] private class Document : IExtensibleDataObject
        {
            [DataMember] public int Version = 1;
            [DataMember] public bool LegacyMigrationCompleted = false;
            [DataMember] public List<Entry> ArchivedConflicts = new List<Entry>();
            [DataMember] public List<string> MigrationConflicts = new List<string>();
            [DataMember] public SortedDictionary<string,Entry> ArchivedEntries = new SortedDictionary<string,Entry>(StringComparer.Ordinal);
            [DataMember] public List<EffectOverride> Effects = new List<EffectOverride>();
            [DataMember] public List<EffectOverride> ArchivedEffects = new List<EffectOverride>();
            public ExtensionDataObject ExtensionData { get; set; }
            [DataMember] public SortedDictionary<string, Entry> Entries = new SortedDictionary<string,Entry>(StringComparer.Ordinal);
            public Document Copy()
            {
                var copy=(Document)MemberwiseClone();
                copy.Entries=new SortedDictionary<string,Entry>(StringComparer.Ordinal);
                foreach(var pair in Entries) copy.Entries.Add(pair.Key,pair.Value?.Copy());
                copy.ArchivedEntries=new SortedDictionary<string,Entry>(StringComparer.Ordinal);
                foreach(var pair in ArchivedEntries) copy.ArchivedEntries.Add(pair.Key,pair.Value?.Copy());
                copy.ArchivedConflicts=ArchivedConflicts.Select(item=>item?.Copy()).ToList();
                copy.Effects=Effects.Select(item=>item?.Copy()).ToList();
                copy.ArchivedEffects=ArchivedEffects.Select(item=>item?.Copy()).ToList();
                copy.MigrationConflicts=new List<string>(MigrationConflicts);
                return copy;
            }
        }
        [DataContract] private class Entry : IExtensibleDataObject
        {
            public ExtensionDataObject ExtensionData { get; set; }
            [DataMember] public string SourceKind;
            [DataMember] public string AssetId;
            [DataMember] public string PackagePath;
            [DataMember] public string SubscriptionId;
            [DataMember] public Dictionary<string,string> SuggestedFiles=new Dictionary<string,string>();
            [DataMember] public string PrefabName; [DataMember] public string Category; [DataMember] public string[] Subcategories; [DataMember] public bool Active;
            [DataMember] public Dictionary<string,string> Sounds = new Dictionary<string,string>();
            public Entry Copy()
            {
                var copy=(Entry)MemberwiseClone();
                copy.Sounds=Sounds==null?null:new Dictionary<string,string>(Sounds,Sounds.Comparer);
                copy.SuggestedFiles=SuggestedFiles==null?null:new Dictionary<string,string>(SuggestedFiles,SuggestedFiles.Comparer);
                copy.Subcategories=Subcategories==null?null:(string[])Subcategories.Clone();
                return copy;
            }
        }
        [DataContract]
        private sealed class AssetAudioRuleDocument : IExtensibleDataObject
        {
            [DataMember(Name="version")] public int Version = 1;
            [DataMember(Name="rules")] public List<AssetAudioRule> Rules = new List<AssetAudioRule>();
            public ExtensionDataObject ExtensionData { get; set; }
        }
        internal struct AudioCategoryResolution
        {
            internal string Category;
            internal string Source;
            internal bool IsExplicit => Source=="personal-rule" || (Source!=null && Source.StartsWith("manifest-rule:",StringComparison.Ordinal));
        }
        [DataContract]
        private sealed class AssetAudioRule : IExtensibleDataObject
        {
            [DataMember(Name="sourceKind")] public string SourceKind;
            [DataMember(Name="subscriptionId")] public string SubscriptionId;
            [DataMember(Name="assetId")] public string AssetId;
            [DataMember(Name="packagePath")] public string PackagePath;
            [DataMember(Name="prefabName")] public string PrefabName;
            [DataMember(Name="audioCategory", EmitDefaultValue=false)] public string AudioCategory;
            [DataMember(Name="vvvfPatternId", EmitDefaultValue=false)] public string VvvfPatternId;
            [DataMember(Name="vvvfElectricTraction", EmitDefaultValue=false)] public bool? VvvfElectricTraction;
            [DataMember(Name="slots")] public Dictionary<string,AssetAudioSlotRule> Slots = new Dictionary<string,AssetAudioSlotRule>(StringComparer.OrdinalIgnoreCase);
            public ExtensionDataObject ExtensionData { get; set; }
        }
        [DataContract]
        private sealed class AssetAudioSlotRule : IExtensibleDataObject
        {
            [DataMember(Name="mode")] public string Mode;
            [DataMember(Name="file", EmitDefaultValue=false)] public string File;
            public ExtensionDataObject ExtensionData { get; set; }
        }
        private static readonly object assetAudioRulesLock = new object();
        private static readonly object assetAudioFilesLock = new object();
        private static AssetAudioRuleDocument assetAudioRules;
        private static Dictionary<string,List<AssetAudioRule>> assetAudioRulesByPrefab;
        private static Dictionary<string,List<AssetAudioRule>> assetAudioRulesByIdentity;
        private static bool assetAudioRulesInvalid;
        private static int assetAudioEditorVersion;
        private static int assetAudioFilesVersion;
        private static string[] assetAudioFiles;
        private static string assetAudioFilesRoot;
        private static string assetAudioFilesStatus="Private OGG list has not been loaded.";
        private static string assetAudioPreviewSubscription;
        private static string[] assetAudioPreviewOwners=Array.Empty<string>();
        internal static int GetAssetAudioEditorVersion()
        {
            EnsureAssetOverrideReferences();
            return Volatile.Read(ref assetAudioEditorVersion);
        }
        internal static void InvalidateAssetAudioEditorOptions() => Interlocked.Increment(ref assetAudioEditorVersion);
        internal static int GetAssetAudioFilesVersion() => Volatile.Read(ref assetAudioFilesVersion);
        private static string AssetAudioRulesPath => Path.Combine(Mod.LocalSoundpacksPath,"AssetAudioRules.json");
        internal static void RefreshAssetAudioRules()
        {
            lock(assetAudioRulesLock) { assetAudioRules=null; assetAudioRulesByPrefab=null; assetAudioRulesByIdentity=null; assetAudioRulesInvalid=false; }
            InvalidateAssetAudioEditorOptions();
        }
        private static void IndexAssetAudioRules(AssetAudioRuleDocument document)
        {
            var byPrefab=new Dictionary<string,List<AssetAudioRule>>(StringComparer.Ordinal);
            var byIdentity=new Dictionary<string,List<AssetAudioRule>>(StringComparer.Ordinal);
            foreach(var rule in document.Rules)
            {
                if(rule==null || string.IsNullOrEmpty(rule.PrefabName)) continue;
                if(!byPrefab.TryGetValue(rule.PrefabName,out var prefabRules))
                    byPrefab.Add(rule.PrefabName,prefabRules=new List<AssetAudioRule>());
                prefabRules.Add(rule);
                if(string.IsNullOrWhiteSpace(rule.AssetId)) continue;
                string identity=SoundpackCatalog.AssetRuleIdentityKey(rule.SourceKind,rule.SubscriptionId,rule.AssetId);
                if(!byIdentity.TryGetValue(identity,out var identityRules))
                    byIdentity.Add(identity,identityRules=new List<AssetAudioRule>());
                identityRules.Add(rule);
            }
            assetAudioRulesByPrefab=byPrefab;
            assetAudioRulesByIdentity=byIdentity;
        }
        private static DataContractJsonSerializer AssetAudioRuleSerializer() =>
            new DataContractJsonSerializer(typeof(AssetAudioRuleDocument),
                new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat=true });

        private static AssetAudioRuleDocument CloneAssetAudioRules(AssetAudioRuleDocument source)
        {
            using(var stream=new MemoryStream())
            {
                AssetAudioRuleSerializer().WriteObject(stream,source);
                stream.Position=0;
                return (AssetAudioRuleDocument)AssetAudioRuleSerializer().ReadObject(stream);
            }
        }

        private static AssetAudioRuleDocument ReadAssetAudioRules()
        {
            lock(assetAudioRulesLock)
            {
                if(assetAudioRules!=null) return assetAudioRules;
                if(!File.Exists(AssetAudioRulesPath))
                {
                    assetAudioRules=new AssetAudioRuleDocument();
                    IndexAssetAudioRules(assetAudioRules);
                    return assetAudioRules;
                }
                try
                {
                    using(var stream=File.OpenRead(AssetAudioRulesPath))
                        assetAudioRules=(AssetAudioRuleDocument)AssetAudioRuleSerializer().ReadObject(stream);
                    if(assetAudioRules==null || assetAudioRules.Version!=1 || assetAudioRules.Rules==null)
                        throw new InvalidDataException("Unsupported AssetAudioRules.json schema");
                    foreach(var rule in assetAudioRules.Rules)
                        if(rule.Slots==null) rule.Slots=new Dictionary<string,AssetAudioSlotRule>(StringComparer.OrdinalIgnoreCase);
                    IndexAssetAudioRules(assetAudioRules);
                    return assetAudioRules;
                }
                catch(Exception ex)
                {
                    assetAudioRulesInvalid=true;
                    Mod.DiagnosticWarning("Asset audio rules could not be loaded; the original file will not be overwritten: "+ex.Message);
                    assetAudioRules=new AssetAudioRuleDocument();
                    IndexAssetAudioRules(assetAudioRules);
                    return assetAudioRules;
                }
            }
        }

        private static bool SaveAssetAudioRules(AssetAudioRuleDocument document)
        {
            lock(assetAudioRulesLock)
            {
                if(assetAudioRulesInvalid)
                {
                    Mod.DiagnosticError("Asset audio rules were not saved because the existing file is invalid.");
                    return false;
                }
                Directory.CreateDirectory(Mod.LocalSoundpacksPath);
                string temp=AssetAudioRulesPath+"."+Guid.NewGuid().ToString("N")+".tmp";
                try
                {
                    using(var stream=File.Create(temp))
                    using(var writer=JsonReaderWriterFactory.CreateJsonWriter(stream,Encoding.UTF8,true,true))
                        AssetAudioRuleSerializer().WriteObject(writer,document);
                    if(File.Exists(AssetAudioRulesPath)) File.Replace(temp,AssetAudioRulesPath,null);
                    else File.Move(temp,AssetAudioRulesPath);
                    assetAudioRules=document;
                    IndexAssetAudioRules(document);
                    return true;
                }
                catch(Exception ex)
                {
                    Mod.DiagnosticError("Asset audio rules could not be saved: "+ex.Message);
                    return false;
                }
                finally { if(File.Exists(temp)) File.Delete(temp); }
            }
        }

        private static bool AssetRuleMatches(AssetAudioRule rule,string name,Origin origin)
        {
            if(rule==null || !string.Equals(rule.PrefabName,name,StringComparison.Ordinal)) return false;
            if(!string.Equals(rule.SourceKind,origin.Kind,StringComparison.Ordinal)) return false;
            if(!string.IsNullOrWhiteSpace(rule.SubscriptionId)
                && !string.Equals(rule.SubscriptionId,origin.Subscription,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.IsNullOrWhiteSpace(rule.AssetId)
                && !string.Equals(rule.AssetId,origin.Id,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.IsNullOrWhiteSpace(rule.SubscriptionId) || !string.IsNullOrWhiteSpace(rule.AssetId)) return true;
            return !string.IsNullOrWhiteSpace(rule.PackagePath) && !string.IsNullOrWhiteSpace(origin.Package)
                && string.Equals(rule.PackagePath,origin.Package,StringComparison.OrdinalIgnoreCase);
        }

        private static bool AssetRuleIdentityMatches(AssetAudioRule rule,Origin origin)
        {
            return rule!=null && !string.IsNullOrWhiteSpace(rule.AssetId)
                && string.Equals(rule.SourceKind,origin.Kind,StringComparison.Ordinal)
                && string.Equals(rule.AssetId,origin.Id,StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(rule.SubscriptionId)
                    || string.Equals(rule.SubscriptionId,origin.Subscription,StringComparison.OrdinalIgnoreCase));
        }

        private static AssetAudioRule FindAssetAudioRule(string name,Origin origin)
        {
            if(string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(origin.Kind) || origin.Kind=="Unknown") return null;
            ReadAssetAudioRules();
            lock(assetAudioRulesLock)
            {
                if(assetAudioRulesByPrefab.TryGetValue(name,out var prefabRules))
                    foreach(AssetAudioRule rule in prefabRules)
                        if(AssetRuleMatches(rule,name,origin)) return rule;
                string identityKey=AssetIdentityKey(origin);
                if(identityKey==null || !assetAudioRulesByIdentity.TryGetValue(identityKey,out var identityRules))
                    return null;
                AssetAudioRule match=null;
                foreach(AssetAudioRule rule in identityRules)
                    if(AssetRuleIdentityMatches(rule,origin))
                    {
                        if(match!=null)
                        {
                            SoundpackCatalog.ReportAssetRuleIdentityIssue("personal",name,match.PrefabName,rule.PrefabName);
                            return null;
                        }
                        match=rule;
                    }
                if(match==null || !HasUniqueAssetIdentity(name,AssetIdentityKey(origin))) return null;
                SoundpackCatalog.ReportAssetRuleIdentityIssue("personal",name,match.PrefabName,false);
                return match;
            }
        }

        private static AssetAudioRule FindAssetAudioRule(AssetAudioRuleDocument document,string owner,Origin origin)
        {
            AssetAudioRule exact=document.Rules.FirstOrDefault(candidate=>AssetRuleMatches(candidate,owner,origin));
            if(exact!=null || string.IsNullOrWhiteSpace(origin.Id)
                || !HasUniqueAssetIdentity(owner,origin.Kind,origin.Subscription,origin.Id)) return exact;
            AssetAudioRule match=null;
            foreach(AssetAudioRule candidate in document.Rules)
                if(AssetRuleIdentityMatches(candidate,origin))
                {
                    if(match!=null) return null;
                    match=candidate;
                }
            return match;
        }

        internal static AudioCategoryResolution ResolveAudioCategory(string owner,string detectedCategory,string clip=null,bool includeManifestTarget=true)
        {
            return ResolveAudioCategoryCore(owner,detectedCategory,clip,includeManifestTarget,null,false,out _,out _,out _);
        }

        internal static AudioCategoryResolution ResolveAudioCategoryAndSlotRule(string owner,string detectedCategory,
            string clip,string slotKey,out bool hasSlotRule,out string mode,out string file)
        {
            return ResolveAudioCategoryCore(owner,detectedCategory,clip,true,slotKey,true,
                out hasSlotRule,out mode,out file);
        }

        private static AudioCategoryResolution ResolveAudioCategoryCore(string owner,string detectedCategory,string clip,
            bool includeManifestTarget,string slotKey,bool resolveSlotRule,out bool hasSlotRule,out string mode,out string file)
        {
            hasSlotRule=false;mode=null;file=null;
            AssetAudioRule personalRule=null;
            Origin origin=default(Origin);
            bool hasOrigin=origins.TryGetValue(owner??"",out origin);
            if(hasOrigin) personalRule=FindAssetAudioRule(owner,origin);

            bool hasPersonalSlot=false;
            string slotMode=null,slotFile=null;
            if(resolveSlotRule && personalRule?.Slots!=null && personalRule.Slots.TryGetValue(slotKey??"",out var personalSlot))
            {
                hasPersonalSlot=true;
                slotMode=personalSlot?.Mode;
                slotFile=personalSlot?.File;
            }

            bool personalCategoryKnown=SoundpackCatalog.IsKnownCategory(personalRule?.AudioCategory);
            bool hasManifestRule=false;
            string manifestCategory=null,packId=null;
            SoundpackCatalog.AssetAudioSlotRule manifestSlot=null;
            if(hasOrigin && (!personalCategoryKnown || resolveSlotRule && !hasPersonalSlot))
                hasManifestRule=SoundpackCatalog.TryGetSelectedRailAssetRule(owner,origin.Kind,origin.Subscription,origin.Id,
                    out manifestCategory,out manifestSlot,out packId,resolveSlotRule?slotKey:null,origin.IdentityKey);

            if(string.Equals(manifestCategory,"BulletTrain",StringComparison.OrdinalIgnoreCase)
                && (personalCategoryKnown
                    || !string.Equals(detectedCategory,"Train",StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(slotKey) || TrainSoundRouting.GetSlot(slotKey)==null))
                manifestSlot=null;

            if(!hasPersonalSlot && manifestSlot!=null)
            {
                slotMode=manifestSlot.Mode;
                slotFile=manifestSlot.File;
            }
            if(resolveSlotRule && (hasPersonalSlot || manifestSlot!=null))
            {
                mode=slotMode;
                file=slotFile;
                hasSlotRule=mode=="GameOriginal" || mode=="CustomOgg";
            }

            if(personalCategoryKnown)
                return ResolveExplicitAudioCategory(personalRule.AudioCategory,detectedCategory,clip,"personal-rule");
            if(hasManifestRule && SoundpackCatalog.IsKnownCategory(manifestCategory))
                return ResolveExplicitAudioCategory(manifestCategory,detectedCategory,clip,"manifest-rule:"+packId);
            if(includeManifestTarget && !string.IsNullOrEmpty(owner) && !string.IsNullOrEmpty(clip)
                && manifestVehicleAudioCategories.TryGetValue(owner,out var ownerCategories)
                && ownerCategories.TryGetValue(clip,out string targetCategory))
                return new AudioCategoryResolution{Category=targetCategory,Source="manifest-target"};
            return new AudioCategoryResolution{Category=detectedCategory,Source="detected"};
        }

        private static AudioCategoryResolution ResolveExplicitAudioCategory(string requestedCategory,
            string detectedCategory,string clip,string source)
        {
            if(!string.Equals(requestedCategory,"BulletTrain",StringComparison.OrdinalIgnoreCase))
                return new AudioCategoryResolution{Category=requestedCategory,Source=source};
            if(string.IsNullOrEmpty(source) || !source.StartsWith("manifest-rule:",StringComparison.Ordinal))
                return new AudioCategoryResolution{Category=detectedCategory,Source="detected"};
            bool trainOwner=string.Equals(detectedCategory,"Train",StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(clip) || TrainSoundRouting.GetSlot(clip)!=null);
            if(trainOwner)
                return new AudioCategoryResolution{Category="BulletTrain",Source=source};
            return new AudioCategoryResolution{Category=detectedCategory,Source="detected"};
        }

        internal static string EffectiveAudioCategory(string owner,string detectedCategory)
        {
            return ResolveAudioCategory(owner,detectedCategory,null,false).Category;
        }

        internal static string GetVehicleAudioCategory(string owner,string detectedCategory,string clip)
        {
            return ResolveAudioCategory(owner,detectedCategory,clip).Category;
        }

        internal static bool IsVvvfElectricEngine(string owner,string category,string audioKey, bool verifiedElectricTraction = false)
        {
            return string.Equals(GetVvvfEligibilityReason(owner,category,audioKey,verifiedElectricTraction),"eligible",StringComparison.Ordinal);
        }
        internal static void SetVehicleElectricTraction(string owner, bool electric)
        {
            if (owner == null) return;
            if (inventory.TryGetValue(owner, out var slot)) slot.ElectricTraction = electric;
        }

        internal static string GetVvvfEligibilityReason(string owner,string category,string audioKey, bool verifiedElectricTraction = false) =>
            EvaluateVvvfEligibility(owner, category, audioKey, verifiedElectricTraction, out _);

        internal static bool? GetAssetVvvfTractionOverride(string owner)
        {
            if (string.IsNullOrWhiteSpace(owner) || !origins.TryGetValue(owner, out var origin)) return null;
            return FindAssetAudioRule(owner, origin)?.VvvfElectricTraction;
        }

        internal static string GetAssetVvvfTractionSetting(string owner)
        {
            bool? value=GetAssetVvvfTractionOverride(owner);
            return value.HasValue ? (value.Value ? "Electric" : "NonElectric") : "Auto";
        }

        internal static bool SaveAssetVvvfTraction(string owner,string selection)
        {
            if (string.IsNullOrWhiteSpace(owner) || !origins.TryGetValue(owner,out var origin)
                || (selection!="Auto" && selection!="Electric" && selection!="NonElectric")) return false;
            var document=CloneAssetAudioRules(ReadAssetAudioRules());
            var rule=FindAssetAudioRule(document,owner,origin);
            if(rule==null)
            {
                if(selection=="Auto") return true;
                rule=new AssetAudioRule { SourceKind=origin.Kind,SubscriptionId=origin.Subscription,AssetId=origin.Id,
                    PackagePath=origin.Package,PrefabName=owner,Slots=new Dictionary<string,AssetAudioSlotRule>(StringComparer.OrdinalIgnoreCase) };
                document.Rules.Add(rule);
            }
            rule.VvvfElectricTraction=selection=="Auto" ? (bool?)null : selection=="Electric";
            if(rule.VvvfElectricTraction==null && rule.AudioCategory==null && rule.Slots.Count==0
                && string.IsNullOrWhiteSpace(rule.VvvfPatternId)) document.Rules.Remove(rule);
            if(!SaveAssetAudioRules(document)) return false;
            InvalidateAssetAudioEditorOptions();
            if(Mod.Settings?.EnableVvvfBeta==true) VvvfAudioSynth.RefreshBindings();
            SoundTunerSystem.RequestReload();
            return true;
        }

        private static Dictionary<string,string[]> fallbackKeysByOwner=new Dictionary<string,string[]>(StringComparer.Ordinal);
        internal static int FallbackMappingVersion { get; private set; }
        internal static string[] GetNoOriginalClipFallbackAudioKeys(string owner) =>
            owner!=null && fallbackKeysByOwner.TryGetValue(owner,out var keys) ? keys : Array.Empty<string>();

        internal static string GetStandardElectricEngineKey(string category)
        {
            if (string.Equals(category,"Train",StringComparison.OrdinalIgnoreCase)
                || string.Equals(category,"BulletTrain",StringComparison.OrdinalIgnoreCase))
                return "public_transportation_train_engine_loop1";
            if (string.Equals(category,"Subway",StringComparison.OrdinalIgnoreCase))
                return "public_transportation_subway_engine_loop";
            if (string.Equals(category,"Tram",StringComparison.OrdinalIgnoreCase))
                return "public_transportation_tram_engine_loop";
            return null;
        }
        internal static bool HasObservedVehicleClips(string owner) =>
            owner!=null && inventory.TryGetValue(owner,out var slot) && slot.Clips.Length!=0;
        internal static bool HasNoOriginalClipFallbackMappings() => noOriginalClipFallbackMappings.Count>0;
        internal static bool HasUnclassifiedNoOriginalClipFallbackMappings() => hasUnclassifiedNoOriginalClipFallbackMappings;

        private static bool IsRailAudioCategory(string category) =>
            string.Equals(category,"Train",StringComparison.OrdinalIgnoreCase)
            || string.Equals(category,"BulletTrain",StringComparison.OrdinalIgnoreCase)
            || string.Equals(category,"Subway",StringComparison.OrdinalIgnoreCase)
            || string.Equals(category,"Tram",StringComparison.OrdinalIgnoreCase);

        internal static string GetDetectedVehicleCategory(string owner,string fallback)
        {
            return inventory.TryGetValue(owner??"",out var slot)?slot.DetectedCategory:fallback;
        }

        internal static string GetAssetIdentityDescription(string owner)
        {
            if(!origins.TryGetValue(owner??"",out var origin)) return "identity=unresolved";
            return "sourceKind="+(origin.Kind??"Unknown")+" subscriptionId="+(origin.Subscription??"<none>")+
                " assetId="+(origin.Id??"<none>")+" packagePath="+(origin.Package??"<none>");
        }

        internal static bool HasUniqueAssetIdentity(string owner,string sourceKind,string subscriptionId,string assetId)
        {
            if(string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(sourceKind) || string.IsNullOrWhiteSpace(assetId))
                return false;
            return HasUniqueAssetIdentity(owner,SoundpackCatalog.AssetRuleIdentityKey(sourceKind,subscriptionId,assetId));
        }

        internal static bool HasUniqueAssetIdentity(string owner,string identityKey)
        {
            return !string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(identityKey)
                && assetOwnersByIdentity.TryGetValue(identityKey,out var owners)
                && owners.Count==1 && owners.Contains(owner);
        }

        private static bool HasUniqueAssetIdentity(string owner,Origin origin)
        {
            string identityKey=AssetIdentityKey(origin);
            return !string.IsNullOrEmpty(owner) && identityKey!=null
                && assetOwnersByIdentity.TryGetValue(identityKey,out var owners)
                && owners.Count==1 && owners.Contains(owner);
        }

        internal static bool TryGetAssetAudioSlotRule(string owner,string slotKey,out string mode,out string file)
        {
            return TryGetAssetAudioSlotRule(owner,slotKey,out mode,out file,out _);
        }

        internal static bool TryGetAssetAudioSlotRule(string owner,string slotKey,out string mode,out string file,out string sourcePackId)
        {
            mode=null; file=null; sourcePackId=null;
            if(!origins.TryGetValue(owner??"",out var origin)) return false;
            var rule=FindAssetAudioRule(owner,origin);
            AssetAudioSlotRule slotRule=null;
            if(rule==null || !rule.Slots.TryGetValue(slotKey??"",out slotRule))
            {
                SoundpackCatalog.AssetAudioSlotRule packSlot;
                if(!SoundpackCatalog.TryGetSelectedRailAssetRule(owner,origin.Kind,origin.Subscription,origin.Id,
                    out _,out packSlot,out sourcePackId,slotKey,origin.IdentityKey)) return false;
                if(packSlot!=null) slotRule=new AssetAudioSlotRule{Mode=packSlot.Mode,File=packSlot.File};
            }
            if(slotRule==null) return false;
            mode=slotRule.Mode;
            file=slotRule.File;
            return mode=="GameOriginal" || mode=="CustomOgg";
        }

        internal static bool HasPrivateAudioRule(string owner,string slotKey) =>
            TryGetAssetAudioSlotRule(owner,slotKey,out _,out _);

        internal static string ResolvePrivateAudioFile(string file)
        {
            if(string.IsNullOrWhiteSpace(file) || Path.IsPathRooted(file)) return null;
            try
            {
                string root=Path.GetFullPath(Mod.LocalSoundpacksPath).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
                string full=Path.GetFullPath(Path.Combine(root,file));
                return full.StartsWith(root,StringComparison.OrdinalIgnoreCase)
                    && full.EndsWith(".ogg",StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
            }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                Mod.DiagnosticWarning("Invalid private audio path: "+ex.Message);
                return null;
            }
        }

        internal static string[] GetAssetAudioOwners()
        {
            EnsureAssetOverrideReferences();
            string[] references;
            lock(assetOverrideReferencesLock) references=assetOverrideReferences.Keys.ToArray();
            return inventory.Keys.Concat(effectTargets.Values.Select(item=>(string)item["target"]))
                .Concat(references)
                .Where(name=>!string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal)
                .OrderBy(name=>name,StringComparer.OrdinalIgnoreCase).ToArray();
        }

        internal static string[] GetAssetAudioSlots(string owner)
        {
            EnsureAssetOverrideReferences();
            var slots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(inventory.TryGetValue(owner??"",out var vehicle)) foreach(string clip in vehicle.Clips) slots.Add(clip);
            foreach(var pair in effectTargets)
                if(string.Equals((string)pair.Value["target"],owner,StringComparison.Ordinal)) slots.Add(pair.Key);
            lock(assetOverrideReferencesLock)
                if(assetOverrideReferences.TryGetValue(owner??"",out var reference))
                    slots.UnionWith(reference.Slots);
            return slots.OrderBy(value=>value,StringComparer.OrdinalIgnoreCase).ToArray();
        }

        internal static string[] GetAssetAudioCategories(string owner)
        {
            bool isEffect=effectTargets.Values.Any(item=>string.Equals((string)item["target"],owner,StringComparison.Ordinal));
            bool isVehicle=inventory.ContainsKey(owner??"");
            EnsureAssetOverrideReferences();
            lock(assetOverrideReferencesLock)
                if(assetOverrideReferences.TryGetValue(owner??"",out var reference))
                {
                    isEffect|=reference.HasEffect;
                    isVehicle|=reference.HasVehicle;
                }
            var categories=new HashSet<string>(StringComparer.Ordinal);
            if(isVehicle) categories.UnionWith(new[]{"Car","Tram","Subway","Train","Flight"});
            if(isEffect) categories.UnionWith(SoundpackCatalog.EffectCategories);
            if(categories.Count==0) categories.UnionWith(new[]{"Car","Tram","Subway","Train","Flight"});
            return categories.OrderBy(value=>value,StringComparer.Ordinal).ToArray();
        }

        internal static string GetAssetAudioOwnerLabel(string owner)
        {
            EnsureAssetOverrideReferences();
            bool hasReference;
            AssetAudioOwnerReference reference=null;
            lock(assetOverrideReferencesLock) hasReference=assetOverrideReferences.TryGetValue(owner??"",out reference);
            if(!origins.TryGetValue(owner??"",out var origin))
            {
                if(!hasReference) return owner;
                if(reference.Ambiguous) return owner+" [subscription identity conflict]";
                return owner+" [Subscribed "+reference.Origin.Subscription+"; saved reference]";
            }
            if(hasReference && (reference.Ambiguous || !SameAssetIdentity(origin,reference.Origin)))
                return owner+" [subscription identity conflict]";
            string source=origin.Kind=="Subscribed"?"Subscribed "+origin.Subscription:origin.Kind;
            return owner+" ["+source+"]";
        }

        internal static string GetAssetAudioStatus(string owner,string slotKey)
        {
            bool fromReference;
            if(!TryGetAssetAudioOrigin(owner,out var origin,out fromReference))
            {
                EnsureAssetOverrideReferences();
                lock(assetOverrideReferencesLock)
                    if(assetOverrideReferences.TryGetValue(owner??"",out var unavailable))
                        return unavailable.Ambiguous
                            ? "Asset identity conflicts in AssetOverrides.json; editing is disabled."
                            : "AssetOverrides reference found, but its identity conflicts with the current session.";
                return "Asset not currently discovered";
            }
            var rule=FindAssetAudioRule(owner,origin);
            string detected=inventory.TryGetValue(owner,out var vehicle)?vehicle.DetectedCategory:
                effectTargets.Values.Where(item=>string.Equals((string)item["target"],owner,StringComparison.Ordinal))
                    .Select(item=>(string)item["category"]).FirstOrDefault()??GetAssetAudioReferenceCategory(owner)??"Unknown";
            string sourceClip=vehicle!=null && vehicle.Clips.Contains(slotKey??"",StringComparer.OrdinalIgnoreCase)?slotKey:null;
            AudioCategoryResolution resolution=ResolveAudioCategory(owner,detected,sourceClip);
            string result="detected="+detected+", effective="+resolution.Category+", source="+resolution.Source;
            result+="; manifestRules=automatic from selected vehicle soundpacks";
            if(fromReference) result+="; AssetOverrides reference only, not discovered this session";
            if(!string.IsNullOrEmpty(slotKey) && TryGetAssetAudioSlotRule(owner,slotKey,out string slotMode,out string slotFile,out string slotPackId))
            {
                string slotSource=rule!=null && rule.Slots.ContainsKey(slotKey)?"personal":"manifest:"+slotPackId;
                result+="; slot="+slotMode+" source="+slotSource+(slotMode=="CustomOgg"?" file="+slotFile:"");
            }
            else result+="; slot follows category";
            return result;
        }

        internal static bool HasPrivateArrivalOverrides()
        {
            for(int i=0;i<arrivalRuleTargets.Count;i++)
            {
                string key=arrivalRuleTargets[i];
                if(!effectTargets.TryGetValue(key,out var item) || (string)item["category"]!="TrainArrival" || item["event"]==null) continue;
                if(TryGetAssetAudioSlotRule((string)item["target"],key,out string mode,out _)
                    && mode=="CustomOgg") return true;
            }
            return false;
        }

        internal static void AddAssetAudioEffectMappings(Dictionary<string,string> target)
        {
            foreach(var pair in effectTargets)
            {
                JObject item=pair.Value;
                string owner=(string)item["target"];
                string originalCategory=(string)item["category"];
                string category=EffectiveAudioCategory(owner,originalCategory);
                if(!SoundpackCatalog.TryEffectKey(category,owner,(string)item["audioKey"],(string)item["event"],out string mappedKey))
                    continue;
                if(!TryGetAssetAudioSlotRule(owner,pair.Key,out string mode,out string file,out string sourcePack)) continue;
                if(mode=="GameOriginal") target.Remove(mappedKey);
                else if(mode=="CustomOgg")
                {
                    string path=sourcePack!=null ? file : ResolvePrivateAudioFile(file);
                    if(path!=null) target[mappedKey]=path;
                    else Mod.DiagnosticWarning("Private effect OGG missing/invalid; preserving original effect: owner="+owner+" key="+pair.Key+" file="+file);
                }
            }
        }

        internal static string[] GetAssetAudioFiles()
        {
            lock(assetAudioFilesLock)
            {
                string currentRoot=Path.GetFullPath(Mod.LocalSoundpacksPath).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
                if(assetAudioFiles==null || !string.Equals(assetAudioFilesRoot,currentRoot,StringComparison.OrdinalIgnoreCase))
                    RefreshAssetAudioFilesUnsafe();
                return (string[])(assetAudioFiles??Array.Empty<string>()).Clone();
            }
        }

        internal static bool RefreshAssetAudioFiles()
        {
            lock(assetAudioFilesLock) return RefreshAssetAudioFilesUnsafe();
        }

        private static bool RefreshAssetAudioFilesUnsafe()
        {
            string localRoot=Path.GetFullPath(Mod.LocalSoundpacksPath).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)
                +Path.DirectorySeparatorChar;
            string root=Path.Combine(localRoot,"Overrides");
            string[] files;
            try
            {
                files=Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
                    .Where(file=>string.Equals(Path.GetExtension(file),".ogg",StringComparison.OrdinalIgnoreCase))
                    .Select(file=>Path.GetFullPath(file).Substring(localRoot.Length).Replace(Path.DirectorySeparatorChar,'/'))
                    .OrderBy(file=>file,StringComparer.OrdinalIgnoreCase).ToArray();
                assetAudioFilesStatus="Folder: "+root+"; OGG files: "+files.Length;
            }
            catch(DirectoryNotFoundException)
            {
                files=Array.Empty<string>();
                assetAudioFilesRoot=localRoot.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
                assetAudioFilesStatus="Folder not found: "+root+". Open the folder or add it, then refresh.";
            }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                assetAudioFilesRoot=localRoot.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
                assetAudioFilesStatus="Could not read "+root+": "+ex.Message;
                Mod.DiagnosticWarning("Private OGG list could not be read: "+assetAudioFilesStatus);
                if(assetAudioFiles==null) assetAudioFiles=Array.Empty<string>();
                Interlocked.Increment(ref assetAudioFilesVersion);
                return false;
            }

            assetAudioFiles=files;
            assetAudioFilesRoot=localRoot.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            Interlocked.Increment(ref assetAudioFilesVersion);
            return true;
        }

        internal static string GetAssetAudioFilesStatus()
        {
            lock(assetAudioFilesLock)
            {
                string currentRoot=Path.GetFullPath(Mod.LocalSoundpacksPath).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
                if(assetAudioFiles==null || !string.Equals(assetAudioFilesRoot,currentRoot,StringComparison.OrdinalIgnoreCase))
                    RefreshAssetAudioFilesUnsafe();
                return assetAudioFilesStatus;
            }
        }

        internal static string GetAssetVvvfPatternId(string owner, string category = null, string audioKey = null, bool categoryIsEffective = false)
        {
            var settings = Mod.Settings;
            if (settings == null) return "hyundai-rotem-igbt";
            if (!string.IsNullOrWhiteSpace(owner) && origins.TryGetValue(owner, out var origin))
            {
                AssetAudioRule rule = FindAssetAudioRule(owner, origin);
                if (!string.IsNullOrWhiteSpace(rule?.VvvfPatternId))
                    return VvvfPatternCatalog.NormalizeId(rule.VvvfPatternId);
            }
            string effective = categoryIsEffective ? category : GetVehicleAudioCategory(owner, GetDetectedVehicleCategory(owner, category), audioKey);
            return settings.GetCategoryVvvfPatternId(effective);
        }

        internal static string GetAssetVvvfOverrideId(string owner)
        {
            if (!string.IsNullOrWhiteSpace(owner) && origins.TryGetValue(owner, out var origin))
            {
                var rule = FindAssetAudioRule(owner, origin);
                if (!string.IsNullOrWhiteSpace(rule?.VvvfPatternId))
                    return VvvfPatternCatalog.NormalizeId(rule.VvvfPatternId);
            }
            return Setting.FollowDefaultVvvfPattern;
        }

        internal static bool SaveAssetVvvfPattern(string owner,string patternId)
        {
            if(string.IsNullOrWhiteSpace(owner) || !origins.TryGetValue(owner,out var origin)
                || (patternId != Setting.FollowDefaultVvvfPattern
                    && !VvvfPatternCatalog.GetIds().Contains(patternId,StringComparer.OrdinalIgnoreCase)))
                return false;
            var document=CloneAssetAudioRules(ReadAssetAudioRules());
            var rule=FindAssetAudioRule(document,owner,origin);
            if(rule==null)
            {
                rule=new AssetAudioRule { SourceKind=origin.Kind,SubscriptionId=origin.Subscription,AssetId=origin.Id,
                    PackagePath=origin.Package,PrefabName=owner,Slots=new Dictionary<string,AssetAudioSlotRule>(StringComparer.OrdinalIgnoreCase) };
                document.Rules.Add(rule);
            }
            rule.VvvfPatternId = patternId == Setting.FollowDefaultVvvfPattern
                ? null : VvvfPatternCatalog.NormalizeId(patternId);
            if(!SaveAssetAudioRules(document)) return false;
            if (Mod.Settings?.EnableVvvfBeta == true) VvvfAudioSynth.RefreshOwnerPattern(owner);
            return true;
        }
        internal static bool SaveAssetAudioRule(string owner,string category,string slotKey,string mode,string file)
        {
            return SaveAssetAudioRules(new[]{owner},category,slotKey,mode,file);
        }

        internal static string PreviewAssetAudioPackage(string owner)
        {
            assetAudioPreviewSubscription=null;
            assetAudioPreviewOwners=Array.Empty<string>();
            if(!origins.TryGetValue(owner??"",out var selected) || !IsVerifiedSubscription(selected))
                return "Package preview unavailable: select an asset with a confirmed subscription identity.";
            assetAudioPreviewSubscription=selected.Subscription;
            assetAudioPreviewOwners=GetAssetAudioOwners().Where(name=>origins.TryGetValue(name,out var origin)
                && IsVerifiedSubscription(origin) && origin.Subscription==selected.Subscription)
                .OrderBy(name=>name,StringComparer.Ordinal).ToArray();
            return "Preview: "+assetAudioPreviewOwners.Length+" asset(s) in subscription "+selected.Subscription+": "
                +string.Join(", ",assetAudioPreviewOwners);
        }

        internal static bool SaveAssetAudioRuleToPreviewedPackage(string owner,string category,string slotKey,string mode,string file)
        {
            if(!origins.TryGetValue(owner??"",out var origin) || !IsVerifiedSubscription(origin)
                || assetAudioPreviewSubscription!=origin.Subscription)
            {
                Mod.DiagnosticWarning("Package asset rules were not applied: preview the selected subscription first.");
                return false;
            }
            string[] current=GetAssetAudioOwners().Where(name=>origins.TryGetValue(name,out var item)
                && IsVerifiedSubscription(item) && item.Subscription==origin.Subscription)
                .OrderBy(name=>name,StringComparer.Ordinal).ToArray();
            if(!current.SequenceEqual(assetAudioPreviewOwners,StringComparer.Ordinal))
            {
                Mod.DiagnosticWarning("Package asset rules were not applied: discovered assets changed after preview; preview again.");
                return false;
            }
            return SaveAssetAudioRules(assetAudioPreviewOwners,category,slotKey,mode,file);
        }

        private static bool SaveAssetAudioRules(IEnumerable<string> owners,string category,string slotKey,string mode,string file)
        {
            string[] selectedOwners=(owners??Enumerable.Empty<string>()).Where(name=>!string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal).ToArray();
            if(selectedOwners.Length==0) return false;
            bool resetCategory=string.IsNullOrWhiteSpace(category) || category=="Auto";
            if(!resetCategory && !SoundpackCatalog.IsKnownCategory(category)) return false;
            bool categoryOnly=slotKey=="__CATEGORY_ONLY__";
            AssetAudioSlotRule nextSlot=null;
            if(!categoryOnly && !string.IsNullOrWhiteSpace(slotKey) && mode!="FollowCategory")
            {
                if(mode=="GameOriginal") nextSlot=new AssetAudioSlotRule{Mode="GameOriginal"};
                else if(mode=="CustomOgg" && ResolvePrivateAudioFile(file)!=null)
                    nextSlot=new AssetAudioSlotRule{Mode="CustomOgg",File=file};
                else
                {
                    Mod.DiagnosticWarning("Asset audio rule was not saved: select a valid OGG under Soundpacks/Overrides.");
                    return false;
                }
            }
            var document=CloneAssetAudioRules(ReadAssetAudioRules());
            foreach(string owner in selectedOwners)
            {
                if(!TryGetAssetAudioOrigin(owner,out var origin,out _)
                    || string.IsNullOrWhiteSpace(origin.Id) && string.IsNullOrWhiteSpace(origin.Subscription)
                        && string.IsNullOrWhiteSpace(origin.Package))
                {
                    Mod.DiagnosticWarning("Asset audio rule was not saved: the asset has no unique, verified identity: "+owner);
                    return false;
                }
                var rule=FindAssetAudioRule(document,owner,origin);
                if(rule==null)
                {
                    rule=new AssetAudioRule { SourceKind=origin.Kind,SubscriptionId=origin.Subscription,AssetId=origin.Id,
                        PackagePath=origin.Package,PrefabName=owner,Slots=new Dictionary<string,AssetAudioSlotRule>(StringComparer.OrdinalIgnoreCase) };
                    document.Rules.Add(rule);
                }
                else rule.PrefabName=owner;
                rule.AudioCategory=resetCategory?null:category;
                bool hasSlot=!categoryOnly && !string.IsNullOrWhiteSpace(slotKey)
                    && GetAssetAudioSlots(owner).Contains(slotKey,StringComparer.OrdinalIgnoreCase);
                if(hasSlot)
                {
                    if(nextSlot==null) rule.Slots.Remove(slotKey);
                    else rule.Slots[slotKey]=new AssetAudioSlotRule{Mode=nextSlot.Mode,File=nextSlot.File};
                }
                if(rule.AudioCategory==null && rule.Slots.Count==0 && string.IsNullOrWhiteSpace(rule.VvvfPatternId) && !rule.VvvfElectricTraction.HasValue)
                    document.Rules.Remove(rule);
            }
            if(!SaveAssetAudioRules(document)) return false;
            InvalidateAssetAudioEditorOptions();
            foreach(string owner in selectedOwners)
            {
                if(inventory.TryGetValue(owner,out var vehicle))
                {
                    vehicle.Category=EffectiveAudioCategory(owner,vehicle.DetectedCategory);
                    vehicle.Groups=RemapVehicleGroups(vehicle.DetectedGroups,vehicle.Category);
                }
                if (Mod.Settings?.EnableVvvfBeta == true) VvvfAudioSynth.RefreshOwnerPattern(owner);
            }
            SoundTunerSystem.RequestReload();
            SoundTunerSystem.RequestSettingsRefresh();
            return true;
        }

        internal static bool ClearAssetAudioRules(string owner)
        {
            if(!TryGetAssetAudioOrigin(owner,out var origin,out _)) return false;
            var document=CloneAssetAudioRules(ReadAssetAudioRules());
            var rule=FindAssetAudioRule(document,owner,origin);
            if(rule==null) return true;
            document.Rules.Remove(rule);
            if(!SaveAssetAudioRules(document)) return false;
            if (Mod.Settings?.EnableVvvfBeta == true) VvvfAudioSynth.RefreshOwnerPattern(owner);
            InvalidateAssetAudioEditorOptions();
            if(inventory.TryGetValue(owner,out var vehicle))
            {
                vehicle.Category=vehicle.DetectedCategory;
                vehicle.Groups=RemapVehicleGroups(vehicle.DetectedGroups,vehicle.Category);
            }
            SoundTunerSystem.RequestReload();
            SoundTunerSystem.RequestSettingsRefresh();
            return true;
        }
        private static string IndexPath => Path.Combine(Mod.LocalSoundpacksPath, "AssetOverrides.json");
        private static DataContractJsonSerializer Serializer() => new DataContractJsonSerializer(typeof(Document),
            new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
        private static readonly object overrideDocumentLock=new object();
        private static Document overrideDocument, queuedOverrideDocument;
        private static string overrideDocumentPath;
        private static DateTime overrideWriteTime;
        private static long overrideLength;
        private static Task overrideWriter;
        private static bool overrideWriteFailed;
        private static void GetOverrideStamp(string path,out DateTime time,out long length)
        {
            var info=new FileInfo(path);
            time=info.Exists?info.LastWriteTimeUtc:DateTime.MinValue;
            length=info.Exists?info.Length:-1;
        }
        private static Document CloneDocument(Document doc) => doc.Copy();
        private static Document Read()
        {
            lock(overrideDocumentLock)
            {
                string path=IndexPath;
                GetOverrideStamp(path,out var time,out long length);
                if(overrideDocument!=null && string.Equals(overrideDocumentPath,path,StringComparison.OrdinalIgnoreCase)
                    && (overrideWriter!=null || overrideWriteFailed || time==overrideWriteTime && length==overrideLength))
                    return CloneDocument(overrideDocument);
                overrideDocumentPath=path; overrideWriteTime=time; overrideLength=length;
                var doc=ReadDisk();
                bool compacted=PruneArchivedVehicleData(doc);
                overrideDocument=CloneDocument(doc);
                if(compacted) QueueDocument(doc);
                return doc;
            }
        }
        private static void QueueDocument(Document doc)
        {
            PruneArchivedVehicleData(doc);
            lock(overrideDocumentLock)
            {
                var snapshot=CloneDocument(doc);
                overrideDocument=snapshot;
                overrideDocumentPath=IndexPath;
                queuedOverrideDocument=snapshot;
                overrideWriteFailed=false;
                if(overrideWriter==null) overrideWriter=Task.Run(WriteOverrideQueue);
            }
        }
        private static void WriteOverrideQueue()
        {
            while(true)
            {
                Document next; string path; DateTime expectedTime; long expectedLength;
                lock(overrideDocumentLock)
                {
                    next=queuedOverrideDocument;
                    if(next==null) { overrideWriter=null; return; }
                    queuedOverrideDocument=null;
                    path=overrideDocumentPath; expectedTime=overrideWriteTime; expectedLength=overrideLength;
                }
                try
                {
                    GetOverrideStamp(path,out var time,out long length);
                    if(time!=expectedTime || length!=expectedLength)
                        throw new IOException("AssetOverrides.json changed externally; the pending save was not written.");
                    WriteDocument(next);
                    GetOverrideStamp(path,out time,out length);
                    lock(overrideDocumentLock) { overrideWriteTime=time; overrideLength=length; }
                }
                catch(Exception ex)
                {
                    lock(overrideDocumentLock) { overrideWriteFailed=true; queuedOverrideDocument=null; overrideWriter=null; }
                    Mod.log.Error("AssetOverrides save failed; existing file retained: "+ex.Message);
                    return;
                }
            }
        }
        internal static void FlushAssetOverrides()
        {
            while(true)
            {
                Task writer;
                lock(overrideDocumentLock) writer=overrideWriter;
                if(writer==null) return;
                writer.GetAwaiter().GetResult();
            }
        }
        private static Document ReadDisk()
        {
            string legacy=Path.Combine(Mod.LocalSoundpacksPath,"VehicleOverrides.json");
            bool exists=File.Exists(IndexPath);
            // Normal reads stream directly into the contract. Only legacy migration needs a JSON tree.
            if(exists)
            {
                Document current;
                using(var stream=File.OpenRead(IndexPath)) current=(Document)Serializer().ReadObject(stream);
                if(current==null || current.Version!=1 || current.Entries==null)
                    throw new InvalidDataException("Invalid asset override document");
                current.Effects=current.Effects??new List<EffectOverride>();
                current.ArchivedEffects=current.ArchivedEffects??new List<EffectOverride>();
                current.ArchivedEntries=current.ArchivedEntries??new SortedDictionary<string,Entry>(StringComparer.Ordinal);
                current.MigrationConflicts=current.MigrationConflicts??new List<string>();
                current.ArchivedConflicts=current.ArchivedConflicts??new List<Entry>();
                if(current.LegacyMigrationCompleted || !File.Exists(legacy)) return current;
            }
            var json=exists?JObject.Parse(File.ReadAllText(IndexPath)):new JObject { ["Version"]=1,["Entries"]=new JObject() };
            if((int?)json["Version"]!=1 || !(json["Entries"] is JObject)) throw new InvalidDataException("Invalid asset override document");
            bool migrate=(bool?)json["LegacyMigrationCompleted"]!=true && File.Exists(legacy);
            if(migrate)
            {
                var old=JObject.Parse(File.ReadAllText(legacy));
                if((int?)old["Version"]!=1 || !(old["Entries"] is JObject)) throw new InvalidDataException("Invalid legacy vehicle overrides; migration cancelled");
                var conflicts=json["MigrationConflicts"] as JArray ?? new JArray();
                MergeLegacy(json,old,"",conflicts);
                json["MigrationConflicts"]=conflicts;
                json["LegacyMigrationCompleted"]=true;
            }
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(json.ToString())))
            {
                var doc=(Document)Serializer().ReadObject(stream);
                doc.Effects=doc.Effects??new List<EffectOverride>();
                doc.ArchivedEffects=doc.ArchivedEffects??new List<EffectOverride>();
                doc.ArchivedEntries=doc.ArchivedEntries??new SortedDictionary<string,Entry>(StringComparer.Ordinal);
                doc.MigrationConflicts=doc.MigrationConflicts??new List<string>();
                doc.ArchivedConflicts=doc.ArchivedConflicts??new List<Entry>();
                if(migrate)
                {
                    QueueDocument(doc);
                    Mod.DiagnosticInfo("Legacy overrides migrated; preserved conflicts="+doc.MigrationConflicts.Count);
                }
                return doc;
            }
        }
        private static void MergeLegacy(JObject target,JObject legacy,string prefix,JArray conflicts)
        {
            foreach(var property in legacy.Properties())
            {
                if(property.Name=="LegacyMigrationCompleted" || property.Name=="MigrationConflicts") continue;
                string path=prefix+"/"+property.Name;
                var current=target[property.Name];
                if(current==null || current.Type==JTokenType.Null || current.Type==JTokenType.String && string.IsNullOrEmpty((string)current)) target[property.Name]=property.Value.DeepClone();
                else if(current is JObject a && property.Value is JObject b) MergeLegacy(a,b,path,conflicts);
                else if(!JToken.DeepEquals(current,property.Value))
                {
                    string conflict=path+" legacy="+property.Value.ToString(Newtonsoft.Json.Formatting.None)+" current="+current.ToString(Newtonsoft.Json.Formatting.None);
                    conflicts.Add(conflict); Mod.DiagnosticWarning("Preserved override migration conflict: "+conflict);
                }
            }
        }
        private static void WriteDocument(Document doc)
        {
            Directory.CreateDirectory(Mod.LocalSoundpacksPath);
            string temp=IndexPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var stream=File.Create(temp))
                using(var writer=JsonReaderWriterFactory.CreateJsonWriter(stream,Encoding.UTF8,true,true)) Serializer().WriteObject(writer,doc);
                if(File.Exists(IndexPath)) File.Replace(temp,IndexPath,null); else File.Move(temp,IndexPath);
                InvalidateAssetOverrideReferences();
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }

        private sealed class Slot
        {
            public bool Subscribed;
            public bool ElectricTraction;
            public string LastMappingDiagnostic;
            public string Category;
            public string DetectedCategory;
            public string[] Groups;
            public string[] DetectedGroups;
            public string[] Clips;
            public readonly Dictionary<string,Dictionary<string,string>> GroupsByCategory =
                new Dictionary<string,Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
        }
        private static Dictionary<string, Slot> inventory = new Dictionary<string, Slot>();
        private static Dictionary<string,Dictionary<string,string>> manifestVehicleAudioCategories=
            new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
        private static HashSet<string> noOriginalClipFallbackMappings=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool hasUnclassifiedNoOriginalClipFallbackMappings;
        private static readonly Dictionary<string,UnityEngine.AudioClip> vanillaVehicleClips=
            new Dictionary<string,UnityEngine.AudioClip>(StringComparer.OrdinalIgnoreCase);
        internal struct VanillaVehicleSpeedProfile
        {
            public float MinSpeed,MaxSpeed;
            public float MinPitch,MaxPitch;
            public float MinVolume,MaxVolume;
        }
        private static readonly Dictionary<string,VanillaVehicleSpeedProfile> vanillaVehicleSpeedProfiles=
            new Dictionary<string,VanillaVehicleSpeedProfile>(StringComparer.OrdinalIgnoreCase);
        internal static void RememberVanillaFallbackClip(string category,string audioKey,UnityEngine.AudioClip clip)
        {
            if(clip==null || !SoundpackCatalog.IsSupportedAudioKey(category,audioKey)) return;
            if(!vanillaVehicleClips.ContainsKey(audioKey)) vanillaVehicleClips.Add(audioKey,clip);
        }
        internal static void RememberVanillaVehicleSpeedProfile(string category,string audioKey,float minSpeed,float maxSpeed,
            float minPitch,float maxPitch,float minVolume,float maxVolume)
        {
            if(!SoundpackCatalog.IsSupportedAudioKey(category,audioKey)
                || float.IsNaN(minSpeed)||float.IsInfinity(minSpeed)||float.IsNaN(maxSpeed)||float.IsInfinity(maxSpeed)||maxSpeed<=minSpeed
                || float.IsNaN(minPitch)||float.IsInfinity(minPitch)||float.IsNaN(maxPitch)||float.IsInfinity(maxPitch)
                || float.IsNaN(minVolume)||float.IsInfinity(minVolume)||float.IsNaN(maxVolume)||float.IsInfinity(maxVolume)) return;
            if(!vanillaVehicleSpeedProfiles.ContainsKey(audioKey))
                vanillaVehicleSpeedProfiles.Add(audioKey,new VanillaVehicleSpeedProfile
                {MinSpeed=minSpeed,MaxSpeed=maxSpeed,MinPitch=minPitch,MaxPitch=maxPitch,MinVolume=minVolume,MaxVolume=maxVolume});
        }
        internal static bool TryGetVanillaVehicleSpeedProfile(string audioKey,out VanillaVehicleSpeedProfile profile)
        {
            profile=default(VanillaVehicleSpeedProfile);
            return !string.IsNullOrWhiteSpace(audioKey)
                && vanillaVehicleSpeedProfiles.TryGetValue(audioKey.Trim(),out profile);
        }
        internal static bool TryGetVanillaFallbackClip(string audioKey,out UnityEngine.AudioClip clip)
        {
            clip=null;
            return !string.IsNullOrWhiteSpace(audioKey)
                && vanillaVehicleClips.TryGetValue(audioKey.Trim(),out clip) && clip!=null;
        }
        private static readonly Dictionary<string,HashSet<string>> assetOwnersByIdentity=
            new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        private static bool pendingClipChanges;
        private static int assetInventoryRefreshRequested;
        private static string assetAudioInventoryStatus="Waiting for a city to load.";
        private int lastVehicleCandidates,lastVehicleFailures,lastVehicleSubscribed,lastVehicleBuiltin,lastVehicleUnknown;
        private string lastVehicleScanError;
        private static readonly HashSet<string> classificationConflicts = new HashSet<string>();
        private static readonly Dictionary<string,HashSet<string>> observed = new Dictionary<string,HashSet<string>>();
        internal static string GetAssetAudioInventoryStatus() => Volatile.Read(ref assetAudioInventoryStatus);
        internal static void RequestAssetAudioInventoryRefresh()
        {
            Interlocked.Exchange(ref assetInventoryRefreshRequested,1);
            SetAssetAudioInventoryStatus("Asset inventory refresh queued; waiting for vehicle systems.");
        }
        internal static bool TakeAssetAudioInventoryRefreshRequest() => Interlocked.Exchange(ref assetInventoryRefreshRequested,0)!=0;
        private static void SetAssetAudioInventoryStatus(string status)
        {
            if(string.Equals(Volatile.Read(ref assetAudioInventoryStatus),status,StringComparison.Ordinal)) return;
            Volatile.Write(ref assetAudioInventoryStatus,status);
            InvalidateAssetAudioEditorOptions();
        }
        private static bool IsVerifiedSubscription(Origin origin) =>
            string.Equals(origin.Kind, "Subscribed", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(origin.Subscription);

        private static void RegisterVehicleSlot(string name,Origin origin,string category,string[] groups,string[] clips)
        {
            if (origin.Kind == "Subscribed" && string.IsNullOrWhiteSpace(origin.Subscription))
                origin.Kind = "Unknown";
            if(origins.TryGetValue(name,out var previous) && !string.IsNullOrEmpty(previous.Id) && !string.IsNullOrEmpty(origin.Id) && previous.Id!=origin.Id)
            {
                origin.Kind="Unknown";
                inventory.Remove(name);
                StoreOrigin(name,origin);
                InvalidateAssetAudioEditorOptions();
                Mod.DiagnosticWarning("Conflicting prefab identity: "+name);
                return;
            }
            bool hadOrigin=origins.TryGetValue(name,out var previousOrigin);
            bool hadSlot=inventory.TryGetValue(name,out var previousSlot);
            string[] nextClips=(clips??Array.Empty<string>())
                .Concat(observed.TryGetValue(name,out var knownClips)?knownClips:Enumerable.Empty<string>())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            bool editorOptionsChanged=!hadOrigin || previousOrigin.Kind!=origin.Kind || previousOrigin.Id!=origin.Id
                || previousOrigin.Package!=origin.Package || previousOrigin.Subscription!=origin.Subscription
                || !hadSlot || previousSlot.DetectedCategory!=category
                || !previousSlot.Clips.SequenceEqual(nextClips,StringComparer.OrdinalIgnoreCase);
            StoreOrigin(name,origin);
            string[] detectedGroups=groups??Array.Empty<string>();
            string audioCategory=EffectiveAudioCategory(name,category);
            inventory[name]=new Slot { Subscribed=IsVerifiedSubscription(origin),Category=audioCategory,DetectedCategory=category,
                DetectedGroups=detectedGroups,Groups=RemapVehicleGroups(detectedGroups,audioCategory),
                Clips=nextClips };
            foreach(string clip in inventory[name].Clips) SoundpackCatalog.RecordDiscoveredClip(clip,category);
            if(editorOptionsChanged) InvalidateAssetAudioEditorOptions();
            pendingClipChanges=true;
        }

        private static void StoreOrigin(string owner,Origin origin)
        {
            if(string.IsNullOrWhiteSpace(owner)) return;
            if(origins.TryGetValue(owner,out var previous))
            {
                string previousKey=AssetIdentityKey(previous);
                if(previousKey!=null && assetOwnersByIdentity.TryGetValue(previousKey,out var previousOwners))
                {
                    previousOwners.Remove(owner);
                    if(previousOwners.Count==0) assetOwnersByIdentity.Remove(previousKey);
                }
            }
            string identityKey=AssetIdentityKey(origin);
            origin.IdentityKey=identityKey;
            origins[owner]=origin;
            if(identityKey==null) return;
            if(!assetOwnersByIdentity.TryGetValue(identityKey,out var owners))
                assetOwnersByIdentity.Add(identityKey,owners=new HashSet<string>(StringComparer.Ordinal));
            owners.Add(owner);
        }

        private static void RemoveOrigin(string owner)
        {
            if(string.IsNullOrWhiteSpace(owner) || !origins.TryGetValue(owner,out var previous)) return;
            string identityKey=AssetIdentityKey(previous);
            if(identityKey!=null && assetOwnersByIdentity.TryGetValue(identityKey,out var owners))
            {
                owners.Remove(owner);
                if(owners.Count==0) assetOwnersByIdentity.Remove(identityKey);
            }
            origins.Remove(owner);
        }

        private static void RebuildAssetOwnerIdentityIndex()
        {
            assetOwnersByIdentity.Clear();
            foreach(var pair in origins)
            {
                string identityKey=AssetIdentityKey(pair.Value);
                if(identityKey==null) continue;
                if(!assetOwnersByIdentity.TryGetValue(identityKey,out var owners))
                    assetOwnersByIdentity.Add(identityKey,owners=new HashSet<string>(StringComparer.Ordinal));
                owners.Add(pair.Key);
            }
        }

        private static string AssetIdentityKey(Origin origin) =>
            origin.IdentityKey ?? (string.IsNullOrWhiteSpace(origin.Kind) || string.IsNullOrWhiteSpace(origin.Id) ? null
                : SoundpackCatalog.AssetRuleIdentityKey(origin.Kind,origin.Subscription,origin.Id));

        // Train slots come from native audio keys; remap only the remaining metadata-based categories.
        private static string[] RemapVehicleGroups(string[] detectedGroups,string category)
        {
            var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string group in detectedGroups??Array.Empty<string>())
            {
                int separator=group.IndexOf('/');
                if(separator<0) continue;
                string sourceCategory=group.Substring(0,separator);
                string subtype=group.Substring(separator+1);
                if(category=="Flight")
                {
                    if(sourceCategory=="Flight" && (subtype=="Airplane" || subtype=="Helicopter")) result.Add(group);
                }
                else if(category=="Car")
                {
                    if(group.StartsWith("Car/",StringComparison.OrdinalIgnoreCase)) result.Add(group);
                }
                else if(category=="Subway" && sourceCategory=="Subway")
                {
                    if(subtype=="Electric" || subtype=="Diesel") result.Add("Subway/"+subtype);
                }
                else if(category=="Tram" && sourceCategory=="Tram")
                {
                    if(subtype=="Engine") result.Add("Tram/Engine");
                    else if(subtype=="Rolling") result.Add("Tram/Rolling");
                }
            }
            return result.ToArray();
        }
        private static void Observe(string name, UnityEngine.AudioSource source)
        {
            if(name==null || !inventory.TryGetValue(name,out var slot) || slot.Category=="Other") return;
            string key=SoundPlaybackHarmonyPatches.OriginalLoopKey(source);
            if(string.IsNullOrEmpty(key)) return;
            if(!observed.TryGetValue(name,out var clips)) observed[name]=clips=new HashSet<string>();
            if (!clips.Add(key)) return;
            SoundpackCatalog.RecordDiscoveredClip(key,slot.Category);
            if (slot.Clips.Contains(key, StringComparer.OrdinalIgnoreCase)) return;
            slot.Clips = slot.Clips.Concat(new[] { key }).ToArray();
            InvalidateAssetAudioEditorOptions();
            pendingClipChanges = true;
        }
        internal static bool ObserveVehicleClip(string name, UnityEngine.AudioClip original, out string category)
        {
            category=null;
            if(original==null || SoundTunerSystem.IsCustomClip(original) || !inventory.TryGetValue(name,out var slot) || slot.Category=="Other") return false;
            category=slot.DetectedCategory ?? slot.Category;
            string key=SoundPlaybackHarmonyPatches.NormalizeClipName(original.name);
            if(string.IsNullOrEmpty(key)) return false;
            if(!slot.Clips.Contains(key,StringComparer.OrdinalIgnoreCase))
            {
                if(!observed.TryGetValue(name,out var heard)) observed[name]=heard=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                heard.Add(key); // Preserve first-play discovery during later prefab registration.
                slot.Clips=slot.Clips.Concat(new[]{key}).ToArray();
                InvalidateAssetAudioEditorOptions();
                SoundpackCatalog.RecordDiscoveredClip(key,category); pendingClipChanges=true;
                Mod.DiagnosticInfo("[Vehicle original clip] owner="+name+" category="+category+" clip="+key);
            }
            return true;
        }
        private static void ReportVehicleMapping(string owner,string category,string[] groups,Slot slot,string message)
        {
            if(!Mod.DiagnosticsEnabled || (category!="Subway" && category!="Train")) return;
            if(slot.LastMappingDiagnostic==message) return;
            slot.LastMappingDiagnostic=message;
            Mod.DiagnosticInfo("[Vehicle mapping] owner="+owner+" category="+category+" groups="+string.Join(",",groups)+" "+message);
        }
        private static void LoadPackVehicles(Dictionary<string,string> target)
        {
            var setting=Mod.Settings;
            if(setting==null) { noOriginalClipFallbackMappings.Clear(); fallbackKeysByOwner.Clear(); FallbackMappingVersion++; hasUnclassifiedNoOriginalClipFallbackMappings=false; return; }
            var nextAudioCategories=new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
            var nextNoOriginalClipFallbackMappings=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var nextFallbackKeys=new Dictionary<string,List<string>>(StringComparer.Ordinal);
            bool nextHasUnclassifiedNoOriginalClipFallbackMappings=false;
            foreach(var pair in inventory)
            {
                var slot=pair.Value;
                bool syntheticFallback=slot.Clips.Length==0;
                if(slot.Category=="Other" && !syntheticFallback) continue;
                var diagnostics=new List<string>();
                string diagnosticCategory=EffectiveAudioCategory(pair.Key,slot.DetectedCategory);
                string[] clipsToMap=slot.Clips;
                if(syntheticFallback)
                {
                    string[] candidateCategories=IsRailAudioCategory(slot.DetectedCategory)
                        ? new[]{slot.DetectedCategory,EffectiveAudioCategory(pair.Key,slot.DetectedCategory)}
                        : new[]{"Tram","Subway","Train","BulletTrain"};
                    clipsToMap=candidateCategories.Distinct(StringComparer.OrdinalIgnoreCase)
                        .SelectMany(SoundpackCatalog.GetSupportedAudioKeys)
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                }
                foreach(string clip in clipsToMap)
                {
                    string targetKey=Key(pair.Key,clip);
                    string detectedCategory=slot.DetectedCategory??slot.Category;
                    AudioCategoryResolution categoryResolution=ResolveAudioCategory(pair.Key,detectedCategory,clip,false);
                    bool explicitCategory=categoryResolution.IsExplicit;
                    string category=categoryResolution.Category;
                    string categorySource=categoryResolution.Source;
                    SoundpackCatalog.SoundpackInfo routePack=null;
                    string routePackId=null;
                    string routeFile=null;
                    bool hasManifestRoute=TryFindManifestTargetRoute(pair.Key,slot,clip,category,
                        !explicitCategory,out string manifestCategory,out routePackId,out routePack,out routeFile);
                    bool commonEngineFallback=false;
                    if(syntheticFallback && !hasManifestRoute)
                    {
                        // Only synthesize one verified electric engine slot for a prefab with no
                        // observed clips. Rolling and diesel slots still require an exact route.
                        if(string.Equals(clip,GetStandardElectricEngineKey(category),StringComparison.OrdinalIgnoreCase)
                            && IsVvvfElectricEngine(pair.Key,category,clip))
                        {
                            string selection=SelectedVehiclePackForCategory(setting,slot,pair.Key,category,clip);
                            if(selection!=Setting.DefaultPackId && SoundpackCatalog.TryGetPack(category,selection,out var commonPack))
                            {
                                string groupKey=SelectedVehicleGroup(slot,pair.Key,clip,category,setting);
                                string commonFile=ResolvePackMappingFile(commonPack,category,pair.Key,clip,groupKey,out _);
                                if(commonFile!=null)
                                {
                                    routePackId=selection; routePack=commonPack; commonEngineFallback=true;
                                }
                            }
                            else if(Mod.Settings.EnableVvvfBeta && TryGetVanillaFallbackClip(clip,out _))
                                commonEngineFallback=true;
                        }
                        if(!commonEngineFallback)
                        {
                            diagnostics.Add(clip+" category="+category+" fallback=<none: no exact manifest target>");
                            continue;
                        }
                    }
                    if(syntheticFallback)
                    {
                        nextNoOriginalClipFallbackMappings.Add(targetKey);
                        if(!nextFallbackKeys.TryGetValue(pair.Key,out var keys)) nextFallbackKeys.Add(pair.Key,keys=new List<string>());
                        keys.Add(clip);
                        if(!IsRailAudioCategory(slot.DetectedCategory)) nextHasUnclassifiedNoOriginalClipFallbackMappings=true;
                    }
                    if(hasManifestRoute)
                    {
                        category=manifestCategory;
                        if(!explicitCategory) categorySource="manifest-target";
                        if(!explicitCategory && !string.Equals(category,detectedCategory,StringComparison.OrdinalIgnoreCase))
                        {
                            if(!nextAudioCategories.TryGetValue(pair.Key,out var ownerCategories))
                                nextAudioCategories.Add(pair.Key,ownerCategories=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase));
                            ownerCategories[clip]=category;
                        }
                    }
                    diagnosticCategory=category;
                    string group=SelectedVehicleGroup(slot,pair.Key,clip,category,setting);
                    string[] groups=VehicleGroupsForCategory(slot,category);
                    string routeDetail=clip+" category="+category+" category-source="+categorySource+
                        (syntheticFallback?(commonEngineFallback?" fallback=verified-electric-engine":" fallback=manifest-target"):"");
                    if(TryGetAssetAudioSlotRule(pair.Key,clip,out string privateMode,out string privateFile,out string sourcePack))
                    {
                        if(privateMode=="GameOriginal")
                        {
                            diagnostics.Add(routeDetail+" private=GameOriginal -> <original: explicit>");
                            continue;
                        }
                        if(privateMode=="CustomOgg")
                        {
                            string privatePath=sourcePack!=null ? privateFile : ResolvePrivateAudioFile(privateFile);
                            if(privatePath!=null) target[targetKey]=privatePath;
                            else Mod.DiagnosticWarning("Private asset OGG missing/invalid; preserving original clip: owner="+pair.Key+" clip="+clip+" file="+privateFile);
                            diagnostics.Add(routeDetail+" private=CustomOgg file="+privateFile+" -> "+(privatePath??"<original: private-file-invalid>"));
                            continue;
                        }
                    }
                    string selected=routePackId??SelectedVehiclePackForCategory(setting,slot,pair.Key,category,clip);
                    SoundpackCatalog.SoundpackInfo selectedPack=routePack;
                    if(selectedPack==null && selected!=Setting.DefaultPackId)
                        SoundpackCatalog.TryGetPack(category,selected,out selectedPack);
                    string file=null;
                    string detail="";
                    if(selectedPack!=null)
                        file=ResolvePackMappingFile(selectedPack,category,pair.Key,clip,group,out detail);
                    else if(selected!=Setting.DefaultPackId)
                        detail="pack-unavailable="+selected;

                    string trainFallbackFile=null;
                    if(string.Equals(category,"BulletTrain",StringComparison.OrdinalIgnoreCase))
                    {
                        string trainSelection=SelectedVehiclePackForCategory(setting,slot,pair.Key,"Train",clip);
                        if(trainSelection!=Setting.DefaultPackId
                            && SoundpackCatalog.TryGetPack("Train",trainSelection,out var trainPack))
                        {
                            string trainGroup=SelectedVehicleGroup(slot,pair.Key,clip,"Train",setting);
                            string trainDetail;
                            trainFallbackFile=ResolvePackMappingFile(trainPack,"Train",pair.Key,clip,trainGroup,out trainDetail);
                            if(trainFallbackFile==null) detail="Train fallback="+trainDetail;
                            else if(file==null) detail="BulletTrain unavailable; Train fallback selected="+trainSelection+" group="+(trainGroup??"parent");
                            else target[BulletTrainFallbackKey(pair.Key,clip)]=trainFallbackFile;
                        }
                        else if(trainSelection!=Setting.DefaultPackId)
                            detail="Train fallback pack-unavailable="+trainSelection;
                        else if(file==null)
                            detail="BulletTrain and Train selections are default";
                        if(file==null && trainFallbackFile!=null) file=trainFallbackFile;
                    }

                    if(file!=null)
                    {
                        target[targetKey]=file;
                    }
                    diagnostics.Add(routeDetail+" selected="+selected+" group="+(group??"parent")+
                        (string.Equals(category,"BulletTrain",StringComparison.OrdinalIgnoreCase) && trainFallbackFile!=null?" fallback=Train":"")+
                        " -> "+(file??"<original"+(detail.Length==0?"":": "+detail)+">"));
                }
                ReportVehicleMapping(pair.Key,diagnosticCategory,VehicleGroupsForCategory(slot,diagnosticCategory),slot,
                    slot.Clips.Length==0
                        ? diagnostics.Count==0?"reason=no-original-clips":"reason=no-original-clips fallback="+string.Join("; ",diagnostics)
                        : string.Join("; ",diagnostics));
            }
            manifestVehicleAudioCategories=nextAudioCategories;
            noOriginalClipFallbackMappings=nextNoOriginalClipFallbackMappings;
            fallbackKeysByOwner=nextFallbackKeys.ToDictionary(pair=>pair.Key,pair=>pair.Value.ToArray(),StringComparer.Ordinal);
            FallbackMappingVersion++;
            hasUnclassifiedNoOriginalClipFallbackMappings=nextHasUnclassifiedNoOriginalClipFallbackMappings;
        }

        private static string ResolvePackMappingFile(SoundpackCatalog.SoundpackInfo pack,string category,
            string owner,string clip,string group,out string detail)
        {
            detail="";
            if(pack==null) return null;
            string targetKey=Key(owner,clip);
            SoundpackCatalog.TryGetMapping(pack,category,targetKey,out var exact);
            bool explicitTarget=SoundpackCatalog.TryGetDeclaredTargetMapping(
                pack,category,owner,clip,out string declaredTargetFile);
            string file=null;
            bool exactOwnerMapping=exact!=null
                && (!string.IsNullOrEmpty(exact.VehicleTarget) || exact.RequiresObservedOwner);
            if(exactOwnerMapping)
            {
                if(File.Exists(exact.RelativePath)) file=exact.RelativePath;
                else detail="explicit-file-missing="+exact.RelativePath;
            }
            else if(explicitTarget)
            {
                detail="explicit-file-invalid="+(declaredTargetFile??"<unspecified>");
            }

            if(file==null && !explicitTarget && !exactOwnerMapping)
            {
                if(group!=null && pack.ResolvedSharedFiles.TryGetValue(group,out string sharedFile)
                    && File.Exists(sharedFile))
                    file=sharedFile;
                if(file==null && exact!=null)
                {
                    if(File.Exists(exact.RelativePath)) file=exact.RelativePath;
                    else detail="explicit-file-missing="+exact.RelativePath;
                }
                if(file==null)
                {
                    SoundpackCatalog.TryGetMapping(pack,category,clip,out var common);
                    if(common!=null && File.Exists(common.RelativePath)) file=common.RelativePath;
                }
            }
            return file;
        }

        private static bool TryFindManifestTargetRoute(string owner,Slot slot,string clip,string preferredCategory,
            bool searchOtherCategories,out string category,out string packId,out SoundpackCatalog.SoundpackInfo pack,out string file)
        {
            category=null;packId=null;pack=null;file=null;
            var candidates=new List<Tuple<string,string,SoundpackCatalog.SoundpackInfo,string>>();
            string[] categories=searchOtherCategories?new[]{"Car","Tram","Subway","Train","BulletTrain"}:new[]{preferredCategory};
            foreach(string candidateCategory in categories)
            {
                string selected=SelectedVehiclePackForCategory(Mod.Settings,slot,owner,candidateCategory,clip);
                if(string.IsNullOrWhiteSpace(selected) || selected==Setting.DefaultPackId
                    || !SoundpackCatalog.TryGetPack(candidateCategory,selected,out var candidatePack)
                    || !SoundpackCatalog.TryGetDeclaredTargetMapping(candidatePack,candidateCategory,owner,clip,out string candidateFile))
                    continue;
                candidates.Add(Tuple.Create(candidateCategory,selected,candidatePack,candidateFile));
            }
            if(candidates.Count==0) return false;
            var preferred=candidates.FirstOrDefault(candidate=>string.Equals(candidate.Item1,preferredCategory,StringComparison.OrdinalIgnoreCase));
            if(preferred!=null)
            {
                category=preferred.Item1;packId=preferred.Item2;pack=preferred.Item3;file=preferred.Item4;
                return true;
            }
            if(candidates.Count==1)
            {
                category=candidates[0].Item1;packId=candidates[0].Item2;pack=candidates[0].Item3;file=candidates[0].Item4;
                return true;
            }
            ReportClassificationConflict(owner,"manifest|"+clip,"owner-target mapping exists in multiple audio categories; using detected category");
            return false;
        }

        private static bool SameAssetIdentity(Entry entry,Origin origin)
        {
            bool hasEntryId=!string.IsNullOrWhiteSpace(entry.AssetId);
            bool hasOriginId=!string.IsNullOrWhiteSpace(origin.Id);
            if(hasEntryId && hasOriginId && !string.Equals(entry.AssetId,origin.Id,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.IsNullOrWhiteSpace(entry.SubscriptionId) && !string.IsNullOrWhiteSpace(origin.Subscription)
                && !string.Equals(entry.SubscriptionId,origin.Subscription,StringComparison.OrdinalIgnoreCase)) return false;
            if(hasEntryId && hasOriginId) return true;
            if(!string.IsNullOrWhiteSpace(entry.SubscriptionId) && !string.IsNullOrWhiteSpace(origin.Subscription)) return true;
            if(!string.IsNullOrWhiteSpace(entry.PackagePath) && !string.IsNullOrWhiteSpace(origin.Package))
                return string.Equals(entry.PackagePath,origin.Package,StringComparison.OrdinalIgnoreCase);
            return entry.SourceKind=="UnresolvedLegacy" && !hasEntryId && string.IsNullOrWhiteSpace(entry.SubscriptionId)
                && string.IsNullOrWhiteSpace(origin.Id) && string.IsNullOrWhiteSpace(origin.Subscription)
                && string.IsNullOrWhiteSpace(origin.Package);
        }

        private static bool SameAssetIdentity(Entry left,Entry right)
        {
            if(!string.IsNullOrWhiteSpace(left.AssetId) && !string.IsNullOrWhiteSpace(right.AssetId)
                && !string.Equals(left.AssetId,right.AssetId,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.IsNullOrWhiteSpace(left.SubscriptionId) && !string.IsNullOrWhiteSpace(right.SubscriptionId)
                && !string.Equals(left.SubscriptionId,right.SubscriptionId,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.IsNullOrWhiteSpace(left.AssetId) && !string.IsNullOrWhiteSpace(right.AssetId)) return true;
            if(!string.IsNullOrWhiteSpace(left.SubscriptionId) && !string.IsNullOrWhiteSpace(right.SubscriptionId)) return true;
            if(!string.IsNullOrWhiteSpace(left.PackagePath) && !string.IsNullOrWhiteSpace(right.PackagePath))
                return string.Equals(left.PackagePath,right.PackagePath,StringComparison.OrdinalIgnoreCase);
            return left.SourceKind=="UnresolvedLegacy" && right.SourceKind=="UnresolvedLegacy";
        }

        // DataContractJsonSerializer can create an empty ExtensionDataObject even when
        // the record contains no unknown fields. Keep records with actual extensions.
        private static readonly System.Reflection.FieldInfo extensionMembers =
            typeof(ExtensionDataObject).GetField("members", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        private static bool HasExtensionFields(ExtensionDataObject data)
        {
            if(data==null) return false;
            if(extensionMembers==null) return true; // Unknown runtime layout: preserve.
            try
            {
                object members=extensionMembers.GetValue(data);
                return members!=null && (!(members is System.Collections.ICollection collection) || collection.Count!=0);
            }
            catch { return true; }
        }
        private static bool HasUserVehicleOverride(Entry entry)
        {
            if(entry==null) return false;
            if((entry.Sounds!=null && entry.Sounds.Values.Any(value=>!string.IsNullOrWhiteSpace(value)))
                || HasExtensionFields(entry.ExtensionData)) return true;
            if(entry.SuggestedFiles==null) return false;
            // Preserve edited suggestions as well as explicit sound paths.
            return entry.SuggestedFiles.Any(pair=>!string.IsNullOrWhiteSpace(pair.Value)
                && (string.IsNullOrWhiteSpace(entry.PrefabName)
                    || (pair.Value!=SuggestedVehicleFile(entry.PrefabName,entry.AssetId,pair.Key,1)
                        && pair.Value!=SuggestedVehicleFile(entry.PrefabName,entry.AssetId,pair.Key,2))));
        }

        private static bool PruneArchivedVehicleData(Document doc)
        {
            bool changed=false;
            foreach(string key in doc.Entries.Where(pair=>!HasUserVehicleOverride(pair.Value)).Select(pair=>pair.Key).ToArray())
            { doc.Entries.Remove(key); changed=true; }
            int activeEffects=doc.Effects.Count;
            doc.Effects=doc.Effects.Where(HasUserEffectOverride).ToList();
            changed |= activeEffects!=doc.Effects.Count;
            foreach(string key in doc.ArchivedEntries.Where(pair => !HasUserVehicleOverride(pair.Value)).Select(pair => pair.Key).ToArray())
            { doc.ArchivedEntries.Remove(key); changed=true; }
            int conflictCount=doc.ArchivedConflicts.Count;
            doc.ArchivedConflicts=doc.ArchivedConflicts.Where(HasUserVehicleOverride).ToList();
            int effectCount=doc.ArchivedEffects.Count;
            doc.ArchivedEffects=doc.ArchivedEffects.Where(HasUserEffectOverride).ToList();
            return changed || conflictCount!=doc.ArchivedConflicts.Count || effectCount!=doc.ArchivedEffects.Count;
        }

        private static void ArchiveEntry(Document doc,string name,Entry entry,string sourceKind=null)
        {
            if(!HasUserVehicleOverride(entry)) return;
            entry.Active=false;
            if(!string.IsNullOrWhiteSpace(sourceKind)) entry.SourceKind=sourceKind;
            string key=name;
            if(doc.ArchivedEntries.TryGetValue(key,out var prior) && !ReferenceEquals(prior,entry))
            {
                doc.ArchivedConflicts.Add(prior);
                key=name+"|"+SafeIdentity(name,(entry.SubscriptionId??"")+"|"+(entry.AssetId??"")+"|"+(entry.PackagePath??""));
                while(doc.ArchivedEntries.ContainsKey(key)) key+="_";
            }
            entry.PrefabName=name;
            doc.ArchivedEntries[key]=entry;
        }

        private static bool TryTakeArchivedEntry(Document doc,Origin origin,out string archiveKey,out Entry entry)
        {
            foreach(var pair in doc.ArchivedEntries)
                if(SameAssetIdentity(pair.Value,origin))
                {
                    archiveKey=pair.Key;
                    entry=pair.Value;
                    return true;
                }
            archiveKey=null;
            entry=null;
            return false;
        }

        private static void SaveVehicleInventory(bool completedScan)
        {
            try
            {
                var doc=Read();
                bool changed=PruneArchivedVehicleData(doc);
                foreach(string name in doc.Entries.Keys.ToArray())
                {
                    bool explicitlyUnsubscribed=inventory.TryGetValue(name,out var current) && !current.Subscribed;
                    bool absentFromCompleteScan=completedScan && !inventory.ContainsKey(name);
                    if(!explicitlyUnsubscribed && !absentFromCompleteScan) continue;

                    var entry=doc.Entries[name];
                    string sourceKind=null;
                    if(explicitlyUnsubscribed && origins.TryGetValue(name,out var source))
                    {
                        sourceKind=source.Kind;
                        entry.AssetId=source.Id;
                        entry.PackagePath=source.Package;
                        entry.SubscriptionId=source.Subscription;
                    }
                    ArchiveEntry(doc,name,entry,sourceKind);
                    doc.Entries.Remove(name);
                    changed=true;
                }

                foreach(var pair in inventory)
                {
                    if(!origins.TryGetValue(pair.Key,out var origin)) continue;
                    if(!pair.Value.Subscribed) continue;

                    Entry entry=null;
                    if(doc.Entries.TryGetValue(pair.Key,out var active))
                    {
                        if(SameAssetIdentity(active,origin)) entry=active;
                        else
                        {
                            ArchiveEntry(doc,pair.Key,active);
                            doc.Entries.Remove(pair.Key);
                            changed=true;
                        }
                    }
                    if(entry==null)
                    {
                        if(TryTakeArchivedEntry(doc,origin,out string archiveKey,out entry))
                            doc.ArchivedEntries.Remove(archiveKey);
                        else continue;
                        doc.Entries[pair.Key]=entry;
                        changed=true;
                    }

                    if(entry.SourceKind!=origin.Kind || entry.AssetId!=origin.Id || entry.PackagePath!=origin.Package
                        || entry.SubscriptionId!=origin.Subscription) changed=true;
                    entry.SourceKind=origin.Kind;
                    entry.AssetId=origin.Id;
                    entry.PackagePath=origin.Package;
                    entry.SubscriptionId=origin.Subscription;
                    entry.PrefabName=pair.Key;
                }

                if(changed)
                {
                    QueueDocument(doc);
                    SoundTunerSystem.RequestReload();
                }
                Mod.DiagnosticInfo("[Vehicle inventory] complete="+completedScan+" observed="+inventory.Count+
                    " subscribed="+inventory.Count(item=>item.Value.Subscribed)+" activeSaved="+doc.Entries.Count+
                    " archived="+doc.ArchivedEntries.Count+" path="+IndexPath);
            }
            catch(Exception ex){Mod.DiagnosticWarning("Vehicle index: "+ex.Message);}
        }
        internal static string Key(string prefab,string clip) => "vehicle/"+prefab.Length+"/"+prefab+"/"+clip;
        internal static string BulletTrainFallbackKey(string prefab,string clip) => "bullettrain-fallback/"+Key(prefab,clip);
        internal static void AddMappings(Dictionary<string,string> target)
        {
            try
            {
                LoadPackVehicles(target);

            }
            catch(Exception ex){Mod.DiagnosticWarning("Vehicle sound mappings: "+ex.Message);}
        }
        internal static bool HasVehicle(string name) => name != null && inventory.ContainsKey(name);
        internal static bool UsesGameSounds(string name,string category) => UsesGameSounds(name,category,null);
        internal static bool UsesGameSounds(string name,string category,string clip)
        {
            if(name!=null && inventory.TryGetValue(name,out var slot))
            {
                string effective=GetVehicleAudioCategory(name,slot.DetectedCategory,clip);
                return UsesDefaultVehicleSlot(name,slot,effective,clip);
            }
            return UsesGameSoundsForEffectiveCategory(name,category,clip);
        }

        internal static bool UsesGameSoundsForEffectiveCategory(string name,string category,string clip)
        {
            if(name!=null && inventory.TryGetValue(name,out var slot))
                return UsesDefaultVehicleSlot(name,slot,category,clip);
            var setting = Mod.Settings;
            if (setting == null) return true;
            string selected = category=="BulletTrain"
                ? (ParentVehiclePack(setting,category)==Setting.DefaultPackId
                    ? ParentVehiclePack(setting,"Train") : ParentVehiclePack(setting,category))
                : ParentVehiclePack(setting,category);
            return string.IsNullOrWhiteSpace(selected) || selected == Setting.DefaultPackId;
        }
        internal static bool IsMappedVehicleClip(string name,string clip)
        {
            if(name==null || !inventory.TryGetValue(name,out var slot) || slot.Category=="Other") return false;
            if(slot.Clips.Contains(clip,StringComparer.OrdinalIgnoreCase)) return true;
            string category=GetVehicleAudioCategory(name,slot.DetectedCategory,clip);
            if(!SoundpackCatalog.TryGetPack(category,SelectedVehiclePack(name,category,clip),out var pack)) return false;
            string target=Key(name,clip);
            return pack.Mappings.Any(m=>m.Category.Equals(category,StringComparison.OrdinalIgnoreCase) &&
                (m.AudioKey.Equals(clip,StringComparison.OrdinalIgnoreCase) || m.AudioKey.Equals(target,StringComparison.OrdinalIgnoreCase)));
        }
        private static string[] VehicleGroupsForCategory(Slot slot,string category)
        {
            if(string.Equals(category,"Train",StringComparison.OrdinalIgnoreCase)
                || string.Equals(category,"BulletTrain",StringComparison.OrdinalIgnoreCase))
                return TrainSoundRouting.GetGroups(slot.Clips,category);
            return string.Equals(slot.Category,category,StringComparison.OrdinalIgnoreCase)
                ? slot.Groups : RemapVehicleGroups(slot.DetectedGroups,category);
        }

        private static string SelectedVehicleGroup(Slot slot,string owner,string clip,string category,Setting setting)
        {
            if((category=="Train" || category=="BulletTrain") && !string.IsNullOrWhiteSpace(clip))
                return TrainSoundRouting.GetGroup(clip,category);
            if(string.Equals(category,"Subway",StringComparison.OrdinalIgnoreCase)
                && SoundpackCatalog.KnownVehicleSoundSlot(category,clip)=="Rolling")
                return "Subway/Rolling";
            if(UsesRoutedSubwayMotor(slot,owner,category,clip)) return "Subway/Electric";
            if(category=="Subway" && setting!=null)
            {
                string[] groups=VehicleGroupsForCategory(slot,category);
                string selectedOverride=groups.FirstOrDefault(setting.HasExplicitAdvancedPack);
                if(selectedOverride!=null) return selectedOverride;
            }
            string categoryKey=category??string.Empty;
            if(!slot.GroupsByCategory.TryGetValue(categoryKey,out var categoryGroups))
                slot.GroupsByCategory.Add(categoryKey,categoryGroups=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase));
            string clipKey=clip??string.Empty;
            if(categoryGroups.TryGetValue(clipKey,out string cached)) return cached.Length==0?null:cached;
            string group=ComputeVehicleGroup(slot,owner,clip,category,VehicleGroupsForCategory(slot,category));
            categoryGroups[clipKey]=group??string.Empty;
            return group;
        }

        private static string ComputeVehicleGroup(Slot slot,string owner,string clip,string category,string[] groups)
        {
            if(category=="Train" || category=="BulletTrain")
                return TrainSoundRouting.GetGroup(clip,category);
            if(category=="Subway")
                return groups.FirstOrDefault();
            if(category=="Tram")
            {
                string role=VehicleClipRole(category,owner,clip);
                if(category=="Tram")
                    return role=="Engine" ? "Tram/Engine" : role=="Rolling" ? "Tram/Rolling" : null;
            }
            return groups.FirstOrDefault();
        }

        internal static void InvalidateVehicleSlotRoles()
        {
            foreach(var slot in inventory.Values) slot.GroupsByCategory.Clear();
        }

        private static string VehicleClipRole(string category,string owner,string clip)
        {
            string known=SoundpackCatalog.KnownVehicleSoundSlot(category,clip);
            bool conflict;
            bool hasDeclaration=SoundpackCatalog.TryGetDeclaredVehicleSoundSlot(category,owner,clip,out string declared,out conflict);
            if(conflict)
                ReportClassificationConflict(owner,"declaration|"+clip,"conflicting manifest slot declarations");
            if(known!=null && hasDeclaration && !known.Equals(declared,StringComparison.OrdinalIgnoreCase))
                ReportClassificationConflict(owner,"role|"+clip,"manifest slot conflicts with original clip role; using "+known);
            return known??(conflict?null:hasDeclaration?declared:null);
        }

        private static void ReportClassificationConflict(string owner,string axis,string reason)
        {
            if(classificationConflicts.Add(owner+"|"+axis))
                Mod.DiagnosticWarning("[Vehicle classification] owner="+owner+" slot="+axis+" reason="+reason);
        }

        private static string ParentVehiclePack(Setting setting,string category) =>
            category=="Tram"?setting.SelectedTramSoundpack:category=="Subway"?setting.SelectedSubwaySoundpack:
            category=="Train"?setting.SelectedTrainSoundpack:
            category=="BulletTrain"?setting.SelectedBulletTrainSoundpack:
            category=="Car"?setting.SelectedCarSoundpack:
            category=="Flight"?setting.SelectedFlightSoundpack:Setting.DefaultPackId;

        internal static string SelectedVehiclePack(string name,string category) => SelectedVehiclePack(name,category,null);
        internal static string SelectedVehiclePack(string name,string category,string clip)
        {
            var setting=Mod.Settings;
            if(setting==null) return Setting.DefaultPackId;
            if(name!=null && inventory.TryGetValue(name,out var slot))
            {
                category=GetVehicleAudioCategory(name,slot.DetectedCategory,clip);
                return SelectedVehiclePackForCategory(setting,slot,name,category,clip);
            }
            return ParentVehiclePack(setting,category);
        }
        private static string SelectedVehiclePackForCategory(Setting setting,Slot slot,string owner,string category,string clip)
        {
            string group=SelectedVehicleGroup(slot,owner,clip,category,setting);
            if(group!=null) return setting.AdvancedPack(group);
            return ParentVehiclePack(setting,category);
        }

        internal static string GetPlaybackSelectionDiagnostic(string owner,string category,string audioKey)
        {
            if(string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(audioKey))
                return "selectionCategory=<unresolved> group=<unresolved> pack=<unresolved> file=<unresolved>";

            string resolvedCategory=category;
            string group=string.IsNullOrWhiteSpace(owner)?"<owner-unresolved>":"<owner-unregistered>";
            string mappingKey=audioKey;
            string selected=Setting.DefaultPackId;
            var setting=Mod.Settings;
            if(setting!=null)
            {
                if(!string.IsNullOrWhiteSpace(owner) && inventory.TryGetValue(owner,out var slot))
                {
                    resolvedCategory=GetVehicleAudioCategory(owner,slot.DetectedCategory??category,audioKey);
                    group=SelectedVehicleGroup(slot,owner,audioKey,resolvedCategory,setting)??"parent";
                    selected=SelectedVehiclePackForCategory(setting,slot,owner,resolvedCategory,audioKey);
                    mappingKey=Key(owner,audioKey);
                }
                else
                    selected=ParentVehiclePack(setting,resolvedCategory);
            }

            string file="<original>";
            if(!SoundTunerSystem.TryGetActiveMappingPath(mappingKey,out string activePath)
                && !mappingKey.Equals(audioKey,StringComparison.OrdinalIgnoreCase))
                SoundTunerSystem.TryGetActiveMappingPath(audioKey,out activePath);
            if(string.IsNullOrWhiteSpace(activePath)
                && string.Equals(resolvedCategory,"BulletTrain",StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(owner))
                SoundTunerSystem.TryGetActiveMappingPath(BulletTrainFallbackKey(owner,audioKey),out activePath);
            if(!string.IsNullOrWhiteSpace(activePath)) file=activePath;
            return "selectionCategory="+resolvedCategory+" group="+group+" pack="+selected+" file="+file;
        }

        private static bool UsesDefaultVehicleSlot(string name,Slot slot,string category,string clip)
        {
            if(name==null || Mod.Settings==null) return false;
            if(string.Equals(category,"BulletTrain",StringComparison.OrdinalIgnoreCase))
            {
                string bulletSelected=SelectedVehiclePackForCategory(Mod.Settings,slot,name,category,clip);
                string trainSelected=SelectedVehiclePackForCategory(Mod.Settings,slot,name,"Train",clip);
                return bulletSelected==Setting.DefaultPackId && trainSelected==Setting.DefaultPackId;
            }
            string selected=SelectedVehiclePackForCategory(Mod.Settings,slot,name,category,clip);
            return selected==Setting.DefaultPackId;
        }


        private static readonly HashSet<string> playbackIdentityAttempts=new HashSet<string>(StringComparer.Ordinal);
        private bool discoveryComplete;
        private int discoveryAttempts, discoveryFrames;
        private bool discoveryPending;
        private bool effectInventoryPending;
        private int effectInventoryAttempts,effectInventoryFrames;
        private void BeginVehicleSession()
        {
            reportedVehicleClassFallbacks.Clear();reportedVehicleAssetIdentities.Clear();lastClassMetadataError=null;effectDiagnostics.Clear();
            inventoryFlushAt=-1f;
            discoveryComplete=false;discoveryAttempts=0;discoveryFrames=0;discoveryPending=true;
            lastVehicleCandidates=lastVehicleFailures=lastVehicleSubscribed=lastVehicleBuiltin=lastVehicleUnknown=0;
            lastVehicleScanError=null;
            Interlocked.Exchange(ref assetInventoryRefreshRequested,0);
            SetAssetAudioInventoryStatus("Preparing vehicle asset discovery.");
            effectInventoryReady=false;effectTargets.Clear();arrivalRuleTargets.Clear();pendingEffectTargets=false;
            effectInventoryPending=false;effectInventoryAttempts=0;effectInventoryFrames=0;
            vanillaVehicleClips.Clear();vanillaVehicleSpeedProfiles.Clear();
            inventory.Clear();manifestVehicleAudioCategories.Clear();noOriginalClipFallbackMappings.Clear();fallbackKeysByOwner.Clear();FallbackMappingVersion++;hasUnclassifiedNoOriginalClipFallbackMappings=false;classificationConflicts.Clear();observed.Clear();origins.Clear();assetOwnersByIdentity.Clear();playbackIdentityAttempts.Clear();SoundpackCatalog.ClearDiscoveredClips();
            InvalidateAssetAudioEditorOptions();
        }
        private void RunInitialDiscovery(Func<bool> scan,Action<bool> save)
        {
            if(discoveryComplete || !discoveryPending) return;
            discoveryAttempts++;
            SetAssetAudioInventoryStatus("Scanning vehicle assets (attempt "+discoveryAttempts+" of 3).");
            try { discoveryComplete=scan(); save(discoveryComplete); }
            catch(Exception ex) { discoveryComplete=false;lastVehicleScanError=ex.Message;Mod.DiagnosticWarning("Vehicle discovery: "+ex.Message); }
            discoveryPending=!discoveryComplete && discoveryAttempts<3;
            if(discoveryComplete)
                SetAssetAudioInventoryStatus("Scan complete: "+lastVehicleCandidates+" prefab candidates, "+inventory.Count+" registered owners, "+
                    lastVehicleSubscribed+" confirmed subscribed, "+lastVehicleBuiltin+" built-in, "+lastVehicleUnknown+" unknown.");
            else if(discoveryPending)
            {
                string reason=lastVehicleScanError!=null?" Scan error: "+lastVehicleScanError:
                    lastVehicleCandidates==0?" No vehicle prefab candidates were found.":" "+lastVehicleFailures+" prefab(s) failed to register.";
                SetAssetAudioInventoryStatus("Scan incomplete; retrying ("+discoveryAttempts+" of 3)."+reason);
            }
            else
            {
                Mod.DiagnosticWarning("Initial inventory incomplete after bounded attempts; individual playback registration remains active.");
                string reason=lastVehicleScanError!=null?" Last error: "+lastVehicleScanError:
                    lastVehicleCandidates==0?" No vehicle prefab candidates were found.":" "+lastVehicleFailures+" prefab(s) failed to register.";
                SetAssetAudioInventoryStatus("Scan incomplete after 3 attempts."+reason+" Load a city and use Refresh Asset Inventory.");
            }
        }
        private static float inventoryFlushAt = -1f;
        internal static bool ShouldFlushInventory(bool pending, float now)
        {
            if (!pending) { inventoryFlushAt = -1f; return false; }
            if (inventoryFlushAt < 0f) inventoryFlushAt = now + 0.25f;
            if (now < inventoryFlushAt) return false;
            inventoryFlushAt = -1f;
            return true;
        }
        private struct Origin { public string Kind, Id, Package, Subscription, IdentityKey; }
        private sealed class AssetAudioOwnerReference
        {
            public Origin Origin;
            public bool HasVehicle,HasEffect,Ambiguous;
            public string Category;
            public readonly HashSet<string> Slots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        private static readonly object assetOverrideReferencesLock=new object();
        private static Dictionary<string,AssetAudioOwnerReference> assetOverrideReferences=new Dictionary<string,AssetAudioOwnerReference>(StringComparer.Ordinal);
        private static bool assetOverrideReferencesLoaded;
        private static string assetOverrideReferencePath;
        private static long assetOverrideReferenceLength=-1;
        private static DateTime assetOverrideReferenceWriteTimeUtc=DateTime.MinValue;
        private static string assetOverrideReferenceStatus="AssetOverrides.json references have not been loaded.";
        private static readonly Dictionary<string,Origin> origins=new Dictionary<string,Origin>(StringComparer.Ordinal);
        internal static void RefreshAssetAudioOwnerReferences() => EnsureAssetOverrideReferences(true);
        private static void InvalidateAssetOverrideReferences()
        {
            lock(assetOverrideReferencesLock) assetOverrideReferencesLoaded=false;
            InvalidateAssetAudioEditorOptions();
        }
        private static void EnsureAssetOverrideReferences(bool force=false)
        {
            lock(assetOverrideReferencesLock)
            {
                string path=IndexPath;
                var info=new FileInfo(path);
                long length=info.Exists?info.Length:-1;
                DateTime writeTime=info.Exists?info.LastWriteTimeUtc:DateTime.MinValue;
                if(!force && assetOverrideReferencesLoaded
                    && string.Equals(path,assetOverrideReferencePath,StringComparison.OrdinalIgnoreCase)
                    && length==assetOverrideReferenceLength
                    && writeTime==assetOverrideReferenceWriteTimeUtc) return;
                if(!info.Exists)
                {
                    assetOverrideReferences=new Dictionary<string,AssetAudioOwnerReference>(StringComparer.Ordinal);
                    assetOverrideReferenceStatus="AssetOverrides.json not found; no subscribed references are available.";
                    assetOverrideReferencePath=path;
                    assetOverrideReferenceLength=-1;
                    assetOverrideReferenceWriteTimeUtc=DateTime.MinValue;
                    assetOverrideReferencesLoaded=true;
                    InvalidateAssetAudioEditorOptions();
                    return;
                }
                try
                {
                    JObject json=JObject.Parse(File.ReadAllText(path));
                    if((int?)json["Version"]!=1 || !(json["Entries"] is JObject entries))
                        throw new InvalidDataException("Unsupported AssetOverrides.json schema");
                    var next=new Dictionary<string,AssetAudioOwnerReference>(StringComparer.Ordinal);
                    foreach(var property in entries.Properties())
                    {
                        var entry=property.Value as JObject;
                        if(entry==null || !IsActiveSubscribedReference(entry)) continue;
                        string owner=ReferenceString(entry,"PrefabName","prefabName")??property.Name;
                        if(string.IsNullOrWhiteSpace(owner)) continue;
                        var origin=ReadAssetAudioReferenceOrigin(entry);
                        AddAssetAudioOwnerReference(next,owner,origin,
                            ReferenceString(entry,"Category","category"),false,
                            (entry["Sounds"] as JObject)?.Properties().Select(slot=>slot.Name));
                    }
                    if(json["Effects"] is JArray effects)
                        foreach(var token in effects)
                        {
                            var effect=token as JObject;
                            if(effect==null || !IsActiveSubscribedReference(effect)) continue;
                            string owner=ReferenceString(effect,"target");
                            string category=ReferenceString(effect,"category");
                            if(string.IsNullOrWhiteSpace(owner)
                                || !SoundpackCatalog.TryEffectKey(category,owner,ReferenceString(effect,"audioKey"),
                                    ReferenceString(effect,"event"),out string slot)) continue;
                            AddAssetAudioOwnerReference(next,owner,ReadAssetAudioReferenceOrigin(effect),category,true,new[]{slot});
                        }
                    assetOverrideReferences=next;
                    assetOverrideReferenceStatus="AssetOverrides.json: "+next.Count+" active subscribed asset reference(s).";
                    assetOverrideReferencePath=path;
                    assetOverrideReferenceLength=length;
                    assetOverrideReferenceWriteTimeUtc=writeTime;
                    assetOverrideReferencesLoaded=true;
                    InvalidateAssetAudioEditorOptions();
                }
                catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException
                    || ex is Newtonsoft.Json.JsonException || ex is InvalidDataException || ex is ArgumentException)
                {
                    assetOverrideReferenceStatus="AssetOverrides.json could not be read: "+ex.Message;
                    assetOverrideReferencePath=path;
                    assetOverrideReferenceLength=length;
                    assetOverrideReferenceWriteTimeUtc=writeTime;
                    assetOverrideReferencesLoaded=true;
                    Mod.DiagnosticWarning(assetOverrideReferenceStatus+" The last valid reference list was retained.");
                }
            }
        }
        private static string ReferenceString(JObject value,params string[] names)
        {
            foreach(string name in names)
                if(value[name]!=null && value[name].Type!=JTokenType.Null) return (string)value[name];
            return null;
        }
        private static bool IsActiveSubscribedReference(JObject value)
        {
            string kind=ReferenceString(value,"SourceKind","sourceKind");
            string subscription=ReferenceString(value,"SubscriptionId","subscriptionId");
            JToken active=value["Active"]??value["active"];
            return string.Equals(kind,"Subscribed",StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(subscription) && (bool?)active==true;
        }
        private static Origin ReadAssetAudioReferenceOrigin(JObject value) => new Origin
        {
            Kind="Subscribed",
            Id=ReferenceString(value,"AssetId","assetId")??"",
            Package=ReferenceString(value,"PackagePath","packagePath")??"",
            Subscription=ReferenceString(value,"SubscriptionId","subscriptionId")??""
        };
        private static void AddAssetAudioOwnerReference(Dictionary<string,AssetAudioOwnerReference> target,
            string owner,Origin origin,string category,bool effect,IEnumerable<string> slots)
        {
            if(!target.TryGetValue(owner,out var reference))
            {
                reference=new AssetAudioOwnerReference{Origin=origin};
                target.Add(owner,reference);
            }
            else if(!SameAssetIdentity(reference.Origin,origin)) reference.Ambiguous=true;
            if(effect) reference.HasEffect=true; else reference.HasVehicle=true;
            if(SoundpackCatalog.IsKnownCategory(category))
            {
                if(reference.Category==null) reference.Category=category;
            }
            if(slots!=null) reference.Slots.UnionWith(slots.Where(slot=>!string.IsNullOrWhiteSpace(slot)));
        }
        private static bool SameAssetIdentity(Origin left,Origin right)
        {
            if(!string.Equals(left.Kind,right.Kind,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.IsNullOrWhiteSpace(left.Id) && !string.IsNullOrWhiteSpace(right.Id)
                && !string.Equals(left.Id,right.Id,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.IsNullOrWhiteSpace(left.Subscription) && !string.IsNullOrWhiteSpace(right.Subscription)
                && !string.Equals(left.Subscription,right.Subscription,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.IsNullOrWhiteSpace(left.Id) && !string.IsNullOrWhiteSpace(right.Id)) return true;
            if(!string.IsNullOrWhiteSpace(left.Subscription) && !string.IsNullOrWhiteSpace(right.Subscription)) return true;
            return !string.IsNullOrWhiteSpace(left.Package) && !string.IsNullOrWhiteSpace(right.Package)
                && string.Equals(left.Package,right.Package,StringComparison.OrdinalIgnoreCase);
        }
        private static bool TryGetAssetAudioOrigin(string owner,out Origin origin,out bool fromReference)
        {
            EnsureAssetOverrideReferences();
            fromReference=false;
            if(origins.TryGetValue(owner??"",out origin))
            {
                if(string.IsNullOrWhiteSpace(origin.Kind) || origin.Kind=="Unknown") return false;
                lock(assetOverrideReferencesLock)
                    return !assetOverrideReferences.TryGetValue(owner??"",out var reference)
                        || !reference.Ambiguous && SameAssetIdentity(origin,reference.Origin);
            }
            lock(assetOverrideReferencesLock)
            {
                if(assetOverrideReferences.TryGetValue(owner??"",out var reference) && !reference.Ambiguous)
                {
                    origin=reference.Origin;
                    fromReference=true;
                    return true;
                }
            }
            origin=default(Origin);
            return false;
        }
        private static string GetAssetAudioReferenceCategory(string owner)
        {
            EnsureAssetOverrideReferences();
            lock(assetOverrideReferencesLock)
                return assetOverrideReferences.TryGetValue(owner??"",out var reference) && !reference.Ambiguous
                    ? reference.Category : null;
        }
        private static Origin ResolveOrigin(bool subscribed,bool builtin,string id,string path)
        {
            var result=new Origin { Kind=subscribed?"Subscribed":builtin?"Builtin":"Unknown",Id=id??"",Package=path??"",Subscription="" };
            if(!string.IsNullOrEmpty(path))
            {
                try
                {
                    string root=Path.GetFullPath(Mod.SubscribedModsPath).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
                    string full=Path.GetFullPath(path);
                    if(full.StartsWith(root,StringComparison.OrdinalIgnoreCase))
                    {
                        string folder=full.Substring(root.Length).Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)[0];
                        string mod=folder.Split('_')[0];
                        if(mod.Length>0 && mod.All(char.IsDigit)) { result.Kind="Subscribed";result.Subscription=mod; }
                    }
                }
                catch(Exception ex) { Mod.DiagnosticWarning("Asset origin path unavailable: "+ex.Message); }
            }
            return result;
        }
        private static string SafeIdentity(string name,string identity)
        {
            string stem=new string((name??"asset").Select(c=>char.IsLetterOrDigit(c)||c=='-'||c=='_'?c:'_').Take(48).ToArray());
            using(var sha=SHA256.Create()) return stem+"_"+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(identity??name??"asset"))).Replace("-","").Substring(0,16).ToLowerInvariant();
        }
        private static string SuggestedVehicleFile(string name,string id,string clip,int count)
        {
            string asset=SafeIdentity(name,string.IsNullOrEmpty(id)?name:id);
            return "Overrides/"+asset+"/"+(count==1?asset:SafeIdentity(clip,clip))+".ogg";
        }
        private static string ResolveOverrideFile(string explicitPath,string suggestedPath)
        {
            string relative=string.IsNullOrWhiteSpace(explicitPath)?suggestedPath:explicitPath;
            if(string.IsNullOrWhiteSpace(relative)) return null;
            try
            {
                string root=Path.GetFullPath(Mod.LocalSoundpacksPath).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
                if(Path.IsPathRooted(relative)) return null;
                string path=Path.GetFullPath(Path.Combine(root,relative));
                return path.StartsWith(root,StringComparison.OrdinalIgnoreCase) && path.EndsWith(".ogg",StringComparison.OrdinalIgnoreCase) && File.Exists(path)?path:null;
            }
            catch(Exception ex) { Mod.DiagnosticWarning("Invalid override path: "+ex.Message); return null; }
        }


        private static readonly Dictionary<string,JObject> effectTargets=new Dictionary<string,JObject>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> arrivalRuleTargets=new List<string>();
        private static bool effectInventoryReady, pendingEffectTargets;
        private static void RecordEffectTarget(string category,string owner,string clip,string ev,bool loop,string evidence)
        {
            if(!SoundpackCatalog.TryEffectKey(category,owner,clip,ev,out string key)) return;
            if(effectTargets.ContainsKey(key)) return;
            var entry=new JObject { ["category"]=category,["target"]=owner,["file"]="Overrides/"+SafeIdentity(owner,origins.TryGetValue(owner,out var origin)?origin.Id:owner)+"/"+category+"_"+SafeIdentity(ev??clip,ev??clip)+".ogg",["loop"]=loop,["evidence"]=evidence };
            if(ev!=null) entry["event"]=ev; else entry["audioKey"]=clip;
            effectTargets.Add(key,entry);
            InvalidateAssetAudioEditorOptions();
            if(category=="TrainArrival" && ev!=null) arrivalRuleTargets.Add(key);
            pendingEffectTargets=true;
        }
        [System.Runtime.Serialization.DataContract]
        private sealed class EffectOverride : System.Runtime.Serialization.IExtensibleDataObject
        {
            [System.Runtime.Serialization.DataMember(Name="sourceKind")] public string SourceKind;
            [System.Runtime.Serialization.DataMember(Name="assetId")] public string AssetId;
            [System.Runtime.Serialization.DataMember(Name="packagePath")] public string PackagePath;
            [System.Runtime.Serialization.DataMember(Name="subscriptionId")] public string SubscriptionId;
            [System.Runtime.Serialization.DataMember(Name="category")] public string Category;
            [System.Runtime.Serialization.DataMember(Name="target")] public string Target;
            [System.Runtime.Serialization.DataMember(Name="audioKey",EmitDefaultValue=false)] public string AudioKey;
            [System.Runtime.Serialization.DataMember(Name="event",EmitDefaultValue=false)] public string Event;
            [System.Runtime.Serialization.DataMember(Name="file")] public string File="";
            [System.Runtime.Serialization.DataMember(Name="suggestedFile")] public string SuggestedFile;
            [System.Runtime.Serialization.DataMember(Name="active")] public bool Active;
            public System.Runtime.Serialization.ExtensionDataObject ExtensionData { get; set; }
            public EffectOverride Copy() => (EffectOverride)MemberwiseClone();
        }

        private static bool SameEffectIdentity(EffectOverride entry,Origin origin)
        {
            if(!string.IsNullOrWhiteSpace(entry.AssetId) && !string.IsNullOrWhiteSpace(origin.Id)
                && !string.Equals(entry.AssetId,origin.Id,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.IsNullOrWhiteSpace(entry.SubscriptionId) && !string.IsNullOrWhiteSpace(origin.Subscription)
                && !string.Equals(entry.SubscriptionId,origin.Subscription,StringComparison.OrdinalIgnoreCase)) return false;
            if(!string.IsNullOrWhiteSpace(entry.AssetId) && !string.IsNullOrWhiteSpace(origin.Id)) return true;
            if(!string.IsNullOrWhiteSpace(entry.SubscriptionId) && !string.IsNullOrWhiteSpace(origin.Subscription)) return true;
            if(!string.IsNullOrWhiteSpace(entry.PackagePath) && !string.IsNullOrWhiteSpace(origin.Package))
                return string.Equals(entry.PackagePath,origin.Package,StringComparison.OrdinalIgnoreCase);
            return entry.SourceKind=="UnresolvedLegacy" && string.IsNullOrWhiteSpace(entry.AssetId)
                && string.IsNullOrWhiteSpace(entry.SubscriptionId) && string.IsNullOrWhiteSpace(origin.Id)
                && string.IsNullOrWhiteSpace(origin.Subscription) && string.IsNullOrWhiteSpace(origin.Package);
        }

        private static bool SameEffectDefinition(EffectOverride entry,JObject item)
        {
            return string.Equals(entry.Category,(string)item["category"],StringComparison.OrdinalIgnoreCase)
                && string.Equals(entry.AudioKey,(string)item["audioKey"],StringComparison.OrdinalIgnoreCase)
                && string.Equals(entry.Event,(string)item["event"],StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasUserEffectOverride(EffectOverride entry)
        {
            if(entry==null) return false;
            if(!string.IsNullOrWhiteSpace(entry.File) || HasExtensionFields(entry.ExtensionData)) return true;
            if(string.IsNullOrWhiteSpace(entry.SuggestedFile)) return false;
            string slot=entry.Event??entry.AudioKey;
            if(string.IsNullOrWhiteSpace(entry.Target) || string.IsNullOrWhiteSpace(slot)) return true;
            string generated="Overrides/"+SafeIdentity(entry.Target,entry.AssetId??entry.Target)+"/"+entry.Category+"_"+SafeIdentity(slot,slot)+".ogg";
            return entry.SuggestedFile!=generated;
        }

        private static void ArchiveEffect(Document doc,EffectOverride entry,Origin? observedOrigin=null)
        {
            if(!HasUserEffectOverride(entry)) return;
            entry.Active=false;
            if(observedOrigin.HasValue)
            {
                var origin=observedOrigin.Value;
                entry.SourceKind=origin.Kind??"Unknown";
                entry.AssetId=origin.Id;
                entry.PackagePath=origin.Package;
                entry.SubscriptionId=origin.Subscription;
            }
            doc.ArchivedEffects.Add(entry);
        }

        private static bool TryTakeArchivedEffect(Document doc,JObject item,Origin origin,out EffectOverride entry)
        {
            for(int i=0;i<doc.ArchivedEffects.Count;i++)
            {
                var candidate=doc.ArchivedEffects[i];
                if(SameEffectDefinition(candidate,item) && SameEffectIdentity(candidate,origin))
                {
                    entry=candidate;
                    doc.ArchivedEffects.RemoveAt(i);
                    return true;
                }
            }
            entry=null;
            return false;
        }

        private static EffectOverride CreateEffectOverride(JObject item,Origin origin,bool active)
        {
            return new EffectOverride
            {
                Category=(string)item["category"],Target=(string)item["target"],
                AudioKey=(string)item["audioKey"],Event=(string)item["event"],
                SuggestedFile=(string)item["file"],Active=active,
                SourceKind=origin.Kind??"Unknown",AssetId=origin.Id,PackagePath=origin.Package,SubscriptionId=origin.Subscription
            };
        }

        private static bool UpdateEffectOverride(EffectOverride entry,JObject item,Origin origin,bool active=true)
        {
            bool needsSuggestedFile=string.IsNullOrWhiteSpace(entry.SuggestedFile);
            bool changed=entry.SourceKind!=origin.Kind || entry.AssetId!=origin.Id || entry.PackagePath!=origin.Package
                || entry.SubscriptionId!=origin.Subscription || entry.Category!=(string)item["category"]
                || entry.Target!=(string)item["target"] || entry.AudioKey!=(string)item["audioKey"] || entry.Event!=(string)item["event"]
                || (needsSuggestedFile && !string.IsNullOrWhiteSpace((string)item["file"])) || entry.Active!=active;
            entry.SourceKind=origin.Kind??"Unknown";
            entry.AssetId=origin.Id;
            entry.PackagePath=origin.Package;
            entry.SubscriptionId=origin.Subscription;
            entry.Category=(string)item["category"];
            entry.Target=(string)item["target"];
            entry.AudioKey=(string)item["audioKey"];
            entry.Event=(string)item["event"];
            if(needsSuggestedFile) entry.SuggestedFile=(string)item["file"];
            entry.Active=active;
            return changed;
        }

        internal static void ExportEffectTargets()
        {
            if(!effectInventoryReady) { Mod.DiagnosticInfo("Asset effect inventory requires a loaded city; existing overrides retained."); return; }
            pendingEffectTargets=false;
            try
            {
                var doc=Read();
                if(doc.Effects==null) doc.Effects=new List<EffectOverride>();
                if(doc.ArchivedEffects==null) doc.ArchivedEffects=new List<EffectOverride>();
                bool changed=PruneArchivedVehicleData(doc);
                var active=new List<EffectOverride>();
                var activeByKey=new Dictionary<string,EffectOverride>(StringComparer.OrdinalIgnoreCase);
                foreach(var entry in doc.Effects)
                {
                    if(!SoundpackCatalog.TryEffectKey(entry.Category,entry.Target,entry.AudioKey,entry.Event,out string key))
                    {
                        ArchiveEffect(doc,entry);
                        changed=true;
                        continue;
                    }
                    if(!effectTargets.TryGetValue(key,out var item))
                    {
                        ArchiveEffect(doc,entry);
                        changed=true;
                        continue;
                    }
                    origins.TryGetValue((string)item["target"],out var source);
                    if(!IsVerifiedSubscription(source) || !SameEffectIdentity(entry,source))
                    {
                        ArchiveEffect(doc,entry,source);
                        changed=true;
                        continue;
                    }
                    if(activeByKey.ContainsKey(key))
                    {
                        ArchiveEffect(doc,entry);
                        changed=true;
                        Mod.DiagnosticWarning("Preserved duplicate asset effect record: "+key);
                        continue;
                    }
                    if(UpdateEffectOverride(entry,item,source)) changed=true;
                    active.Add(entry);
                    activeByKey.Add(key,entry);
                }
                foreach(var pair in effectTargets.OrderBy(v=>v.Key,StringComparer.Ordinal))
                {
                    var item=pair.Value;
                    origins.TryGetValue((string)item["target"],out var source);
                    // Discovery metadata for built-in or unknown assets is not a user override.
                    if(!IsVerifiedSubscription(source)) continue;
                    if(activeByKey.ContainsKey(pair.Key)) continue;
                    if(!TryTakeArchivedEffect(doc,item,source,out var restored)) continue;
                    if(UpdateEffectOverride(restored,item,source)) changed=true;
                    active.Add(restored);
                    activeByKey.Add(pair.Key,restored);
                    changed=true;
                }
                doc.Effects=active;
                if(changed)
                {
                    QueueDocument(doc);
                    SoundTunerSystem.RequestReload();
                }
                int subscribed=effectTargets.Count(pair=>origins.TryGetValue((string)pair.Value["target"],out var source)&&IsVerifiedSubscription(source));
                int builtin=effectTargets.Count(pair=>origins.TryGetValue((string)pair.Value["target"],out var source)&&source.Kind=="Builtin");
                int unknown=effectTargets.Count(pair=>!origins.TryGetValue((string)pair.Value["target"],out var source)||source.Kind=="Unknown");
                Mod.DiagnosticInfo("[Effect inventory saved] candidates="+effectTargets.Count+" subscribedConfirmed="+subscribed+" builtin="+builtin+
                    " unknown="+unknown+" activeSaved="+doc.Effects.Count+" archived="+doc.ArchivedEffects.Count+" written="+changed+" path="+IndexPath+
                    ". Legacy VehicleOverrides.json is retained as the legacy original.");
            }
            catch(Exception ex) { Mod.DiagnosticWarning("Asset inventory update failed; existing file retained: "+ex.Message); }
        }
        internal static void AddEffectOverrides(Dictionary<string,string> target)
        {
            if(Mod.Settings==null || new[]{"Siren","TrainArrival","Building","StationAmbient"}.All(c=>Mod.Settings.EffectPack(c)==Setting.DefaultPackId)) return;
            try
            {
                var entries=Read().Effects??new List<EffectOverride>();
                var explicitKeys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var entry in entries)
                    if(SoundpackCatalog.TryEffectKey(entry.Category,entry.Target,entry.AudioKey,entry.Event,out string key)) explicitKeys.Add(key);
                // Suggested files remain usable without persisting discovery-only records.
                foreach(var pair in effectTargets)
                {
                    if(explicitKeys.Contains(pair.Key)) continue;
                    var item=pair.Value;
                    if(!origins.TryGetValue((string)item["target"],out var origin) || !IsVerifiedSubscription(origin)
                        || Mod.Settings.EffectPack((string)item["category"])==Setting.DefaultPackId) continue;
                    var entry=CreateEffectOverride(item,origin,true);
                    if(ResolveOverrideFile(null,entry.SuggestedFile)!=null) entries.Add(entry);
                }
                var groups=entries.Where(e=>SoundpackCatalog.TryEffectKey(e.Category,e.Target,e.AudioKey,e.Event,out _))
                    .GroupBy(e=>SoundpackCatalog.EffectKey(e.Category,e.Target,e.Event??e.AudioKey,e.Event!=null),StringComparer.OrdinalIgnoreCase);
                string root=Path.GetFullPath(Mod.LocalSoundpacksPath).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
                foreach(var group in groups)
                {
                    var entry=group.First();
                    if(group.Count()!=1) { Mod.DiagnosticWarning("Conflicting AssetOverrides effect entries: "+group.Key); continue; }
                    if(!effectTargets.TryGetValue(group.Key,out var targetInfo)
                        || !origins.TryGetValue((string)targetInfo["target"],out var origin) || !IsVerifiedSubscription(origin)
                        || Mod.Settings==null || Mod.Settings.EffectPack(entry.Category)==Setting.DefaultPackId) continue;
                    if(!string.IsNullOrWhiteSpace(entry.File)) target.Remove(group.Key);
                    string file=ResolveOverrideFile(entry.File,entry.SuggestedFile);
                    if(file!=null) target[group.Key]=file;
                    else if(!string.IsNullOrWhiteSpace(entry.File)) Mod.DiagnosticWarning("Missing/invalid asset effect override: "+entry.File);
                }
            }
            catch(Exception ex) { Mod.DiagnosticWarning("Asset effect overrides: "+ex.Message); }
        }
    }
}
