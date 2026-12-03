// Ground-floor outlines and opening anchors exported in the same local metres as each GLB.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    internal class KitFloorPlan
    {
        public KitRoom[] Rooms { get; set; }
        public float[][][] Outlines { get; set; }
        public float[][][] Holes { get; set; }
        public KitEntrance[] Doors { get; set; }
        public KitEntrance[] ExteriorPassages { get; set; }
        private KitEntrance[] _thresholds;
        internal KitEntrance[] Thresholds => ExteriorPassages is { Length: > 0 }
            ? _thresholds ??= [..Doors ?? Array.Empty<KitEntrance>(), ..ExteriorPassages] : Doors ?? Array.Empty<KitEntrance>();
        public KitEntrance[] Windows { get; set; }
        public KitEntrance[] InteriorDoors { get; set; }
    }

    internal sealed class KitUpperFloor : KitFloorPlan
    {
        public int Level { get; set; }
        public float BaseY { get; set; }
        public float CeilingY { get; set; }
        public float[][] FloorRects { get; set; }
    }

    internal sealed class KitStairSegment
    {
        public float[] Rect { get; set; }
        public float[] Bottom { get; set; }
        public float[] Top { get; set; }
    }

    internal sealed class KitStairLanding
    {
        public float Y { get; set; }
        public float[] Rect { get; set; }
    }

    internal sealed class KitStair
    {
        public string Id { get; set; }
        public int FromLevel { get; set; }
        public int ToLevel { get; set; }
        public float[] Rect { get; set; }
        public float[] Bottom { get; set; }
        public float[] Top { get; set; }
        public float[] BottomLanding { get; set; }
        public float[] TopLanding { get; set; }
        public KitStairSegment[] Segments { get; set; }
        public KitStairLanding[] Landings { get; set; }
    }

    internal sealed class KitGroundFloor : KitFloorPlan
    {
        internal string KitId { get; private set; }
        public float GroundY { get; set; }
        public float StoreyHeight { get; set; } = 3f;
        public KitUpperFloor[] UpperFloors { get; set; } = Array.Empty<KitUpperFloor>();
        public KitStair[] Stairs { get; set; } = Array.Empty<KitStair>();
        public KitSignFace[] Signs { get; set; }
        public KitEntryLight[] EntryLights { get; set; }

        internal KitUpperFloor GetUpperFloor(int requested)
        {
            if (requested <= 0 || UpperFloors == null) return null;
            KitUpperFloor best = null;
            foreach (var floor in UpperFloors)
                if (floor.Level <= requested && (best == null || floor.Level > best.Level)) best = floor;
            return best;
        }

        internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh, KitGroundFloor> ByMesh = new();

        private sealed class Catalog
        {
            public int Version { get; set; }
            public Dictionary<string, KitGroundFloor> Kits { get; set; }
        }

        internal static Dictionary<string, KitGroundFloor> Read(string path, out string fingerprint)
        {
            fingerprint = "legacy";
            if (!File.Exists(path)) return new();
            try
            {
                var bytes = File.ReadAllBytes(path);
                fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
                var data = JsonSerializer.Deserialize<Catalog>(bytes,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (data?.Version == 1 && data.Kits != null)
                {
                    foreach (var kit in data.Kits) kit.Value.KitId = kit.Key;
                    return data.Kits;
                }
            }
            catch (JsonException ex) { GD.PushWarning($"Invalid building architecture in {path}: {ex.Message}"); }
            return new();
        }
    }

    internal sealed class KitEntryLight
    {
        public string Kind { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Nx { get; set; }
        public float Ny { get; set; }
        public float Nz { get; set; }
        public float Push { get; set; }
    }

    internal sealed class KitRoom
    {
        public string Id { get; set; }
        public string Role { get; set; }
        public string Label { get; set; }
        public float[][] Rects { get; set; }
        public KitPassage[] Passages { get; set; }
    }

    internal sealed class KitPassage
    {
        public string To { get; set; }
        public string Kind { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
    }

    internal sealed class KitEntrance
    {
        public string Kind { get; set; }
        public bool Climbable { get; set; } = true;
        public string Profile { get; set; }
        public string Axis { get; set; }
        public float? Split { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Nx { get; set; }
        public float Nz { get; set; }
        public float Width { get; set; }
        public float Height { get; set; }
        public int Component { get; set; }
        public int Segment { get; set; }
    }
}
