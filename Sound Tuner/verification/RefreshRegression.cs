using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Sound_Tuner;
using Game.Settings;
using UnityEngine;
using UnityEngine.Networking;
class RefreshSystem : SoundTunerSystem { public void Tick() => OnUpdate(); public void Dispose() => OnDestroy(); }
class RefreshRegression
{
    static int count;
    static void Check(bool pass,string description) { if(!pass) throw new Exception("FAIL: "+description);count++;Console.WriteLine("PASS: "+description); }
    static string WritePack(string parent,string folder,string name,string category="Subway",string key="public_transportation_subway_engine_loop")
    {
        string dir=Path.Combine(parent,folder);Directory.CreateDirectory(Path.Combine(dir,category));
        File.WriteAllText(Path.Combine(dir,category,"custom.ogg"),"audio placeholder");
        File.WriteAllText(Path.Combine(dir,"manifest.json"),"{\"version\":1,\"name\":\""+name+"\",\"mappings\":[{\"category\":\""+category+"\",\"audioKey\":\""+key+"\",\"file\":\"custom.ogg\"}]}");
        return dir;
    }
    static void Complete(RefreshSystem system)
    {
        foreach(var req in UnityWebRequestMultimedia.Requests) req.Operation.isDone=true;
        system.Tick();
    }
    private static void RunTramGroupNormalizationChecks(Setting settings,RefreshSystem system)
    {
        Check(SoundpackCatalog.IsKnownCategory("Train")
            &&SoundpackCatalog.GetSupportedAudioKeys("Train").SequenceEqual(TrainSoundRouting.GetAudioKeys()),
            "Train exposes only its exact native AudioClip keys");
        string tramPath=Path.Combine(Mod.LocalSoundpacksPath,"TramGroupMappings");
        Directory.CreateDirectory(Path.Combine(tramPath,"Tram"));
        File.WriteAllText(Path.Combine(tramPath,"Tram","tram-engine.ogg"),"test");
        File.WriteAllText(Path.Combine(tramPath,"Tram","tram-rolling.ogg"),"test");
        File.WriteAllText(Path.Combine(tramPath,"manifest.json"),"{\"name\":\"Tram Group Mappings\",\"version\":1,\"mappings\":["
            +"{\"category\":\"Tram\",\"audioKey\":\"public_transportation_tram_engine_loop\",\"slot\":\"Engine\",\"group\":\"Engine\",\"file\":\"Tram/tram-engine.ogg\"},"
            +"{\"category\":\"Tram\",\"audioKey\":\"public_transportation_tram_car_loop\",\"slot\":\"Rolling\",\"group\":\"Rolling\",\"file\":\"Tram/tram-rolling.ogg\"}],\"sharedFiles\":{}}");
        settings.ReloadSounds=true;system.Tick();
        Check(SoundpackCatalog.TryGetPack("Tram","TramGroupMappings",out var tramPack)
            &&Path.GetFileName(tramPack.ResolvedSharedFiles["Tram/Engine"])=="tram-engine.ogg"
            &&Path.GetFileName(tramPack.ResolvedSharedFiles["Tram/Rolling"])=="tram-rolling.ogg",
            "Tram manifest group entries accept separate engine and rolling OGG files");
        string tramConventionPath=Path.Combine(Mod.LocalSoundpacksPath,"TramConvention");
        Directory.CreateDirectory(Path.Combine(tramConventionPath,"Tram"));
        File.WriteAllText(Path.Combine(tramConventionPath,"Tram","tram-engine.ogg"),"test");
        File.WriteAllText(Path.Combine(tramConventionPath,"Tram","tram-rolling.ogg"),"test");
        File.WriteAllText(Path.Combine(tramConventionPath,"manifest.json"),"{\"name\":\"Tram Convention\",\"version\":1,\"sharedFiles\":{}}");
        settings.ReloadSounds=true;system.Tick();
        Check(SoundpackCatalog.TryGetPack("Tram","TramConvention",out var tramConventionPack)
            &&Path.GetFileName(tramConventionPack.ResolvedSharedFiles["Tram/Engine"])=="tram-engine.ogg"
            &&Path.GetFileName(tramConventionPack.ResolvedSharedFiles["Tram/Rolling"])=="tram-rolling.ogg",
            "Tram/tram-engine.ogg and Tram/tram-rolling.ogg auto-discover as Tram sound slots");
        string trainGroupPath=Path.Combine(Mod.LocalSoundpacksPath,"TrainGroupMappings");
        Directory.CreateDirectory(Path.Combine(trainGroupPath,"Train"));
        foreach(string name in new[]{"electronic.ogg","diesel.ogg","wheel.ogg"})
            File.WriteAllText(Path.Combine(trainGroupPath,"Train",name),"test");
        File.WriteAllText(Path.Combine(trainGroupPath,"manifest.json"),"{\"name\":\"Train Group Mappings\",\"version\":1,\"sharedFiles\":{"
            +"\"Train/ElectronicEngine\":\"Train/electronic.ogg\",\"Train/DieselEngine\":\"Train/diesel.ogg\","
            +"\"Train/WheelTruck\":\"Train/wheel.ogg\"}}");
        settings.ReloadSounds=true;system.Tick();
        Check(SoundpackCatalog.TryGetPack("Train","TrainGroupMappings",out var trainPack)
            &&Path.GetFileName(trainPack.ResolvedSharedFiles["Train/ElectronicEngine"])=="electronic.ogg"
            &&Path.GetFileName(trainPack.ResolvedSharedFiles["Train/DieselEngine"])=="diesel.ogg"
            &&Path.GetFileName(trainPack.ResolvedSharedFiles["Train/WheelTruck"])=="wheel.ogg",
            "Train shared mappings accept only the three observed audio-key slots");
        Check(settings.GetTrainAdvancedItems().Any(item=>item.value=="TrainGroupMappings")
            &&Setting.IsSupportedAdvancedPackGroup("Train","Train/ElectronicEngine")
            &&Setting.IsSupportedAdvancedPackGroup("Train","Train/DieselEngine")
            &&Setting.IsSupportedAdvancedPackGroup("Train","Train/WheelTruck")
            &&Setting.IsSupportedAdvancedPackGroup("BulletTrain","BulletTrain/ElectronicEngine")
            &&Setting.IsSupportedAdvancedPackGroup("BulletTrain","BulletTrain/DieselEngine")
            &&Setting.IsSupportedAdvancedPackGroup("BulletTrain","BulletTrain/WheelTruck")
            &&TrainSoundRouting.GetGroup("public_transportation_train_engine_loop1")=="Train/ElectronicEngine"
            &&TrainSoundRouting.GetGroup("public_transportation_train_engine_loop2")=="Train/DieselEngine"
            &&TrainSoundRouting.GetGroup("public_transportation_train_car_loop")=="Train/WheelTruck",
            "Train and BulletTrain selectors match their exact observed key slots");
        Check(!Setting.IsSupportedAdvancedPackGroup("Train","Train/Electric")
            &&!Setting.IsSupportedAdvancedPackGroup("Train","Train/Diesel")
            &&!Setting.IsSupportedAdvancedPackGroup("Train","Train/Freight")
            &&!Setting.IsSupportedAdvancedPackGroup("Train","Train/Passenger"),
            "retired Train energy, freight, and passenger classifications are not selectable");
    }
    internal static void Run()
    {
        string root=Path.Combine(Path.GetTempPath(),"SoundTuner","refresh-fixture-"+Guid.NewGuid().ToString("N"));
        try { Run(root); }
        finally { if(Directory.Exists(root)) Directory.Delete(root,true); }
    }
    private static void Run(string root)
    {
        Directory.CreateDirectory(root);
        Mod.ModInstallPath=root;Mod.LocalSoundpacksPath=Path.Combine(root,"local","Soundpacks");
        Mod.SoundpacksPath=Mod.LocalSoundpacksPath;Mod.SoundsPath=Path.Combine(root,"Sounds");
        Mod.SubscribedModsPath=Path.Combine(root,"pdx_mods");
        var settings=new Setting(null);Mod.Settings=settings;settings.EnableVvvfDiagnostics=true;var system=new RefreshSystem();
        SoundpackCatalog.Reload();int version=settings.GetSoundpackListVersion();
        Check(settings.GetSubwaySoundpackItems().Length==1,"empty catalog exposes default option");
        string local=WritePack(Mod.LocalSoundpacksPath,"LocalA","Local A");
        string subscribed=WritePack(Path.Combine(Mod.SubscribedModsPath,"123_1"),"PdxA","PDX A");
        settings.ReloadSounds=false;system.Tick();
        Check(settings.GetSoundpackListVersion()==version,"false button setter does not scan");
        settings.ReloadSounds=true;system.Tick();
        Check(settings.GetSoundpackListVersion()>version,"refresh increments dropdown items version");
        var items=settings.GetSubwaySoundpackItems();
        Check(items.Length==3,"refresh finds both new local and PDX packs");
        Check(items.Any(i=>i.value=="LocalA"),"canonical local pack keeps stable plain ID");
        Check(items.Any(i=>i.value=="subscribed:123:PdxA"),"PDX pack uses stable subscription ID");
        Check(Mod.log.Messages.Any(m=>m.Contains("2 added")),"scan reports added packs");
        var vanilla=new AudioClip {name="public_transportation_subway_engine_loop"};
        var source=new AudioSource {clip=vanilla,isPlaying=true,loop=true};
        SoundPlaybackHarmonyPatches.OnSourceConfigured(source);
        Check(SoundPlaybackHarmonyPatches.OriginalLoopKey(source)==vanilla.name,"active source is registered at its configuration boundary");
        settings.SelectedSubwaySoundpack="LocalA";system.Tick();Complete(system);
        Check(source.clip!=vanilla,"newly discovered local selection applies to playing source");
        var active=source.clip;
        File.WriteAllText(Path.Combine(local,"Subway","custom.ogg"),"updated placeholder data with a new length");
        version=settings.GetSoundpackListVersion();settings.ReloadSounds=true;system.Tick();
        Check(source.clip==active,"refresh retains active clip while reloading file changes");
        Check(settings.SelectedSubwaySoundpack=="LocalA","valid selected pack survives refresh");
        Check(Mod.log.Messages.Any(m=>m.Contains("1 updated")),"scan detects changed OGG metadata");
        Complete(system);Check(source.clip!=active,"modified OGG reload replaces existing clip instance");
        settings.SelectedSubwaySoundpack="subscribed:123:PdxA";system.Tick();Complete(system);
        Check(settings.SelectedSubwaySoundpack=="subscribed:123:PdxA" && source.clip!=vanilla,"new PDX selection applies immediately");
        // Simulate deletion by moving the fixture out of every scanned root.
        Directory.Move(subscribed,Path.Combine(root,"removed-pdx"));
        settings.ReloadSounds=true;system.Tick();Complete(system);
        Check(settings.SelectedSubwaySoundpack==Setting.DefaultPackId,"removed active PDX pack resets selection");
        Check(source.clip==vanilla,"removed active pack restores vanilla playback");
        Check(settings.Saves>0,"removed selection correction is saved");
        Check(settings.GetSubwaySoundpackItems().Length==2,"removed PDX pack disappears from dropdown");
        Check(Mod.log.Messages.Any(m=>m.Contains("1 removed")),"scan reports removed pack");
        settings.EnableVvvfDiagnostics=false;
        WritePack(Mod.LocalSoundpacksPath,"Cars","Cars","Car","private_vehicles_car1_loop");
        WritePack(Path.Combine(Mod.SubscribedModsPath,"456_2","Soundpacks"),"Nested","Nested PDX");
        settings.ReloadSounds=true;settings.ReloadSounds=true;system.Tick();
        Check(settings.GetCarSoundpackItems().Length==2,"category lists remain separate");
        Check(settings.GetSubwaySoundpackItems().Any(i=>i.value=="subscribed:456:Nested"),"legacy nested PDX layout remains supported");
        int before=settings.GetSoundpackListVersion();settings.ReloadSounds=true;settings.ReloadSounds=true;system.Tick();
        Check(settings.GetSoundpackListVersion()==before+1,"repeated refresh requests coalesce into one scan");
        Directory.Move(local,Path.Combine(root,"removed-local"));settings.ReloadSounds=true;system.Tick();
        Check(!settings.GetSubwaySoundpackItems().Any(i=>i.value=="LocalA"),"removed unselected local pack disappears");
        Check(settings.GetSubwaySoundpackItems().First().value==Setting.DefaultPackId,"default stays first after catalog changes");
        var open=typeof(Setting).GetProperty(nameof(Setting.OpenSoundsFolder));var refresh=typeof(Setting).GetProperty(nameof(Setting.ReloadSounds));
        Check(open.GetCustomAttribute<SettingsUIButtonGroupAttribute>().Name==refresh.GetCustomAttribute<SettingsUIButtonGroupAttribute>().Name,"toolbar buttons share one row");
        Check(open.GetCustomAttribute<SettingsUISectionAttribute>().Group==Setting.ToolbarGroup,"toolbar has separate category group");
        Check(typeof(Setting).GetCustomAttribute<SettingsUIGroupOrderAttribute>().Groups[0]==Setting.ToolbarGroup,"toolbar ordered above all categories");
        Check(!open.CanRead && open.CanWrite && !refresh.CanRead && refresh.CanWrite,"game button factory accepts write-only actions");
        Check(open.MetadataToken<refresh.MetadataToken,"open folder declared before refresh for left-to-right order");
        foreach(string category in new[]{"Car","Tram","Subway"})
            Check(typeof(Setting).GetProperty("Selected"+category+"Soundpack").GetCustomAttribute<SettingsUIValueVersionAttribute>().Method==nameof(Setting.GetSoundpackListVersion),category+" dropdown uses dynamic catalog version");
        Mod.SoundpacksPath=Path.Combine(root,"installation","Soundpacks");
        WritePack(Mod.SoundpacksPath,"Bundled","Bundled");
        settings.ReloadSounds=true;system.Tick();
        Check(settings.GetSubwaySoundpackItems().Any(i=>i.value=="Bundled"),"bundled development pack keeps previous ID");
        WritePack(Mod.LocalSoundpacksPath,"Bundled","Local override");settings.ReloadSounds=true;system.Tick();
        Check(SoundpackCatalog.GetPacks("Subway").Single(p=>p.Id=="Bundled").Name=="Local override","canonical local folder wins duplicate pack IDs");
        var invalid=Path.Combine(Mod.LocalSoundpacksPath,"Invalid");Directory.CreateDirectory(invalid);File.WriteAllText(Path.Combine(invalid,"manifest.json"),"invalid json");
        settings.ReloadSounds=true;system.Tick();
        Check(!settings.GetSubwaySoundpackItems().Any(i=>i.value=="Invalid"),"invalid manifest does not disrupt refresh");
        WritePack(Mod.SubscribedModsPath,"Direct","Direct");
        WritePack(Path.Combine(Mod.SubscribedModsPath,"987_2","Sounds","Soundpacks"),"Older","Older");
        settings.ReloadSounds=true;system.Tick();
        Check(settings.GetSubwaySoundpackItems().Any(i=>i.value=="pdx-root:Direct"),"direct PDX pack after refresh");
        Check(settings.GetSubwaySoundpackItems().Any(i=>i.value=="subscribed:987:Older"),"legacy subscription after refresh");
        RunTramGroupNormalizationChecks(settings,system);
        if(Environment.GetEnvironmentVariable("CHECK_ACTUAL_PDX") is string actual)
        {
            Mod.SubscribedModsPath=actual;settings.ReloadSounds=true;system.Tick();
            Check(SoundpackCatalog.IsKnownCategory("Train")&&SoundpackCatalog.GetSupportedAudioKeys("Train").Length==3,"actual catalog retains the three-key Train category");
            Check(settings.GetSubwaySoundpackItems().Any(i=>i.displayName.Text=="Realistic Soundpack No.2"),"actual Subway list contains No.2");
        }
        string verifyFolder=Environment.GetEnvironmentVariable("VERIFY_DMU_PACK");
        string packagedSoundpacks=verifyFolder??Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Soundpacks");
        if(verifyFolder!=null && !Directory.Exists(verifyFolder)) throw new DirectoryNotFoundException(verifyFolder);
        string searchDirectory=AppDomain.CurrentDomain.BaseDirectory;
        for(int depth=0;depth<8&&!Directory.Exists(packagedSoundpacks);depth++)
        {
            string candidate=Path.Combine(searchDirectory,"Soundpacks");
            if(Directory.Exists(candidate)) packagedSoundpacks=candidate;
            DirectoryInfo parent=Directory.GetParent(searchDirectory.TrimEnd(Path.DirectorySeparatorChar));
            if(parent==null) break;
            searchDirectory=parent.FullName;
        }
        searchDirectory=AppDomain.CurrentDomain.BaseDirectory;
        for(int depth=0;depth<8&&!Directory.Exists(packagedSoundpacks);depth++)
        {
            string candidate=Path.Combine(searchDirectory,"bin","Debug","net48","Soundpacks");
            if(Directory.Exists(candidate)) packagedSoundpacks=candidate;
            DirectoryInfo parent=Directory.GetParent(searchDirectory.TrimEnd(Path.DirectorySeparatorChar));
            if(parent==null) break;
            searchDirectory=parent.FullName;
        }
        if(!Directory.Exists(packagedSoundpacks))
            packagedSoundpacks=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","..","..","Soundpacks"));
        Mod.LocalSoundpacksPath=packagedSoundpacks;
        Mod.SoundpacksPath=packagedSoundpacks;
        settings.ReloadSounds=true;system.Tick();
        Check(SoundpackCatalog.IsKnownCategory("Train")
            &&SoundpackCatalog.GetSupportedCategories().OrderBy(category=>category,StringComparer.Ordinal)
                .SequenceEqual(new[]{"Building","BulletTrain","Car","Flight","Siren","StationAmbient","Subway","Train","TrainArrival","Tram"}),
            "packaged soundpacks use only supported categories");
        VvvfPatternCatalog.Refresh();
        Check(VvvfPatternCatalog.GetIds().Contains("hyundai-rotem-igbt")
            && !VvvfPatternCatalog.GetIds().Contains("generic-pwm"),"packaged VVVF catalog uses pitch bands without Generic PWM");
        var no2=SoundpackCatalog.GetPacks("Subway").SingleOrDefault(pack=>pack.Name=="Realistic Train Soundpack No.2");
        Check(no2!=null,"packaged Subway soundpack remains discoverable");
        if(no2!=null)
        {
            Check(no2.Mappings.All(mapping=>File.Exists(mapping.RelativePath)),"remaining Subway mappings reference available soundpack files");
            settings.SelectedSubwaySoundpack=no2.Id;
            Check(SoundpackCatalog.TryGetSelectedRailAssetRule("SeoulLine56S","Subscribed","158975","850f95874caf76fe7d47468f0ed28237",
                out string routedCategory,out _,out string matchedPack,null)
                &&routedCategory=="Subway"&&matchedPack==no2.Id,"selected Subway pack resolves its current SeoulLine56S route");
            if (verifyFolder!=null)
            {
                settings.SelectedTrainSoundpack=no2.Id;
                settings.SelectedTramSoundpack=no2.Id;
                settings.SelectedBulletTrainSoundpack="Bullet Train Soundpack";
                const string owner="DMU 8-car",key="public_transportation_subway_engine_loop";
                Check(SoundpackCatalog.TryGetSelectedRailAssetRule(owner,"Subscribed","133250","d0ca30748b6a52f1b6b825035eb192a6",
                    out string route,out _,out string packId,null) && route=="Subway" && packId==no2.Id
                    && SoundpackCatalog.TryGetDeclaredTargetMapping(no2,route,owner,key,out var file)
                    && file=="Subway/subway_motor.ogg"
                    && SoundpackCatalog.TryGetMapping(no2,route,VehicleSoundSystem.Key(owner,key),out var mapped)
                    && File.Exists(mapped.RelativePath) && Path.GetFileName(mapped.RelativePath)=="subway_motor.ogg",
                    "routed DMU matches the current No.2 subscription rule and OGG with all logged pack selections");
                settings.SelectedTrainSoundpack=settings.SelectedTramSoundpack=settings.SelectedBulletTrainSoundpack=Setting.DefaultPackId;
            }
            settings.SelectedSubwaySoundpack=Setting.DefaultPackId;
        }
        Mod.LocalSoundpacksPath=Path.Combine(root,"shared-test");
        var sharedDir=Path.Combine(Mod.LocalSoundpacksPath,"ElectricOnly");
        Directory.CreateDirectory(Path.Combine(sharedDir,"Subway"));
        File.WriteAllText(Path.Combine(sharedDir,"Subway","Electric.ogg"),"test");
        File.WriteAllText(Path.Combine(sharedDir,"manifest.json"),"{\"name\":\"Subway Electric Engine\",\"version\":1,\"sharedFiles\":{\"Subway/ElectricEngine\":\"Electric.ogg\"}}");
        settings.ReloadSounds=true;system.Tick();
        Check(settings.GetSubwayAdvancedItems().Any(i=>i.value=="ElectricOnly"),"shared-only pack available to the Subway advanced selector");
        Check(!settings.GetCarAdvancedItems().Any(i=>i.value=="ElectricOnly"),"shared-only Subway pack excluded from cars");
        var subwayDieselPath=Path.Combine(Mod.LocalSoundpacksPath,"SubwayDieselOnly");
        Directory.CreateDirectory(Path.Combine(subwayDieselPath,"Subway"));
        File.WriteAllText(Path.Combine(subwayDieselPath,"Subway","Diesel.ogg"),"test");
        File.WriteAllText(Path.Combine(subwayDieselPath,"manifest.json"),"{\"name\":\"Subway diesel only\",\"version\":1,\"sharedFiles\":{\"Subway/Diesel\":\"Diesel.ogg\"}}");
        var subwayLegacyPath=Path.Combine(Mod.LocalSoundpacksPath,"LegacySubwayPassenger");
        Directory.CreateDirectory(Path.Combine(subwayLegacyPath,"Subway"));
        File.WriteAllText(Path.Combine(subwayLegacyPath,"Subway","Passenger.ogg"),"test");
        File.WriteAllText(Path.Combine(subwayLegacyPath,"manifest.json"),"{\"name\":\"Legacy Subway rolling\",\"version\":1,\"sharedFiles\":{\"Subway/Passenger\":\"Passenger.ogg\"}}");
        settings.ReloadSounds=true;system.Tick();
        Check(settings.GetSubwayAdvancedItems().Any(i=>i.value=="SubwayDieselOnly"),"Subway/Diesel shared-file pack appears in the Subway category");
        Check(!settings.GetSubwayAdvancedItems().Any(i=>i.value=="LegacySubwayPassenger"),"retired Subway/Passenger shared group is rejected");
        string assetRulePack=Path.Combine(Mod.LocalSoundpacksPath,"AssetRuleOnly");
        Directory.CreateDirectory(assetRulePack);
        File.WriteAllText(Path.Combine(assetRulePack,"private.ogg"),"fixture");
        File.WriteAllText(Path.Combine(assetRulePack,"manifest.json"),"{\"version\":1,\"name\":\"Asset rule only\",\"assetRules\":[{\"sourceKind\":\"Subscribed\",\"subscriptionId\":\"777\",\"assetId\":\"asset-777\",\"prefabName\":\"RuleStation\",\"audioCategory\":\"StationAmbient\",\"slots\":{\"effect/StationAmbient/11/RuleStation/clip/station_loop\":{\"mode\":\"CustomOgg\",\"file\":\"private.ogg\"}}}]}");
        settings.ReloadSounds=true;system.Tick();
        Check(SoundpackCatalog.GetAssetRulePacks().Any(pack=>pack.Id=="AssetRuleOnly"),"manifest containing only assetRules is discovered");
        Check(!SoundpackCatalog.TryGetSelectedRailAssetRule("RuleStation","Subscribed","777","asset-777",
            out _,out _,"effect/StationAmbient/11/RuleStation/clip/station_loop"),
            "effect-only rules are not treated as rail rules");
        string railRulePack=Path.Combine(Mod.LocalSoundpacksPath,"RailRuleOnly");
        Directory.CreateDirectory(railRulePack);
        File.WriteAllText(Path.Combine(railRulePack,"private.ogg"),"fixture");
        File.WriteAllText(Path.Combine(railRulePack,"manifest.json"),"{\"version\":1,\"name\":\"Rail rule only\",\"assetRules\":[{\"sourceKind\":\"Subscribed\",\"subscriptionId\":\"777\",\"assetId\":\"asset-777\",\"prefabName\":\"RuleTrain\",\"audioCategory\":\"Train\",\"slots\":{\"public_transportation_train_engine_loop1\":{\"mode\":\"CustomOgg\",\"file\":\"private.ogg\"}}}]}");
        string dmuPack=Path.Combine(Mod.LocalSoundpacksPath,"DmuRule");
        Directory.CreateDirectory(dmuPack);
        File.WriteAllText(Path.Combine(dmuPack,"manifest.json"),"{\"version\":1,\"name\":\"DMU rule\",\"assetRules\":[{\"sourceKind\":\"Subscribed\",\"subscriptionId\":\"133250\",\"assetId\":\"18310aee61b18e68780142593a175988\",\"prefabName\":\"DMU Car\",\"audioCategory\":\"Subway\"}]}");
        settings.RefreshSoundpacks();
        settings.SelectedSubwaySoundpack="DmuRule";
        Check(SoundpackCatalog.TryGetSelectedRailAssetRule("DMU Car","Subscribed","133250","18310aee61b18e68780142593a175988",
            out string dmuCategory,out _,out string dmuPackId,null) && dmuCategory=="Subway" && dmuPackId=="DmuRule"
            && !SoundpackCatalog.TryGetSelectedRailAssetRule("DMU Car","Subscribed","133250","wrong-asset",out _,out _,null),
            "selected Subway pack retains its identity-checked DMU route");
        settings.SelectedSubwaySoundpack=Setting.DefaultPackId;
        Check(SoundpackCatalog.TryGetPack("Train","RailRuleOnly",out _),"rail assetRules-only pack is selectable");
        settings.SelectedTrainSoundpack="RailRuleOnly"; system.Tick(); Complete(system);
        Check(SoundpackCatalog.TryGetSelectedRailAssetRule("RuleTrain","Subscribed","777","asset-777",out string railCategory,out var railSlot,
            "public_transportation_train_engine_loop1") && railCategory=="Train" && railSlot?.Mode=="CustomOgg",
            "selected rail-only pack exposes its explicit slot rule");
        settings.SelectedTrainSoundpack=Setting.DefaultPackId; system.Tick(); Complete(system);
        Check(!SoundpackCatalog.TryGetSelectedRailAssetRule("RuleTrain","Subscribed","777","asset-777",out _,out _,
            "public_transportation_train_engine_loop1"),"unselected rail-only pack does not affect playback");

        foreach(var fixture in new[]{
            new { Name="ConflictTram",Category="Tram",AudioKey="public_transportation_tram_engine_loop",AudioFile="Tram/engine.ogg",RuleCategory="Tram" },
            new { Name="ConflictSubway",Category="Subway",AudioKey="public_transportation_subway_engine_loop",AudioFile="Subway/engine.ogg",RuleCategory="Subway" }
        })
        {
            string directory=Path.Combine(Mod.LocalSoundpacksPath,fixture.Name);
            Directory.CreateDirectory(Path.Combine(directory,fixture.Category));
            File.WriteAllText(Path.Combine(directory,fixture.AudioFile),"fixture");
            var manifest=new Newtonsoft.Json.Linq.JObject
            {
                ["version"]=1,
                ["name"]=fixture.Name,
                ["mappings"]=new Newtonsoft.Json.Linq.JArray(new Newtonsoft.Json.Linq.JObject
                {
                    ["category"]=fixture.Category,["audioKey"]=fixture.AudioKey,["file"]=fixture.AudioFile
                }),
                ["assetRules"]=new Newtonsoft.Json.Linq.JArray(new Newtonsoft.Json.Linq.JObject
                {
                    ["sourceKind"]="Subscribed",["subscriptionId"]="777",["assetId"]="asset-777",
                    ["prefabName"]="RuleStation",["audioCategory"]=fixture.RuleCategory
                })
            };
            File.WriteAllText(Path.Combine(directory,"manifest.json"),manifest.ToString());
        }
        settings.ReloadSounds=true;system.Tick();
        string previousTramPack=settings.SelectedTramSoundpack,previousSubwayPack=settings.SelectedSubwaySoundpack;
        settings.SelectedTramSoundpack="ConflictTram";
        settings.SelectedSubwaySoundpack="ConflictSubway";
        settings.EnableVvvfDiagnostics=true;
        int conflictLogStart=Mod.log.Messages.Count;
        Check(!SoundpackCatalog.TryGetSelectedRailAssetRule("RuleStation","Subscribed","777","asset-777",
            out _,out _,null),"conflicting selected-pack category rules fail closed");
        Check(!SoundpackCatalog.TryGetSelectedRailAssetRule("RuleStation","Subscribed","777","asset-777",
            out _,out _,null),"repeated conflicting rule lookup remains fail-closed");
        Check(Mod.log.Messages.Skip(conflictLogStart).Count(message=>message.Contains("Conflicting selected soundpack assetRules"))==1,
            "repeated selected-rule conflict logs once");
        settings.EnableVvvfDiagnostics=false;
        settings.SelectedTramSoundpack=previousTramPack;
        settings.SelectedSubwaySoundpack=previousSubwayPack;
        Check(settings.HideAdvanced(),"advanced selectors collapsed initially");
        settings.ShowAdvanced=true;
        Check(!settings.HideAdvanced(),"advanced selectors expand");
        settings.SubwayElectricPack="ElectricOnly";
        settings.SubwayDieselPack=Setting.DefaultPackId;
        Check(settings.AdvancedPack("Subway/Electric")=="ElectricOnly"
            &&settings.AdvancedPack("Subway/Diesel")==Setting.DefaultPackId
            &&settings.AdvancedPack("Tram/Engine")==Setting.DefaultPackId
            &&settings.AdvancedPack("Tram/Rolling")==Setting.DefaultPackId,"independent Subway propulsion and Tram selectors");
        system.Dispose();
        Console.WriteLine($"{count} refresh checks passed; fixtures cleaned.");
    }
}





