using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace SoundTunerBridge
{
    // Keeps Harmony's concrete instruction type out of the game-processed assembly.
    public static class HarmonyBridge
    {
        private static Func<IEnumerable<CodeInstruction>, MethodBase, IEnumerable<CodeInstruction>> implementation;

        public static MethodInfo Configure(MethodInfo method, Assembly expectedHarmony)
        {
            if (typeof(CodeInstruction).Assembly != expectedHarmony)
                throw new InvalidOperationException("The bridge resolved a different Harmony assembly.");
            implementation = (Func<IEnumerable<CodeInstruction>, MethodBase, IEnumerable<CodeInstruction>>)
                Delegate.CreateDelegate(typeof(Func<IEnumerable<CodeInstruction>, MethodBase, IEnumerable<CodeInstruction>>), method);
            return typeof(HarmonyBridge).GetMethod(nameof(Transpile), BindingFlags.Public | BindingFlags.Static);
        }

        public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            if (implementation == null) throw new InvalidOperationException("Harmony bridge is not configured.");
            return implementation(instructions, __originalMethod);
        }
    }
}