// Cache the authored distance shell once per kit. All instances use the normal building material and sign atlas.
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitLibrary
    {
        private readonly Dictionary<int, Mesh> _distantExterior = new();

        // The baked near kit uses awning sashes on apartments, a meeting rail on older
        // weatherboard stock, and a centre stile on the remaining residential casements.
        private static int DistantSash(string kit) => kit switch
        {
            "house-annex-flat" or "house-cottage" or "house-farm-manager" or "house-farmhouse" or
            "house-fibro" or "house-r1e" or "house-workers-cottage" or "terrace-row" => 1,
            _ when kit.StartsWith("apartment", System.StringComparison.Ordinal) => 2,
            _ when kit.StartsWith("house-", System.StringComparison.Ordinal) || kit.StartsWith("townhouse-", System.StringComparison.Ordinal) || kit == "semi-detached-pair" => 3,
            _ => 0
        };

        public Mesh DistantExterior(int kit)
        {
            if ((uint)kit >= (uint)Entries.Count) return null;
            if (_distantExterior.TryGetValue(kit, out var cached)) return cached;
            var entry = Entries[kit];
            var source = LoadGlbMesh(Path.Combine(_dir, "lod", entry.File));
            if (source == null) return _distantExterior[kit] = Exterior(kit);
            GroundFloors.TryGetValue(entry.Name, out var floor);
            return _distantExterior[kit] = MergeSlots(source, entry.Name, true, floor?.Signs);
        }
    }
}
