// Preserve authored industrial enclosures. Residential boundary choices are stable at the parcel level.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class StreetFenceSelector
    {
        internal static string Select(string prefab, Vector2 anchor, int district, bool nearStreet, int seed)
        {
            if (prefab.Contains("chainlink",StringComparison.OrdinalIgnoreCase)) return prefab;
            uint h = ParcelHash(anchor,seed);
            if (prefab.Contains("sheet",StringComparison.OrdinalIgnoreCase) || prefab.Contains("colorbond",StringComparison.OrdinalIgnoreCase))
                return SheetFinish(h);
            if (!prefab.Contains("paling",StringComparison.OrdinalIgnoreCase)) return prefab;
            if (district > 0) return (h % 5 == 0) ? "Fence_Panel_Chainlink_4m" : "BoundaryPalisade_Black";
            if (!nearStreet && h % 5 < 2) return SheetFinish(h);
            return (h % 100 < (nearStreet ? 62u : 38u)) ? "BoundaryBrick_Clay" : "BoundaryPalisade_Black";
        }

        private static uint ParcelHash(Vector2 p, int seed)
        {
            uint h = unchecked((uint)Mathf.RoundToInt(p.X * 4f) * 73856093u ^ (uint)Mathf.RoundToInt(p.Y * 4f) * 19349663u ^ (uint)seed * 83492791u);
            h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15;
            return h;
        }

        private static string SheetFinish(uint hash) => ((hash >> 8) % 10) switch
        {
            < 4 => "BoundaryColorbond_Grey",
            < 7 => "BoundaryColorbond_Green",
            < 9 => "BoundaryColorbond_Blue",
            _ => "BoundaryColorbond_Red"
        };
    }
}
