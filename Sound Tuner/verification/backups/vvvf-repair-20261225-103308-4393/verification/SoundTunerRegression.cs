using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Sound_Tuner;
using UnityEngine;
using UnityEngine.Networking;
class EffectTestSystem : SoundTunerSystem { public void Initialize()=>OnCreate(); public void Tick()=>OnUpdate(); public void Dispose()=>OnDestroy(); }
partial class SoundTunerRegression
{
 static void OtherOwnerPostfix() {}
 static int count;
 static void Check(bool pass,string label) { if(!pass) { Console.WriteLine("FAIL "+label); throw new Exception(label); } count++; Console.WriteLine("PASS "+label); }
 static void Complete(EffectTestSystem sys) { foreach(var r in UnityWebRequestMultimedia.Requests) if(!r.Disposed) r.Operation.isDone=true; sys.Tick(); }
 static void Select(Setting s,string category,string value) => typeof(Setting).GetProperty("Selected"+category+"Soundpack").SetValue(s,value);
 static void Main(string[] args)
 {
   string root=Path.Combine(Environment.CurrentDirectory,"vvvf-"+Guid.NewGuid().ToString("N").Substring(0,8));
   try { Run(root,args!=null&&args.Any(arg=>string.Equals(arg,"--vvvf-only",StringComparison.OrdinalIgnoreCase))); }
   catch (Exception e) { Console.WriteLine("ERROR "+e.GetType().FullName+" "+e.Message); Console.WriteLine(e.StackTrace); Environment.ExitCode=1; }
   finally { if(Directory.Exists(root)) Directory.Delete(root,true); }
  }
  private static void Run(string root,bool vvvfOnly)
  {
  Mod.ModInstallPath=root; Mod.LocalSoundpacksPath=Path.Combine(root,"Soundpacks"); Mod.SoundpacksPath=Mod.LocalSoundpacksPath; Mod.SoundsPath=Path.Combine(root,"Sounds"); Mod.SubscribedModsPath=Path.Combine(root,"pdx_mods");
  Directory.CreateDirectory(Mod.LocalSoundpacksPath); Directory.CreateDirectory(Mod.SubscribedModsPath);
  foreach(string pack in new[]{"A","B"})
  {
   string folder=Path.Combine(Mod.LocalSoundpacksPath,pack); Directory.CreateDirectory(folder);
   var entries=new System.Collections.Generic.List<string>();
      foreach(string cat in SoundpackCatalog.EffectCategories.Concat(new[]{"BulletTrain","Car","Flight","Tram","Subway","Train"}))
   {
    Directory.CreateDirectory(Path.Combine(folder,"custom",cat)); File.WriteAllText(Path.Combine(folder,"custom",cat,"custom.ogg"),"fixture");
        string key=cat=="Car"?"private_vehicles_car1_loop":cat=="Tram"?"public_transportation_tram_engine_loop":cat=="Subway"?"public_transportation_subway_car_loop":cat=="Train"||cat=="BulletTrain"?"public_transportation_train_engine_loop1":"original";
    entries.Add("{\"category\":\""+cat+"\",\"target\":\"Owner\",\"audioKey\":\""+key+"\",\"file\":\""+"custom/"+cat+"/custom.ogg\"}");
    if(!SoundpackCatalog.IsEffectCategory(cat)) entries[entries.Count-1]=entries[entries.Count-1].Replace("\"target\":\"Owner\",", "");
     if(cat=="TrainArrival")
     {
      entries.Add("{\"category\":\"TrainArrival\",\"target\":\"ExactStation\",\"event\":\"Approaching\",\"file\":\"custom/TrainArrival/custom.ogg\"}");
      entries.Add("{\"category\":\"TrainArrival\",\"scope\":\"TrainStations\",\"event\":\"Approaching\",\"file\":\"custom/TrainArrival/custom.ogg\"}");
     }
    if(cat=="Tram") entries.Add("{\"category\":\"Tram\",\"audioKey\":\"public_transportation_tram_car_loop\",\"file\":\"custom/Tram/custom.ogg\"}");
     if(cat=="Train")
     {
       entries.Add("{\"category\":\"Train\",\"audioKey\":\"public_transportation_train_engine_loop2\",\"slot\":\"EngineLoop2\",\"file\":\"custom/Train/custom.ogg\"}");
      entries.Add("{\"category\":\"Train\",\"audioKey\":\"public_transportation_train_car_loop\",\"slot\":\"Rolling\",\"file\":\"custom/Train/custom.ogg\"}");
     }
      if(cat=="BulletTrain")
      {
        entries.Add("{\"category\":\"BulletTrain\",\"audioKey\":\"public_transportation_train_engine_loop2\",\"slot\":\"EngineLoop2\",\"file\":\"custom/BulletTrain/custom.ogg\"}");
        entries.Add("{\"category\":\"BulletTrain\",\"audioKey\":\"public_transportation_train_car_loop\",\"slot\":\"Rolling\",\"file\":\"custom/BulletTrain/custom.ogg\"}");
      }
   }
   entries.Add("{\"category\":\"Subway\",\"audioKey\":\"public_transportation_subway_engine_loop\",\"file\":\"custom/Subway/custom.ogg\"}");
    File.WriteAllText(Path.Combine(folder,"manifest.json"),"{\"version\":1,\"name\":\""+pack+"\",\"mappings\":["+string.Join(",",entries)+"],\"assetRules\":[{\"sourceKind\":\"Subscribed\",\"subscriptionId\":\"fixture-bullet-subscription\",\"assetId\":\"fixture-bullet-asset\",\"prefabName\":\"FixtureBulletTrain\",\"audioCategory\":\"BulletTrain\"}]}");
  }
   var settings=new Setting(null); Mod.Settings=settings; var sys=new EffectTestSystem(); sys.Initialize(); settings.RefreshSoundpacks(); sys.Tick(); Complete(sys);
  foreach(string cat in SoundpackCatalog.EffectCategories)
  {
   Check(SoundpackCatalog.GetPacks(cat).Length==2,cat+" dropdown discovers both packs");
   var vanilla=new AudioClip{name="original"}; var source=new AudioSource{clip=vanilla,loop=true,isPlaying=true};
   SoundPlaybackHarmonyPatches.BindEffect(source,"Owner",cat,vanilla);
   Check(source.clip==vanilla,cat+" default");
   Select(settings,cat,"A"); sys.Tick(); Complete(sys); var first=source.clip;
   Check(first!=vanilla,cat+" A applies to active loop");
   var other=new AudioSource{clip=vanilla,loop=true,isPlaying=true}; SoundPlaybackHarmonyPatches.BindEffect(other,"OtherOwner",cat,vanilla);
   Check(other.clip==vanilla,cat+" shared clip does not leak to other owner");
   Select(settings,cat,"B"); sys.Tick(); Complete(sys); Check(source.clip!=first && source.clip!=vanilla,cat+" B replaces active loop");
   Select(settings,cat,Setting.DefaultPackId); sys.Tick(); Complete(sys); Check(source.clip==vanilla,cat+" restores original");
   Select(settings,cat,"A"); sys.Tick(); Select(settings,cat,"B"); sys.Tick(); Complete(sys);
   Check(SoundTunerSystem.TryResolveCustomClip(SoundpackCatalog.EffectKey(cat,"Owner","original"),out var latest) && source.clip==latest,cat+" rapid selection commits latest");
   Select(settings,cat,"A"); sys.Tick(); foreach(var r in UnityWebRequestMultimedia.Requests) if(!r.Disposed) r.result=UnityWebRequest.Result.ConnectionError; Complete(sys);
   Check(source.clip==vanilla,cat+" decode failure restores original");
   Select(settings,cat,"B"); sys.Tick(); Complete(sys);
   var shot=new AudioSource{clip=vanilla,loop=false}; SoundPlaybackHarmonyPatches.BindEffect(shot,"Owner",cat,vanilla); var shotClip=shot.clip; shot.Play();
   Select(settings,cat,"A"); sys.Tick(); Complete(sys); Check(shot.clip==shotClip,cat+" one-shot finishes current snapshot");
   var next=new AudioSource{clip=vanilla,loop=false}; SoundPlaybackHarmonyPatches.BindEffect(next,"Owner",cat,vanilla); Check(next.clip!=shotClip && next.clip!=vanilla,cat+" next one-shot uses new pack");
   File.Delete(Path.Combine(Mod.LocalSoundpacksPath,"A","custom",cat,"custom.ogg")); settings.RefreshSoundpacks(); sys.Tick(); Complete(sys);
   Check(source.clip==vanilla && settings.EffectPack(cat)==Setting.DefaultPackId,cat+" removed OGG refresh restores default");
  }
    foreach(string cat in new[]{"Car","Tram","Subway","Train"})
  {
    string[] keys=cat=="Train"?SoundpackCatalog.GetSupportedAudioKeys(cat):new[]{SoundpackCatalog.GetSupportedAudioKeys(cat)[0]};
    foreach(string key in keys)
    {
     var vanilla=new AudioClip{name=key};var source=new AudioSource{clip=vanilla,loop=true,isPlaying=true,volume=0.4f,pitch=0.83f};
     string mappingKey=key,trainOwner=null;
     if(cat=="Train")
     {
      trainOwner="FixtureTrainRegression"+Array.IndexOf(keys,key);
      var origin=Activator.CreateInstance(typeof(VehicleSoundSystem).GetNestedType("Origin",BindingFlags.NonPublic));
      origin.GetType().GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(origin,"Subscribed");
      origin.GetType().GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(origin,"fixture-train-regression-subscription");
      Call(null,typeof(VehicleSoundSystem),"RegisterVehicleSlot",trainOwner,origin,"Train",Array.Empty<string>(),new[]{key});
      mappingKey=VehicleSoundSystem.Key(trainOwner,key);
     }
     Select(settings,cat,"A");sys.Tick();Complete(sys);
     if(cat=="Train") SoundPlaybackHarmonyPatches.BindVehicle(source,trainOwner,"Train",vanilla);
     else SoundPlaybackHarmonyPatches.ApplyToSource(source);
     bool loadedMapping=SoundTunerSystem.TryResolveCustomClip(mappingKey,out var loadedClip);
     Check(loadedMapping&&source.clip==loadedClip&&source.isPlaying&&source.loop
       &&Math.Abs(source.volume-0.4f)<0.0001f&&Math.Abs(source.pitch-0.83f)<0.0001f,
       cat+" "+key+" custom mapping applies without changing playback state");
     Select(settings,cat,Setting.DefaultPackId);sys.Tick();Complete(sys);
     Check(source.clip==vanilla&&source.isPlaying&&source.loop,
       cat+" "+key+" default restores the original clip without stopping playback");
    }
  }
  Check(!SoundpackCatalog.TryEffectKey("Siren","*","clip",null,out _),"wildcard owners rejected");
  Check(!SoundpackCatalog.TryEffectKey("TrainArrival","Owner","clip","Arrived",out _),"ambiguous clip and event rejected");
  Check(SoundpackCatalog.TryEffectKey("TrainArrival","Owner",null,"Arrived",out _),"arrival event accepted");
  Check(!SoundTunerSystem.IsArrivalEdge(false,false,true,true),"save load while boarding is silent");
  Check(SoundTunerSystem.IsArrivalEdge(true,false,true,true),"boarding edge plays once");
  Check(!SoundTunerSystem.IsArrivalEdge(true,true,true,true),"boarding repeated frames silent");
  Check(!SoundTunerSystem.IsArrivalEdge(true,false,false,true),"departure is silent");
  Check(!SoundTunerSystem.IsArrivalEdge(true,false,true,false),"route or stop change does not replay old visit");
  var harmony=new HarmonyLib.Harmony("SoundTuner.Effects.Regression");
  var hook=SoundVolumeHarmonyPatches.CreateContextTranspiler(typeof(HarmonyLib.Harmony).Assembly);
  try { harmony.Patch(typeof(Game.Audio.AudioManager).GetMethod("OnUpdate"),transpiler:new HarmonyLib.HarmonyMethod(hook)); } catch(Exception ex) { for(var e=ex;e!=null;e=e.InnerException) Console.WriteLine(e.GetType().FullName+" "+e.Message); Environment.Exit(1); }
  var audio=new Game.Audio.AudioManager(); audio.OnUpdate();
  Check(audio.Observed==84,"real Harmony transpiler passes owner context for both playback branches");
  var context=typeof(SoundVolumeHarmonyPatches).GetField("s_contexts",BindingFlags.Static|BindingFlags.NonPublic);
  Check(((System.Collections.IList)context.GetValue(null)).Count==0,"transpiler clears owner context after configuration");
  Check(!HarmonyLib.Harmony.GetPatchInfo(typeof(Game.Audio.AudioManager).GetMethod("OnUpdate")).Transpilers.Any(p=>p.PatchMethod.ContainsGenericParameters||p.PatchMethod.IsGenericMethod),"registered transpiler metadata is nongeneric");
  var otherHarmony=new HarmonyLib.Harmony("SoundTuner.OtherOwner.Regression");
   var otherPatch=typeof(SoundTunerRegression).GetMethod("OtherOwnerPostfix",BindingFlags.Static|BindingFlags.NonPublic);
  otherHarmony.Patch(typeof(Game.Audio.AudioManager).GetMethod("OnUpdate"),postfix:new HarmonyLib.HarmonyMethod(otherPatch));
  otherHarmony.UnpatchAll("SoundTuner.OtherOwner.Regression");
  Check(HarmonyLib.Harmony.GetPatchInfo(typeof(Game.Audio.AudioManager).GetMethod("OnUpdate")).Transpilers.Count==1,"other owner unpatch reconstructs and preserves our nongeneric transpiler");
  harmony.UnpatchAll("SoundTuner.Effects.Regression");
  Check(!settings.GetCarSoundpackItems().Any(i=>i.value==Setting.AssetOverridesPackId) && !settings.GetTrainArrivalPackItems().Any(i=>i.value==Setting.AssetOverridesPackId),"reference inventory hidden from vehicle and effect dropdowns");
  settings.SelectedTrainArrivalSoundpack=Setting.AssetOverridesPackId; settings.SubwayElectricPack=Setting.AssetOverridesPackId; settings.RefreshSoundpacks();
  Check(settings.SelectedTrainArrivalSoundpack==Setting.DefaultPackId && settings.SubwayElectricPack==Setting.DefaultPackId,"legacy reference selections return to Default");
  string checkFolder=Path.Combine(Mod.LocalSoundpacksPath,"SchemaChecks"); Directory.CreateDirectory(checkFolder);
  Directory.CreateDirectory(Path.Combine(checkFolder,"jingles"));
  File.WriteAllText(Path.Combine(checkFolder,"jingles","custom-name.ogg"),"fixture");
  string checkManifest=Path.Combine(checkFolder,"manifest.json");
  string validRow="{\"category\":\"TrainArrival\",\"target\":\"FixtureStation\",\"event\":\"Arrived\",\"file\":\"jingles/custom-name.ogg\"}";
  File.WriteAllText(checkManifest,"{\"version\":2,\"name\":\"SchemaChecks\",\"mappings\":["+validRow+"]}");
  settings.RefreshSoundpacks();
  Check(SoundpackCatalog.TryGetPack("TrainArrival","SchemaChecks",out var schemaPack) && schemaPack.Mappings.Count==1,"version 2 preserves explicit arrival mapping and arbitrary relative filename");
  settings.SelectedTrainArrivalSoundpack="SchemaChecks"; sys.Tick(); Complete(sys);
  Check(SoundTunerSystem.TryResolveCustomClip(SoundpackCatalog.EffectKey("TrainArrival","FixtureStation","Arrived",true),out _),"manifest arrival event reaches actual asynchronous loader");
  foreach(string invalid in new[]{"../outside.ogg","/absolute.ogg","jingles/../custom-name.ogg","jingles/custom-name.wav"})
  {
   File.WriteAllText(checkManifest,"{\"version\":1,\"mappings\":["+validRow.Replace("jingles/custom-name.ogg",invalid)+"]}");
   settings.RefreshSoundpacks();
   Check(!SoundpackCatalog.TryGetPack("TrainArrival","SchemaChecks",out _),"unsafe or non-OGG path excluded: "+invalid);
  }
  File.WriteAllText(checkManifest,"{\"version\":1,\"mappings\":["+validRow.Replace("{","{\"enabled\":false,")+"]}");
  settings.RefreshSoundpacks(); sys.Tick(); Complete(sys);
  Check(!SoundpackCatalog.TryGetPack("TrainArrival","SchemaChecks",out _) && !SoundTunerSystem.TryResolveCustomClip(SoundpackCatalog.EffectKey("TrainArrival","FixtureStation","Arrived",true),out _),"disabled template neither advertises support nor leaves an event mapping");
  File.WriteAllText(checkManifest,"{\"version\":1,\"mappings\":["+validRow.Replace("Arrived","UnknownEvent")+"]}");
  settings.RefreshSoundpacks(); Check(!SoundpackCatalog.TryGetPack("TrainArrival","SchemaChecks",out _),"unknown event rejected");


  var oldPitchSettings=new Setting(null);
  oldPitchSettings.PitchSettingsVersion=1;
  oldPitchSettings.TrainPitchMin=-2f; oldPitchSettings.TrainPitchMax=4f;
  oldPitchSettings.CarPitchMin=2f; oldPitchSettings.CarPitchMax=0f;
  oldPitchSettings.MigratePitchSettings();
  Check(oldPitchSettings.PitchSettingsVersion==2 && oldPitchSettings.TrainPitch==1f && oldPitchSettings.CarPitch==1f,
    "legacy pitch ranges migrate to their midpoint");
  oldPitchSettings.TrainPitch=2f; oldPitchSettings.MigratePitchSettings();
  Check(oldPitchSettings.TrainPitch==2f,"pitch migration does not overwrite new settings");
  settings.EnableCar=true; settings.CarVolume=50f; settings.CarPitch=1f;
  var gainSource=new AudioSource{clip=new AudioClip{name=SoundpackCatalog.GetSupportedAudioKeys("Car")[0]},loop=true,volume=0.6f,pitch=1.2f};
  SoundPlaybackHarmonyPatches.ApplyToSource(gainSource);
  int randomCalls=UnityEngine.Random.Calls;
  var samePitchSource=new AudioSource{clip=new AudioClip{name=gainSource.clip.name},loop=true,volume=0.6f,pitch=1.2f};
  SoundPlaybackHarmonyPatches.ApplyToSource(samePitchSource);
  Check(Math.Abs(samePitchSource.pitch-gainSource.pitch)<0.0001f && UnityEngine.Random.Calls==randomCalls,
    "equal baselines receive the same pitch without random sampling");
  SoundPlaybackHarmonyPatches.ForgetSource(samePitchSource);
  float expectedPitch=gainSource.pitch;
  for(int i=0;i<100;i++) { SoundPlaybackHarmonyPatches.BeforeSourceUpdate(gainSource); gainSource.volume=0.6f; gainSource.pitch=1.2f; SoundPlaybackHarmonyPatches.RefreshBoundSource(gainSource); }
  Check(Math.Abs(gainSource.volume-0.3f)<0.0001f && Math.Abs(gainSource.pitch-expectedPitch)<0.0001f,"reused refresh buffers preserve non-compounding volume and pitch");
  SoundPlaybackHarmonyPatches.BeforeSourceUpdate(gainSource); gainSource.volume=0.4f;
  SoundPlaybackHarmonyPatches.RefreshBoundSource(gainSource);
  Check(Math.Abs(gainSource.volume-0.2f)<0.0001f,"new game volume baseline survives refresh");
   gainSource.clip=new AudioClip{name=SoundpackCatalog.GetSupportedAudioKeys("Subway")[0]};
  SoundPlaybackHarmonyPatches.OnSourceConfigured(gainSource); SoundPlaybackHarmonyPatches.RefreshBoundSource(gainSource);
  Check(SoundPlaybackHarmonyPatches.OriginalLoopKey(gainSource)==gainSource.clip.name,"pooled source reclassification survives snapshot reuse");
  UnityEngine.Object.Destroy(gainSource); SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
  var tracker=(System.Collections.IDictionary)typeof(SoundPlaybackHarmonyPatches).GetField("s_states",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
  Check(!tracker.Contains(gainSource.GetInstanceID()),"destroyed source removed with reused cleanup buffer");
  File.WriteAllText(checkManifest,"{\"version\":1,\"name\":\"SchemaChecks\",\"mappings\":[{\"category\":\"TrainArrival\",\"scope\":\"TrainStations\",\"event\":\"Approaching\",\"file\":\"jingles/custom-name.ogg\"}]}");
  settings.RefreshSoundpacks(); settings.SelectedTrainArrivalSoundpack="SchemaChecks"; sys.Tick(); Complete(sys);
  Check(SoundTunerSystem.TryResolveCustomClip(SoundpackCatalog.CommonArrivalKey("Approaching"),out _),"common approach manifest loads without original clip or asset target");

  File.WriteAllText(Path.Combine(checkFolder,"jingles-train-approach.ogg"),"root fixture");
  File.WriteAllText(checkManifest,"{\"version\":1,\"name\":\"SchemaChecks\",\"mappings\":[{\"category\":\"TrainArrival\",\"scope\":\"TrainStations\",\"event\":\"Approaching\",\"file\":\"jingles-train-approach.ogg\"}]}");
  settings.RefreshSoundpacks(); settings.SelectedTrainArrivalSoundpack="SchemaChecks"; sys.Tick(); Complete(sys);
  Check(SoundTunerSystem.TryResolveCustomClip(SoundpackCatalog.CommonArrivalKey("Approaching"),out var rootJingle),"bare event filename loads from pack root without AssetOverrides");
  var resolution=typeof(SoundTunerSystem).GetMethod("ResolveEventClip",BindingFlags.NonPublic|BindingFlags.Static);
  object[] resolutionArgs={"FixtureStation","Approaching",null};
  Check((bool)resolution.Invoke(null,resolutionArgs) && (AudioClip)resolutionArgs[2]==rootJingle,"real event resolver uses common clip for unmapped station");
  var eventMappings=(System.Collections.Generic.Dictionary<string,string>)typeof(SoundTunerSystem).GetField("m_loadingMappings",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(sys);
  string blockedKey=SoundpackCatalog.EffectKey("TrainArrival","FixtureStation","Approaching",true);
  eventMappings[blockedKey]="";
  Check(!(bool)resolution.Invoke(null,resolutionArgs),"failed individual event mapping blocks a valid common jingle");
  eventMappings.Remove(blockedKey);
  var visit=new SoundTunerSystem.ApproachVisit();
  Check(!SoundTunerSystem.AdvanceApproach(ref visit,false,false,false,true,true,false,true),"first observation while arriving is silent");
  visit=new SoundTunerSystem.ApproachVisit();
  Check(!SoundTunerSystem.AdvanceApproach(ref visit,true,true,false,true,false,false,true),"next stop alone cannot announce");
  Check(SoundTunerSystem.AdvanceApproach(ref visit,true,true,true,true,true,false,true),"game Arriving edge opens bounded resolution");
  Check(SoundTunerSystem.AdvanceApproach(ref visit,true,true,false,true,true,false,true),"unresolved arrival retries current visit");
  SoundTunerSystem.CompleteApproach(ref visit);
  Check(!SoundTunerSystem.AdvanceApproach(ref visit,true,true,true,true,true,false,true),"same visit cannot replay even if arriving toggles");
  visit=new SoundTunerSystem.ApproachVisit();
  SoundTunerSystem.AdvanceApproach(ref visit,true,true,true,true,true,false,true);
  Check(!SoundTunerSystem.AdvanceApproach(ref visit,true,true,false,true,true,true,true),"Boarding cancels unresolved approach");
  visit=new SoundTunerSystem.ApproachVisit();
  Check(!SoundTunerSystem.AdvanceApproach(ref visit,true,false,true,true,true,false,true),"route replacement is silent");
  visit=new SoundTunerSystem.ApproachVisit();
  Check(!SoundTunerSystem.AdvanceApproach(ref visit,true,true,true,true,true,false,false),"reload cancels approach");
  visit=new SoundTunerSystem.ApproachVisit(); int attempts=0;
  for(int i=0;i<20;i++) if(SoundTunerSystem.AdvanceApproach(ref visit,true,true,i==0,true,true,false,true)) attempts++;
  Check(attempts==8,"resolution retries bounded to eight attempts");
  Check(!SoundpackCatalog.TryScopedEventKey("Building","TrainStations",null,null,"Approaching",out _),"scope cannot globalize building clips");
  Check(!SoundpackCatalog.TryScopedEventKey("TrainArrival","TrainStations","Owner",null,"Approaching",out _),"ambiguous scope and target rejected");
  Check(SoundpackCatalog.TryEffectKey("TrainArrival","Station",null,"Arrived",out _),"legacy Arrived remains an independent supported event");
  Check(!SoundTunerSystem.ShouldScanArrivals(true,true,true),"default arrival selection skips ECS scan");
  Check(!SoundTunerSystem.ShouldScanArrivals(true,false,false),"native-only or unavailable event mapping skips ECS scan");
  Check(!SoundTunerSystem.ShouldScanArrivals(false,false,true),"unloaded session skips arrival scan");
  Check(SoundTunerSystem.ShouldScanArrivals(true,false,true),"loaded event mapping enables arrival scan");
  Check(!SoundTunerSystem.IsArrivalEdge(false,false,true,true),"reactivation baseline does not replay boarded train");
  if(vvvfOnly)
  {
#if RUNTIME
   RuntimeChecks(sys,settings,root);
#endif
   sys.Dispose(); Console.WriteLine(count+" checks passed (VVVF-targeted Unity/game boundaries simulated)."); return;
  }
  try { VehicleSoundSystem.RunSubscriptionChecks(Check); }
  catch(Exception error) { Console.WriteLine("Subscription regression failed: "+error.GetType().FullName+" | "+error.Message+" | "+error.StackTrace); Environment.ExitCode=1; return; }
  VehicleSoundSystem.ShouldFlushInventory(false,0f);
  int flushes=0;
  for(int frame=0;frame<20;frame++) if(VehicleSoundSystem.ShouldFlushInventory(true,frame/60f)) flushes++;
  Check(flushes==1,"20 consecutive discovery frames coalesce to one flush before final pending batch");
  Check(VehicleSoundSystem.ShouldFlushInventory(true,0.6f),"pending tail flushes within bounded delay");
  Check(!VehicleSoundSystem.ShouldFlushInventory(false,1f),"idle inventory never triggers file work");
  Console.WriteLine("BATCH 20 discovery frames: before=20 flush opportunities; after=2 including pending tail (rule test, not disk instrumentation)");
#if RUNTIME
  RuntimeChecks(sys,settings,root);
#endif
   MeasureTrackedVehiclePlayback();
  try { RefreshRegression.Run(); } catch(Exception error) { Console.WriteLine("REFRESH ERROR "+error.GetType().FullName+" | "+error.Message+" | "+error.StackTrace); throw new Exception("Refresh regression failed at runtime: "+error.GetType().FullName+" | "+error.Message); }
  sys.Dispose(); Console.WriteLine(count+" checks passed (Unity/game boundaries simulated).");
  }
  private static void MeasureTrackedVehiclePlayback()
  {
    string owner="FixtureSubwayVehicle",clipKey="public_transportation_subway_engine_loop";
   foreach(int sourceCount in new[]{1,100,500,1000})
   {
    SoundPlaybackHarmonyPatches.RestoreAllOriginalClips();
    var original=new AudioClip{name=clipKey};
    var sources=new System.Collections.Generic.List<AudioSource>(sourceCount);
    for(int i=0;i<sourceCount;i++)
    {
     var source=new AudioSource{clip=original,loop=true,isPlaying=(i&1)==0,volume=0.4f};
      sources.Add(source);SoundPlaybackHarmonyPatches.BindVehicle(source,owner,"Subway",original);
    }
    for(int frame=0;frame<50;frame++) { foreach(var source in sources) { SoundPlaybackHarmonyPatches.BeforeSourceUpdate(source); source.volume=0.4f; SoundPlaybackHarmonyPatches.RefreshBoundSource(source); } }
    GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
    long allocatedBefore=GC.GetAllocatedBytesForCurrentThread();
    var timer=System.Diagnostics.Stopwatch.StartNew();
    const int frames=200;
    for(int frame=0;frame<frames;frame++) { foreach(var source in sources) { SoundPlaybackHarmonyPatches.BeforeSourceUpdate(source); source.volume=0.4f; SoundPlaybackHarmonyPatches.RefreshBoundSource(source); } }
    timer.Stop();
    long allocated=GC.GetAllocatedBytesForCurrentThread()-allocatedBefore;
    Console.WriteLine("BENCH per-source boundary trace=off sources="+sourceCount+" frames="+frames+
     " mixedIdlePlaying=1:1 elapsed_ms="+timer.Elapsed.TotalMilliseconds.ToString("F3")+
     " bytes="+allocated+" bytes_per_frame="+(allocated/(double)frames).ToString("F2"));
    for(int frame=0;frame<50;frame++) { foreach(var source in sources) { SoundPlaybackHarmonyPatches.BeforeSourceUpdate(source); source.volume=0.4f; } SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false); }
    GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
    allocatedBefore=GC.GetAllocatedBytesForCurrentThread(); timer=System.Diagnostics.Stopwatch.StartNew();
    for(int frame=0;frame<frames;frame++) { foreach(var source in sources) { SoundPlaybackHarmonyPatches.BeforeSourceUpdate(source); source.volume=0.4f; } SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false); }
    timer.Stop(); allocated=GC.GetAllocatedBytesForCurrentThread()-allocatedBefore;
    Console.WriteLine("BENCH removed whole-set frame refresh trace=off sources="+sourceCount+" frames="+frames+
     " elapsed_ms="+timer.Elapsed.TotalMilliseconds.ToString("F3")+" bytes="+allocated+" bytes_per_frame="+(allocated/(double)frames).ToString("F2"));
    foreach(var source in sources) UnityEngine.Object.Destroy(source);
    SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
  }
 }
}


