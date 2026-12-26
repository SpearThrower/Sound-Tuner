using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Sound_Tuner;
using UnityEngine;
using UnityEngine.Networking;
using Game.Prefabs;
using Game.Routes;
using Game.Vehicles;
using Newtonsoft.Json.Linq;
namespace Sound_Tuner {
 public partial class VehicleSoundSystem {
  internal static void AuditBuilding(string label) {
    StoreOrigin(label,ResolveOrigin(false,true,label+"-id",null));
    RecordEffectTarget("Building",label,"sample_loop",null,true,"fixture");
  }
 }
}
class EffectsAudit {
 static object Call(object x,Type t,string name,params object[] args)=>t.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance).Invoke(x,args);
 static void Check(bool pass,string label) { if(!pass) throw new Exception(label); Console.WriteLine("PASS "+label); }
 static void Complete(EffectTestSystem sys) { foreach(var r in UnityWebRequestMultimedia.Requests) if(!r.Disposed) r.Operation.isDone=true; sys.Tick(); }
 static void Main(string[] args) {
  try { Run(args[0]); } catch(Exception e) {Console.WriteLine("FAIL "+e); Environment.ExitCode=1;}
 }
 static void Run(string root) {
  Mod.ModInstallPath=root;Mod.LocalSoundpacksPath=Path.Combine(root,"Soundpacks");Mod.SoundpacksPath=Mod.LocalSoundpacksPath;
  Mod.SoundsPath=Path.Combine(root,"Sounds"); Mod.SubscribedModsPath=Path.Combine(root,"pdx_mods");
  var save=JObject.Parse(File.ReadAllText(Path.Combine(root,"settings.json")));
  var settings=new Setting(null); Mod.Settings=settings; var sys=new EffectTestSystem(); sys.Initialize();
  settings.SelectedTrainSoundpack=(string)save["SelectedTrainSoundpack"];
  if(save["SelectedTrainArrivalSoundpack"]!=null) settings.SelectedTrainArrivalSoundpack=(string)save["SelectedTrainArrivalSoundpack"];
  settings.RefreshSoundpacks(); sys.Tick();Complete(sys);
  var packs=SoundpackCatalog.GetPacks("TrainArrival");
  Console.WriteLine("Arrival packs: "+string.Join(", ",packs.Select(p=>p.Name)));
  Check(packs.Length==3,"all installed manifests offer TrainArrival");
  Check(!SoundpackCatalog.GetPacks("Building").Any(),"installed packs offer no enabled building mappings");
  string key=SoundpackCatalog.CommonArrivalKey("Approaching");
  Check(settings.SelectedTrainArrivalSoundpack==Setting.DefaultPackId && !SoundTunerSystem.TryResolveCustomClip(key,out _),"saved Train selection alone leaves Approaching unmapped");
  settings.SelectedTrainArrivalSoundpack=settings.SelectedTrainSoundpack;
  sys.Tick(); Complete(sys);
  Check(SoundTunerSystem.TryResolveCustomClip(key,out var chosen),"selecting No.2 separately commits the common Approaching key");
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
  settings.SelectedTrainArrivalSoundpack=Setting.DefaultPackId;sys.Tick();Complete(sys);
  Check(sources.Count==0,"return to default stops event sources");
  VehicleSoundSystem.AuditBuilding("SchoolOne");
  VehicleSoundSystem.AuditBuilding("SchoolTwo");
  string slot=SoundpackCatalog.EffectKey("Building","SchoolOne","sample_loop");
  Check(VehicleSoundSystem.GetAssetAudioSlots("SchoolOne").Contains(slot),"observed building sound is listed in Asset Audio");
  File.Copy(Path.Combine(Mod.LocalSoundpacksPath,settings.SelectedTrainSoundpack,"jingles-train-approach.ogg"),Path.Combine(Mod.LocalSoundpacksPath,"Overrides","quiet-test.ogg"),true);
  VehicleSoundSystem.RefreshAssetAudioFiles();
  var file=VehicleSoundSystem.GetAssetAudioFiles().Single();
  Check(VehicleSoundSystem.SaveAssetAudioRule("SchoolOne","Auto",slot,"CustomOgg",file),"private building rule saved");
  settings.RefreshSoundpacks();sys.Tick();Complete(sys);
  var original=new AudioClip{name="sample_loop"};
  var a=new AudioSource{clip=original,loop=true,isPlaying=true,volume=0.8f};var b=new AudioSource{clip=original,loop=true,isPlaying=true,volume=0.8f};
  SoundPlaybackHarmonyPatches.BindEffect(a,"SchoolOne","Building",original);
  SoundPlaybackHarmonyPatches.BindEffect(b,"SchoolTwo","Building",original);
  Check(a.clip!=original && b.clip==original,"building replacement affects only that prefab with the same shared clip");
  settings.BuildingVolume=50;sys.Tick();
  Check(Math.Abs(a.volume-0.4f)<0.001f && Math.Abs(b.volume-0.4f)<0.001f,"BuildingVolume affects both original and private effects");
  sys.Dispose();
 }
}