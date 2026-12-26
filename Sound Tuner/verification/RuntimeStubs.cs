using System;
using System.Collections.Generic;
using System.Linq;
namespace UnityEngine
{
    public class Object
    {
        internal static readonly List<Object> Objects = new();
        private readonly int m_instanceID;
        public string name;
        public bool Destroyed;
        public Object() { m_instanceID=Objects.Count+1; Objects.Add(this); }
        public int GetInstanceID() => m_instanceID;
        public static T[] FindObjectsOfType<T>() where T : Object => Objects.OfType<T>().Where(o => !o.Destroyed).ToArray();
        public static T FindObjectOfType<T>() where T : Object => Objects.OfType<T>().FirstOrDefault(o => !o.Destroyed);
        public static void Destroy(Object o) { if (o != null) o.Destroyed = true; }
        public static bool operator ==(Object a, Object b) => ReferenceEquals(a,b) || (ReferenceEquals(a,null) && b?.Destroyed == true) || (ReferenceEquals(b,null) && a?.Destroyed == true);
        public static bool operator !=(Object a, Object b) => !(a == b);
        public override bool Equals(object o) => ReferenceEquals(this,o);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }
    public enum AudioDataLoadState { Loaded, Failed }
    public enum AudioType { OGGVORBIS }
    public class AudioClip : Object
    {
        public float length = 10;
        public int samples = 441000, channels = 2, frequency = 44100;
        public AudioDataLoadState loadState = AudioDataLoadState.Loaded;
        public float TestSampleValue = 0.25f;
        public bool CanReadData = true;
        public void LoadAudioData() {}
        public bool GetData(float[] data,int offsetSamples)
        {
            if(!CanReadData) return false;
            for(int i=0;i<data.Length;i++) data[i]=TestSampleValue;
            return true;
        }
    }
    public class AudioSource : Component
    {
        public AudioClip clip;
        public float volume = 1, time; public float pitch { get; set; } = 1;
        public bool enabled=true, mute, loop, isPlaying;
        public int PlayCount;
        public bool playOnAwake; public float spatialBlend,minDistance,maxDistance,dopplerLevel,spread; public int priority; public AudioRolloffMode rolloffMode; public UnityEngine.Audio.AudioMixerGroup outputAudioMixerGroup;
        public bool isActiveAndEnabled => enabled && !Destroyed;
  public void Stop() {isPlaying=false;}
        public void Play() { isPlaying = true; PlayCount++; }
    }
    public static class Time { public static float realtimeSinceStartup; public static float unscaledTime; public static int frameCount; public static float unscaledDeltaTime=1f/60f; }
    public static class Random
    {
        public static int Calls;
        public static float Range(float min, float max) { Calls++; return min + (max-min)*0.37f; }
    }
    public static class Mathf
    {
        public static bool Approximately(float a, float b) => Math.Abs(a-b) < 0.00001f;
        public static float Clamp(float v, float min, float max) => Math.Max(min,Math.Min(max,v));
        public static float Clamp01(float v) => Clamp(v,0,1);
        public static float Abs(float v) => Math.Abs(v);
        public static float Min(float a,float b) => Math.Min(a,b);
        public static float Exp(float v) => (float)Math.Exp(v);
        public static float Max(float a, float b) => Math.Max(a,b);
        public static float Pow(float a, float b) => (float)Math.Pow(a,b);
        public static float Sqrt(float value) => (float)Math.Sqrt(value);
        public static int FloorToInt(float value) => (int)Math.Floor(value);
        public static float Lerp(float a,float b,float t) => a+(b-a)*Clamp01(t);
    }
    public static class Debug
    {
        public static void Log(object o) {}
        public static void LogWarning(object o) {}
        public static readonly List<string> Errors=new();
        public static void LogError(object o) { Errors.Add(o is Exception e ? e.GetType().FullName+": "+e.Message : o?.GetType().FullName+": "+o); }
    }
}
namespace UnityEngine.Networking
{
    public class UnityWebRequestAsyncOperation { public bool isDone; }
    public class DownloadHandlerAudioClip
    {
        public bool streamAudio;
        public static UnityEngine.AudioClip GetContent(UnityWebRequest request) => request.Clip;
    }
    public class UnityWebRequest : IDisposable
    {
        public enum Result { Success, ConnectionError }
        public Result result;
        public string error = "simulated invalid OGG";
        public object downloadHandler = new DownloadHandlerAudioClip();
        public UnityWebRequestAsyncOperation Operation = new();
        public UnityEngine.AudioClip Clip = new();
        public bool Disposed;
        public UnityWebRequestAsyncOperation SendWebRequest() => Operation;
        public void Dispose() { Disposed = true; }
    }
    public static class UnityWebRequestMultimedia
    {
        public static readonly List<UnityWebRequest> Requests = new();
        public static UnityWebRequest GetAudioClip(string uri, UnityEngine.AudioType type)
        {
            var r = new UnityWebRequest(); Requests.Add(r); return r;
        }
    }
}
namespace Game
{
    public enum GameMode { Game, Menu }
    public class GameSystemBase
    {
        public Unity.Entities.World World=new Unity.Entities.World();
        public Unity.Entities.EntityManager EntityManager=>World.EntityManager;
        protected Unity.Entities.EntityQuery GetEntityQuery(Unity.Entities.EntityQueryDesc desc)=>EntityManager.CreateEntityQuery(desc);
        protected Unity.Entities.EntityQuery GetEntityQuery(params Unity.Entities.ComponentType[] components)=>new Unity.Entities.EntityQuery(EntityManager,components);
        protected virtual void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose,GameMode mode) {}
        protected virtual void OnCreate() {}
        protected virtual void OnUpdate() {}
        protected virtual void OnDestroy() {}
    }
}
namespace Sound_Tuner
{
    public static class Mod
    {
        public static Setting Settings; public static bool IsLoadingSettings;
        public static string ModInstallPath, LocalSoundpacksPath, SoundpacksPath, SoundsPath, SubscribedModsPath;
        public static Logger log = new();
        internal static bool DiagnosticsEnabled => Settings?.EnableVvvfDiagnostics == true;
        internal static void DiagnosticInfo(string message) { if (DiagnosticsEnabled) log.Info(message); }
        internal static void DiagnosticWarning(string message) { if (DiagnosticsEnabled) log.Warn(message); }
        internal static void DiagnosticError(string message) { if (DiagnosticsEnabled) log.Error(message); }
    }
    public class Logger
    {
        public readonly System.Collections.Generic.List<string> Messages = new();
        public void Info(string s) { Messages.Add(s); }
        public void Warn(string s) { Messages.Add(s); }
        public void Error(string s) { Messages.Add(s); }
    }
}
namespace Colossal.IO.AssetDatabase
{
    public class FileLocationAttribute : System.Attribute { public FileLocationAttribute(string value) {} }
}
namespace Game.Modding
{
    public interface IMod {}
    public class ModSetting
    {
        public ModSetting(IMod mod) {}
        public virtual void SetDefaults() {}
        public virtual void Apply() {}
        public string GetOptionGroupLocaleID(string s)=>s; public string GetOptionLabelLocaleID(string s)=>s; public string GetOptionDescLocaleID(string s)=>s;
        public int Saves;
        public void ApplyAndSave() { Saves++; Apply(); }
    }
}
namespace Game.UI { public static class Unit { public const string kFloatTwoFractions="float"; } }
namespace Game.UI.Localization
{
    public struct LocalizedString { public string Text; public static LocalizedString Value(string value) => new LocalizedString { Text=value }; }
}
namespace Game.UI.Widgets
{
    public struct DropdownItem<T> { public T value; public Game.UI.Localization.LocalizedString displayName; }
}
namespace Game.Settings
{
    [System.AttributeUsage(System.AttributeTargets.All)] public class SettingsUITabOrderAttribute : System.Attribute { public string[] Tabs; public SettingsUITabOrderAttribute(params string[] tabs) { Tabs=tabs; } }
    [System.AttributeUsage(System.AttributeTargets.All)] public class SettingsUIGroupOrderAttribute : System.Attribute { public string[] Groups; public SettingsUIGroupOrderAttribute(params string[] groups) { Groups=groups; } }
    public class SettingsUIShowGroupNameAttribute : System.Attribute { public SettingsUIShowGroupNameAttribute(params string[] groups) {} }
    public class SettingsUIHiddenAttribute : System.Attribute {}
    public class SettingsUISectionAttribute : System.Attribute { public string Group; public SettingsUISectionAttribute(string tab,string group) { Group=group; } }
    public class SettingsUIButtonAttribute : System.Attribute {}
    public class SettingsUIButtonGroupAttribute : System.Attribute { public string Name; public SettingsUIButtonGroupAttribute(string name) { Name=name; } }
    public class SettingsUISliderAttribute : System.Attribute { public float min,max,step; public string unit; }
    public class SettingsUIDropdownAttribute : System.Attribute { public SettingsUIDropdownAttribute(System.Type type,string method) {} }
    public class SettingsUIValueVersionAttribute : System.Attribute { public string Method; public SettingsUIValueVersionAttribute(System.Type type,string method) { Method=method; } }
}

