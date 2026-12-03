// GodotLotGrader.cs  grades the rendered terrain under every building to a flat pad Stem metres below the floor,
// feathered out to natural terrain over an apron, so a building meets the ground with a short stem wall instead of a
// tall foundation box. Residential floors follow the 0.62 m podium rule; other buildings sit on their sim floor.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike {
    public sealed class GodotLotGrader {
        public const float Stem = 0.62f;            // commercial/industrial podium height
        public const float ResidentialStem = 0.14f; // residential kits meet the ground cleanly (no chunky slab pedestal)
        private const float ApronM = 18f;           // feathered embankment width; wide enough to blend neighbours
        private const float CellM = 48f;            // spatial bucket; must exceed max lot half-span + apron

        private readonly struct Lot {
            public readonly float Cx, Cz, Hw, Hd, Cos, Sin, PadY;
            public Lot(float cx, float cz, float hw, float hd, float yaw, float padY) {
                Cx = cx; Cz = cz; Hw = hw; Hd = hd;
                Cos = MathF.Cos(yaw); Sin = MathF.Sin(yaw); PadY = padY;
            }
        }

        private const float RoadClearM = 3.2f;   // curb + sidewalk + 4m grid margin kept un-graded around a road

        private readonly List<Lot> _lots = new();
        private readonly Dictionary<long, List<int>> _grid = new();
        private readonly LoadedWorldSimScene _scene;
        private readonly GodotRoadClearanceIndex _roadIndex;

        public GodotLotGrader(LoadedWorldSimScene scene, SceneBuildingRec[] buildings) {
#if DEBUG
            if (!_checked) { _checked = true; SelfCheck(); }
#endif
            _scene = scene;
            _roadIndex = new GodotRoadClearanceIndex(scene?.Polylines, RoadClearM);
            if (scene?.Terrain == null || buildings == null) return;
            for (var i = 0; i < buildings.Length; i++) {
                ref readonly var b = ref buildings[i];
                var floorY = BuildingKitAssigner.GradedY(b, scene);   // same floor the renderer places the building at
                var stem = b.District == 0 ? ResidentialStem : Stem;
                var idx = _lots.Count;
                _lots.Add(new Lot(b.Cx, b.Cz, MathF.Max(1f, b.W * 0.5f), MathF.Max(1f, b.D * 0.5f),
                    b.YawRad, floorY - stem));
                var key = Key((int)MathF.Floor(b.Cx / CellM), (int)MathF.Floor(b.Cz / CellM));
                if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<int>(4);
                list.Add(idx);
            }
        }

        public bool IsNearRoad(float x, float z, float extraMarginM = 3.0f) =>
            ResidentialPodiumGrader.FindNearestRoad(_scene, x, z) is { } road
            && road.Dist < road.HalfWidth + RoadClearM + extraMarginM;

        // Blends the raw terrain height toward the strongest overlapping lot pad.
        public float Grade(float x, float z, float rawY) {
            if (_lots.Count == 0) return rawY;
            var bestT = 0f;
            var bestPad = 0f;
            var cx = (int)MathF.Floor(x / CellM);
            var cz = (int)MathF.Floor(z / CellM);
            for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++) {
                    if (!_grid.TryGetValue(Key(cx + dx, cz + dz), out var list)) continue;
                    foreach (var li in list) {
                        var lot = _lots[li];
                        var t = Influence(x, z, in lot);
                        if (t > bestT) { bestT = t; bestPad = lot.PadY; }
                    }
                }
            if (bestT <= 0f) return rawY;
            // Keep lot grading off the carriageway: don't raise points on a road surface (critic: terrain covers the road).
            if (_roadIndex.IsOnRoad(x, z)) return rawY;
            return rawY + (bestPad - rawY) * bestT;
        }

        private static float Influence(float x, float z, in Lot lot) {
            var rx = x - lot.Cx;
            var rz = z - lot.Cz;
            var lx = MathF.Abs(lot.Cos * rx - lot.Sin * rz) - lot.Hw;   // distance outside footprint, local X
            var lz = MathF.Abs(lot.Sin * rx + lot.Cos * rz) - lot.Hd;   // local Z
            if (lx <= 0f && lz <= 0f) return 1f;                        // inside the footprint: full pad
            var ox = MathF.Max(lx, 0f);
            var oz = MathF.Max(lz, 0f);
            var d = MathF.Sqrt(ox * ox + oz * oz);
            if (d >= ApronM) return 0f;
            var u = 1f - d / ApronM;
            return u * u * (3f - 2f * u);                               // smoothstep feather
        }

        private static long Key(int gx, int gz) => ((long)gx << 32) | (uint)gz;

#if DEBUG
        private static bool _checked;
        private static void SelfCheck() {
            var lot = new Lot(0f, 0f, 5f, 5f, 0f, 10f);   // 10x10 footprint, pad at y=10
            Check(Influence(0f, 0f, in lot) == 1f, "centre inside -> full pad");
            Check(Influence(4.9f, 0f, in lot) == 1f, "footprint edge -> full pad");
            Check(Influence(5f + ApronM + 1f, 0f, in lot) == 0f, "beyond apron -> no effect");
            var t = Influence(5f + ApronM * 0.5f, 0f, in lot);
            Check(t > 0f && t < 1f, "mid apron -> feathered");
        }
        private static void Check(bool ok, string what) {
            if (!ok) GD.PushError($"[GodotLotGrader] self-check failed: {what}");
        }
#endif
    }
}
