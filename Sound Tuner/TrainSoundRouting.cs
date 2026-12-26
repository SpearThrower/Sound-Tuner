using System;
using System.Collections.Generic;
using System.Linq;

namespace Sound_Tuner
{
    internal static class TrainSoundRouting
    {
        private static readonly KeyValuePair<string, string>[] s_nativeSlots =
        {
            new KeyValuePair<string, string>("EngineLoop1", "public_transportation_train_engine_loop1"),
            new KeyValuePair<string, string>("EngineLoop2", "public_transportation_train_engine_loop2"),
            new KeyValuePair<string, string>("Rolling", "public_transportation_train_car_loop")
        };

        internal static string[] GetAudioKeys() => s_nativeSlots.Select(slot => slot.Value).ToArray();

        internal static string[] GetSlots() => s_nativeSlots.Select(slot => slot.Key).ToArray();

        internal static string GetSlot(string audioKey)
        {
            if (string.IsNullOrWhiteSpace(audioKey)) return null;
            string key = audioKey.Trim();
            foreach (var slot in s_nativeSlots)
                if (string.Equals(slot.Value, key, StringComparison.OrdinalIgnoreCase)) return slot.Key;
            return null;
        }

        internal static string GetGroup(string audioKey)
        {
            string slot = GetSlot(audioKey);
            return slot == null ? null : "Train/" + GetGroupName(slot);
        }

        internal static string GetGroup(string audioKey, string category)
        {
            string slot = GetSlot(audioKey);
            return slot == null || string.IsNullOrWhiteSpace(category)
                ? null : category.Trim() + "/" + GetGroupName(slot);
        }

        internal static string[] GetGroups(IEnumerable<string> audioKeys, string category = "Train") =>
            (audioKeys ?? Enumerable.Empty<string>())
                .Select(key => GetGroup(key, category))
                .Where(group => group != null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

        private static string GetGroupName(string slot)
        {
            if (slot == "EngineLoop1") return "ElectronicEngine";
            if (slot == "EngineLoop2") return "DieselEngine";
            if (slot == "Rolling") return "WheelTruck";
            return slot;
        }
    }
}