namespace Game.Settings { public class SettingsUIHideByConditionAttribute : System.Attribute {public SettingsUIHideByConditionAttribute(System.Type t,string name){} } }

namespace Sound_Tuner {
}

namespace Game.Effects { public struct SourceInfo { public Unity.Entities.Entity m_Entity; public int m_EffectIndex; public int Value; } }
namespace Game.Audio {
 public class AudioManager : Game.GameSystemBase {
  private UnityEngine.Audio.AudioMixerGroup m_WorldGroup=new UnityEngine.Audio.AudioMixerGroup {name="World"};
  public int Observed;
  public int SyncCount;
  public Game.Effects.SourceInfo QueuedInfo = new Game.Effects.SourceInfo {Value=42};
  public Game.Prefabs.Effects.SFX QueuedSfx;
  public UnityEngine.AudioSource QueuedSource;
  private static void KeepSource(ref Game.Effects.SourceInfo source) { System.GC.KeepAlive(source); }
  public void SetAudioSourceData(UnityEngine.AudioSource source,Game.Prefabs.Effects.SFX sfx,float volume) {
   var field=typeof(Sound_Tuner.SoundVolumeHarmonyPatches).GetField("s_contexts",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
   var contexts=(System.Collections.IList)field.GetValue(null);
   var context=contexts[contexts.Count-1];
   var info=context.GetType().GetField("Source").GetValue(context);
   Observed+=((Game.Effects.SourceInfo)info).Value;
   if(source!=null && sfx!=null) {
     source.clip=sfx.m_AudioClip; source.loop=sfx.m_Loop; source.pitch=1f; source.volume=volume;
   }
  }
  [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
  public bool UpdateAudioSource(UnityEngine.AudioSource source,Game.Prefabs.Effects.SFX sfx,Game.Objects.Transform transform,float fade,bool active,int effectIndex,int fadeStatus,Game.Effects.SourceInfo info) {
   if(source!=null) source.volume=fade;
   return active;
  }
  [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
  public void UpdateAudioSourceByVelocity(UnityEngine.AudioSource source,float speed,Game.Prefabs.VehicleAudioEffectData data,int fade) {
    if (data.MaxSpeed>0) speed=UnityEngine.Mathf.Clamp01(speed/data.MaxSpeed);
    if(source!=null) source.pitch=speed;
  }
  public void SyncAudioSources() { SyncCount++; }
  [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
  public new void OnUpdate() {
   Game.Effects.SourceInfo source=QueuedInfo;
   KeepSource(ref source);
   SetAudioSourceData(QueuedSource,QueuedSfx,1f);
   if(QueuedSource!=null) QueuedSource.Play();
   SetAudioSourceData(null,null,1f);
   KeepSource(ref source);
  }
 }
}

namespace Unity.Mathematics { public struct float2 {public float x,y; public float2(float a,float b){x=a;y=b;} } public struct float3 {public float x,y,z; public float3(float a,float b,float c){x=a;y=b;z=c;} } public static class math {public static float length(float3 value)=>(float)Math.Sqrt(value.x*value.x+value.y*value.y+value.z*value.z);} }
namespace UnityEngine {
 public struct Vector3 {public static Vector3 zero=>default; public float x,y,z;public Vector3(float a,float b,float c){x=a;y=b;z=c;} public float sqrMagnitude=>x*x+y*y+z*z; public float magnitude=>(float)Math.Sqrt(sqrMagnitude); public static Vector3 operator -(Vector3 a,Vector3 b)=>new Vector3(a.x-b.x,a.y-b.y,a.z-b.z); }
 public enum AudioRolloffMode {Logarithmic,Linear}
 public class Transform { public Vector3 position; }
 public class Component:Object { public GameObject gameObject; public Transform transform=>gameObject?.transform; public T GetComponent<T>() where T:class=>gameObject?.GetComponent<T>(); }
 public class MonoBehaviour:Component { public bool enabled=true; public bool isActiveAndEnabled=>enabled&&!Destroyed; }
 public class GameObject:Object { private readonly List<Component> components=new(); public Transform transform=new(); public GameObject(string value){name=value;} public T AddComponent<T>() where T:Component,new(){var component=new T{gameObject=this};components.Add(component);return component;} public T GetComponent<T>() where T:class=>components.OfType<T>().FirstOrDefault(); }
 public class Camera:Object { public static Camera main; public bool isActiveAndEnabled=true; public Transform transform=new(); }
 public static class AudioSettings { public static int outputSampleRate=48000; }
}
namespace UnityEngine.Audio {public class AudioMixerGroup:UnityEngine.Object {} }
namespace Colossal.Serialization.Entities {public enum Purpose {LoadGame} }
namespace Unity.Collections {public enum Allocator {Temp} }
namespace Unity.Entities {
 public struct Entity {public int Index,Version; public static Entity Null=>default; public static bool operator ==(Entity a,Entity b)=>a.Index==b.Index&&a.Version==b.Version; public static bool operator !=(Entity a,Entity b)=>!(a==b);public override bool Equals(object b)=>b is Entity e&&this==e; public override int GetHashCode()=>Index*397^Version;public override string ToString()=>Index+":"+Version;}
 public struct ComponentType {public Type Type;public static ComponentType ReadOnly<T>()=>new ComponentType{Type=typeof(T)};}
 public class EntityArray:List<Entity>,IDisposable {public EntityArray(IEnumerable<Entity> e):base(e){} public void Dispose(){} }
  public enum EntityQueryOptions { IncludePrefab }
  public class EntityQueryDesc { public ComponentType[] All,Any; public EntityQueryOptions Options; }
  public class EntityQuery:IDisposable {EntityManager em; ComponentType[] components,any;
    public EntityQuery(EntityManager e,ComponentType[] c,ComponentType[] a=null){em=e;components=c;any=a;}
    public void Dispose() {}
    public EntityArray ToEntityArray(Unity.Collections.Allocator a){em.Queries++;em.EntitiesVisited+=em.Data.Count;return new EntityArray(em.Data.Keys.Where(e=>components.All(c=>em.Data[e].ContainsKey(c.Type)) && (any==null || any.Any(c=>em.Data[e].ContainsKey(c.Type)))));} }
 public class Buffer<T> {List<T> values; public List<T>.Enumerator GetEnumerator()=>values.GetEnumerator();public Buffer(List<T> v){values=v;}public int Length=>values.Count;public T this[int i]=>values[i];public void Add(T v)=>values.Add(v);}
 public class EntityManager {
  public EntityQuery CreateEntityQuery(EntityQueryDesc d)=>new EntityQuery(this,d.All,d.Any);
   internal Dictionary<Entity,Dictionary<Type,object>> Data=new(); public int Queries; public long EntitiesVisited;
  public Entity New(){var e=new Entity{Index=Data.Count+1,Version=1};Data[e]=new();return e;}
  public void Set<T>(Entity e,T value){Data[e][typeof(T)]=value;}
  public bool Exists(Entity e)=>Data.ContainsKey(e); public bool HasComponent<T>(Entity e)=>Exists(e)&&Data[e].ContainsKey(typeof(T));
  public T GetComponentData<T>(Entity e)=>(T)Data[e][typeof(T)];
  public bool HasBuffer<T>(Entity e)=>HasComponent<List<T>>(e);public Buffer<T> GetBuffer<T>(Entity e,bool readOnly)=>new Buffer<T>((List<T>)Data[e][typeof(List<T>)]);
 }
 public class World { public bool IsCreated=true; public T GetOrCreateSystemManaged<T>() where T:new()=>GetExistingSystemManaged<T>(); public EntityManager EntityManager=new();private Dictionary<Type,object> systems=new();public T GetExistingSystemManaged<T>() where T:new(){if(!systems.TryGetValue(typeof(T),out var s))systems[typeof(T)]=s=new T();return (T)s;} }
}
namespace Game.Simulation {public class SimulationSystem {public float selectedSpeed=1f;} }
namespace Game.Common {public struct Owner {public Unity.Entities.Entity m_Owner;} public struct Target{public Unity.Entities.Entity m_Target;} }
namespace Game.Net {public enum TrackTypes {None,Train,Tram,Subway} }
namespace Game.Tools { public struct Temp {public Unity.Entities.Entity m_Original;} }
namespace Game.Objects {public struct Transform {public Unity.Mathematics.float3 m_Position;}public struct Moving {public Unity.Mathematics.float3 m_Velocity;} }
namespace Game.Routes {public struct TransportStop{} public struct Connected {public Unity.Entities.Entity m_Connected;}public struct CurrentRoute {public Unity.Entities.Entity m_Route;}public struct RouteWaypoint {public Unity.Entities.Entity m_Waypoint;} }
namespace Game.Vehicles {
  public struct Vehicle {} [Flags] public enum EnergyTypes {None=0,Fuel=1,Electricity=2} public struct Controller {public Unity.Entities.Entity m_Controller;}public struct PublicTransport {public PublicTransportFlags m_State;}public struct Train {}public struct TrainNavigation {public float m_Speed;}
  public static class VehicleUtils {public const float MAX_TRAIN_SPEED=80f;}
 [Flags]public enum PublicTransportFlags {Returning=1,EnRoute=2,Boarding=4,Arriving=8,AbandonRoute=512,DummyTraffic=8192}
}
namespace Game.Prefabs {
  public struct PrefabData {} public struct VehicleData {} public struct BicycleData {} public struct CarData {}
  public struct AirplaneData {} public struct HelicopterData {} public struct DeliveryTruckData {} public struct PersonalCarData {}
  public struct PoliceCarData {} public struct AmbulanceData {} public struct FireEngineData {} public struct BuildingData {}
  public class EffectSource {public EffectEntry[] m_Effects;}
  public class EffectEntry {public PrefabBase m_Effect;}
  public class MockAsset {public GuidData id; public string path; public MockDatabase database;}
  public struct GuidData { public Guid guid; }
  public class MockDatabase { public string rootPath; }
  public struct TrainData {public Game.Net.TrackTypes m_TrackType; public Game.Vehicles.EnergyTypes m_EnergyType;} public struct AudioSourceData {public Unity.Entities.Entity m_SFXEntity;} public struct PrefabRef {public Unity.Entities.Entity m_Prefab;}public struct Effect {public Unity.Entities.Entity m_Effect;}public struct PublicTransportStationData {}public struct PublicTransportVehicleData {public TransportType m_TransportType;}public enum TransportType {Train=1,Bus=2,Subway=8}
  public class PrefabBase {public bool isBuiltin, isSubscribedMod; public MockAsset asset; public T GetComponent<T>() where T:class=>components.OfType<T>().FirstOrDefault(); public string name;public System.Collections.Generic.List<object> components=new();}
 public class PrefabSystem {public bool TryGetPrefab(PrefabRef r,out PrefabBase p)=>TryGetPrefab(r.m_Prefab,out p);public Dictionary<Unity.Entities.Entity,PrefabBase> Prefabs=new();public bool TryGetPrefab(Unity.Entities.Entity e,out PrefabBase p)=>Prefabs.TryGetValue(e,out p);public string GetPrefabName(Unity.Entities.Entity e)=>Prefabs[e].name;}
}
namespace Game.Prefabs.Effects {
 public class VehicleSFX {public Unity.Mathematics.float2 m_SpeedLimits,m_SpeedPitches,m_SpeedVolumes;}
 public class SFX {public string name;public bool m_Loop; public UnityEngine.AudioClip m_AudioClip;public VehicleSFX TestVehicleSFX;public T GetComponent<T>() where T:class=>TestVehicleSFX as T;}
}
namespace Game.SceneFlow {public class GameManager {public static GameManager instance=new();public bool isGameLoading;} }

namespace UnityEngine {
 public class AudioListener:Component { public bool isActiveAndEnabled=true; }
 public static class Application { public static event System.Action onBeforeRender; public static void Render(){onBeforeRender?.Invoke();} }
}


namespace Game.Prefabs { public struct VehicleAudioEffectData {public float MaxSpeed;} }
