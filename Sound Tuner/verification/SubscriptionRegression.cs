using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
namespace Sound_Tuner
{
 public partial class VehicleSoundSystem
 {
  internal static void RunSubscriptionChecks(Action<bool,string> check)
  {
    RegisterVehicleSlot("ObservedSubway",new Origin{Kind="Builtin"},"Subway",new[]{"Subway/Electric"},Array.Empty<string>());
   var originalSubway=new UnityEngine.AudioClip{name="public_transportation_subway_engine_loop"};
   check(ObserveVehicleClip("ObservedSubway",originalSubway,out var subwayCategory) && subwayCategory=="Subway" && inventory["ObservedSubway"].Clips.Length==1,"empty Subway inventory captures source SFX original without source.loop prerequisite");
   ObserveVehicleClip("ObservedSubway",originalSubway,out _);
   check(inventory["ObservedSubway"].Clips.Length==1,"Subway original clip discovery deduplicates");
   var subwaySource=new UnityEngine.AudioSource{clip=originalSubway,loop=true,isPlaying=true};
   SoundPlaybackHarmonyPatches.BindVehicle(subwaySource,"ObservedSubway","Subway",originalSubway);
   var subwaySystem=new global::EffectTestSystem();
   Action finishSubwayLoad=()=> { subwaySystem.Tick(); foreach(var request in UnityEngine.Networking.UnityWebRequestMultimedia.Requests) if(!request.Disposed) request.Operation.isDone=true; subwaySystem.Tick(); };
   Mod.Settings.SelectedSubwaySoundpack="A"; finishSubwayLoad();
   var firstSubway=subwaySource.clip;
   check(firstSubway!=originalSubway,"registered Subway engine newly observed clip loads selected pack A");
   Mod.Settings.SelectedSubwaySoundpack="B"; finishSubwayLoad();
   check(subwaySource.clip!=firstSubway && subwaySource.clip!=originalSubway,"registered Subway engine changes A to B through actual vehicle mappings");
   var otherTrain=new UnityEngine.AudioSource{clip=originalSubway,loop=true};
     SoundPlaybackHarmonyPatches.BindVehicle(otherTrain,"UnmappedRail","Train",originalSubway);
    check(otherTrain.clip==originalSubway,"Subway selection does not override an unclassified rail owner's default");
   Mod.Settings.SelectedSubwaySoundpack=Setting.DefaultPackId; finishSubwayLoad();
   check(subwaySource.clip==originalSubway,"registered Subway engine returns to original on Default");
   subwaySystem.Dispose();
   var compact=new Document();
   for(int i=0;i<1000;i++)
   {
     string name="Generated"+i, slot="engine_loop";
     compact.ArchivedEntries[name]=new Entry { PrefabName=name, AssetId=name,
       SuggestedFiles=new Dictionary<string,string>{{slot,SuggestedVehicleFile(name,name,slot,1)}} };
     compact.ArchivedEffects.Add(new EffectOverride { Target=name,AssetId=name,Category="Building",AudioKey=slot,
       SuggestedFile="Overrides/"+SafeIdentity(name,name)+"/Building_"+SafeIdentity(slot,slot)+".ogg" });
   }
   compact.Entries["Edited"]=new Entry { PrefabName="Edited",AssetId="id",
     SuggestedFiles=new Dictionary<string,string>{{"loop","Overrides/my-edit.ogg"}} };
   compact.Effects.Add(new EffectOverride { Target="Edited",Category="Building",AudioKey="loop",File="my-effect.ogg" });
   using(var stream=new MemoryStream())
   {
     Serializer().WriteObject(stream,compact);
     stream.Position=0;
     compact=(Document)Serializer().ReadObject(stream);
   }
   check(PruneArchivedVehicleData(compact) && compact.ArchivedEntries.Count==0 && compact.ArchivedEffects.Count==0
     && compact.Entries.ContainsKey("Edited") && compact.Effects.Count==1,
     "compaction removes generated inventory and retains edited paths");
   FlushAssetOverrides();
   string previousRoot=Mod.LocalSoundpacksPath;
   Mod.LocalSoundpacksPath=Path.Combine(previousRoot,"subscription-tests");Directory.CreateDirectory(Mod.LocalSoundpacksPath);
   string legacy=Path.Combine(Mod.LocalSoundpacksPath,"VehicleOverrides.json");
   File.WriteAllText(legacy,"{\"Version\":1,\"Entries\":{\"OldCar\":{\"PrefabName\":\"OldCar\",\"Sounds\":{\"loop\":\"legacy.ogg\",\"extra\":\"extra.ogg\"},\"UserNote\":\"keep me\"}},\"LegacyExtra\":{\"custom\":true}}");
   File.WriteAllText(IndexPath,"{\"Version\":1,\"Entries\":{\"OldCar\":{\"PrefabName\":\"OldCar\",\"Sounds\":{\"loop\":\"modern.ogg\"}}},\"Effects\":[],\"UserRoot\":42}");
   var doc=Read(); FlushAssetOverrides(); WriteDocument(doc); var json=JObject.Parse(File.ReadAllText(IndexPath));
   check(doc.Entries["OldCar"].Sounds["loop"]=="modern.ogg" && doc.Entries["OldCar"].Sounds["extra"]=="extra.ogg","both-file migration merges missing settings without overwriting current paths");
   check(doc.MigrationConflicts.Any(c=>c.Contains("legacy.ogg")),"conflicting legacy value preserved and reported");
   check((string)json["Entries"]["OldCar"]["UserNote"]=="keep me" && (int)json["UserRoot"]==42 && (bool)json["LegacyExtra"]["custom"],"unknown entry and root fields survive real serializer");
   int conflicts=doc.MigrationConflicts.Count;check(Read().MigrationConflicts.Count==conflicts,"legacy migration is idempotent");
   check(Directory.GetFiles(Mod.LocalSoundpacksPath,"*.bak").Length==0,"migration and replacements create no automatic backups");
   var pdx=ResolveOrigin(false,false,"test-guid",Path.Combine(Mod.SubscribedModsPath,"137636_5","asset.cok"));
   check(pdx.Kind=="Subscribed" && pdx.Subscription=="137636","package origin recognizes subscribed asset even when flag is false");
   check(ResolveOrigin(false,false,"",null).Kind=="Unknown","missing asset metadata is not classified as vanilla");
   check(ResolveOrigin(false,true,"builtin",null).Kind=="Builtin","positive builtin metadata identifies vanilla");
   check(ResolveOrigin(false,false,"x",Path.Combine(Mod.SubscribedModsPath+"-other","137636_5","asset.cok")).Kind=="Unknown","lookalike package root is rejected");
    inventory.Clear();origins.Clear();RebuildAssetOwnerIdentityIndex();observed.Clear();
     RegisterVehicleSlot("CustomVehicle",pdx,"Car",new[]{"Car/PassengerCar"},new[]{"custom_rolling_not_in_fixed_list"});
     RegisterVehicleSlot("OtherVehicle",new Origin { Kind="Subscribed",Id="other",Subscription="other-sub" },"Car",new[]{"Car/PassengerCar"},new[]{"custom_rolling_not_in_fixed_list"});
     RegisterVehicleSlot("UnknownVehicle",new Origin { Kind="Unknown",Id="unknown" },"Car",new[]{"Car/PassengerCar"},new[]{"unknown_loop"});
   SaveVehicleInventory(true);doc=Read();
    check(inventory.ContainsKey("CustomVehicle") && origins["CustomVehicle"].Subscription=="137636"
      && !doc.Entries.ContainsKey("CustomVehicle"),"discovered subscribed identity stays in memory without an empty override");
    string clip="custom_rolling_not_in_fixed_list";
    doc.Entries["CustomVehicle"]=new Entry { PrefabName="CustomVehicle",SourceKind=pdx.Kind,AssetId=pdx.Id,
      SubscriptionId=pdx.Subscription,PackagePath=pdx.Package,Category="Car",Active=true };
    doc.Entries["CustomVehicle"].Sounds[clip]="user-reference.ogg";
    doc.Entries["CustomVehicle"].Sounds["keep"]="keep.ogg";
    doc.Entries["CustomVehicle"].SuggestedFiles[clip]=SuggestedVehicleFile("CustomVehicle",pdx.Id,clip,1);
    QueueDocument(doc);FlushAssetOverrides();doc=Read();
   check(!doc.Entries.ContainsKey("OldCar") && doc.ArchivedEntries["OldCar"].Sounds["loop"]=="modern.ogg","legacy unconfirmed list archived without losing overrides");
    check(!doc.ArchivedEntries.ContainsKey("UnknownVehicle"),"unmodified unknown discovery metadata is not archived");
    string suggested=doc.Entries["CustomVehicle"].SuggestedFiles[clip];
   string file=Path.Combine(Mod.LocalSoundpacksPath,suggested);Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllText(file,"audio test boundary");
   var mapped=new Dictionary<string,string>();AddMappings(mapped);
   check(mapped.Count==0,"reference inventory suggested paths do not activate vehicle mappings");
     Mod.Settings.EnableCar=true;Mod.Settings.CarVolume=100f;Mod.Settings.CarPitch=0f;Mod.Settings.CarPitch=0f;
    var vanilla=new UnityEngine.AudioClip {name=clip};var source=new UnityEngine.AudioSource
    {clip=vanilla,loop=true,isPlaying=true,volume=0.37f,pitch=0.83f,mute=true,enabled=false};
    int playCount=source.PlayCount;
    SoundPlaybackHarmonyPatches.BindVehicle(source,"CustomVehicle","Car",vanilla);
    check(source.clip==vanilla && source.isPlaying && source.PlayCount==playCount && source.loop
        && source.volume==0.37f && source.pitch==0.83f && source.mute && !source.enabled,
        "reference-only selection preserves the vanilla clip and every observed source playback value");
     string trainPack=Path.Combine(Mod.LocalSoundpacksPath,"TrainNativeFixture");
     Directory.CreateDirectory(Path.Combine(trainPack,"Train"));
     string[] trainKeys=TrainSoundRouting.GetAudioKeys();
     string[] trainSlots=TrainSoundRouting.GetSlots();
     var trainMappings=new List<string>();
     for(int i=0;i<trainKeys.Length;i++)
     {
       string trainFile="native-slot-"+i+".ogg";
       File.WriteAllText(Path.Combine(trainPack,"Train",trainFile),"train fixture "+i);
       trainMappings.Add("{\"category\":\"Train\",\"audioKey\":\""+trainKeys[i]+"\",\"slot\":\""+trainSlots[i]+"\",\"file\":\"Train/"+trainFile+"\"}");
     }
     File.WriteAllText(Path.Combine(trainPack,"manifest.json"),"{\"version\":1,\"name\":\"TrainNativeFixture\",\"mappings\":["+string.Join(",",trainMappings)+"]}");
     Mod.Settings.RefreshSoundpacks();
     Mod.Settings.SelectedTrainSoundpack="TrainNativeFixture";
       string[] trainGroups=TrainSoundRouting.GetGroups(trainKeys);
     RegisterVehicleSlot("ObservedTrain",new Origin{Kind="Builtin",Id="observed-train"},"Train",trainGroups,trainKeys);
     RegisterVehicleSlot("SecondTrain",new Origin{Kind="Builtin",Id="second-train"},"Train",trainGroups,trainKeys);
     mapped.Clear();AddMappings(mapped);
     for(int i=0;i<trainKeys.Length;i++)
      check(mapped.TryGetValue(Key("ObservedTrain",trainKeys[i]),out string actual)
          &&Path.GetFileName(actual)=="native-slot-"+i+".ogg"
          &&mapped.TryGetValue(Key("SecondTrain",trainKeys[i]),out string second)
          &&Path.GetFileName(second)=="native-slot-"+i+".ogg",
          "native Train key maps to its exact slot for each owner: "+trainSlots[i]);
      check(!mapped.ContainsKey(trainKeys[0])&&SoundpackCatalog.IsKnownCategory("BulletTrain")&&SoundpackCatalog.IsKnownCategory("Flight"),
          "Train mappings remain owner-scoped and BulletTrain is registered as an isolated overlay category");
     inventory.Remove("ObservedTrain");inventory.Remove("SecondTrain");RemoveOrigin("ObservedTrain");RemoveOrigin("SecondTrain");
     RebuildAssetOwnerIdentityIndex();mapped.Clear();AddMappings(mapped);
     Mod.Settings.SelectedTrainSoundpack=Setting.DefaultPackId;
    var unavailableOriginalSource=new UnityEngine.AudioSource
    {clip=vanilla,loop=true,isPlaying=true,volume=0.29f,pitch=1.12f,mute=true,enabled=false};
    int unavailableOriginalPlayCount=unavailableOriginalSource.PlayCount;
    check(!BindSource(null,unavailableOriginalSource,null,default(Game.Effects.SourceInfo))
        && unavailableOriginalSource.clip==vanilla && unavailableOriginalSource.isPlaying
        && unavailableOriginalSource.PlayCount==unavailableOriginalPlayCount && unavailableOriginalSource.loop
        && unavailableOriginalSource.volume==0.29f && unavailableOriginalSource.pitch==1.12f
        && unavailableOriginalSource.mute && !unavailableOriginalSource.enabled,
        "missing SFX original rejects binding without altering the existing source");
   string explicitFile="explicit.ogg";File.WriteAllText(Path.Combine(Mod.LocalSoundpacksPath,explicitFile),"explicit");
    doc=Read();doc.Entries["CustomVehicle"].Sounds[clip]=explicitFile;FlushAssetOverrides();WriteDocument(doc);mapped.Clear();AddMappings(mapped);
    check(mapped.Count==0 && Read().Entries["CustomVehicle"].Sounds[clip]==explicitFile,"explicit reference path preserved without activating playback");
   File.Delete(Path.Combine(Mod.LocalSoundpacksPath,explicitFile));mapped.Clear();AddMappings(mapped);
    check(!mapped.ContainsKey(Key("CustomVehicle",clip)),"missing explicit file does not silently fall back to automatic file");
    doc=Read();doc.Entries["CustomVehicle"].Sounds[clip]="";FlushAssetOverrides();WriteDocument(doc);
     RegisterVehicleSlot("CustomVehicle",pdx,"Car",new[]{"Car/PassengerCar"},new[]{clip,"custom_engine"});SaveVehicleInventory(false);doc=Read();
    check(doc.Entries["CustomVehicle"].SuggestedFiles[clip]==suggested && SuggestedVehicleFile("CustomVehicle",pdx.Id,"custom_engine",2)!=suggested,"later clip discovery preserves prior path and separates new sound slot");
   check(SafeIdentity("A/B","one")!=SafeIdentity("A:B","two") && SafeIdentity("Case","one")!=SafeIdentity("case","two"),"unsafe and case-colliding names get distinct filenames");
   check(ResolveOverrideFile("../outside.ogg",suggested)==null,"override cannot escape Soundpacks");
    FlushAssetOverrides();
    var userFields=JObject.Parse(File.ReadAllText(IndexPath));userFields["Entries"]["CustomVehicle"]["UserNote"]="keep across unsubscribe";File.WriteAllText(IndexPath,userFields.ToString());
     RegisterVehicleSlot("CustomVehicle",new Origin{Kind="Unknown",Id=pdx.Id,Package=pdx.Package},"Car",new[]{"Car/PassengerCar"},new[]{clip});SaveVehicleInventory(true);doc=Read();
    check(!doc.Entries.ContainsKey("CustomVehicle") && doc.ArchivedEntries.Values.Any(e=>e.PrefabName=="CustomVehicle"&&!e.Active),"confirmed non-subscribed origin moves its record out of active Entries");
     inventory.Remove("CustomVehicle");RemoveOrigin("CustomVehicle");
     RegisterVehicleSlot("CustomVehicleRenamed",pdx,"Car",new[]{"Car/PassengerCar"},new[]{clip});SaveVehicleInventory(true);FlushAssetOverrides();doc=Read();
    check(doc.Entries.ContainsKey("CustomVehicleRenamed") && (string)JObject.Parse(File.ReadAllText(IndexPath))["Entries"]["CustomVehicleRenamed"]["UserNote"]=="keep across unsubscribe","stable asset identity restores archived user fields after rename and resubscription");
   check(mapped.Count==0,"vehicle Default suppresses individual overrides");
    var building=ResolveOrigin(false,false,"building-id",Path.Combine(Mod.SubscribedModsPath,"321_1","building.cok"));StoreOrigin("CustomStation",building);
    var builtinBuilding=ResolveOrigin(false,true,"builtin-building-id",null);StoreOrigin("BuiltinStation",builtinBuilding);
   effectTargets.Clear();effectInventoryReady=true;RecordEffectTarget("StationAmbient","CustomStation","station_custom_loop",null,true,"test");
   RecordEffectTarget("Building","BuiltinStation","builtin_effect_loop",null,true,"test");ExportEffectTargets();doc=Read();
   check(!doc.Effects.Any(e=>e.Target=="CustomStation"),"unmodified effect discovery is not persisted");
   var effect=CreateEffectOverride(effectTargets.Values.Single(item=>(string)item["target"]=="CustomStation"),building,true);
   effect.File="user-effect.ogg"; doc.Effects.Add(effect); QueueDocument(doc); FlushAssetOverrides(); doc=Read();
   effect=doc.Effects.Single(e=>e.Target=="CustomStation");
   check(effect.SourceKind=="Subscribed" && effect.SubscriptionId=="321","building effect stores real origin classification");
   check(doc.Effects.All(e=>e.SourceKind=="Subscribed"&&e.Active) && !doc.ArchivedEffects.Any(e=>e.Target=="BuiltinStation"),"built-in effect discovery is not persisted as an archive");
   effect.File="user-effect.ogg";doc.Effects.Remove(effect);doc.ArchivedEffects.Add(effect);FlushAssetOverrides();WriteDocument(doc);effectTargets.Clear();
   RecordEffectTarget("StationAmbient","CustomStation","station_custom_loop",null,true,"test");ExportEffectTargets();doc=Read();
   check(doc.Effects.Single(e=>e.Target=="CustomStation").File=="user-effect.ogg" && !doc.ArchivedEffects.Any(e=>e.Target=="CustomStation"),"stable effect identity restores archived user fields on resubscribe");
   string effectPath=Path.Combine(Mod.LocalSoundpacksPath,effect.SuggestedFile);Directory.CreateDirectory(Path.GetDirectoryName(effectPath));File.WriteAllText(effectPath,"test");Mod.Settings.SelectedStationAmbientSoundpack=Setting.AssetOverridesPackId;
   mapped.Clear();SoundpackMappingStore.AddEffectMappings(mapped);check(!mapped.ContainsKey(SoundpackCatalog.EffectKey("StationAmbient","CustomStation","station_custom_loop")),"building suggested paths remain reference-only in production mapping path");
    inventory.Clear();origins.Clear();RebuildAssetOwnerIdentityIndex();observed.Clear();effectTargets.Clear();SoundpackCatalog.ClearDiscoveredClips();
   var lifecycle=new VehicleSoundSystem(); int scans=0;
   lifecycle.BeginVehicleSession();lifecycle.RunInitialDiscovery(()=>{scans++;throw new Exception("prefabs not ready");},complete=>SaveVehicleInventory(complete));
   check(!lifecycle.discoveryComplete && lifecycle.discoveryPending,"failed startup is not marked complete");
   lifecycle.RunInitialDiscovery(()=>{scans++;return true;},complete=>SaveVehicleInventory(complete));lifecycle.RunInitialDiscovery(()=>{scans++;return true;},complete=>SaveVehicleInventory(complete));
   check(lifecycle.discoveryComplete && scans==2,"successful retry completes once and stops scanning");
     RegisterVehicleSlot("PriorActive",pdx,"Car",new[]{"Car/PassengerCar"},new[]{clip});SaveVehicleInventory(true);
   lifecycle.BeginVehicleSession();int priorActive=Read().Entries.Count;for(int i=0;i<10;i++) lifecycle.RunInitialDiscovery(()=>false,complete=>SaveVehicleInventory(complete));
   check(lifecycle.discoveryAttempts==3 && !lifecycle.discoveryPending,"startup retries are bounded without periodic scanning");
    check(GetAssetAudioInventoryStatus().Contains("incomplete after 3 attempts"),"asset editor reports exhausted discovery retries");
   check(Read().Entries.Count==priorActive && !Read().Entries.ContainsKey("LateTrain"),"incomplete scan retains prior active subscriptions without bulk archiving");
     RegisterVehicleSlot("LateVehicle",pdx,"Car",new[]{"Car/PassengerCar"},new[]{clip});SaveVehicleInventory(false);
    check(inventory.ContainsKey("LateVehicle") && !Read().Entries.ContainsKey("LateVehicle"),"late vehicle remains in memory without persisting an empty override");
   lifecycle.BeginVehicleSession();
   check(inventory.Count==0 && origins.Count==0 && observed.Count==0 && !lifecycle.discoveryComplete,"new save session clears stale discovery state");
     FlushAssetOverrides(); File.WriteAllText(IndexPath,"{\"Version\":1,\"Entries\":{\"ReferenceOnly\":{\"SourceKind\":\"Subscribed\",\"SubscriptionId\":\"reference-sub\",\"AssetId\":\"reference-asset\",\"PackagePath\":\"reference-package\",\"PrefabName\":\"ReferenceOnly\",\"Category\":\"Car\",\"Active\":true,\"Sounds\":{\"reference_loop\":\"user-reference.ogg\"}},\"UnknownOnly\":{\"SourceKind\":\"Unknown\",\"SubscriptionId\":\"\",\"PrefabName\":\"UnknownOnly\",\"Active\":true,\"Sounds\":{\"unknown_loop\":\"\"}}},\"Effects\":[{\"sourceKind\":\"Subscribed\",\"subscriptionId\":\"reference-sub\",\"assetId\":\"reference-asset\",\"packagePath\":\"reference-package\",\"category\":\"Building\",\"target\":\"ReferenceOnly\",\"audioKey\":\"reference_effect\",\"file\":\"user-effect.ogg\",\"active\":true}],\"ArchivedEntries\":{\"ArchivedOnly\":{\"SourceKind\":\"Subscribed\",\"SubscriptionId\":\"archived-sub\",\"PrefabName\":\"ArchivedOnly\",\"Active\":true}}}");
    check(GetAssetAudioOwners().Contains("ReferenceOnly") && !GetAssetAudioOwners().Contains("UnknownOnly")
        && !GetAssetAudioOwners().Contains("ArchivedOnly"),"asset picker includes active subscribed references but excludes unknown and archived entries");
    check(GetAssetAudioOwnerLabel("ReferenceOnly").Contains("saved reference")
        && GetAssetAudioSlots("ReferenceOnly").Contains("reference_loop")
          && GetAssetAudioCategories("ReferenceOnly").Contains("Car")
           && GetAssetAudioCategories("ReferenceOnly").Contains("Train"),"reference-only asset exposes identity, saved clip slots, and supported category choices");
     check(SaveAssetAudioRule("ReferenceOnly","Car","__CATEGORY_ONLY__","FollowCategory","")
        && JObject.Parse(File.ReadAllText(AssetAudioRulesPath))["rules"].Any(rule=>(string)rule["prefabName"]=="ReferenceOnly"),
        "personal asset rules can be saved using the confirmed subscribed identity from the reference file");
      check(!SaveAssetAudioRule("ReferenceOnly","UnknownCategory","__CATEGORY_ONLY__","FollowCategory",""),"unsupported categories cannot be selected by asset audio rules");
    check(EffectiveAudioCategory("ReferenceOnly","Car")=="Car","saved reference rule remains inert before live asset identity is registered");
    RegisterVehicleSlot("ReferenceOnly",new Origin{Kind="Subscribed",Subscription="reference-sub",Id="reference-asset"},
        "Car",new[]{"Car/Rolling"},new[]{"reference_loop"});
     check(EffectiveAudioCategory("ReferenceOnly","Car")=="Car","saved reference rule activates after matching live subscription identity is registered");
    inventory.Remove("ReferenceOnly");RemoveOrigin("ReferenceOnly");
    var changedReferences=JObject.Parse(File.ReadAllText(IndexPath));
    changedReferences["Effects"][0]["subscriptionId"]="conflicting-sub";
    File.WriteAllText(IndexPath,changedReferences.ToString());
    check(GetAssetAudioOwnerLabel("ReferenceOnly").Contains("identity conflict")
         && !SaveAssetAudioRule("ReferenceOnly","Car","__CATEGORY_ONLY__","FollowCategory",""),
        "conflicting reference identities remain visible but cannot receive rules");
   Mod.LocalSoundpacksPath=previousRoot;
  }
 }
}
