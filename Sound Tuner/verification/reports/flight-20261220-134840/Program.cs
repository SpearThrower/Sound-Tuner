using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using var stream=File.OpenRead(args[0]);
using var pe=new PEReader(stream);
var md=pe.GetMetadataReader();
foreach(var handle in md.TypeDefinitions) {
 var t=md.GetTypeDefinition(handle);
 string ns=md.GetString(t.Namespace), name=md.GetString(t.Name);
 if(ns!="Game.Prefabs" || !(name.Contains("Aircraft")||name.Contains("Airplane")||name.Contains("Helicopter"))) continue;
 Console.WriteLine(ns+"."+name);
 foreach(var f in t.GetFields()) { var field=md.GetFieldDefinition(f); Console.WriteLine("  "+md.GetString(field.Name)); }
}
