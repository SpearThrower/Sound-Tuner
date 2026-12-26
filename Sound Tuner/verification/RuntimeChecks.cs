using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Diagnostics;
using Sound_Tuner;
using UnityEngine;
using UnityEngine.Networking;
using Unity.Entities;
using Game.Prefabs;
using Game.Routes;
using Game.Vehicles;
partial class SoundTunerRegression {
 static object MotorFilter(AudioSource source) => ((System.Collections.IDictionary)typeof(VvvfAudioSynth).GetField("s_filters",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null))[source.GetInstanceID()];
 static float TestPitch(VvvfPattern pattern,float speed,float acceleration) => VvvfAudioSynth.EvaluateTargetPitchRatio(pattern,speed,acceleration < -0.12f ? 1f : 0f);
 static object Call(object instance,Type t,string name,params object[] args)=>t.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static|BindingFlags.Instance).Invoke(instance,args);
 static void CheckPackVvvfProfiles(Setting settings, AudioSource motor, string engineKey)
 {
   string Profile(string value) => "{\"version\":1,\"patterns\":["
     +"{\"id\":\"bad\",\"displayName\":\"Invalid\",\"pitchBands\":[]},"
     +"{\"id\":\"fixture-vvvf\",\"displayName\":\"Metro\",\"pitchBands\":[{\"startKmh\":0,\"startMultiplier\":"+value+"}],"
     +"\"decelerationPitchBands\":[{\"startKmh\":0,\"startMultiplier\":0.65}]}]}";
   string AddProfile(string folder, string file, string value)
   {
     Directory.CreateDirectory(folder);
     File.WriteAllText(Path.Combine(folder,"manifest.json"),"{\"version\":1,\"name\":\"Test Metro\"}");
     string path=Path.Combine(folder,file);
     File.WriteAllText(path,Profile(value));
     return path;
   }
   string local=Path.Combine(Mod.LocalSoundpacksPath,"A","VVVFPattern.json");
   string shared=Path.Combine(Mod.LocalSoundpacksPath,"VVVFPatterns.json");
   string original=File.ReadAllText(shared);
   string pdx=Path.Combine(Mod.SubscribedModsPath,"873512_2");
   string pdxNext=Path.Combine(Mod.SubscribedModsPath,"873512_3");
   string broken=Path.Combine(Mod.LocalSoundpacksPath,"B","VVVFPatterns.json");
   string global=settings.DefaultVvvfPatternId;
   float originalPitch=settings.TrainPitch;
   const string localId="pack/A/fixture-vvvf", directId="pack/pdx-root:873512/fixture-vvvf";
   const string nestedId="pack/subscribed:873512:Nested/fixture-vvvf";
   int before=settings.GetVvvfPatternListVersion();
   File.WriteAllText(local,Profile("0.83"));
   File.WriteAllText(broken,"{");
   AddProfile(pdx,"VVVFPatterns.json","0.91");
   AddProfile(Path.Combine(pdx,"Soundpacks","Nested"),"VVVFPattern.json","1.14");
   try
   {
     settings.TrainPitch=0;
     settings.RefreshSoundpacks();
     var ids=settings.GetVvvfPatternItems().Select(item=>item.value).ToArray();
     Check(settings.GetVvvfPatternListVersion()!=before
       && new[]{"fixture-vvvf",localId,directId,nestedId}.All(id=>ids.Contains(id))
       && settings.GetCategoryVvvfPatternItems().Any(i=>i.value==directId)
       && settings.GetAssetVvvfPatternItems().Any(i=>i.value==nestedId),
       "pack VVVF profiles appear independently in all selectors alongside the same global ID");
     Check(VvvfPatternCatalog.GetName(localId).Contains("[A]")
       && VvvfPatternCatalog.GetName(nestedId)!=VvvfPatternCatalog.GetName(directId)
       && !ids.Any(id=>id.EndsWith("/bad")) && SoundpackCatalog.TryGetPack("Train","B",out _)
       && !SoundpackCatalog.TryGetPack("Train","pdx-root:873512_2",out _),
       "pack VVVF labels disambiguate identical names, malformed profiles preserve audio, pattern-only packs add no OGG choices");
     Check(Math.Abs(TestPitch(VvvfPatternCatalog.Get(nestedId),45f,-1f)-0.65f)<0.0001f
       && Math.Abs(TestPitch(VvvfPatternCatalog.Get(nestedId),45f,1f)-1.14f)<0.0001f,
       "pack VVVF acceleration and braking curves reach the existing pitch evaluator");
     settings.DefaultVvvfPatternId=directId;
     Check(Math.Abs(motor.pitch-0.91f)<0.001f,"pack VVVF default applies to a playing motor");
     settings.TrainVvvfPattern=localId;
     Check(Math.Abs(motor.pitch-0.83f)<0.001f,"pack VVVF category selection overrides the default");
     File.WriteAllText(local,Profile("1.23"));
     settings.RefreshSoundpacks();
     Check(Math.Abs(motor.pitch-1.23f)<0.001f && VvvfAudioSynth.TryGetPitchRatio(motor,"FixtureVVVFTrain",engineKey,out float ratio)
       && Math.Abs(ratio-1.23f)<0.001f,"pack VVVF refresh updates the active source at its cached speed");
     Check(VehicleSoundSystem.SaveAssetVvvfPattern("FixtureVVVFTrain",nestedId),"pack VVVF asset choice is saved");
     Directory.Move(pdx,pdxNext);
     settings.RefreshSoundpacks();
     Check(VehicleSoundSystem.GetAssetVvvfOverrideId("FixtureVVVFTrain")==nestedId
       && Math.Abs(motor.pitch-1.14f)<0.001f && VvvfPatternCatalog.GetIds().Contains(directId),
       "pack VVVF asset selection and PDX root ID survive a subscription version change");
     VehicleSoundSystem.SaveAssetVvvfPattern("FixtureVVVFTrain",Setting.FollowDefaultVvvfPattern);
     File.Delete(local);
     settings.RefreshSoundpacks();
     Check(!VvvfPatternCatalog.GetIds().Contains(localId) && settings.TrainVvvfPattern==localId
       && VvvfPatternCatalog.Get(localId).Id=="hyundai-rotem-igbt",
       "pack VVVF removal falls back without forgetting the saved selection");
     File.WriteAllText(local,Profile("0.75"));
     settings.RefreshSoundpacks();
     Check(Math.Abs(motor.pitch-0.75f)<0.001f && File.ReadAllText(local)==Profile("0.75")
       && File.ReadAllText(shared)==original && File.ReadAllText(broken)=="{",
       "pack VVVF re-add restores playback without writing pack data to the root or changing packs");
   }
   finally
   {
     settings.TrainVvvfPattern=Setting.FollowDefaultVvvfPattern;
     settings.DefaultVvvfPatternId=global;
     settings.TrainPitch=originalPitch;
     File.Delete(local); File.Delete(broken);
     if(Directory.Exists(pdxNext)) Directory.Delete(pdxNext,true);
     if(Directory.Exists(pdx)) Directory.Delete(pdx,true);
     settings.RefreshSoundpacks();
   }
 }
 static void CheckRailSceneSnapshot() {
   var system=new EffectTestSystem();
   var em=system.EntityManager;
   var prefabs=system.World.GetExistingSystemManaged<PrefabSystem>();
   Entity prefab=em.New(), vehicle=em.New(), effect=em.New();
   prefabs.Prefabs[prefab]=new PrefabBase{name="SubwayEngine01"};
   prefabs.Prefabs[effect]=new PrefabBase{components=new List<object>{new Game.Prefabs.Effects.SFX {
     m_Loop=true, m_AudioClip=new AudioClip{name="public_transportation_subway_engine_loop"} }}};
   em.Set(prefab,new TrainData{m_TrackType=Game.Net.TrackTypes.Subway,m_EnergyType=EnergyTypes.Electricity});
   em.Set(prefab,new List<Effect>{new Effect{m_Effect=effect}});
   em.Set(vehicle,new List<AudioSourceData>{new AudioSourceData{m_SFXEntity=effect}});
   em.Set(vehicle,new Train()); em.Set(vehicle,new PrefabRef{m_Prefab=prefab});
   em.Set(vehicle,new Game.Objects.Transform{m_Position=new Unity.Mathematics.float3(1,2,3)});
   em.Set(vehicle,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(0,0,10)});
   var query=new EntityQuery(em,new[]{ComponentType.ReadOnly<Train>(),ComponentType.ReadOnly<PrefabRef>(),ComponentType.ReadOnly<Game.Objects.Transform>()});
   typeof(SoundTunerSystem).GetField("m_railSceneQuery",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(system,query);
   bool previousDiagnostics=Mod.Settings.EnableVvvfDiagnostics;
   Mod.Settings.EnableVvvfDiagnostics=false;
   int before=Mod.log.Messages.Count;
   Call(system,typeof(SoundTunerSystem),"LogRailSceneSnapshot","SubwayEngine01");
   Check(Mod.log.Messages.Count==before,"rail snapshot is silent with diagnostics disabled");
   Mod.Settings.EnableVvvfDiagnostics=true;
   Call(system,typeof(SoundTunerSystem),"LogRailSceneSnapshot","SubwayEngine01");
   var lines=Mod.log.Messages.Skip(before).ToArray();
   Check(lines.Any(l=>l.Contains("owner=SubwayEngine01 liveEntities=1") && l.Contains("speedKmh=36.0")),"rail snapshot distinguishes live vehicles and speed");
   Check(lines.Any(l=>l.Contains("[Rail prefab effect]") && l.Contains("public_transportation_subway_engine_loop")),"rail snapshot reports actual prefab clip");
   Check(lines.Any(l=>l.Contains("[Rail direct source]") && l.Contains("public_transportation_subway_engine_loop")),"rail snapshot resolves direct audio buffer clips");
   before=Mod.log.Messages.Count;
   Call(system,typeof(SoundTunerSystem),"LogRailSceneSnapshot","NoSuchPrefab");
   Check(Mod.log.Messages.Skip(before).Any(l=>l.Contains("matched=0")),"rail snapshot reports unmatched filter");
   prefabs.Prefabs[prefab].name="AdditionalElectricPrefab";
   Call(system,typeof(SoundTunerSystem),"LogRailSceneSnapshot",string.Empty);
   Check(Mod.log.Messages.Skip(before).Any(l=>l.Contains("owner=AdditionalElectricPrefab liveEntities=1") && l.Contains("nativeMotors=0")),
      "rail diagnostics include motors outside the original hardcoded sample and distinguish missing emitters");
   Mod.Settings.EnableVvvfDiagnostics=previousDiagnostics;
 }
 // Use the production owner resolver and installed Harmony hooks. Only game services and Unity objects are simulated.
 static void CheckNativeRailPlayback(Setting settings, EffectTestSystem sys) {
   var manager=new Game.Audio.AudioManager();
   var em=manager.EntityManager;
   var world=manager.World;
   var prefabs=world.GetExistingSystemManaged<PrefabSystem>();
   var vehicles=world.GetExistingSystemManaged<VehicleSoundSystem>();
   vehicles.World=world;
   Call(vehicles,typeof(VehicleSoundSystem),"OnCreate");
   var source=new GameObject("Stock rail emitter").AddComponent<AudioSource>();
   var data=new VehicleAudioEffectData{MaxSpeed=60f};
   var previousBeta=settings.EnableVvvfBeta;
   var previousPattern=settings.DefaultVvvfPatternId;
   settings.DefaultVvvfPatternId="fixture-vvvf";
   VvvfAudioSynth.SetSimulationSpeed(1f);
   foreach(var sample in new[]{
     ("SubwayEngine01",Game.Net.TrackTypes.Subway,"public_transportation_subway_engine_loop"),
     ("EU_TrainPassengerEngine01",Game.Net.TrackTypes.Train,"public_transportation_train_engine_loop1"),
     ("NA_TrainPassengerEngine01",Game.Net.TrackTypes.Train,"public_transportation_train_engine_loop1"),
     ("TramEngine01",Game.Net.TrackTypes.Tram,"public_transportation_tram_engine_loop")
   }) {
     var prefab=em.New(); var vehicle=em.New(); var effect=em.New();
     var sfx=new Game.Prefabs.Effects.SFX{m_Loop=true,m_AudioClip=new AudioClip{name=sample.Item3},TestVehicleSFX=new Game.Prefabs.Effects.VehicleSFX()};
     prefabs.Prefabs[prefab]=new PrefabBase{name=sample.Item1,isBuiltin=true};
     prefabs.Prefabs[effect]=new PrefabBase{components=new List<object>{sfx}};
     em.Set(prefab,new TrainData{m_TrackType=sample.Item2,m_EnergyType=EnergyTypes.Electricity});
     em.Set(prefab,new List<Effect>{new Effect{m_Effect=effect}});
     em.Set(vehicle,new Train()); em.Set(vehicle,new PrefabRef{m_Prefab=prefab});
     var info=new Game.Effects.SourceInfo{m_Entity=vehicle,m_EffectIndex=0};
     settings.EnableVvvfBeta=false;
     source.clip=sfx.m_AudioClip; source.loop=true; source.pitch=1f; source.Play();
     void Step(float speed) {
       Time.frameCount++;
       em.Set(vehicle,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(speed,0,0)});
       manager.UpdateAudioSource(source,sfx,default,0.4f,true,0,0,info);
       manager.UpdateAudioSourceByVelocity(source,speed,data,0);
     }
     Step(4f);
     Check(!VvvfAudioSynth.NeedsSpeed(source) && Math.Abs(source.pitch-4f/60f)<0.001f,
       "native rail "+sample.Item1+" retains game velocity with VVVF disabled");
     settings.EnableVvvfBeta=true;
     Check(VvvfAudioSynth.NeedsSpeed(source) && VvvfAudioSynth.TryGetPitchRatio(source,sample.Item1,sample.Item3,out float initial)
        && Math.Abs(source.pitch-initial)<0.001f && Math.Abs(initial-1f)>0.01f,
       "native rail "+sample.Item1+" joins VVVF immediately when enabled mid-loop");
     float low=source.pitch;
     for(int n=0;n<60;n++) Step(22f);
     Check(source.pitch>low && Math.Abs(source.pitch-22f/60f)>0.1f && source.clip==sfx.m_AudioClip && source.isPlaying,
       "native rail "+sample.Item1+" follows motor pattern after the final velocity write");
     settings.EnableVvvfBeta=false;
     Check(Math.Abs(source.pitch-22f/60f)<0.001f,"native rail "+sample.Item1+" restores game pitch when disabled");
     settings.EnableVvvfBeta=true;
     Step(8f);
     manager.UpdateAudioSource(source,sfx,default,0f,false,0,0,info);
     Check(!VvvfAudioSynth.NeedsSpeed(source) && !SoundPlaybackHarmonyPatches.IsBoundToOwner(source,sample.Item1,sfx.m_AudioClip),
       "native rail "+sample.Item1+" release clears pooled ownership");

     // A fresh entity enters with VVVF already on. The game may temporarily wrap it in Temp.
     var active=em.New(); var temporary=em.New();
     em.Set(active,new Train()); em.Set(active,new PrefabRef{m_Prefab=prefab});
     em.Set(temporary,new Game.Tools.Temp{m_Original=active});
     info.m_Entity=temporary;
     string category=VehicleSoundSystem.CategoryForTrackType(sample.Item2);
     var pattern=VvvfPatternCatalog.Get(settings.GetCategoryVvvfPatternId(category));
     Time.frameCount++;
     source.pitch=0.76f;
     manager.UpdateAudioSource(source,sfx,default,0.4f,true,0,0,info);
     Check(VvvfAudioSynth.NeedsSpeed(source) && !VvvfAudioSynth.TryGetPitchRatio(source,sample.Item1,sample.Item3,out _)
       && Math.Abs(source.pitch-0.76f)<0.001f,"native rail "+sample.Item1+" awaits motion without forcing a neutral pitch");
     manager.UpdateAudioSourceByVelocity(source,15f,data,0);
     float expected=TestPitch(pattern,54f,0);
     Check(Math.Abs(source.pitch-expected)<0.001f && Math.Abs(expected-TestPitch(pattern,0.9f,0))>0.05f,
       "native rail "+sample.Item1+" reads raw 15 m/s before game normalization on first playback");

     // A direct EffectInstance is attached through Owner. Its velocity parameter is a placeholder.
     var instance=em.New(); em.Set(instance,new Game.Common.Owner{m_Owner=vehicle});
     info.m_Entity=instance; info.m_EffectIndex=-1;
     Time.frameCount++;
     manager.UpdateAudioSource(source,sfx,default,0.4f,true,0,0,info);
     manager.UpdateAudioSourceByVelocity(source,0f,data,0);
     Check(VvvfAudioSynth.TryGetPitchRatio(source,sample.Item1,sample.Item3,out float directPitch)
       && Math.Abs(source.pitch-directPitch)<0.001f && directPitch>0,
       "native rail "+sample.Item1+" direct effect reads its owner despite placeholder zero");
     em.Set(instance,new Game.Common.Owner{m_Owner=active});
     Time.frameCount++;
     manager.UpdateAudioSource(source,sfx,default,0.4f,true,0,0,info);
     manager.UpdateAudioSourceByVelocity(source,0f,data,0);
     Check(Math.Abs(source.pitch-expected)<0.001f, "native rail "+sample.Item1+" rebinds an indirect source moved to another entity");
     if(sample.Item2==Game.Net.TrackTypes.Subway) {
       string priorPack=settings.SelectedSubwaySoundpack;
       bool priorEnabled=settings.EnableSubway;
       settings.EnableSubway=true;
       foreach(string pack in new[]{"A","B",Setting.DefaultPackId}) {
         settings.SelectedSubwaySoundpack=pack; sys.Tick(); Complete(sys);
         Time.frameCount++;
         manager.UpdateAudioSource(source,sfx,default,0.4f,true,0,0,info);
         manager.UpdateAudioSourceByVelocity(source,0f,data,0);
         bool correctClip=pack==Setting.DefaultPackId ? source.clip==sfx.m_AudioClip :
           SoundTunerSystem.TryResolveCustomClip(VehicleSoundSystem.Key(sample.Item1,sample.Item3),out var committed)
           && committed==source.clip && committed!=sfx.m_AudioClip;
         Check(correctClip && source.isPlaying && VvvfAudioSynth.TryGetPitchRatio(source,sample.Item1,sample.Item3,out float activeRatio)
           && Math.Abs(source.pitch-activeRatio)<0.001f, "native rail Subway original key retains VVVF for "+pack);
       }
       settings.SelectedSubwaySoundpack=priorPack; settings.EnableSubway=priorEnabled; sys.Tick(); Complete(sys);
     }
     manager.UpdateAudioSource(source,sfx,default,0f,false,0,0,info);

     // Exercise the configuration transpiler before Play, with a fresh moving vehicle and VVVF already on.
     var fresh=em.New();
     em.Set(fresh,new Train()); em.Set(fresh,new PrefabRef{m_Prefab=prefab});
     em.Set(fresh,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(15,0,0)});
     info.m_Entity=fresh; info.m_EffectIndex=0;
     manager.QueuedSource=source; manager.QueuedSfx=sfx; manager.QueuedInfo=info;
     source.Stop(); source.clip=null;
     Time.frameCount++;
     manager.OnUpdate();
     Check(source.isPlaying && source.clip==sfx.m_AudioClip && Math.Abs(source.pitch-expected)<0.001f
       && SoundPlaybackHarmonyPatches.IsBoundToOwner(source,sample.Item1,sfx.m_AudioClip),
       "native rail "+sample.Item1+" binds the moving motor through OnUpdate and SetAudioSourceData before Play");
     manager.UpdateAudioSource(source,sfx,default,0.4f,true,0,0,info);
     manager.UpdateAudioSourceByVelocity(source,15f,data,0);
     Check(Math.Abs(source.pitch-expected)<0.001f && VehicleSoundSystem.DescribeNativeMotor(fresh).Contains("playingMotors=1 withPattern=1"),
       "native rail "+sample.Item1+" retains the pattern after SyncAudioSources sequence");
     manager.UpdateAudioSource(source,sfx,default,0f,false,0,0,info);
   }

   CheckRoutedSubwayMotor(settings,sys,manager,source);
   // Controllers may supply missing energy without changing a shared carriage prefab.
   var coach=em.New();
   prefabs.Prefabs[coach]=new PrefabBase{name="Shared motor car",isBuiltin=true};
   em.Set(coach,new TrainData{m_TrackType=Game.Net.TrackTypes.Train,m_EnergyType=EnergyTypes.None});
   var shared=new Game.Prefabs.Effects.SFX{m_Loop=true,m_AudioClip=new AudioClip{name="public_transportation_train_engine_loop1"}};
   source.clip=shared.m_AudioClip;
   var carriage=em.New();
   em.Set(carriage,new PrefabRef{m_Prefab=coach});
   var carriageInfo=new Game.Effects.SourceInfo{m_Entity=carriage,m_EffectIndex=0};
   Time.frameCount++;
   manager.UpdateAudioSource(source,shared,default,0.4f,true,0,0,carriageInfo);
   Check(!VvvfAudioSynth.NeedsSpeed(source),"native rail defers unknown traction before controller attaches");
   foreach(var energy in new[]{EnergyTypes.Electricity, EnergyTypes.Fuel, EnergyTypes.Electricity}) {
     var powered=em.New(); var controller=em.New();
     em.Set(powered,new TrainData{m_TrackType=Game.Net.TrackTypes.Train,m_EnergyType=energy});
     em.Set(controller,new PrefabRef{m_Prefab=powered});
     em.Set(controller,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(16,0,0)});
     em.Set(carriage,new Controller{m_Controller=controller});
     Time.frameCount++;
     manager.UpdateAudioSource(source,shared,default,0.4f,true,0,0,carriageInfo);
     manager.UpdateAudioSourceByVelocity(source,0f,data,0);
     Check(VvvfAudioSynth.NeedsSpeed(source)==(energy==EnergyTypes.Electricity)
       && !VehicleSoundSystem.IsVvvfElectricEngine("Shared motor car","Train",shared.m_AudioClip.name)
       && (energy!=EnergyTypes.Electricity || source.pitch>0),"native rail owner-specific traction on pooled source "+energy);
   }
   SoundPlaybackHarmonyPatches.ForgetSource(source);
   UnityEngine.Object.Destroy(source);
   settings.EnableVvvfBeta=previousBeta; settings.DefaultVvvfPatternId=previousPattern;
 }
 // Reproduce the logged fuel train with a selected, identity-matched Subway audio rule.
 static void CheckRoutedSubwayMotor(Setting settings,EffectTestSystem sys,Game.Audio.AudioManager manager,AudioSource source) {
   const string owner="DMU 8-car", key="public_transportation_subway_engine_loop";
   var asset=Guid.Parse("d0ca30748b6a52f1b6b825035eb192a6");
   var em=manager.EntityManager;
   var prefabs=manager.World.GetExistingSystemManaged<PrefabSystem>();
   var p=em.New(); var vehicle=em.New(); var fx=em.New();
   var sfx=new Game.Prefabs.Effects.SFX{m_Loop=true,m_AudioClip=new AudioClip{name=key},TestVehicleSFX=new Game.Prefabs.Effects.VehicleSFX()};
   prefabs.Prefabs[p]=new PrefabBase{name=owner,isSubscribedMod=true,asset=new MockAsset{
     id=new GuidData{guid=asset},path=Path.Combine(Mod.SubscribedModsPath,"133250_7","TO Rail Asset Pack.cok")}};
   prefabs.Prefabs[fx]=new PrefabBase{components=new List<object>{sfx}};
   em.Set(p,new TrainData{m_TrackType=Game.Net.TrackTypes.Train,m_EnergyType=EnergyTypes.Fuel});
   em.Set(p,new List<Effect>{new Effect{m_Effect=fx}});
   em.Set(vehicle,new Train()); em.Set(vehicle,new PrefabRef{m_Prefab=p});
   var info=new Game.Effects.SourceInfo{m_Entity=vehicle,m_EffectIndex=0};
   string prior=settings.SelectedSubwaySoundpack, priorPattern=settings.SubwayVvvfPattern;
   bool priorEnabled=settings.EnableSubway;
   settings.EnableSubway=true; settings.SubwayVvvfPattern="fixture-vvvf";
   settings.SelectedSubwaySoundpack="A"; sys.Tick(); Complete(sys);
   source.clip=sfx.m_AudioClip; source.loop=true; source.Play();
   void Step(float speed) {
     Time.frameCount++;
     em.Set(vehicle,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(speed,0,0)});
     manager.UpdateAudioSource(source,sfx,default,0.4f,true,0,0,info);
     manager.UpdateAudioSourceByVelocity(source,speed,new VehicleAudioEffectData{MaxSpeed=60f},0);
   }
   Step(15f);
   Check(!VvvfAudioSynth.NeedsSpeed(source) && VehicleSoundSystem.GetVehicleAudioCategory(owner,"Train",key)=="Train",
     "routed DMU stays fuel powered without an explicit route even with the Subway engine key");
   string path=Path.Combine(Mod.LocalSoundpacksPath,"B","manifest.json");
   string saved=File.ReadAllText(path);
   var manifest=Newtonsoft.Json.Linq.JObject.Parse(saved);
   ((Newtonsoft.Json.Linq.JArray)manifest["assetRules"]).Add(new Newtonsoft.Json.Linq.JObject{
     ["sourceKind"]="Subscribed",["subscriptionId"]="133250",["assetId"]=asset.ToString(),["prefabName"]=owner,["audioCategory"]="Subway"});
   File.WriteAllText(path,manifest.ToString());
   settings.RefreshSoundpacks(); sys.Tick(); Complete(sys); Step(15f);
   bool priorDiagnostics=settings.EnableVvvfDiagnostics;
   int messages=Mod.log.Messages.Count;
   settings.EnableVvvfDiagnostics=true;
   settings.SubwayElectricPack="B"; sys.Tick(); Complete(sys); Step(15f);
   Check(VehicleSoundSystem.GetVehicleAudioCategory(owner,"Train",key)=="Subway",
     "routed DMU matches the selected manifest by subscription and asset identifier");
   Check(VvvfAudioSynth.NeedsSpeed(source) && Math.Abs(source.pitch-TestPitch(VvvfPatternCatalog.Get("fixture-vvvf"),54f,0))<0.001f,
     "routed DMU activates Subway VVVF on a previously running fuel motor after the final velocity write");
   Check(SoundTunerSystem.TryResolveCustomClip(VehicleSoundSystem.Key(owner,key),out var replacement)
     && VehicleSoundSystem.GetPlaybackSelectionDiagnostic(owner,"Subway",key).Contains("group=Subway/Electric pack=B")
     && source.clip==replacement && source.isPlaying,
     "routed DMU gets the electric subcategory clip instead of the parent pack");
   Check(!VehicleSoundSystem.IsVvvfElectricEngine(owner,"Subway","public_transportation_subway_car_loop")
     && !VehicleSoundSystem.IsVvvfElectricEngine(owner,"Subway","public_transportation_train_engine_loop2"),
     "routed DMU excludes rolling and diesel keys");
   Check(Mod.log.Messages.Skip(messages).Any(m=>m.Contains("[VVVF source binding] owner="+owner) &&
        m.Contains("gameElectric=False tractionSource=subway-electric-route") && m.Contains("reason=eligible")),
        "routed DMU diagnostic distinguishes the audio route from game traction");
   settings.EnableVvvfDiagnostics=priorDiagnostics;
   float initialPitch=source.pitch;
   for(int i=0;i<60;i++) Step(5.25f);
   Check(source.pitch<initialPitch && source.clip==replacement,
     "routed DMU tracks deceleration to the observed 18.9 km/h without changing the recording");
   settings.EnableSubway=false; sys.Tick(); Complete(sys); Step(5.25f);
   Check(VvvfAudioSynth.NeedsSpeed(source) && source.clip==sfx.m_AudioClip,
     "routed DMU applies the motor pattern to original audio with OGG replacement off");
   settings.EnableSubway=true; sys.Tick(); Complete(sys);
   Check(VehicleSoundSystem.SaveAssetVvvfTraction(owner,"NonElectric"),"routed DMU saves the manual exclusion");
   sys.Tick(); Complete(sys); Step(15f);
   Check(!VvvfAudioSynth.NeedsSpeed(source) && Math.Abs(source.pitch-0.25f)<0.001f,"routed DMU manual exclusion restores game pitch");
   Check(VehicleSoundSystem.SaveAssetVvvfTraction(owner,"Auto"),"routed DMU removes manual exclusion");
   sys.Tick(); Complete(sys); Step(15f);
   Check(VvvfAudioSynth.NeedsSpeed(source),"routed DMU auto restores the selected electric motor");
   settings.SubwayElectricPack="A"; sys.Tick(); Complete(sys); Step(15f);
   Check(!VvvfAudioSynth.NeedsSpeed(source) && Math.Abs(source.pitch-0.25f)<0.001f,
     "routed DMU removing the last applicable manifest selection restores native pitch");
   Check(VehicleSoundSystem.SaveAssetAudioRule(owner,"Subway","__CATEGORY_ONLY__","FollowCategory",null),
     "routed DMU accepts a personal category rule");
   sys.Tick(); Complete(sys); Step(15f);
   Check(VvvfAudioSynth.NeedsSpeed(source) && VehicleSoundSystem.GetPlaybackSelectionDiagnostic(owner,"Subway",key).Contains("group=Subway/Electric pack=A"),
     "routed DMU personal Subway rule also uses the electric slot");
   Check(VehicleSoundSystem.ClearAssetAudioRules(owner),"routed DMU clears the personal category");
   sys.Tick(); Complete(sys); Step(15f);
   Check(!VvvfAudioSynth.NeedsSpeed(source),"routed DMU clears stale motor state when the personal rule is removed");
   manager.UpdateAudioSource(source,sfx,default,0f,false,0,0,info);
   File.WriteAllText(path,saved); settings.RefreshSoundpacks();
   settings.SelectedSubwaySoundpack=prior; settings.SubwayVvvfPattern=priorPattern; settings.EnableSubway=priorEnabled;
   sys.Tick(); Complete(sys);
 }
 static void RuntimeChecks(EffectTestSystem sys,Setting settings,string root) {
   CheckRailSceneSnapshot();
    Check(VehicleSoundSystem.CategoryForTrackType(Game.Net.TrackTypes.Train)=="Train"
       &&VehicleSoundSystem.CategoryForTrackType(Game.Net.TrackTypes.Tram)=="Tram"
      &&VehicleSoundSystem.CategoryForTrackType(Game.Net.TrackTypes.Subway)=="Subway",
       "vanilla Train, Tram, and Subway track types retain their supported classifications");
   Check(SoundpackCatalog.IsSupportedAudioKey("Tram","public_transportation_tram_engine_loop")
     &&SoundpackCatalog.IsSupportedAudioKey("Tram","public_transportation_tram_car_loop")
     &&SoundpackCatalog.KnownVehicleSoundSlot("Tram","public_transportation_tram_engine_loop")=="Engine"
      &&SoundpackCatalog.KnownVehicleSoundSlot("Tram","public_transportation_tram_car_loop")=="Rolling"
      &&SoundpackCatalog.KnownVehicleSoundSlot("Tram","public_transportation_train_car_loop")==null
      &&SoundpackCatalog.KnownVehicleSoundSlot("Subway","public_transportation_train_car_loop")==null,
     "native tram clips belong only to the separate Tram category");
    Check(SoundpackCatalog.IsSupportedAudioKey("Train","public_transportation_train_engine_loop1")
      &&SoundpackCatalog.IsSupportedAudioKey("Train","public_transportation_train_engine_loop2")
      &&SoundpackCatalog.IsSupportedAudioKey("Train","public_transportation_train_car_loop")
       &&SoundpackCatalog.IsSupportedAudioKey("BulletTrain","public_transportation_train_engine_loop1")
       &&SoundpackCatalog.IsSupportedAudioKey("BulletTrain","public_transportation_train_engine_loop2")
       &&SoundpackCatalog.IsSupportedAudioKey("BulletTrain","public_transportation_train_car_loop")
      &&SoundpackCatalog.KnownVehicleSoundSlot("Train","public_transportation_train_engine_loop1")=="EngineLoop1"
      &&SoundpackCatalog.KnownVehicleSoundSlot("Train","public_transportation_train_engine_loop2")=="EngineLoop2"
       &&SoundpackCatalog.KnownVehicleSoundSlot("Train","public_transportation_train_car_loop")=="Rolling"
       &&SoundpackCatalog.KnownVehicleSoundSlot("BulletTrain","public_transportation_train_car_loop")=="Rolling"
       &&SoundpackCatalog.TryGetCategoryForAudioClipKey("public_transportation_train_engine_loop1",out string nativeCategory)
       &&nativeCategory=="Train",
       "Train and BulletTrain use the three native keys while native clip discovery remains Train");
     Check(SoundpackCatalog.GetSupportedCategories().OrderBy(category=>category,StringComparer.Ordinal)
        .SequenceEqual(new[]{"Building","BulletTrain","Car","Flight","Siren","StationAmbient","Subway","Train","TrainArrival","Tram"}),
        "category catalog registers BulletTrain separately from Train and effects");
  foreach(string category in new[]{"Siren","TrainArrival","Building","StationAmbient"})
  {
   var prop=typeof(Setting).GetProperty(category+"Volume");
   Check((float)prop.GetValue(new Setting(null))==100f,category+" missing saved field defaults to 100%");
   foreach(string selection in new[]{Setting.DefaultPackId,"B"})
   {
    Select(settings,category,selection);sys.Tick();Complete(sys);
    var original=new AudioClip{name="original"};
    var loop=new AudioSource{clip=original,volume=0.4f,pitch=0.83f,loop=true,isPlaying=true};
    var shot=new AudioSource{clip=original,volume=0.4f,pitch=1.17f,loop=false};
    SoundPlaybackHarmonyPatches.BindEffect(loop,"Owner",category,original);SoundPlaybackHarmonyPatches.BindEffect(shot,"Owner",category,original);shot.Play();
    int plays=shot.PlayCount;int requests=UnityWebRequestMultimedia.Requests.Count;
    foreach(float percent in new[]{0f,50f,100f,150f,200f})
    {
     prop.SetValue(settings,percent);settings.Apply();sys.Tick();
     for(int frame=0;frame<4;frame++){SoundPlaybackHarmonyPatches.BeforeSourceUpdate(loop);SoundPlaybackHarmonyPatches.BeforeSourceUpdate(shot);loop.volume=0.4f;shot.volume=0.4f;SoundPlaybackHarmonyPatches.BindEffect(loop,"Owner",category,original);SoundPlaybackHarmonyPatches.BindEffect(shot,"Owner",category,original);}
     Check(Math.Abs(loop.volume-0.4f*percent/100f)<0.0001f && Math.Abs(shot.volume-0.4f*percent/100f)<0.0001f,category+" "+selection+" "+percent+"% loop/shot noncompounding");
     Check(loop.pitch==0.83f&&shot.pitch==1.17f&&shot.PlayCount==plays,category+" pitch and one-shot play count unchanged");
    }
    Check(UnityWebRequestMultimedia.Requests.Count==requests,category+" UI Apply does not decode OGG for volume changes");
    SoundPlaybackHarmonyPatches.RestoreAllOriginalClips();Check(loop.volume==0.4f&&shot.volume==0.4f,category+" restore game base volume");
   }
   prop.SetValue(settings,100f);
  }
  settings.SirenVolume=0;settings.BuildingVolume=150;
  Check(settings.StationAmbientVolume==100f&&settings.TrainArrivalVolume==100f,"effect volume settings are independent");
  settings.SetDefaults();sys.Tick();Complete(sys);
  Check(settings.SirenVolume==100f&&settings.BuildingVolume==100f&&settings.StationAmbientVolume==100f&&settings.TrainArrivalVolume==100f,"reset restores all effect volumes");
  // VVVF beta uses only the intended electric engine slots and actual runtime pattern/DSP code.
  Check(!settings.EnableVvvfBeta,"VVVF beta is disabled by default");
  Check(settings.DefaultVvvfPatternId=="hyundai-rotem-igbt","VVVF global pattern defaults to Hyundai Rotem");
  Type vvvfVehicleType=typeof(VehicleSoundSystem);
  Type originType=vvvfVehicleType.GetNestedType("Origin",BindingFlags.NonPublic);
  object trainOrigin=Activator.CreateInstance(originType);
  originType.GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(trainOrigin,"Subscribed");
  originType.GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(trainOrigin,"vvvf-fixture");
  originType.GetField("Id",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance)?.SetValue(trainOrigin,"vvvf-asset");
  bool previousDiagnostics=settings.EnableVvvfDiagnostics;
  settings.EnableVvvfDiagnostics=false;
  int beforeDiagnostics=Mod.log.Messages.Count;
  Mod.DiagnosticWarning("fixture warning"); Mod.DiagnosticError("fixture error");
  Check(Mod.log.Messages.Count==beforeDiagnostics,"diagnostic warnings and errors are suppressed by default");
  settings.EnableVvvfDiagnostics=true;
  Mod.DiagnosticWarning("fixture warning"); Mod.DiagnosticError("fixture error");
  Check(Mod.log.Messages.Count==beforeDiagnostics+2,"diagnostic warnings and errors are emitted when enabled");
  settings.EnableVvvfDiagnostics=previousDiagnostics;
  const string flightClip="original";
  Call(null,vvvfVehicleType,"RegisterVehicleSlot","FixtureAirplane",trainOrigin,"Flight",new[]{"Flight/Airplane"},new[]{flightClip});
  Call(null,vvvfVehicleType,"RegisterVehicleSlot","FixtureHelicopter",trainOrigin,"Flight",new[]{"Flight/Helicopter"},new[]{flightClip});
  Check(SoundpackCatalog.GetPacks("Flight").Length==2,"Flight packs are discoverable");
  Check(settings.FlightVolume==100f,"Flight defaults to 100% volume");
  settings.SelectedFlightSoundpack="A"; settings.AirplanePack="B";
  var flightMappings=new Dictionary<string,string>(); VehicleSoundSystem.AddMappings(flightMappings);
  Check(flightMappings[VehicleSoundSystem.Key("FixtureAirplane",flightClip)].Contains("\\B\\custom\\Flight\\")
    &&flightMappings[VehicleSoundSystem.Key("FixtureHelicopter",flightClip)].Contains("\\A\\custom\\Flight\\"),
    "Flight airplane and helicopter selections resolve independently");
  settings.FlightVolume=50f;
  Check(Math.Abs(Setting.GetVolumeMultiplier("Flight")-0.5f)<0.0001f,"Flight uses its own volume");
  settings.AirplanePack=Setting.DefaultPackId;
  flightMappings.Clear(); VehicleSoundSystem.AddMappings(flightMappings);
  Check(!flightMappings.ContainsKey(VehicleSoundSystem.Key("FixtureAirplane",flightClip))
    &&flightMappings.ContainsKey(VehicleSoundSystem.Key("FixtureHelicopter",flightClip)),
    "Flight default restores only the selected aircraft group");
  settings.SelectedFlightSoundpack="A"; settings.AirplanePack="B"; settings.FlightVolume=50f;
  sys.Tick(); Complete(sys);
  var flightOriginal=new AudioClip{name=flightClip};
  var planeSource=new AudioSource{clip=flightOriginal,loop=true,isPlaying=true,volume=0.4f};
  var heliSource=new AudioSource{clip=flightOriginal,loop=true,isPlaying=true,volume=0.4f};
  SoundPlaybackHarmonyPatches.BindVehicle(planeSource,"FixtureAirplane","Flight",flightOriginal);
  SoundPlaybackHarmonyPatches.BindVehicle(heliSource,"FixtureHelicopter","Flight",flightOriginal);
  Check(planeSource.clip!=flightOriginal && heliSource.clip!=flightOriginal
    && Math.Abs(planeSource.volume-0.2f)<0.0001f && Math.Abs(heliSource.volume-0.2f)<0.0001f,
    "Flight custom sources receive the Flight volume");
  settings.SelectedFlightSoundpack=Setting.DefaultPackId; sys.Tick(); Complete(sys);
  Check(planeSource.clip==flightOriginal && heliSource.clip==flightOriginal,
    "Flight default restores both original clips");
  settings.SelectedFlightSoundpack=Setting.DefaultPackId; settings.FlightVolume=100f;
  // A saved parent selection must be inherited when older settings lack Car slots.
  var legacyCarSettings=new Setting(null);
  typeof(Setting).GetField("m_selectedCarSoundpack",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(legacyCarSettings,"A");
  Check(legacyCarSettings.ClassCityCarPack=="A" && legacyCarSettings.CarBusPack=="A"
    && legacyCarSettings.CarTruckPack=="A" && legacyCarSettings.CarPassengerCarPack=="A",
    "unset Car subcategories inherit a saved parent selection");
  legacyCarSettings.ClassCityCarPack=Setting.DefaultPackId;
  Check(legacyCarSettings.ClassCityCarPack==Setting.DefaultPackId && legacyCarSettings.CarBusPack=="A",
    "explicit Car default overrides the parent without changing other groups");
  const string carClip="private_vehicles_car1_loop";
  Call(null,vvvfVehicleType,"RegisterVehicleSlot","FixtureCarCity",trainOrigin,"Car",
    new[]{"Car/City Car","Car/PassengerCar"},new[]{carClip});
  string previousCarPack=settings.SelectedCarSoundpack;
  settings.SelectedCarSoundpack="A";
  settings.ClassCityCarPack="B";
  var carMappings=new Dictionary<string,string>();
  VehicleSoundSystem.AddMappings(carMappings);
  Check(VehicleSoundSystem.SelectedVehiclePack("FixtureCarCity","Car",carClip)=="B"
    && carMappings[VehicleSoundSystem.Key("FixtureCarCity",carClip)].Contains("\\B\\custom\\Car\\"),
    "Car subcategory selection resolves to the selected pack and original clip");
  settings.ClassCityCarPack=Setting.DefaultPackId;
  carMappings.Clear(); VehicleSoundSystem.AddMappings(carMappings);
  Check(!carMappings.ContainsKey(VehicleSoundSystem.Key("FixtureCarCity",carClip)),
    "Car subcategory default removes its custom mapping");
  settings.SelectedCarSoundpack=previousCarPack;
  settings.CarVolume=50f;
  Check(Math.Abs(Setting.GetVolumeMultiplier("Car")-0.5f)<0.0001f,"Car volume uses the Car setting");
  settings.CarVolume=100f;
  const string vvvfTrainEngine1="public_transportation_train_engine_loop1";
  const string vvvfTrainEngine2="public_transportation_train_engine_loop2";
  const string vvvfTrainRolling="public_transportation_train_car_loop";
  const string tramEngine="public_transportation_tram_engine_loop";
  const string tramRolling="public_transportation_tram_car_loop";
  const string subwayEngine="public_transportation_subway_engine_loop";
  Call(null,vvvfVehicleType,"RegisterVehicleSlot","FixtureVVVFTrain",trainOrigin,"Train",new[]{"Train/ElectronicEngine"},new[]{vvvfTrainEngine1,vvvfTrainEngine2,vvvfTrainRolling});
  Call(null,vvvfVehicleType,"RegisterVehicleSlot","FixtureVVVFTram",trainOrigin,"Tram",new[]{"Tram/Engine"},new[]{tramEngine,tramRolling});
  Call(null,vvvfVehicleType,"RegisterVehicleSlot","FixtureVVVFSubwayElectric",trainOrigin,"Subway",new[]{"Subway/Electric"},new[]{subwayEngine,"public_transportation_subway_car_loop"});
  Call(null,vvvfVehicleType,"RegisterVehicleSlot","FixtureVVVFSubwayDiesel",trainOrigin,"Subway",new[]{"Subway/Diesel"},new[]{subwayEngine,"public_transportation_subway_car_loop"});
  Check(!VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFTrain","Train",vvvfTrainEngine1),
    "Unconfirmed traction cannot activate synthesis");
  VehicleSoundSystem.SetVehicleElectricTraction("FixtureVVVFTrain",true);
  VehicleSoundSystem.SetVehicleElectricTraction("FixtureVVVFTram",true);
  VehicleSoundSystem.SetVehicleElectricTraction("FixtureVVVFSubwayElectric",true);
  Check(VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFTrain","Train",vvvfTrainEngine1),
    "VVVF engine eligibility is independent of whether the beta switch is currently enabled");
  Check(VehicleSoundSystem.GetAssetVvvfPatternId("FixtureVVVFTrain")=="hyundai-rotem-igbt",
    "assets without an individual VVVF rule inherit the global video profile");
  Check(!VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFSubwayDiesel","Subway",subwayEngine)
    && VehicleSoundSystem.SaveAssetVvvfTraction("FixtureVVVFSubwayDiesel","Electric")
    && VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFSubwayDiesel","Subway",subwayEngine)
    && !VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFSubwayDiesel","Subway","public_transportation_subway_car_loop"),
    "explicit electric traction enables only the selected asset's motor");
  Check(VehicleSoundSystem.SaveAssetVvvfTraction("FixtureVVVFSubwayDiesel","NonElectric")
    && !VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFSubwayDiesel","Subway",subwayEngine,true)
    && VehicleSoundSystem.SaveAssetVvvfTraction("FixtureVVVFSubwayDiesel","Auto")
    && VehicleSoundSystem.GetAssetVvvfTractionSetting("FixtureVVVFSubwayDiesel")=="Auto",
    "explicit non-electric overrides game data and Auto restores detection");
  Check(settings.HideVvvfPatternSelectors(),"category pattern selectors are hidden when beta is off");
  settings.EnableVvvfBeta=true;
  Check(!settings.HideVvvfPatternSelectors(),"category pattern selectors are visible when beta is on");
  var builtinOrigin=Activator.CreateInstance(originType);
  originType.GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(builtinOrigin,"Builtin");
  Call(null,vvvfVehicleType,"RegisterVehicleSlot","FixtureBuiltinElectric",builtinOrigin,"Train",Array.Empty<string>(),new[]{vvvfTrainEngine1});
  VehicleSoundSystem.SetVehicleElectricTraction("FixtureBuiltinElectric",true);
  Check(VehicleSoundSystem.IsVvvfElectricEngine("UnregisteredElectric","Train",vvvfTrainEngine1,true)
    && !VehicleSoundSystem.IsVvvfElectricEngine("UnregisteredElectric","Train",vvvfTrainRolling,true)
    && !VehicleSoundSystem.IsVvvfElectricEngine("UnregisteredElectric","Car",vvvfTrainEngine1,true)
    && !VehicleSoundSystem.IsVvvfElectricEngine("UnregisteredElectric","Train",vvvfTrainEngine1),
    "verified electric traction permits an unregistered rail engine only");
  var nativeMotor=new GameObject("Native motor").AddComponent<AudioSource>();
  var nativeMotorClip=new AudioClip{name=vvvfTrainEngine1}; nativeMotor.clip=nativeMotorClip;
  nativeMotor.pitch=1.8f; nativeMotor.Play();
  SoundPlaybackHarmonyPatches.BindMotorVehicle(nativeMotor,"UnregisteredElectric","Train",nativeMotorClip,vvvfTrainEngine1,true,true);
  Time.frameCount++; VvvfAudioSynth.PublishSpeed(nativeMotor,15f);
  SoundPlaybackHarmonyPatches.RefreshBoundSource(nativeMotor);
  float nativePitch=nativeMotor.pitch;
  Check(!nativeMotor.mute && nativeMotor.clip==nativeMotorClip && VvvfAudioSynth.NeedsSpeed(nativeMotor)
    && nativePitch < 1.8f,"native motor receives pattern without muting or duplicating the source");
  VvvfAudioSynth.TryGetPitchRatio(nativeMotor,"UnregisteredElectric",vvvfTrainEngine1,out float beforeRebind);
  SoundPlaybackHarmonyPatches.BindMotorVehicle(nativeMotor,"UnregisteredElectric","Train",nativeMotorClip,vvvfTrainEngine1,true,true);
  Check(VvvfAudioSynth.TryGetPitchRatio(nativeMotor,"UnregisteredElectric",vvvfTrainEngine1,out float afterRebind)
    && Math.Abs(beforeRebind-afterRebind)<0.0001f,"repeated motor binding preserves motion and pitch");
  VvvfAudioSynth.SetSimulationSpeed(0f); Time.frameCount++;
  VvvfAudioSynth.PublishSpeed(nativeMotor,0f);
  Check(VvvfAudioSynth.TryGetPitchRatio(nativeMotor,"UnregisteredElectric",vvvfTrainEngine1,out float pausedRatio)
    && Math.Abs(pausedRatio-afterRebind)<0.0001f,"paused simulation preserves motor pitch");
  VvvfAudioSynth.SetSimulationSpeed(1f);
  settings.EnableVvvfBeta=false; SoundPlaybackHarmonyPatches.RefreshVvvfBindings();
  SoundPlaybackHarmonyPatches.RefreshBoundSource(nativeMotor);
  Check(!VvvfAudioSynth.NeedsSpeed(nativeMotor),"disabling native motor pattern releases its binding");
  settings.EnableVvvfBeta=true;
  SoundPlaybackHarmonyPatches.ForgetSource(nativeMotor);
  UnityEngine.Object.Destroy(nativeMotor);
  var builtinSource=new GameObject("Builtin engine").AddComponent<AudioSource>();
  var builtinClip=new AudioClip{name=vvvfTrainEngine1};
  builtinSource.clip=builtinClip;
  SoundPlaybackHarmonyPatches.BindVehicle(builtinSource,"FixtureBuiltinElectric","Train",builtinClip);
  Check(!VvvfAudioSynth.NeedsSpeed(builtinSource),"native engine does not acquire a VVVF filter");
  SoundPlaybackHarmonyPatches.BindMotorVehicle(builtinSource,"FixtureBuiltinElectric","Train",builtinClip,vvvfTrainEngine1);
  Time.frameCount++; VvvfAudioSynth.PublishSpeed(builtinSource,15f);
  SoundPlaybackHarmonyPatches.UpdateVehicleSpeed(builtinSource,1f,1f);
  float lowBuiltinPitch=builtinSource.pitch;
  Time.frameCount++; VvvfAudioSynth.PublishSpeed(builtinSource,70f);
  SoundPlaybackHarmonyPatches.UpdateVehicleSpeed(builtinSource,1f,1f);
  Check(VvvfAudioSynth.NeedsSpeed(builtinSource) && builtinSource.clip==builtinClip
    && builtinSource.pitch>lowBuiltinPitch && Math.Abs(builtinSource.pitch-2.5f)>0.01f,
    "owned built-in motor uses the selected pitch with the original recording");
  SoundPlaybackHarmonyPatches.ForgetSource(builtinSource);
  VvvfAudioSynth.UnbindSource(builtinSource);
  UnityEngine.Object.Destroy(builtinSource);
  settings.TramVvvfPattern="fixture-category";
  settings.SubwayVvvfPattern="hyundai-rotem-igbt";
  settings.TrainVvvfPattern="fixture-category";
  settings.BulletTrainVvvfPattern="hyundai-rotem-igbt";
  Check(VehicleSoundSystem.GetAssetVvvfPatternId("unknown","Tram")=="fixture-category"
    &&VehicleSoundSystem.GetAssetVvvfPatternId("unknown","Subway")=="hyundai-rotem-igbt"
    &&VehicleSoundSystem.GetAssetVvvfPatternId("unknown","Train")=="fixture-category"
    &&VehicleSoundSystem.GetAssetVvvfPatternId("unknown","BulletTrain")=="hyundai-rotem-igbt",
    "four VVVF categories resolve independently");
  settings.TrainVvvfPattern=Setting.FollowDefaultVvvfPattern;
  Check(VehicleSoundSystem.GetAssetVvvfPatternId("FixtureVVVFTrain")=="hyundai-rotem-igbt"
    &&settings.GetCategoryVvvfPatternId("Tram")=="fixture-category",
    "category inheritance does not affect other categories");
  settings.TramVvvfPattern=settings.SubwayVvvfPattern=settings.BulletTrainVvvfPattern=Setting.FollowDefaultVvvfPattern;
  Check(VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFTrain","Train",vvvfTrainEngine1)
    &&VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFTrain","Train",vvvfTrainEngine2)
    &&!VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFTrain","Train",vvvfTrainRolling),"Train VVVF accepts both verified engine slots and excludes rolling");
  Check(VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFTram","Tram",tramEngine)
    &&!VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFTram","Tram",tramRolling),"Tram VVVF is limited to its engine slot");
  Check(VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFSubwayElectric","Subway",subwayEngine)
    &&!VehicleSoundSystem.IsVvvfElectricEngine("FixtureVVVFSubwayDiesel","Subway",subwayEngine),"Subway VVVF includes electric engines and excludes diesel engines");
  settings.DefaultVvvfPatternId="hyundai-rotem-igbt";
  Check(VehicleSoundSystem.GetAssetVvvfPatternId("FixtureVVVFTrain")=="hyundai-rotem-igbt",
    "global VVVF pattern changes propagate to assets without individual overrides");
  settings.DefaultVvvfPatternId="hyundai-rotem-igbt";
  string previousInstall=Mod.ModInstallPath, previousLocal=Mod.LocalSoundpacksPath;
  try
  {
    Mod.ModInstallPath=Path.Combine(root,"pattern-bundle");
    Mod.LocalSoundpacksPath=Path.Combine(root,"pattern-user");
    Directory.CreateDirectory(Path.Combine(Mod.ModInstallPath,"Resources"));
    Directory.CreateDirectory(Mod.LocalSoundpacksPath);
    string bundlePath=Path.Combine(Mod.ModInstallPath,"Resources","SoundTuner.VVVFPatterns.json");
    string userPath=Path.Combine(Mod.LocalSoundpacksPath,"VVVFPatterns.json");
    File.WriteAllText(userPath,"{\"version\":1,\"customField\":42,\"patterns\":[{\"id\":\"existing\",\"displayName\":\"User edited\",\"pitchBands\":[{\"startKmh\":0,\"startMultiplier\":0.8,\"endMultiplier\":0.8}]}]}");
    File.WriteAllText(bundlePath,"{\"version\":1,\"patterns\":[{\"id\":\"existing\",\"displayName\":\"Bundled\",\"pitchBands\":[{\"startKmh\":0,\"startMultiplier\":1,\"endMultiplier\":1}]},{\"id\":\"new-valid\",\"displayName\":\"New\",\"pitchBands\":[{\"startKmh\":0,\"startMultiplier\":1.2,\"endMultiplier\":1.2}]},{\"id\":\"bad-bundle\",\"displayName\":\"Bad\",\"pitchBands\":[{\"startKmh\":5,\"startMultiplier\":1,\"endMultiplier\":1}]}]}");
    VvvfPatternCatalog.Refresh();
    var merged=Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(userPath));
    Check(VvvfPatternCatalog.GetIds().Contains("new-valid") && !VvvfPatternCatalog.GetIds().Contains("bad-bundle")
      && (int)merged["customField"]==42 && (string)merged["patterns"][0]["displayName"]=="User edited",
      "bundled patterns are validated and saved without overwriting user fields");
    int backups=Directory.GetFiles(Mod.LocalSoundpacksPath,"*.bak").Length;
    VvvfPatternCatalog.Refresh();
    Check(backups==1 && Directory.GetFiles(Mod.LocalSoundpacksPath,"*.bak").Length==1,
      "pattern merge backs up once and is idempotent");
  }
  finally
  {
    Mod.ModInstallPath=previousInstall; Mod.LocalSoundpacksPath=previousLocal;
    VvvfPatternCatalog.Refresh();
  }
  string vvvfPath=Path.Combine(Mod.LocalSoundpacksPath,"VVVFPatterns.json");
  VvvfPatternCatalog.Refresh();
  var vvvfJson=Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(vvvfPath));
  ((Newtonsoft.Json.Linq.JArray)vvvfJson["patterns"]).Add(Newtonsoft.Json.Linq.JObject.Parse("{\"id\":\"fixture-vvvf\",\"displayName\":\"Fixture VVVF\",\"pitchBands\":[{\"startKmh\":0,\"endKmh\":35,\"startMultiplier\":0.5,\"endMultiplier\":1},{\"startKmh\":35,\"endKmh\":70,\"startMultiplier\":1,\"endMultiplier\":1.5},{\"startKmh\":70,\"startMultiplier\":1.5,\"endMultiplier\":1.5}],\"decelerationPitchBands\":[{\"startKmh\":0,\"endKmh\":35,\"startMultiplier\":0.7,\"endMultiplier\":1},{\"startKmh\":35,\"endKmh\":70,\"startMultiplier\":1,\"endMultiplier\":1.2},{\"startKmh\":70,\"startMultiplier\":1.2,\"endMultiplier\":1.2}]}"));
  var invalid=(Newtonsoft.Json.Linq.JObject)((Newtonsoft.Json.Linq.JArray)vvvfJson["patterns"]).Last.DeepClone();
  invalid["id"]="invalid-vvvf"; invalid["pitchBands"][1]["startKmh"]=0;
  ((Newtonsoft.Json.Linq.JArray)vvvfJson["patterns"]).Add(invalid);
  var userPatterns=Newtonsoft.Json.Linq.JArray.Parse("[{\"id\":\"existing\",\"displayName\":\"User edit\"}]");
  var bundledPatterns=Newtonsoft.Json.Linq.JArray.Parse("[{\"id\":\"EXISTING\",\"displayName\":\"Bundled\"},{\"id\":\"new-pattern\"}]");
  VvvfPatternCatalog.MergeBundledPatterns(userPatterns,bundledPatterns);
  VvvfPatternCatalog.MergeBundledPatterns(userPatterns,bundledPatterns);
  Check(userPatterns.Count==2 && (string)userPatterns[0]["displayName"]=="User edit"
    && (string)userPatterns[1]["id"]=="new-pattern","bundled patterns merge without overwriting user definitions or duplicating IDs");
  var projectPatterns=Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.Combine(Environment.CurrentDirectory,"Soundpacks","VVVFPatterns.json")));
  // Use a fixed fixture so user edits to the shipped pattern do not invalidate the test.
  var rotemEntry=Newtonsoft.Json.Linq.JObject.Parse("{\"id\":\"hyundai-rotem-igbt\",\"displayName\":\"Hyundai Rotem IGBT\",\"pitchBands\":[{\"startKmh\":0,\"endKmh\":30,\"startMultiplier\":0.8,\"endMultiplier\":0.8},{\"startKmh\":30,\"endKmh\":70,\"startMultiplier\":0.5,\"endMultiplier\":1.2},{\"startKmh\":70,\"endKmh\":200,\"startMultiplier\":1,\"endMultiplier\":1.5},{\"startKmh\":200,\"startMultiplier\":1.5,\"endMultiplier\":1.5}]}");
  var bandFixture=(Newtonsoft.Json.Linq.JObject)rotemEntry.DeepClone(); bandFixture["id"]="fixture-bands";
  ((Newtonsoft.Json.Linq.JArray)vvvfJson["patterns"]).Add(bandFixture);
  var invalidBands=(Newtonsoft.Json.Linq.JObject)rotemEntry.DeepClone(); invalidBands["id"]="invalid-bands";
  invalidBands["pitchBands"][1]["startKmh"]=16;
  ((Newtonsoft.Json.Linq.JArray)vvvfJson["patterns"]).Add(invalidBands);
  var retired=new Newtonsoft.Json.Linq.JObject {["id"]="siemens-gto-keikyu",["displayName"]="Retired"};
  ((Newtonsoft.Json.Linq.JArray)vvvfJson["patterns"]).Add(retired);
  ((Newtonsoft.Json.Linq.JArray)vvvfJson["patterns"]).Add(Newtonsoft.Json.Linq.JObject.Parse(
    "{\"id\":\"generic-pwm\",\"displayName\":\"Generic PWM\",\"pitchBands\":[{\"startKmh\":0,\"startMultiplier\":1,\"endMultiplier\":1}]}"));
  ((Newtonsoft.Json.Linq.JArray)vvvfJson["patterns"]).Add(Newtonsoft.Json.Linq.JObject.Parse(
    "{\"id\":\"frequency-only\",\"displayName\":\"Frequency only\",\"acceleration\":[{\"speedKmh\":0,\"frequencyHz\":10}]}"));
  var stepped=(Newtonsoft.Json.Linq.JObject)rotemEntry.DeepClone(); stepped["id"]="invalid-stepped";
  stepped["pitchBands"][0]["steps"]=5;
  ((Newtonsoft.Json.Linq.JArray)vvvfJson["patterns"]).Add(stepped);
  File.WriteAllText(vvvfPath,vvvfJson.ToString()); VvvfPatternCatalog.Refresh();
  Check(VvvfPatternCatalog.Get("fixture-vvvf")!=null&&VvvfPatternCatalog.GetIds().Contains("fixture-vvvf"),"VVVF profile catalog loads a user-defined pattern");
  Check(!VvvfPatternCatalog.GetIds().Contains("invalid-vvvf")&&VvvfPatternCatalog.Get("fixture-vvvf")!=null,
    "invalid duplicate-speed curve is rejected without discarding valid user profiles");
  var rotem=VvvfPatternCatalog.Get("fixture-bands");
  Check(rotem?.PitchBands!=null && !VvvfPatternCatalog.GetIds().Contains("invalid-bands"),
    "explicit pitch bands load and noncontiguous bands are rejected");
  Check(Math.Abs(TestPitch(rotem,0f,0f)-0.8f)<0.0001f && Math.Abs(TestPitch(rotem,29.99f,0f)-0.8f)<0.0001f
    && Math.Abs(TestPitch(rotem,30f,0f)-0.5f)<0.0001f && Math.Abs(TestPitch(rotem,50f,0f)-Math.Sqrt(0.6))<0.0001f
    && Math.Abs(TestPitch(rotem,69.99f,0f)-1.2f)<0.001f && Math.Abs(TestPitch(rotem,70f,0f)-1f)<0.0001f
    && Math.Abs(TestPitch(rotem,135f,-1f)-Math.Sqrt(1.5))<0.0001f && Math.Abs(TestPitch(rotem,200f,-1f)-1.5f)<0.0001f
    && Math.Abs(TestPitch(rotem,300f,-1f)-1.5f)<0.0001f, "Hyundai Rotem doubled pitch bands honor boundaries and interpolation");
  Check(VvvfPatternCatalog.GetIds().Contains("hyundai-rotem-igbt")
    &&VvvfPatternCatalog.Get("hyundai-rotem-igbt").PitchBands!=null,
    "Hyundai Rotem pattern is available in the catalog");
  var defaultJson=Newtonsoft.Json.Linq.JObject.Parse(VvvfPatternCatalog.CreateDefaultDocument().ToString());
  foreach(var definition in defaultJson["patterns"])
  {
    string profileId=(string)definition["id"];
    var shipped=projectPatterns["patterns"].SingleOrDefault(p=>(string)p["id"]==profileId);
    Check(shipped!=null && ((Newtonsoft.Json.Linq.JObject)definition).Properties().All(field=>
      Newtonsoft.Json.Linq.JToken.DeepEquals(field.Value,shipped[field.Name]))
      && shipped["pitchBands"].Last["endKmh"]==null,
      "generated VVVF profile matches the C# default for "+profileId);
  }
  Check(!VvvfPatternCatalog.GetIds().Contains("siemens-gto-keikyu") && !VvvfPatternCatalog.GetIds().Contains("siemens-gto-e501"),
    "retired Siemens profiles are not listed even in legacy files");
  Check(!VvvfPatternCatalog.GetIds().Contains("invalid-stepped"),"stepped custom pitch bands are rejected");
  Check(!VvvfPatternCatalog.GetIds().Contains("generic-pwm") && !VvvfPatternCatalog.GetIds().Contains("frequency-only")
    && VvvfPatternCatalog.NormalizeId("generic-pwm")=="hyundai-rotem-igbt",
    "legacy PWM and frequency-only profiles are not selectable");
  Check(VvvfPatternCatalog.NormalizeId("siemens-gto-keikyu")=="hyundai-rotem-igbt","legacy Siemens settings fall back to Hyundai Rotem");
  var loadedPattern=VvvfPatternCatalog.Get("fixture-vvvf");
  Check(Math.Abs(TestPitch(loadedPattern,52.5f,1f)-Math.Sqrt(1.5))<0.001f
    &&Math.Abs(TestPitch(loadedPattern,52.5f,-1f)-Math.Sqrt(1.2))<0.001f,
    "loaded JSON profile interpolates acceleration and deceleration pitch bands");
  Check(VvvfPatternCatalog.Get("unknown-pattern")?.Id=="hyundai-rotem-igbt","unknown saved pattern safely falls back to Hyundai Rotem");
  settings.TrainVvvfPattern="hyundai-rotem-igbt";
  Check(VehicleSoundSystem.GetAssetVvvfPatternId("FixtureVVVFTrain")=="hyundai-rotem-igbt",
    "asset without override follows its category");
  Check(VehicleSoundSystem.SaveAssetVvvfPattern("FixtureVVVFTrain","fixture-vvvf")
    &&VehicleSoundSystem.GetAssetVvvfPatternId("FixtureVVVFTrain")=="fixture-vvvf","individual VVVF pattern takes priority");
  Check(VehicleSoundSystem.SaveAssetAudioRule("FixtureVVVFTrain","Auto","__CATEGORY_ONLY__","FollowCategory",null)
    &&VehicleSoundSystem.GetAssetVvvfPatternId("FixtureVVVFTrain")=="fixture-vvvf",
    "clearing category and slot rules preserves the individual VVVF pattern");
  Check(VehicleSoundSystem.SaveAssetVvvfPattern("FixtureVVVFTrain",Setting.FollowDefaultVvvfPattern)
    &&VehicleSoundSystem.GetAssetVvvfPatternId("FixtureVVVFTrain")=="hyundai-rotem-igbt",
    "clearing an individual pattern restores category inheritance");
  settings.TrainVvvfPattern=Setting.FollowDefaultVvvfPattern;
  settings.DefaultVvvfPatternId="fixture-vvvf";
  var vvvfSources=new System.Collections.Generic.List<AudioSource>();
  for(int i=0;i<7;i++)
  {
    var go=new GameObject("VVVF source "+i);
    var source=go.AddComponent<AudioSource>();
    source.clip=new AudioClip{name=vvvfTrainEngine1}; source.loop=true; source.isPlaying=true; source.spatialBlend=1f; source.maxDistance=500f;
    go.transform.position=new Vector3(i+1,0,0);
    SoundPlaybackHarmonyPatches.BindMotorVehicle(source,"FixtureVVVFTrain","Train",source.clip,vvvfTrainEngine1,true,true);
    VvvfAudioSynth.PublishSpeed(source,20f);
    vvvfSources.Add(source);
  }
  settings.EnableVvvfDiagnostics=true;
  var sharedObject=new GameObject("Multiple motor sources");
  var firstSource=sharedObject.AddComponent<AudioSource>();
  var secondSource=sharedObject.AddComponent<AudioSource>();
  VvvfAudioSynth.BindSource(firstSource,"FixtureVVVFTrain","Train",vvvfTrainEngine1,true);
  VvvfAudioSynth.BindSource(secondSource,"FixtureVVVFTrain","Train",vvvfTrainEngine1,true);
  Check(MotorFilter(firstSource)!=null && MotorFilter(secondSource)!=null
    && !ReferenceEquals(MotorFilter(firstSource),MotorFilter(secondSource)),
    "multiple sources on one object have independent motor state");
  VvvfAudioSynth.UnbindSource(firstSource);
  Check(!VvvfAudioSynth.NeedsSpeed(firstSource) && VvvfAudioSynth.NeedsSpeed(secondSource),
    "unbinding one source preserves the other");
  UnityEngine.Object.Destroy(secondSource);
  int savedFrame=Time.frameCount;
  Time.frameCount=120; VvvfAudioSynth.SetSimulationSpeed(1f); Time.frameCount=savedFrame;
  Check(MotorFilter(secondSource)==null,"destroyed source state is pruned independently");
  var activeFilter=MotorFilter(vvvfSources[0]);
  var patternField=typeof(VvvfAudioSynth).GetField("m_pattern",BindingFlags.NonPublic|BindingFlags.Instance);
  settings.TrainVvvfPattern="hyundai-rotem-igbt";
  Check(((VvvfPattern)patternField.GetValue(activeFilter)).Id=="hyundai-rotem-igbt",
    "changing the train selector updates an already bound source");
  settings.TrainVvvfPattern=Setting.FollowDefaultVvvfPattern;
  Check(((VvvfPattern)patternField.GetValue(activeFilter)).Id=="fixture-vvvf",
    "restoring category inheritance updates an already bound source");
  CheckPackVvvfProfiles(settings,vvvfSources[0],vvvfTrainEngine1);
  Check(vvvfSources.All(source=>VvvfAudioSynth.NeedsSpeed(source)),
    "eligible sources use the existing pitch path without a DSP source budget");
  Check(Math.Abs(TestPitch(loadedPattern,35f,1f)-1f)<0.0001f
    &&Math.Abs(TestPitch(loadedPattern,35f,-1f)-1f)<0.0001f,"35 km/h is unity pitch for both curves");
  Check(TestPitch(loadedPattern,15f,1f)<1f&&TestPitch(loadedPattern,70f,1f)>1f,
    "pattern pitch decreases below and increases above the reference");
  for(int i=0;i<180;i++) { Time.frameCount++; VvvfAudioSynth.PublishSpeed(vvvfSources[0],35f/3.6f); }
  Check(VvvfAudioSynth.TryGetPitchRatio(vvvfSources[0],"FixtureVVVFTrain",vvvfTrainEngine1,out float ratio)
    &&Math.Abs(ratio-1f)<0.0001f,"source pitch reaches unity at the reference speed");
  Check(!VvvfAudioSynth.TryGetPitchRatio(vvvfSources[0],"OtherOwner",vvvfTrainEngine1,out _),
    "pooled source cannot apply another owner's pitch");
  Check(Mod.log.Messages.Any(message=>message.Contains("[VVVF pitch]")&&message.Contains("mode=logBands")),
    "pitch diagnostics identify pitch-band mode");
  var motionField=typeof(VvvfAudioSynth).GetField("m_motion",BindingFlags.NonPublic|BindingFlags.Instance);
  var motion=motionField.GetValue(activeFilter);
  var decelField=motion.GetType().GetField("IsDecelerating");
  var previousFrame=Time.frameCount; var previousDelta=Time.unscaledDeltaTime;
  Time.unscaledDeltaTime=1f/60f;
  for(int i=0;i<120;i++) { Time.frameCount++; VvvfAudioSynth.PublishSpeed(vvvfSources[0],30f-i*0.1f); }
  Check((bool)decelField.GetValue(motion),"VVVF recognizes sustained braking across render frames");
  for(int i=0;i<120;i++) { Time.frameCount++; VvvfAudioSynth.PublishSpeed(vvvfSources[0],18f+i*0.1f); }
  Check(!(bool)decelField.GetValue(motion),"VVVF returns to acceleration after braking");
  Time.frameCount=previousFrame; Time.unscaledDeltaTime=previousDelta;
  Check(Math.Abs(TestPitch(loadedPattern,17.5f,0f)-Math.Sqrt(0.5))<0.0001f
    &&Math.Abs(TestPitch(loadedPattern,17.5f,-1f)-Math.Sqrt(0.7))<0.0001f,
    "acceleration and deceleration pitch bands remain independent");
  settings.EnableVvvfDiagnostics=false;
  Time.frameCount++;
  VvvfAudioSynth.PublishSpeed(vvvfSources[0],25f);
  var elapsedField=motion.GetType().GetField("AccelAccumulatedDt");
  float elapsed=(float)elapsedField.GetValue(motion);
  VvvfAudioSynth.PublishSpeed(vvvfSources[0],25f);
  Check(Math.Abs((float)elapsedField.GetValue(motion)-elapsed)<0.0001f,
    "duplicate VVVF speed publications in one frame do not advance acceleration time");
  settings.EnableVvvfBeta=false; VvvfAudioSynth.RefreshBindings();
  Check(vvvfSources.All(source=>!VvvfAudioSynth.NeedsSpeed(source)),
    "disabling VVVF returns sources to normal pitch processing");
  settings.EnableVvvfBeta=true; VvvfAudioSynth.RefreshBindings();
  Time.frameCount++; VvvfAudioSynth.PublishSpeed(vvvfSources[0],20f);
  Check(VvvfAudioSynth.TryGetPitchRatio(vvvfSources[0],"FixtureVVVFTrain",vvvfTrainEngine1,out float restoredRatio)
    &&restoredRatio>1f,"reenabling VVVF restores the source pitch ratio");
  var remappedSource=new GameObject("VVVF remapped source").AddComponent<AudioSource>();
  remappedSource.clip=new AudioClip{name=vvvfTrainEngine1}; remappedSource.loop=true;
  SoundPlaybackHarmonyPatches.BindMotorVehicle(remappedSource,"FixtureVVVFTrain","Car",remappedSource.clip,vvvfTrainEngine1);
  Check(VvvfAudioSynth.NeedsSpeed(remappedSource),
    "vanilla rail engine uses detected vehicle category for VVVF even when audio category is remapped");
  var pitchSource=vvvfSources[0];
  SoundPlaybackHarmonyPatches.ForgetSource(pitchSource);
  pitchSource.pitch=0.8f; pitchSource.volume=0.42f;
  SoundPlaybackHarmonyPatches.BindMotorVehicle(pitchSource,"FixtureVVVFTrain","Train",pitchSource.clip,vvvfTrainEngine1);
  motion=motionField.GetValue(activeFilter);
  motion.GetType().GetMethod("Reset").Invoke(motion,null);
  Time.frameCount++; VvvfAudioSynth.PublishSpeed(pitchSource,35f/3.6f);
  SoundPlaybackHarmonyPatches.UpdateVehicleSpeed(pitchSource,1f,1.8f);
  float referencePitch=pitchSource.pitch, referenceVolume=pitchSource.volume;
  Time.frameCount++; VvvfAudioSynth.PublishSpeed(pitchSource,20f);
  SoundPlaybackHarmonyPatches.UpdateVehicleSpeed(pitchSource,1f,1.8f);
  Check(VvvfAudioSynth.TryGetPitchRatio(pitchSource,"FixtureVVVFTrain",vvvfTrainEngine1,out float highRatio)
    &&Math.Abs(pitchSource.pitch-referencePitch*highRatio)<0.001f,
    "source pitch uses the pattern instead of multiplying the ordinary speed pitch twice");
  Check(Math.Abs(pitchSource.volume-referenceVolume)<0.0001f,"VVVF pitch does not change source volume");
  float expectedPatternPitch=pitchSource.pitch;
  // Owned sources are updated only by Sound Tuner.
  SoundPlaybackHarmonyPatches.UpdateVehicleSpeed(pitchSource,1f,1.8f);
  Check(Math.Abs(pitchSource.pitch-expectedPatternPitch)<0.001f,
    "owned motor pitch remains stable across repeated updates");
  float oldPitch=settings.TrainPitch;
  float? referenceDifference=null;
  float? neutralPitch=null;
  float? lowPitch=null;
  foreach(float offset in new[]{-1f,0f,1f,5f})
  {
    settings.TrainPitch=offset;
    var pitchMotion=motionField.GetValue(MotorFilter(pitchSource));
    pitchMotion.GetType().GetMethod("Reset").Invoke(pitchMotion,null);
    Time.frameCount++; VvvfAudioSynth.PublishSpeed(pitchSource,35f/3.6f);
    SoundPlaybackHarmonyPatches.ApplyToSource(pitchSource);
    float atReference=pitchSource.pitch;
    Time.frameCount++; VvvfAudioSynth.PublishSpeed(pitchSource,20f);
    SoundPlaybackHarmonyPatches.ApplyToSource(pitchSource);
    float difference=pitchSource.pitch/atReference;
    if (!referenceDifference.HasValue) referenceDifference=difference;
    if (offset==-1f) lowPitch=atReference;
    if (offset==0f) neutralPitch=atReference;
    if (offset==1f) Check(neutralPitch.HasValue && atReference>neutralPitch.Value,
      "VVVF slider raises the complete pattern above neutral");
    Check(Math.Abs(difference-referenceDifference.Value)<0.001f && Math.Abs(pitchSource.pitch)<=3f,
      "VVVF slider preserves curve ratios at offset "+offset);
  }
  Check(neutralPitch.HasValue && lowPitch.HasValue && lowPitch.Value<neutralPitch.Value,
    "VVVF slider lowers the complete pattern below neutral");
  settings.EnableVvvfDiagnostics=false;
  int diagnosticStart=Mod.log.Messages.Count;
  settings.EnableVvvfBeta=false; settings.EnableVvvfBeta=true;
  Time.frameCount++; VvvfAudioSynth.PublishSpeed(pitchSource,15f);
  SoundPlaybackHarmonyPatches.ApplyToSource(pitchSource);
  Check(!Mod.log.Messages.Skip(diagnosticStart).Any(message=>message.Contains("[VVVF")),
    "VVVF diagnostic messages remain disabled during settings changes and playback");
  int quietCount=Mod.log.Messages.Count;
  Mod.DiagnosticInfo("diagnostic-test"); Mod.DiagnosticWarning("diagnostic-test");
  SoundPlaybackHarmonyPatches.StartPlaybackTrace(null);
  Check(Mod.log.Messages.Count==quietCount && !SoundPlaybackHarmonyPatches.PlaybackTraceActive,
    "disabled diagnostics neither log checks nor start playback tracing");
  settings.EnableVvvfDiagnostics=true;
  Mod.DiagnosticInfo("diagnostic-test");
  Check(Mod.log.Messages.Count==quietCount+1,"enabled diagnostics emit inspection messages");
  settings.EnableVvvfDiagnostics=false;
  settings.TrainPitch=oldPitch;
  SoundPlaybackHarmonyPatches.ForgetSource(pitchSource);
  settings.EnableVvvfBeta=false; VvvfAudioSynth.RefreshBindings();
  foreach(var source in vvvfSources)
  {
    VvvfAudioSynth.UnbindSource(source);
    UnityEngine.Object.Destroy(source);
  }
  // Verify Harmony now touches only per-source boundaries and the small owner-context transpiler.
  UnityEngine.Debug.Errors.Clear();
  SoundVolumeHarmonyPatches.Install();
  Check(UnityEngine.Debug.Errors.Count==0,"Harmony patch installation succeeds: "+string.Join(" | ",UnityEngine.Debug.Errors));
  string volumeOwner="Sound_Tuner.Volume";
  var onUpdate=typeof(Game.Audio.AudioManager).GetMethod("OnUpdate");
  var sync=typeof(Game.Audio.AudioManager).GetMethod("SyncAudioSources");
  var configure=typeof(Game.Audio.AudioManager).GetMethod("SetAudioSourceData");
  var updateSource=typeof(Game.Audio.AudioManager).GetMethod("UpdateAudioSource");
  var velocitySource=typeof(Game.Audio.AudioManager).GetMethod("UpdateAudioSourceByVelocity");
  var onInfo=HarmonyLib.Harmony.GetPatchInfo(onUpdate);
  var syncInfo=HarmonyLib.Harmony.GetPatchInfo(sync);
  var configureInfo=HarmonyLib.Harmony.GetPatchInfo(configure);
  var updateInfo=HarmonyLib.Harmony.GetPatchInfo(updateSource);
  var velocityInfo=HarmonyLib.Harmony.GetPatchInfo(velocitySource);
  Check(velocityInfo!=null && velocityInfo.Prefixes.Any(p=>p.owner==volumeOwner&&p.PatchMethod.Name=="BeforeVelocityUpdate")
    && velocityInfo.Postfixes.Any(p=>p.owner==volumeOwner&&p.PatchMethod.Name=="AfterVelocityUpdate"),
    "velocity pitch is restored and reapplied after the game write");
  Check(onInfo!=null&&onInfo.Transpilers.Count(p=>p.owner==volumeOwner)==1
    &&onInfo.Prefixes.Any(p=>p.owner==volumeOwner&&p.PatchMethod.Name=="BeginFrameContext")&&onInfo.Postfixes.All(p=>p.owner!=volumeOwner)
    &&onInfo.Finalizers.Any(p=>p.owner==volumeOwner&&p.PatchMethod.Name=="EndFrameContext"),"OnUpdate scopes the owner-context transpiler");
  Check(syncInfo==null||!syncInfo.Prefixes.Concat(syncInfo.Postfixes).Concat(syncInfo.Transpilers).Concat(syncInfo.Finalizers).Any(p=>p.owner==volumeOwner),"SyncAudioSources has no Sound Tuner patch");
  Check(configureInfo!=null&&configureInfo.Prefixes.Any(p=>p.owner==volumeOwner&&p.PatchMethod.Name=="BeforeSetAudioSourceData")
    &&configureInfo.Postfixes.Any(p=>p.owner==volumeOwner&&p.PatchMethod.Name=="AudioManagerPostfix"),"SetAudioSourceData uses typed per-source prefix/postfix");
  Check(updateInfo!=null&&updateInfo.Prefixes.Any(p=>p.owner==volumeOwner&&p.PatchMethod.Name=="BeforeUpdateAudioSource")
    &&updateInfo.Postfixes.Any(p=>p.owner==volumeOwner&&p.PatchMethod.Name=="Identify"),"UpdateAudioSource uses per-source baseline and owner binding");
  Check(typeof(SoundVolumeHarmonyPatches).GetMethod("BeforeSetAudioSourceData",BindingFlags.NonPublic|BindingFlags.Static).GetParameters().Length==1
    &&typeof(SoundVolumeHarmonyPatches).GetMethod("AudioManagerPostfix",BindingFlags.NonPublic|BindingFlags.Static).GetParameters().All(p=>p.ParameterType!=typeof(object[])),"hot path Harmony wrappers avoid object-array argument allocation");
  CheckNativeRailPlayback(settings,sys);
  var velocityTestSource=new GameObject("Velocity pitch test").AddComponent<AudioSource>();
  var velocityManager=new Game.Audio.AudioManager();
  velocityManager.UpdateAudioSourceByVelocity(velocityTestSource,0.73f,default(Game.Prefabs.VehicleAudioEffectData),0);
  Check(Math.Abs(velocityTestSource.pitch-0.73f)<0.001f,"unbound sources retain game velocity pitch");
  settings.EnableVvvfBeta=true;
  velocityTestSource.clip=new AudioClip{name=vvvfTrainEngine1}; velocityTestSource.loop=true;
  SoundPlaybackHarmonyPatches.BindVehicle(velocityTestSource,"FixtureVVVFTrain","Train",velocityTestSource.clip);
  velocityManager.UpdateAudioSourceByVelocity(velocityTestSource,1.75f,default(Game.Prefabs.VehicleAudioEffectData),0);
  Check(!VvvfAudioSynth.NeedsSpeed(velocityTestSource) && Math.Abs(velocityTestSource.pitch-1.75f)<0.001f,
    "native velocity processing remains unchanged for non-owned sources");
  SoundPlaybackHarmonyPatches.BindMotorVehicle(velocityTestSource,"FixtureVVVFTrain","Train",velocityTestSource.clip,vvvfTrainEngine1,true,true);
  Time.frameCount++; VvvfAudioSynth.PublishSpeed(velocityTestSource,15f);
  velocityManager.UpdateAudioSourceByVelocity(velocityTestSource,0.6f,default(Game.Prefabs.VehicleAudioEffectData),0);
  float firstVelocityPitch=velocityTestSource.pitch;
  velocityManager.UpdateAudioSourceByVelocity(velocityTestSource,1.75f,default(Game.Prefabs.VehicleAudioEffectData),0);
  Check(VvvfAudioSynth.NeedsSpeed(velocityTestSource) && Math.Abs(velocityTestSource.pitch-firstVelocityPitch)<0.0001f,
    "native motor replaces the final game velocity pitch through the installed Harmony hook");
  SoundPlaybackHarmonyPatches.OnSourceConfigured(velocityTestSource);
  Check(!VvvfAudioSynth.NeedsSpeed(velocityTestSource),"unresolved pooled source releases its previous motor binding");
  settings.EnableVvvfBeta=false;
  SoundPlaybackHarmonyPatches.ForgetSource(velocityTestSource);
  SoundVolumeHarmonyPatches.Uninstall();  // This root is unique for each test invocation and never points at authored/installed JSON.
  Check(root.StartsWith(Path.Combine(Environment.CurrentDirectory,"vvvf-"),StringComparison.OrdinalIgnoreCase),"isolated JSON fixture root under the workspace");
  var vt=typeof(VehicleSoundSystem);
  string index=Path.Combine(Mod.LocalSoundpacksPath,"AssetOverrides.json"),legacy=Path.Combine(Mod.LocalSoundpacksPath,"VehicleOverrides.json");
  VehicleSoundSystem.FlushAssetOverrides();
  File.WriteAllText(index,"{\"Version\":1,\"Entries\":{},\"UnknownExtension\":{\"value\":42}}");
  File.WriteAllText(legacy,"{\"Version\":1,\"Entries\":{\"Fixture\":{\"Sounds\":{\"clip\":\"user.ogg\"}}}}");
  byte[] legacyBytes=File.ReadAllBytes(legacy);
  object doc=Call(null,vt,"Read");
  VehicleSoundSystem.FlushAssetOverrides();
  for(int i=0;i<3;i++) Call(null,vt,"WriteDocument",doc);
  Check(!Directory.GetFiles(Mod.LocalSoundpacksPath,"*.bak").Any(),"migration and repeated writes create no backups");
  Check(File.ReadAllBytes(legacy).SequenceEqual(legacyBytes),"legacy original remains unchanged");
  Check(File.ReadAllText(index).Contains("UnknownExtension")&&File.ReadAllText(index).Contains("user.ogg"),"unknown fields and migrated user path preserved");
  byte[] before=File.ReadAllBytes(index); bool failed=false;
  using(var locked=new FileStream(index,FileMode.Open,FileAccess.Read,FileShare.None))
   try {Call(null,vt,"WriteDocument",doc);}catch(TargetInvocationException){failed=true;}
  Check(failed&&File.ReadAllBytes(index).SequenceEqual(before),"failed atomic replacement preserves prior document");
  Check(!Directory.GetFiles(Mod.LocalSoundpacksPath,"*.tmp").Any(),"failed and successful writes clean temporary files");
  // Real inventory/mapping/source functions, including an original key outside the fixed list.
  var origin=Activator.CreateInstance(vt.GetNestedType("Origin",BindingFlags.NonPublic));
  origin.GetType().GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(origin,"Subscribed");
   origin.GetType().GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(origin,"fixture-subscription");
  string key="fixture_custom_engine_loop",owner="FixtureSubway";
    Call(null,vt,"RegisterVehicleSlot",owner,origin,"Subway",new[]{"Subway/Electric"},new[]{key});
  var discoveredOriginal=new AudioClip{name="fixture_first_play_clip"};
  Check(VehicleSoundSystem.ObserveVehicleClip(owner,discoveredOriginal,out var foundCategory)&&foundCategory=="Subway","first playback registers original with owner classification");
    Call(null,vt,"RegisterVehicleSlot",owner,origin,"Subway",new[]{"Subway/Electric"},new[]{key});
  var inv=(System.Collections.IDictionary)vt.GetField("inventory",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
  var slot=inv[owner];var slotClips=(string[])slot.GetType().GetField("Clips").GetValue(slot);
  Check(slotClips.Contains("fixture_first_play_clip"),"later prefab registration preserves first-play originals");
  foreach(string pack in new[]{"A","B"}) {
   string file=Path.Combine(Mod.LocalSoundpacksPath,pack,"manifest.json");var json=Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file));
   ((Newtonsoft.Json.Linq.JArray)json["mappings"]).Add(new Newtonsoft.Json.Linq.JObject { ["category"]="Subway",["target"]=owner,["audioKey"]=key,["file"]="custom/Subway/custom.ogg" });File.WriteAllText(file,json.ToString());
  }
  settings.RefreshSoundpacks(); settings.SelectedSubwaySoundpack="A";sys.Tick();Complete(sys);
  Check(SoundpackMappingStore.ApplySoundpack("Subway","A"),"mixed common and exact-owner pack applies successfully");
  Check(SoundTunerSystem.TryResolveCustomClip("public_transportation_subway_engine_loop",out _),"target mapping does not discard common subway engine");
  Check(!Mod.log.Messages.Any(m=>m.Contains("Unsupported AudioClip key 'vehicle/")),"no vehicle key rejection during selection or restore");
  settings.RefreshSoundpacks();sys.Tick();Complete(sys);
  Check(SoundTunerSystem.TryResolveCustomClip("public_transportation_subway_engine_loop",out _),"refresh retains common subway engine with target rows");
   var loadingMappings=(Dictionary<string,string>)typeof(SoundTunerSystem).GetField("m_loadingMappings",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(sys);
   var loadedMapping=loadingMappings.First(pair=>File.Exists(pair.Value));
   Check(SoundTunerSystem.TryResolveCustomClip(loadedMapping.Key,out var loadedBeforeReload),"fixture mapping is loaded before ordinary reload");
   Check(SoundTunerSystem.TryGetActiveMappingPath(loadedMapping.Key,out string loadedPath)
    &&Path.GetFullPath(loadedPath)==Path.GetFullPath(loadedMapping.Value),"active clip diagnostics retain the exact mapped OGG path");
   int decodeRequestsBeforeReload=UnityWebRequestMultimedia.Requests.Count;
   SoundTunerSystem.RequestReload();sys.Tick();Complete(sys);
   Check(UnityWebRequestMultimedia.Requests.Count==decodeRequestsBeforeReload
    &&SoundTunerSystem.TryResolveCustomClip(loadedMapping.Key,out var loadedAfterReload)&&loadedAfterReload==loadedBeforeReload,
    "ordinary selection/rule reload reuses unchanged decoded OGG clips");
   int decodeRequestsBeforeRefresh=UnityWebRequestMultimedia.Requests.Count;
   File.WriteAllText(loadedMapping.Value,File.ReadAllText(loadedMapping.Value)+" replacement");
   settings.ReloadSounds=true;sys.Tick();Complete(sys);
   Check(UnityWebRequestMultimedia.Requests.Count>decodeRequestsBeforeRefresh
    &&SoundTunerSystem.TryResolveCustomClip(loadedMapping.Key,out var loadedAfterRefresh)&&loadedAfterRefresh!=loadedBeforeReload,
    "explicit Refresh decodes a replaced OGG at the same path");
    var removableMapping=loadingMappings.First(pair=>pair.Key=="public_transportation_subway_engine_loop");
    byte[] removableBytes=File.ReadAllBytes(removableMapping.Value);
    var removableOriginal=new AudioClip{name=removableMapping.Key};
    var removableSource=new AudioSource{clip=removableOriginal,loop=true,isPlaying=true};
    SoundPlaybackHarmonyPatches.ApplyToSource(removableSource);
    Check(removableSource.clip!=removableOriginal,"selected global mapping is active before removed-file refresh");
    try
    {
     File.Delete(removableMapping.Value);
     settings.ReloadSounds=true;sys.Tick();Complete(sys);
     Check(!SoundTunerSystem.TryResolveCustomClip(removableMapping.Key,out _)
       &&removableSource.clip==removableOriginal,
       "refresh removes a deleted OGG mapping and restores the original clip");
    }
    finally
    {
     File.WriteAllBytes(removableMapping.Value,removableBytes);
     settings.ReloadSounds=true;sys.Tick();Complete(sys);
     settings.SelectedSubwaySoundpack="A";sys.Tick();Complete(sys);
     SoundPlaybackHarmonyPatches.ForgetSource(removableSource);
    }
  var commonOriginal=new AudioClip{name="public_transportation_subway_engine_loop"};
  var commonSource=new AudioSource{clip=commonOriginal,loop=true,isPlaying=true};
  SoundPlaybackHarmonyPatches.ApplyToSource(commonSource);
  Check(commonSource.clip!=commonOriginal,"common subway AudioSource changes despite exact-owner rows");
  Check(VehicleSoundSystem.IsMappedVehicleClip(owner,key),"known engine slot remains eligible without loop flags");
    float previousSubwayVolume=settings.SubwayVolume;
   float previousSubwayPitch=settings.SubwayPitch;
    settings.SubwayVolume=50f;
    settings.SubwayPitch=2f;
   var vanilla=new AudioClip{name=key}; var src=new AudioSource{clip=vanilla,loop=true,isPlaying=true};
   int initialPlayCount=src.PlayCount;
   SoundPlaybackHarmonyPatches.BindVehicle(src,owner,"Subway",vanilla);var first=src.clip;
   Check(first!=vanilla&&src.isPlaying&&src.loop&&src.PlayCount==initialPlayCount+1
     &&Math.Abs(src.volume-0.5f)<0.0001f&&Math.Abs(src.pitch-1.5874f)<0.001f,
     "mapped clip swap preserves active loop while applying only its selected category gain and pitch");
  src.clip=vanilla;SoundPlaybackHarmonyPatches.OnSourceConfigured(src);SoundPlaybackHarmonyPatches.BindVehicle(src,owner,"Subway",vanilla);SoundPlaybackHarmonyPatches.RefreshTrackedAudioSources(false);
  Check(src.clip==first,"configuration then owner binding then frame refresh retains engine replacement");
  settings.SelectedSubwaySoundpack="B";sys.Tick();Complete(sys);Check(src.clip!=first&&src.clip!=vanilla,"subway engine A to B");
    SoundPlaybackHarmonyPatches.BindVehicle(src,"OtherCar","Car",vanilla);
   Check(src.clip==vanilla&&src.isPlaying&&src.loop&&Math.Abs(src.volume-1f)<0.0001f
     &&Math.Abs(src.pitch-1f)<0.001f,"pooled source restores original clip and does not carry prior Subway gain/pitch to another owner");
  SoundPlaybackHarmonyPatches.BindVehicle(src,owner,"Subway",vanilla);settings.SelectedSubwaySoundpack=Setting.DefaultPackId;sys.Tick();Complete(sys);Check(src.clip==vanilla,"subway engine default restores original");
    settings.SubwayVolume=previousSubwayVolume;
   settings.SubwayPitch=previousSubwayPitch;
  Check(commonSource.clip==commonOriginal,"Default restores common and exact-owner sources together");
    // Retain Tram/Subway behavior and verify key-specific Train and manifest-only BulletTrain routing.
  string tramEngineKey="public_transportation_tram_engine_loop",tramRollingKey="public_transportation_tram_car_loop";
  string subwayEngineKey="public_transportation_subway_engine_loop",subwayRollingKey="public_transportation_subway_car_loop";
   string trainEngine2="public_transportation_train_engine_loop2";
  foreach(string selectedPack in new[]{"A","B"})
  {
   string manifestPath=Path.Combine(Mod.LocalSoundpacksPath,selectedPack,"manifest.json");
   var manifest=Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(manifestPath));
   foreach(string category in new[]{"Tram","Subway"}) Directory.CreateDirectory(Path.Combine(Mod.LocalSoundpacksPath,selectedPack,category));
   string tramFolder=Path.Combine(Mod.LocalSoundpacksPath,selectedPack,"Tram");
   File.WriteAllText(Path.Combine(tramFolder,"tram-engine.ogg"),selectedPack+"-tram-engine");
   File.WriteAllText(Path.Combine(tramFolder,"tram-rolling.ogg"),selectedPack+"-tram-rolling");
   string subwayFolder=Path.Combine(Mod.LocalSoundpacksPath,selectedPack,"Subway");
    File.WriteAllText(Path.Combine(subwayFolder,"electric.ogg"),selectedPack+"-subway-electric");
    File.WriteAllText(Path.Combine(subwayFolder,"diesel.ogg"),selectedPack+"-subway-diesel");
     File.WriteAllText(Path.Combine(subwayFolder,"rolling.ogg"),selectedPack+"-subway-rolling");
    string trainFolder=Path.Combine(Mod.LocalSoundpacksPath,selectedPack,"Train");
    Directory.CreateDirectory(trainFolder);
     File.WriteAllText(Path.Combine(trainFolder,"electronic.ogg"),selectedPack+"-train-electronic");
     File.WriteAllText(Path.Combine(trainFolder,"diesel.ogg"),selectedPack+"-train-diesel");
     File.WriteAllText(Path.Combine(trainFolder,"wheel.ogg"),selectedPack+"-train-wheel");
      File.WriteAllText(Path.Combine(trainFolder,"fallback-engine.ogg"),selectedPack+"-fallback-engine");
      File.WriteAllText(Path.Combine(trainFolder,"fallback-wheel.ogg"),selectedPack+"-fallback-wheel");
       File.WriteAllText(Path.Combine(trainFolder,"unknown-engine.ogg"),selectedPack+"-unknown-engine");
      ((Newtonsoft.Json.Linq.JArray)manifest["mappings"]).Add(new Newtonsoft.Json.Linq.JObject
      { ["category"]="Train",["target"]="FixtureNoClipTrain",["audioKey"]="public_transportation_train_engine_loop1",
        ["slot"]="EngineLoop1",["file"]="Train/fallback-engine.ogg" });
      ((Newtonsoft.Json.Linq.JArray)manifest["mappings"]).Add(new Newtonsoft.Json.Linq.JObject
      { ["category"]="Train",["target"]="FixtureNoClipTrain",["audioKey"]="public_transportation_train_car_loop",
        ["slot"]="Rolling",["file"]="Train/fallback-wheel.ogg" });
       ((Newtonsoft.Json.Linq.JArray)manifest["mappings"]).Add(new Newtonsoft.Json.Linq.JObject
       { ["category"]="Train",["target"]="FixtureUnclassifiedTrain",["audioKey"]="public_transportation_train_engine_loop1",
         ["slot"]="EngineLoop1",["file"]="Train/unknown-engine.ogg" });
   manifest["sharedFiles"]=new Newtonsoft.Json.Linq.JObject
   {
    ["Tram/Engine"]="tram-engine.ogg",["Tram/Rolling"]="tram-rolling.ogg",
      ["Subway/Electric"]="Subway/electric.ogg",["Subway/Diesel"]="Subway/diesel.ogg",["Subway/Rolling"]="Subway/rolling.ogg",
       ["Train/ElectronicEngine"]="Train/electronic.ogg",["Train/DieselEngine"]="Train/diesel.ogg",
       ["Train/WheelTruck"]="Train/wheel.ogg"
   };
   File.WriteAllText(manifestPath,manifest.ToString());
  }
   string vanillaFallbackPack=Path.Combine(Mod.LocalSoundpacksPath,"C");
   Directory.CreateDirectory(vanillaFallbackPack);
    Directory.CreateDirectory(Path.Combine(vanillaFallbackPack,"Train"));
    File.WriteAllText(Path.Combine(vanillaFallbackPack,"Train","presence.ogg"),"fixture-presence");
   File.WriteAllText(Path.Combine(vanillaFallbackPack,"manifest.json"),new Newtonsoft.Json.Linq.JObject
   {
    ["name"]="VanillaFallback",
    ["version"]=1,
     ["mappings"]=new Newtonsoft.Json.Linq.JArray(
      new Newtonsoft.Json.Linq.JObject
      {
       ["category"]="Train",["target"]="FixtureNoClipVanillaTrain",["audioKey"]=trainEngine2,
       ["slot"]="EngineLoop2",["file"]="Train/missing-engine.ogg"
      },
      new Newtonsoft.Json.Linq.JObject
      {
       ["category"]="Train",["target"]="FixtureUnrelatedTrain",["audioKey"]="public_transportation_train_engine_loop1",
       ["slot"]="EngineLoop1",["file"]="Train/presence.ogg"
      }),
    ["assetRules"]=new Newtonsoft.Json.Linq.JArray(new Newtonsoft.Json.Linq.JObject
    {
     ["sourceKind"]="Subscribed",["subscriptionId"]="fixture-vanilla-subscription",
     ["assetId"]="fixture-vanilla-asset",["prefabName"]="FixtureNoClipVanillaTrain",["audioCategory"]="Train"
    })
   }.ToString());
  var tramOrigin=Activator.CreateInstance(vt.GetNestedType("Origin",BindingFlags.NonPublic));
  tramOrigin.GetType().GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(tramOrigin,"Subscribed");
  tramOrigin.GetType().GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(tramOrigin,"fixture-tram-subscription");
  Call(null,vt,"RegisterVehicleSlot","FixtureTram",tramOrigin,"Tram",new[]{"Tram/Engine","Tram/Rolling"},new[]{tramEngineKey,tramRollingKey});
  var subwayOrigin=Activator.CreateInstance(vt.GetNestedType("Origin",BindingFlags.NonPublic));
  subwayOrigin.GetType().GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(subwayOrigin,"Subscribed");
  subwayOrigin.GetType().GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(subwayOrigin,"fixture-subway-subscription");
   Call(null,vt,"RegisterVehicleSlot","FixtureSubway",subwayOrigin,"Subway",new[]{"Subway/Electric"},new[]{subwayEngineKey,subwayRollingKey});
   var trainElectricOrigin=Activator.CreateInstance(vt.GetNestedType("Origin",BindingFlags.NonPublic));
   trainElectricOrigin.GetType().GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(trainElectricOrigin,"Subscribed");
   trainElectricOrigin.GetType().GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(trainElectricOrigin,"fixture-train-electric-subscription");
   string trainEngine1="public_transportation_train_engine_loop1",trainRolling="public_transportation_train_car_loop";
    Call(null,vt,"RegisterVehicleSlot","FixtureTrainElectric",trainElectricOrigin,"Train",Array.Empty<string>(),new[]{trainEngine1,trainRolling});
   var trainDieselOrigin=Activator.CreateInstance(vt.GetNestedType("Origin",BindingFlags.NonPublic));
   trainDieselOrigin.GetType().GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(trainDieselOrigin,"Subscribed");
   trainDieselOrigin.GetType().GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(trainDieselOrigin,"fixture-train-diesel-subscription");
    Call(null,vt,"RegisterVehicleSlot","FixtureTrainDiesel",trainDieselOrigin,"Train",Array.Empty<string>(),new[]{trainEngine2,trainRolling});
   var trainFreightOrigin=Activator.CreateInstance(vt.GetNestedType("Origin",BindingFlags.NonPublic));
   trainFreightOrigin.GetType().GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(trainFreightOrigin,"Subscribed");
   trainFreightOrigin.GetType().GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(trainFreightOrigin,"fixture-train-freight-subscription");
    Call(null,vt,"RegisterVehicleSlot","FixtureTrainFreight",trainFreightOrigin,"Train",Array.Empty<string>(),new[]{trainEngine1,trainRolling});
    var bulletOrigin=Activator.CreateInstance(vt.GetNestedType("Origin",BindingFlags.NonPublic));
    bulletOrigin.GetType().GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(bulletOrigin,"Subscribed");
    bulletOrigin.GetType().GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(bulletOrigin,"fixture-bullet-subscription");
    bulletOrigin.GetType().GetField("Id",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(bulletOrigin,"fixture-bullet-asset");
    Call(null,vt,"RegisterVehicleSlot","FixtureBulletTrain",bulletOrigin,"Train",Array.Empty<string>(),new[]{trainEngine1,trainEngine2,trainRolling});
    var ordinaryTrainOrigin=Activator.CreateInstance(vt.GetNestedType("Origin",BindingFlags.NonPublic));
    ordinaryTrainOrigin.GetType().GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(ordinaryTrainOrigin,"Subscribed");
    ordinaryTrainOrigin.GetType().GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(ordinaryTrainOrigin,"fixture-ordinary-train-subscription");
    ordinaryTrainOrigin.GetType().GetField("Id",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(ordinaryTrainOrigin,"fixture-ordinary-train-asset");
    Call(null,vt,"RegisterVehicleSlot","FixtureOrdinaryTrain",ordinaryTrainOrigin,"Train",Array.Empty<string>(),new[]{trainEngine1,trainEngine2,trainRolling});
     var noClipTrainOrigin=Activator.CreateInstance(vt.GetNestedType("Origin",BindingFlags.NonPublic));
     noClipTrainOrigin.GetType().GetField("Kind",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(noClipTrainOrigin,"Subscribed");
     noClipTrainOrigin.GetType().GetField("Subscription",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(noClipTrainOrigin,"fixture-no-clip-train-subscription");
     Call(null,vt,"RegisterVehicleSlot","FixtureNoClipTrain",noClipTrainOrigin,"Train",Array.Empty<string>(),Array.Empty<string>());
 VehicleSoundSystem.SetVehicleElectricTraction("FixtureNoClipTrain",true);
      Call(null,vt,"RegisterVehicleSlot","FixtureNoClipVanillaTrain",noClipTrainOrigin,"Train",Array.Empty<string>(),Array.Empty<string>());
     Call(null,vt,"RegisterVehicleSlot","FixtureNoTargetTrain",noClipTrainOrigin,"Train",Array.Empty<string>(),Array.Empty<string>());
     Call(null,vt,"RegisterVehicleSlot","FixtureUnclassifiedTrain",noClipTrainOrigin,"Other",Array.Empty<string>(),Array.Empty<string>());
  settings.RefreshSoundpacks();
  settings.SelectedTramSoundpack="A";settings.TramEnginePack="B";settings.TramRollingPack="A";
   settings.SelectedSubwaySoundpack="A";settings.SubwayElectricPack="B";settings.SubwayDieselPack="A";settings.SubwayRollingPack="A";
    settings.SelectedTrainSoundpack="A";settings.TrainElectronicEnginePack="B";settings.TrainDieselEnginePack="A";settings.TrainWheelTruckPack="B";
    settings.SelectedBulletTrainSoundpack="B";
  sys.Tick();Complete(sys);
  Check(VehicleSoundSystem.SelectedVehiclePack("FixtureTram","Tram",tramEngineKey)=="B"
    &&VehicleSoundSystem.SelectedVehiclePack("FixtureTram","Tram",tramRollingKey)=="A",
    "Tram engine and rolling selectors remain independent");
   Check(VehicleSoundSystem.SelectedVehiclePack("FixtureSubway","Subway",subwayEngineKey)=="B"
     &&VehicleSoundSystem.SelectedVehiclePack("FixtureSubway","Subway",subwayRollingKey)=="A",
     "Subway engine and rolling selectors remain independent");
    Check(VehicleSoundSystem.SelectedVehiclePack("FixtureTrainElectric","Train",trainEngine1)=="B"
      &&VehicleSoundSystem.SelectedVehiclePack("FixtureTrainDiesel","Train",trainEngine2)=="A"
      &&VehicleSoundSystem.SelectedVehiclePack("FixtureTrainElectric","Train",trainRolling)=="B"
      &&VehicleSoundSystem.SelectedVehiclePack("FixtureTrainFreight","Train",trainRolling)=="B",
      "Train soundpack selection follows each observed native clip key, not vehicle group metadata");
    Check(VehicleSoundSystem.GetVehicleAudioCategory("FixtureBulletTrain","Train",trainEngine1)=="BulletTrain"
      &&VehicleSoundSystem.GetVehicleAudioCategory("FixtureBulletTrain","Train",trainEngine2)=="BulletTrain"
      &&VehicleSoundSystem.GetVehicleAudioCategory("FixtureBulletTrain","Train",trainRolling)=="BulletTrain"
      &&VehicleSoundSystem.GetVehicleAudioCategory("FixtureOrdinaryTrain","Train",trainEngine1)=="Train",
      "only the exact manifest-designated asset receives BulletTrain routing");
  // Exercise the same mapping and playback path with the category switch off.
  Directory.CreateDirectory(Path.Combine(Mod.LocalSoundpacksPath,"Overrides"));
  File.WriteAllText(Path.Combine(Mod.LocalSoundpacksPath,"Overrides","contract.ogg"),"fixture");
  Check(VehicleSoundSystem.SaveAssetAudioRule("FixtureTrainElectric","Auto",trainEngine1,"CustomOgg","Overrides/contract.ogg"),
    "explicit custom slot is saved");
  settings.EnableTrain=false; settings.TrainVolume=50f; settings.TrainPitch=1f;
  sys.Tick();Complete(sys);
  var contractOriginal=new AudioClip{name=trainEngine1};
  var contractSource=new AudioSource{clip=contractOriginal,loop=true,isPlaying=true,volume=0.8f,pitch=1f};
  SoundPlaybackHarmonyPatches.BindVehicle(contractSource,"FixtureTrainElectric","Train",contractOriginal);
  Check(contractSource.clip!=contractOriginal && Math.Abs(contractSource.volume-0.4f)<0.001f
    && Math.Abs(contractSource.pitch-(float)Math.Pow(2,4.0/12))<0.001f,
    "explicit custom, gain and pitch remain active with the category switch off");
  Check(VehicleSoundSystem.SaveAssetAudioRule("FixtureTrainElectric","Auto",trainEngine1,"GameOriginal",null),
    "explicit original slot is saved");
  settings.EnableTrain=true; sys.Tick();Complete(sys);
  SoundPlaybackHarmonyPatches.BindVehicle(contractSource,"FixtureTrainElectric","Train",contractOriginal);
  Check(contractSource.clip==contractOriginal,"explicit original wins over enabled category pack");
  VehicleSoundSystem.ClearAssetAudioRules("FixtureTrainElectric");
  settings.TrainVolume=100f;settings.TrainPitch=0f;sys.Tick();Complete(sys);
  var tramMappings=new Dictionary<string,string>();VehicleSoundSystem.AddMappings(tramMappings);
   Check(Path.GetFileName(tramMappings[VehicleSoundSystem.Key("FixtureSubway",subwayEngineKey)])=="electric.ogg"
     &&Path.GetFileName(tramMappings[VehicleSoundSystem.Key("FixtureSubway",subwayRollingKey)])=="rolling.ogg",
     "Subway engine and rolling selections resolve to separate OGG files");
   Check(tramMappings[VehicleSoundSystem.Key("FixtureTram",tramEngineKey)].EndsWith("Tram\\tram-engine.ogg",StringComparison.OrdinalIgnoreCase)
    &&tramMappings[VehicleSoundSystem.Key("FixtureTram",tramRollingKey)].EndsWith("Tram\\tram-rolling.ogg",StringComparison.OrdinalIgnoreCase),
    "Tram engine and rolling selectors resolve their separate OGG files");
    Check(tramMappings[VehicleSoundSystem.Key("FixtureTrainElectric",trainEngine1)].EndsWith("Train\\electronic.ogg",StringComparison.OrdinalIgnoreCase)
      &&tramMappings[VehicleSoundSystem.Key("FixtureTrainDiesel",trainEngine2)].EndsWith("Train\\diesel.ogg",StringComparison.OrdinalIgnoreCase)
      &&tramMappings[VehicleSoundSystem.Key("FixtureTrainElectric",trainRolling)].EndsWith("Train\\wheel.ogg",StringComparison.OrdinalIgnoreCase)
      &&tramMappings[VehicleSoundSystem.Key("FixtureBulletTrain",trainEngine1)].EndsWith("B\\custom\\BulletTrain\\custom.ogg",StringComparison.OrdinalIgnoreCase)
      &&tramMappings[VehicleSoundSystem.Key("FixtureBulletTrain",trainEngine2)].EndsWith("B\\custom\\BulletTrain\\custom.ogg",StringComparison.OrdinalIgnoreCase)
      &&tramMappings[VehicleSoundSystem.Key("FixtureBulletTrain",trainRolling)].EndsWith("B\\custom\\BulletTrain\\custom.ogg",StringComparison.OrdinalIgnoreCase)
      &&tramMappings[VehicleSoundSystem.BulletTrainFallbackKey("FixtureBulletTrain",trainEngine1)].EndsWith("Train\\electronic.ogg",StringComparison.OrdinalIgnoreCase)
      &&tramMappings[VehicleSoundSystem.BulletTrainFallbackKey("FixtureBulletTrain",trainEngine2)].EndsWith("Train\\diesel.ogg",StringComparison.OrdinalIgnoreCase)
      &&tramMappings[VehicleSoundSystem.BulletTrainFallbackKey("FixtureBulletTrain",trainRolling)].EndsWith("Train\\wheel.ogg",StringComparison.OrdinalIgnoreCase)
      &&tramMappings[VehicleSoundSystem.Key("FixtureOrdinaryTrain",trainEngine1)].EndsWith("Train\\electronic.ogg",StringComparison.OrdinalIgnoreCase),
      "all three BulletTrain mappings override only the designated owner and retain same-owner Train fallback");
     bool hasFallbackEngine=tramMappings.TryGetValue(VehicleSoundSystem.Key("FixtureNoClipTrain",trainEngine1),out string fallbackEngineFile);
     bool hasFallbackRolling=tramMappings.TryGetValue(VehicleSoundSystem.Key("FixtureNoClipTrain",trainRolling),out string fallbackRollingFile);
     Check(hasFallbackEngine&&fallbackEngineFile.EndsWith("Train\\fallback-engine.ogg",StringComparison.OrdinalIgnoreCase)
       &&hasFallbackRolling&&fallbackRollingFile.EndsWith("Train\\fallback-wheel.ogg",StringComparison.OrdinalIgnoreCase)
       &&!tramMappings.ContainsKey(VehicleSoundSystem.Key("FixtureNoTargetTrain",trainEngine1))
       &&tramMappings.ContainsKey(VehicleSoundSystem.Key("FixtureUnclassifiedTrain",trainEngine1)),
       "native-clip-free trains receive exact targets, including explicit category fallback for unknown prefabs");
     VehicleSoundSystem.SetVehicleElectricTraction("FixtureNoTargetTrain",true);
     var commonFallbackMappings=new Dictionary<string,string>(); VehicleSoundSystem.AddMappings(commonFallbackMappings);
     Check(commonFallbackMappings.ContainsKey(VehicleSoundSystem.Key("FixtureNoTargetTrain",trainEngine1))
       && !commonFallbackMappings.ContainsKey(VehicleSoundSystem.Key("FixtureNoTargetTrain",trainRolling)),
       "verified clip-free electric train uses the common engine pack without synthesizing rolling");
     VehicleSoundSystem.SetVehicleElectricTraction("FixtureNoTargetTrain",false);
     commonFallbackMappings.Clear(); VehicleSoundSystem.AddMappings(commonFallbackMappings);
      var vanillaEngine2Clip=new AudioClip{name=trainEngine2};
      VehicleSoundSystem.RememberVanillaFallbackClip("Train",trainEngine2,vanillaEngine2Clip);
       VehicleSoundSystem.RememberVanillaVehicleSpeedProfile("Train",trainEngine2,0f,80f,0.5f,2f,0.1f,0.9f);
      settings.TrainDieselEnginePack="C";
      sys.Tick();Complete(sys);
     var prefabSystem=sys.World.GetExistingSystemManaged<PrefabSystem>();
     var noClipPrefab=sys.EntityManager.New();prefabSystem.Prefabs[noClipPrefab]=new PrefabBase{name="FixtureNoClipTrain"};
     var noTargetPrefab=sys.EntityManager.New();prefabSystem.Prefabs[noTargetPrefab]=new PrefabBase{name="FixtureNoTargetTrain"};
     var unclassifiedPrefab=sys.EntityManager.New();prefabSystem.Prefabs[unclassifiedPrefab]=new PrefabBase{name="FixtureUnclassifiedTrain"};
      var vanillaFallbackPrefab=sys.EntityManager.New();prefabSystem.Prefabs[vanillaFallbackPrefab]=new PrefabBase{name="FixtureNoClipVanillaTrain"};
      var speedEffectPrefab=sys.EntityManager.New();
      var speedVehicleSfx=new Game.Prefabs.Effects.VehicleSFX
      {m_SpeedLimits=new Unity.Mathematics.float2(10f,50f),m_SpeedPitches=new Unity.Mathematics.float2(0.6f,1.6f),
       m_SpeedVolumes=new Unity.Mathematics.float2(0.1f,0.9f)};
      var speedSfx=new Game.Prefabs.Effects.SFX{m_AudioClip=new AudioClip{name=trainEngine1},TestVehicleSFX=speedVehicleSfx};
      prefabSystem.Prefabs[speedEffectPrefab]=new PrefabBase{name="FixtureTrainVehicleSfx",components=new List<object>{speedSfx}};
      sys.EntityManager.Set(noClipPrefab,new List<Game.Prefabs.Effect>{new Game.Prefabs.Effect{m_Effect=speedEffectPrefab}});
     var noClipEntity=sys.EntityManager.New();
     sys.EntityManager.Set(noClipEntity,new Game.Vehicles.Vehicle());
     sys.EntityManager.Set(noClipEntity,new Train());
       sys.EntityManager.Set(noClipEntity,new TrainNavigation{m_Speed=50f});
       sys.EntityManager.Set(noClipEntity,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(10f,0f,0f)});
     sys.EntityManager.Set(noClipEntity,new PrefabRef{m_Prefab=noClipPrefab});
     sys.EntityManager.Set(noClipEntity,new Game.Objects.Transform{m_Position=new Unity.Mathematics.float3(10,20,30)});
     var noTargetEntity=sys.EntityManager.New();
     sys.EntityManager.Set(noTargetEntity,new Game.Vehicles.Vehicle());
     sys.EntityManager.Set(noTargetEntity,new Train());
     sys.EntityManager.Set(noTargetEntity,new PrefabRef{m_Prefab=noTargetPrefab});
     sys.EntityManager.Set(noTargetEntity,new Game.Objects.Transform{m_Position=new Unity.Mathematics.float3(40,50,60)});
     var unclassifiedEntity=sys.EntityManager.New();
       sys.EntityManager.Set(unclassifiedEntity,new Game.Vehicles.Vehicle());
       sys.EntityManager.Set(unclassifiedEntity,new TrainNavigation{m_Speed=0f});
       sys.EntityManager.Set(unclassifiedEntity,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(0f,0f,0f)});
     sys.EntityManager.Set(unclassifiedEntity,new PrefabRef{m_Prefab=unclassifiedPrefab});
     sys.EntityManager.Set(unclassifiedEntity,new Game.Objects.Transform{m_Position=new Unity.Mathematics.float3(70,80,90)});
      var vanillaFallbackEntity=sys.EntityManager.New();
      sys.EntityManager.Set(vanillaFallbackEntity,new Game.Vehicles.Vehicle());
      sys.EntityManager.Set(vanillaFallbackEntity,new Train());
      sys.EntityManager.Set(vanillaFallbackEntity,new TrainNavigation{m_Speed=0f});
       sys.EntityManager.Set(vanillaFallbackEntity,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(0f,0f,0f)});
      sys.EntityManager.Set(vanillaFallbackEntity,new PrefabRef{m_Prefab=vanillaFallbackPrefab});
      sys.EntityManager.Set(vanillaFallbackEntity,new Game.Objects.Transform{m_Position=new Unity.Mathematics.float3(100,110,120)});
     sys.Tick();Complete(sys);
     var fallbackSources=UnityEngine.Object.FindObjectsOfType<AudioSource>()
       .Where(source=>source.gameObject!=null&&source.gameObject.name=="Sound Tuner vehicle fallback").ToArray();
      Check(fallbackSources.Length==4&&fallbackSources.All(source=>source.loop&&source.isPlaying&&source.spatialBlend==1f
       &&source.outputAudioMixerGroup!=null)
       &&fallbackSources.Any(source=>source.gameObject.transform.position.x==10&&source.gameObject.transform.position.z==30)
       &&fallbackSources.Any(source=>source.gameObject.transform.position.x==70&&source.gameObject.transform.position.z==90)
       &&fallbackSources.Any(source=>source.clip==vanillaEngine2Clip&&Math.Abs(source.volume)<0.0001f)
       ,
        "exact target rows create spatial loops, including vanilla-clip fallback when a target OGG is missing");
     var movingSources=fallbackSources.Where(source=>source.clip.name.StartsWith("fallback-",StringComparison.Ordinal)).ToArray();
      Check(movingSources.Length==2&&movingSources.All(source=>Math.Abs(source.volume-0.1f)<0.0001f
        &&Math.Abs(source.pitch-0.6f)<0.0001f),"VehicleSFX speed profile initializes fallback emitter gain and pitch at the train's current speed");
      var defaultProfileSource=fallbackSources.Single(source=>source.clip.name=="unknown-engine");
      var vanillaFallbackLoopSource=fallbackSources.Single(source=>source.clip==vanillaEngine2Clip);
       Check(Math.Abs(defaultProfileSource.volume)<0.0001f&&Math.Abs(defaultProfileSource.pitch-0.8f)<0.0001f
         &&Math.Abs(vanillaFallbackLoopSource.volume)<0.0001f&&Math.Abs(vanillaFallbackLoopSource.pitch-0.5f)<0.0001f,
         "no-profile and vanilla fallback emitters are silent at zero train speed");
     sys.EntityManager.Set(noClipEntity,new Game.Objects.Transform{m_Position=new Unity.Mathematics.float3(11,21,31)});
       sys.EntityManager.Set(noClipEntity,new TrainNavigation{m_Speed=0f});
       sys.EntityManager.Set(noClipEntity,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(50f,0f,0f)});
     // Other test AudioSources are bare mock objects. Enable only this GameObject's
     // synth without rebinding those objects through the global UI setting setter.
     var betaField=typeof(Setting).GetField("m_enableVvvfBeta",BindingFlags.NonPublic|BindingFlags.Instance);
     betaField.SetValue(settings,true);
     var fallbackEngineSource=movingSources.Single(source=>source.clip.name=="fallback-engine");
     VvvfAudioSynth.BindSource(fallbackEngineSource,"FixtureNoClipTrain","Train",trainEngine1,true);
     sys.Tick();
     var fallbackEngineFilter=MotorFilter(fallbackEngineSource);
     Check(fallbackEngineFilter!=null && Math.Abs((float)motionField.GetValue(fallbackEngineFilter).GetType().GetField("Speed").GetValue(motionField.GetValue(fallbackEngineFilter))-50f)<0.0001f,
       "fallback engine supplies actual Moving velocity to the VVVF synthesizer");
     betaField.SetValue(settings,false);
     VvvfAudioSynth.DisableAll();
     Check(movingSources.Length==2&&movingSources.All(source=>source.gameObject.transform.position.x==11&&source.gameObject.transform.position.z==31),
       "vehicle fallback sources follow their moving train entities");
      Check(movingSources.All(source=>Math.Abs(source.volume-0.9f)<0.0001f&&Math.Abs(source.pitch-1.6f)<0.0001f),
         "fallback emitter volume and pitch follow changes in actual Moving velocity");
        sys.EntityManager.Set(vanillaFallbackEntity,new TrainNavigation{m_Speed=0f});
        sys.EntityManager.Set(vanillaFallbackEntity,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(50f,0f,0f)});
       sys.Tick();
        Check(Math.Abs(vanillaFallbackLoopSource.volume-0.6f)<0.0001f&&Math.Abs(vanillaFallbackLoopSource.pitch-1.4375f)<0.0001f,
          "vanilla-clip fallback uses the cached SFX profile and actual Moving velocity, not TrainNavigation speed");
       sys.EntityManager.Set(unclassifiedEntity,new TrainNavigation{m_Speed=Game.Vehicles.VehicleUtils.MAX_TRAIN_SPEED});
       sys.EntityManager.Set(unclassifiedEntity,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(Game.Vehicles.VehicleUtils.MAX_TRAIN_SPEED,0f,0f)});
      sys.Tick();
       Check(Math.Abs(defaultProfileSource.volume-1f)<0.0001f&&Math.Abs(defaultProfileSource.pitch-1.25f)<0.0001f,
        "default fallback pitch and volume rise with speed when prefab VehicleSFX data is unavailable");
        sys.EntityManager.Set(noClipEntity,new TrainNavigation{m_Speed=50f});
        sys.EntityManager.Set(noClipEntity,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(0f,0f,0f)});
        sys.EntityManager.Set(vanillaFallbackEntity,new TrainNavigation{m_Speed=50f});
        sys.EntityManager.Set(vanillaFallbackEntity,new Game.Objects.Moving{m_Velocity=new Unity.Mathematics.float3(0f,0f,0f)});
       sys.Tick();
        Check(movingSources.All(source=>Math.Abs(source.volume)<0.0001f)&&Math.Abs(vanillaFallbackLoopSource.volume)<0.0001f,
         "custom and vanilla fallback loops become silent when their trains stop: "+string.Join(",",movingSources.Select(s=>s.volume))+" vanilla="+vanillaFallbackLoopSource.volume);
      sys.EntityManager.Data.Remove(noClipEntity);sys.EntityManager.Data.Remove(noTargetEntity);sys.EntityManager.Data.Remove(unclassifiedEntity);sys.EntityManager.Data.Remove(vanillaFallbackEntity);sys.Tick();
     Check(UnityEngine.Object.FindObjectsOfType<AudioSource>().All(source=>source.gameObject==null
       ||source.gameObject.name!="Sound Tuner vehicle fallback"),"vehicle fallback sources are removed when their entities disappear");
     var runtimeInventory=(System.Collections.IDictionary)vt.GetField("inventory",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
      runtimeInventory.Remove("FixtureNoClipTrain");runtimeInventory.Remove("FixtureNoClipVanillaTrain");runtimeInventory.Remove("FixtureNoTargetTrain");runtimeInventory.Remove("FixtureUnclassifiedTrain");
     SoundTunerSystem.RequestReload();sys.Tick();Complete(sys);
     Check(!VehicleSoundSystem.HasNoOriginalClipFallbackMappings(),"removing no-clip targets clears the synthetic fallback scan gate");
    var beforeBulletToggle=new Dictionary<string,string>();VehicleSoundSystem.AddMappings(beforeBulletToggle);
    settings.EnableBulletTrain=false;sys.Tick();Complete(sys);
    settings.TrainDieselEnginePack="C";sys.Tick();Complete(sys);
    var disabledBulletMappings=new Dictionary<string,string>();VehicleSoundSystem.AddMappings(disabledBulletMappings);
    string designatedKey=VehicleSoundSystem.Key("FixtureBulletTrain",trainEngine1);
    Check(VehicleSoundSystem.GetVehicleAudioCategory("FixtureBulletTrain","Train",trainEngine1)=="BulletTrain"
      &&disabledBulletMappings.TryGetValue(designatedKey,out string disabledPath)
      &&beforeBulletToggle.TryGetValue(designatedKey,out string previousPath) && disabledPath==previousPath,
      "disabling BulletTrain preserves classification and loaded mappings for independent controls");
        settings.EnableBulletTrain=true;sys.Tick();Complete(sys);
    var bulletOriginal=new AudioClip{name=trainEngine1};
    var bulletSource=new AudioSource{clip=bulletOriginal,volume=0.4f,pitch=0.9f,loop=true,isPlaying=true};
    settings.BulletTrainVolume=50f;
    SoundPlaybackHarmonyPatches.BindVehicle(bulletSource,"FixtureBulletTrain","Train",bulletOriginal);
    Check(SoundTunerSystem.TryResolveCustomClip(VehicleSoundSystem.Key("FixtureBulletTrain",trainEngine1),out var activeBulletClip)
      &&bulletSource.clip==activeBulletClip
      &&bulletSource.isPlaying&&bulletSource.loop&&Math.Abs(bulletSource.volume-0.2f)<0.0001f
      &&Math.Abs(bulletSource.pitch-0.9f)<0.0001f,
      "designated BulletTrain custom audio applies with its own gain and preserves live playback state");
    var activeClips=(Dictionary<string,AudioClip>)typeof(SoundTunerSystem).GetField("s_activeClips",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
    string bulletKey=VehicleSoundSystem.Key("FixtureBulletTrain",trainEngine1);
    AudioClip bulletCustom=activeClips[bulletKey];
    activeClips.Remove(bulletKey);
    var fallbackSource=new AudioSource{clip=new AudioClip{name=trainEngine1},volume=0.4f,pitch=0.9f,loop=true,isPlaying=true};
    SoundPlaybackHarmonyPatches.BindVehicle(fallbackSource,"FixtureBulletTrain","Train",fallbackSource.clip);
    Check(fallbackSource.clip==activeClips[VehicleSoundSystem.BulletTrainFallbackKey("FixtureBulletTrain",trainEngine1)]
      &&fallbackSource.isPlaying&&fallbackSource.loop,
      "missing/failed BulletTrain decoding falls back to the same owner's Train OGG without stopping playback");
    activeClips[bulletKey]=bulletCustom;
    string bulletFallbackKey=VehicleSoundSystem.BulletTrainFallbackKey("FixtureBulletTrain",trainEngine1);
    AudioClip trainFallback=activeClips[bulletFallbackKey];
    activeClips.Remove(bulletKey);activeClips.Remove(bulletFallbackKey);
    var vanillaFallback=new AudioClip{name=trainEngine1};
    var vanillaFallbackSource=new AudioSource{clip=vanillaFallback,isPlaying=true,loop=true};
    SoundPlaybackHarmonyPatches.BindVehicle(vanillaFallbackSource,"FixtureBulletTrain","Train",vanillaFallback);
    Check(vanillaFallbackSource.clip==vanillaFallback&&vanillaFallbackSource.isPlaying&&vanillaFallbackSource.loop,
      "when neither BulletTrain nor same-owner Train OGG is available, vanilla playback continues");
    activeClips[bulletKey]=bulletCustom;activeClips[bulletFallbackKey]=trainFallback;
    settings.SelectedBulletTrainSoundpack=Setting.DefaultPackId;settings.BulletTrainVolume=100f;sys.Tick();Complete(sys);
    Check(VehicleSoundSystem.GetVehicleAudioCategory("FixtureBulletTrain","Train",trainEngine1)=="Train"
      &&VehicleSoundSystem.SelectedVehiclePack("FixtureBulletTrain","Train",trainEngine1)=="B",
      "without a selected BulletTrain manifest rule the designated asset returns to its Train slot selection");
  var tramEngineOriginal=new AudioClip{name=tramEngineKey};
  var tramEngineSource=new AudioSource{clip=tramEngineOriginal,volume=0.4f,pitch=0.9f,loop=true,isPlaying=true};
  SoundPlaybackHarmonyPatches.BindVehicle(tramEngineSource,"FixtureTram","Tram",tramEngineOriginal);
  Check(tramEngineSource.clip!=tramEngineOriginal&&tramEngineSource.isPlaying&&tramEngineSource.loop
    &&!tramEngineSource.mute&&tramEngineSource.enabled&&Math.Abs(tramEngineSource.volume-0.4f)<0.0001f
    &&Math.Abs(tramEngineSource.pitch-0.9f)<0.0001f,
    "Tram engine replacement preserves playback state and values");
  var tramRollingOriginal=new AudioClip{name=tramRollingKey};
  var tramRollingSource=new AudioSource{clip=tramRollingOriginal,volume=0.35f,pitch=1.1f,loop=true,isPlaying=true};
  SoundPlaybackHarmonyPatches.BindVehicle(tramRollingSource,"FixtureTram","Tram",tramRollingOriginal);
  Check(tramRollingSource.clip!=tramRollingOriginal&&tramRollingSource.isPlaying&&tramRollingSource.loop
    &&!tramRollingSource.mute&&tramRollingSource.enabled&&Math.Abs(tramRollingSource.volume-0.35f)<0.0001f
    &&Math.Abs(tramRollingSource.pitch-1.1f)<0.0001f,
    "Tram rolling replacement preserves playback state and values");
   settings.SelectedTrainArrivalSoundpack="B";sys.Tick();Complete(sys);
   Call(sys,typeof(SoundTunerSystem),"OnGameLoadingComplete",
       Colossal.Serialization.Entities.Purpose.LoadGame,Game.GameMode.Game);
 // Verify no changes to fare gate logic or vanilla train skiplines.
  var em=sys.EntityManager;var prefab=em.New();em.Set(prefab,new PublicTransportVehicleData{m_TransportType=TransportType.Train});
  var route=em.New();var w1=em.New();var w2=em.New();var stop=em.New();
  var station=em.New();var stationPrefab=em.New();em.Set(station,new PrefabRef{m_Prefab=stationPrefab});em.Set(stationPrefab,new PublicTransportStationData());
  sys.World.GetExistingSystemManaged<PrefabSystem>().Prefabs[stationPrefab]=new PrefabBase{name="ExactStation"};
  em.Set(station,new Game.Objects.Transform{m_Position=new Unity.Mathematics.float3(88,0,99)});
  em.Set(stop,new TransportStop());em.Set(stop,new Game.Common.Owner{m_Owner=station});em.Set(stop,new Game.Objects.Transform{m_Position=new Unity.Mathematics.float3(12,3,45)});
  em.Set(w2,new Connected{m_Connected=stop});em.Set(route,new List<RouteWaypoint>{new RouteWaypoint{m_Waypoint=w1},new RouteWaypoint{m_Waypoint=w2}});
  var train=em.New();em.Set(train,new PrefabRef{m_Prefab=prefab});em.Set(train,new CurrentRoute{m_Route=route});em.Set(train,new Game.Common.Target{m_Target=w1});em.Set(train,new PublicTransport{m_State=PublicTransportFlags.EnRoute});
  var sources=(List<AudioSource>)typeof(SoundTunerSystem).GetField("s_arrivalSources",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
  Action<bool,bool> state=(arriving,boarding)=>em.Set(train,new PublicTransport{m_State=PublicTransportFlags.EnRoute|(arriving?PublicTransportFlags.Arriving:0)|(boarding?PublicTransportFlags.Boarding:0)});
   int commonQueriesBefore=em.Queries;long commonVisitsBefore=em.EntitiesVisited;
   sys.Tick();Console.WriteLine("ARRIVAL common-event active queries="+(em.Queries-commonQueriesBefore)+" candidate_entities="+(em.EntitiesVisited-commonVisitsBefore));
   Check(sources.Count==0,"ECS initial observation silent");
  em.Set(train,new Game.Common.Target{m_Target=w2});sys.Tick();Check(sources.Count==0,"waypoint changes do not play distant station jingle");
  state(true,false);sys.Tick();Check(sources.Count==1,"game arrival transition plays scheduled station jingle");
  var played=sources.Last();
  int jinglePlays=played.PlayCount;int jingleRequests=UnityWebRequestMultimedia.Requests.Count;
  foreach(float percent in new[]{0f,50f,100f,150f,200f})
  { settings.TrainArrivalVolume=percent;settings.Apply();sys.Tick();Check(Math.Abs(played.volume-Math.Min(1f,percent/100f))<0.0001f,"active jingle volume "+percent); }
  Check(played.PlayCount==jinglePlays&&UnityWebRequestMultimedia.Requests.Count==jingleRequests,"jingle volume neither replays nor reloads");
  settings.TrainArrivalVolume=100f;
Check(played.gameObject.transform.position.x==88&&played.gameObject.transform.position.z==99&&played.outputAudioMixerGroup!=null,"emitter uses verified station position and mixer");
  Check(played.rolloffMode==AudioRolloffMode.Linear&&played.spatialBlend==1,"finite linear attenuation configured for spatial audio");
  sys.Tick();state(false,false);sys.Tick();state(true,false);sys.Tick();Check(sources.Count==1,"same visit and repeated Arriving transitions do not replay");
  state(false,false);em.Set(train,new Game.Common.Target{m_Target=w1});sys.Tick();em.Set(train,new Game.Common.Target{m_Target=w2});sys.Tick();state(true,false);sys.Tick();Check(sources.Count==2,"later station revisit can replay");
  var w3=em.New();em.GetBuffer<RouteWaypoint>(route,true).Add(new RouteWaypoint{m_Waypoint=w3});state(false,false);em.Set(train,new Game.Common.Target{m_Target=w3});sys.Tick();state(true,false);sys.Tick();Check(sources.Count==2,"unresolved stop cannot emit");
  em.Set(w3,new Connected{m_Connected=stop});sys.Tick();Check(sources.Count==3,"late connection resolves within current arrival");
  var w4=em.New();em.GetBuffer<RouteWaypoint>(route,true).Add(new RouteWaypoint{m_Waypoint=w4});state(false,false);em.Set(train,new Game.Common.Target{m_Target=w4});sys.Tick();state(true,false);sys.Tick();em.Set(w4,new Connected{m_Connected=stop});state(true,true);sys.Tick();Check(sources.Count==3,"boarding cancels delayed pre-boarding announcement");
  var orphan=em.New();em.Set(orphan,new TransportStop());em.Set(orphan,new Game.Objects.Transform{m_Position=new Unity.Mathematics.float3(1,1,1)});object[] args={train,orphan,route,"Approaching",null};
  Check(!(bool)Call(sys,typeof(SoundTunerSystem),"PlayArrival",args)&&((string)args[4]).StartsWith("station-owner-unresolved"),"orphan stop Transform is not sufficient for playback");
  args[1]=stop;
  var maps=(Dictionary<string,string>)typeof(SoundTunerSystem).GetField("m_loadingMappings",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(sys);
   string exact=SoundpackCatalog.EffectKey("TrainArrival","ExactStation","Approaching",true);maps[exact]="invalid-file.ogg";
   var arrivalActiveClips=(Dictionary<string,AudioClip>)typeof(SoundTunerSystem).GetField("s_activeClips",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
   arrivalActiveClips.Remove(exact);int countBefore=sources.Count;
  Check((bool)Call(sys,typeof(SoundTunerSystem),"PlayArrival",args)&&sources.Count==countBefore,"failed exact station mapping blocks common jingle");maps.Remove(exact);
   settings.SelectedTrainArrivalSoundpack=Setting.DefaultPackId;sys.Tick();Complete(sys);int queries=em.Queries;long visits=em.EntitiesVisited;sys.Tick();
   Console.WriteLine("ARRIVAL default disabled queries="+(em.Queries-queries)+" candidate_entities="+(em.EntitiesVisited-visits));
   Check(em.Queries==queries&&sources.Count==0&&!played.isPlaying,"default stops jingles and ECS searches");
   int arrivalLogStart=Mod.log.Messages.Count;
   Call(sys,typeof(SoundTunerSystem),"ReportArrivalFailure","station-owner-unresolved",train,w1,stop,route);
   Call(sys,typeof(SoundTunerSystem),"ReportArrivalFailure","station-owner-unresolved",train,w2,stop,route);
   Check(Mod.log.Messages.Count==arrivalLogStart,"station owner failures are not synchronously logged per event");
   settings.EnableVvvfDiagnostics=true;
   Call(sys,typeof(SoundTunerSystem),"FlushArrivalDiagnostics",true);
   Check(Mod.log.Messages.Skip(arrivalLogStart).Count(m=>m.Contains("[Arrival skipped] count=2 reason=station-owner-unresolved"))==1,
     "station owner failures are summarized with a count and sample context");
   settings.EnableVvvfDiagnostics=false;
     
  }
}
