using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Sound_Tuner;
class PerformanceChecks {
 static int checks;
 static void Check(bool value,string name) { if(!value) throw new Exception(name); checks++; Console.WriteLine("PASS "+name); }
 static object Call(string name,params object[] args) => typeof(VehicleSoundSystem).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);
 static int Main() { try { Run(); return 0; } catch(Exception e) { Console.WriteLine("ERROR "+e.GetType().FullName+" "+e.Message); Console.WriteLine("BASE "+e.GetBaseException().GetType().FullName+" "+e.GetBaseException().Message); Console.WriteLine(e.StackTrace); return 1; } }
 static void Run() {
  string root=Path.Combine(Environment.CurrentDirectory,"performance-fixture-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(root);
  try {
   Mod.LocalSoundpacksPath=root; Mod.ModInstallPath=root; Mod.SoundpacksPath=root;
   string path=Path.Combine(root,"AssetOverrides.json");
   File.WriteAllText(path,@"{""Version"":1,""LegacyMigrationCompleted"":true,""Entries"":{},""ArchivedConflicts"":[{""SourceKind"":""Builtin"",""Sounds"":{}},{""SourceKind"":""Subscribed"",""Sounds"":{""original"":""Overrides/user.ogg""}},{""SourceKind"":""Builtin"",""futureField"":42}],""ArchivedEntries"":{},""Effects"":[],""ArchivedEffects"":[{""sourceKind"":""Builtin"",""file"":""""},{""sourceKind"":""Subscribed"",""file"":""Overrides/effect.ogg""}],""futureRoot"":{""value"":7}}");
   object doc=Call("Read");
   var list=(System.Collections.IList)doc.GetType().GetField("ArchivedConflicts").GetValue(doc); Console.WriteLine("conflicts="+list.Count); var ext=list[0].GetType().GetProperty("ExtensionData").GetValue(list[0]); Console.WriteLine("extension="+(ext!=null)); if(ext!=null) foreach(var field in ext.GetType().GetFields(BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance)) { var v=field.GetValue(ext); Console.WriteLine(field.Name+"="+(v==null?"null":v.GetType().FullName)+" count="+(v is System.Collections.ICollection c?c.Count:-1)); }
   Check((bool)Call("PruneArchivedVehicleData",doc),"obsolete archives pruned");
   Call("WriteDocument",doc);
   var json=JObject.Parse(File.ReadAllText(path));
   Check(((JArray)json["ArchivedConflicts"]).Count==2,"user and extended archives preserved");
   Check((string)json["ArchivedConflicts"][0]["Sounds"]["original"]=="Overrides/user.ogg","user vehicle path preserved");
   Check((int)json["ArchivedConflicts"][1]["futureField"]==42 && (int)json["futureRoot"]["value"]==7,"unknown fields preserved");
   Check(((JArray)json["ArchivedEffects"]).Count==1 && (string)json["ArchivedEffects"][0]["file"]=="Overrides/effect.ogg","user effect path preserved");
   Check(Call("Read")!=null,"compact document reloads");
  } finally { Directory.Delete(root,true); }
  Console.WriteLine(checks+" performance checks passed.");
 }
}