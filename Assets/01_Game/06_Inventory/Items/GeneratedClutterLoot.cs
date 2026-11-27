using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.Inventory
{
    /// <summary>Collected authored pickups, independent of live and pooled house instances.</summary>
    public static class GeneratedClutterLoot
    {
        private static readonly HashSet<string> Collected = new(StringComparer.Ordinal);

        internal static string KeyFor(string house, string item, float x, float y, float z) =>
            KeyFor(house, item, SlotFor(x, y, z));

        internal static string KeyFor(string house, string item, string slot) =>
            house + "/" + item + "/" + slot;

        internal static string SlotFor(float x, float y, float z) =>
            Millimetres(x) + ":" + Millimetres(y) + ":" + Millimetres(z);

        private static string Millimetres(float metres) =>
            Math.Round(metres * 1000d, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);

        internal static bool Contains(string key) => Collected.Contains(key);
        internal static bool Collect(string key) => Collected.Add(key);
        internal static void UndoCollect(string key) => Collected.Remove(key);

        public static void Capture(List<string> destination)
        {
            destination.Clear();
            destination.AddRange(Collected);
            destination.Sort(StringComparer.Ordinal);
        }

        public static void Restore(IEnumerable<string> keys)
        {
            Reset();
            if (keys == null) return;
            foreach (var key in keys)
                if (!string.IsNullOrEmpty(key))
                    Collected.Add(key);
        }

        public static void Reset() => Collected.Clear();
    }
}
