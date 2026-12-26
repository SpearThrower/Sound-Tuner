using System;
using System.IO;
using System.Reflection;
using System.Linq;
class ColdCheck
{
    static int Main(string[] args)
    {
        try
        {
            string folder = Path.GetFullPath(args[0]);
            if (AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "0Harmony"))
                throw new Exception("Harmony was already loaded.");
            Assembly mock = Assembly.LoadFrom(Path.Combine(folder, "HarmonyRegression.exe"));
            Type mod = mock.GetType("Sound_Tuner.Mod", true);
            mod.GetField("ModInstallPath", BindingFlags.Public | BindingFlags.Static).SetValue(null, folder);
            Type patches = mock.GetType("Sound_Tuner.SoundVolumeHarmonyPatches", true);
            patches.GetMethod("Install", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
            bool installed = (bool)patches.GetField("s_installed", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            object logger = mod.GetField("log", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            var messages = (System.Collections.IEnumerable)logger.GetType().GetField("Messages").GetValue(logger);
            foreach (object message in messages) Console.WriteLine(message);
            bool expected = args[1] == "present";
            if (installed != expected) throw new Exception("Unexpected installation state: " + installed);
            if (installed)
            {
                Assembly harmony = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "0Harmony");
                if (Path.GetFullPath(harmony.Location) != Path.Combine(folder, "0Harmony.dll"))
                    throw new Exception("Harmony loaded from unexpected location: " + harmony.Location);
                patches.GetMethod("Uninstall", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
                if ((bool)patches.GetField("s_installed", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null))
                    throw new Exception("Uninstall failed.");
            }
            Console.WriteLine("Cold start " + args[1] + " passed.");
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex.ToString()); return 1; }
    }
}