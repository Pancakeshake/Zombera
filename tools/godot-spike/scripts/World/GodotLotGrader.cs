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
        private const float CellM = 48f;

        private readonly struct Lot {
            public readonly float Cx, Cz, Hw, Hd, Cos, Sin, PadY;
            public Lot(float cx, float cz, float hw, float hd, float yaw, float padY) {
                Cx = cx; Cz = cz; Hw = hw; Hd = hd;
                Cos = MathF.Cos(yaw); Sin = MathF.Sin(yaw); PadY = padY;
            }
        }

        private const float RoadClearM = 3.2f;   // curb + sidewalk + 4m grid margin kept un-graded around a road

        private readonly Dictionary<long, List<Lot>> _grid = new();
        private readonly LoadedWorldSimScene _scene;
        private readonly GodotRoadClearanceIndex _roadIndex;
        private readonly GodotRoadClearanceIndex _roadShelfIndex;

        public GodotLotGrader(LoadedWorldSimScene scene, SceneBuildingRec[] buildings) {
#if DEBUG
            if (!_checked) { _checked = true; SelfCheck(); }
#endif
            _scene = scene;
            _roadIndex = new GodotRoadClearanceIndex(scene?.Polylines, RoadClearM);
            _roadShelfIndex = new GodotRoadClearanceIndex(scene?.Polylines, RoadClearM + 1.8f);
            if (scene?.Terrain == null || buildings == null) return;
            for (var i = 0; i < buildings.Length; i++) {
                ref readonly var b = ref buildings[i];
                var floorY = BuildingKitAssigner.GradedY(b, scene);   // same floor the renderer places the building at
                var stem = b.District == 0 ? ResidentialStem : Stem;
                IndexLot(new Lot(b.Cx, b.Cz, MathF.Max(1f, b.W * 0.5f), MathF.Max(1f, b.D * 0.5f),
                    b.YawRad, floorY - stem));
            }
        }

        private void IndexLot(in Lot lot) {
            var radiusX = MathF.Abs(lot.Cos) * lot.Hw + MathF.Abs(lot.Sin) * lot.Hd + ApronM;
            var radiusZ = MathF.Abs(lot.Sin) * lot.Hw + MathF.Abs(lot.Cos) * lot.Hd + ApronM;
            for (var z = Cell(lot.Cz - radiusZ); z <= Cell(lot.Cz + radiusZ); z++)
            for (var x = Cell(lot.Cx - radiusX); x <= Cell(lot.Cx + radiusX); x++) {
                var key = Key(x, z);
                if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<Lot>(4);
                list.Add(lot);
            }
        }

        private static int Cell(float coordinate) => (int)MathF.Floor(coordinate / CellM);

        public bool IsNearRoad(float x, float z, float extraMarginM = 3.0f) =>
            ResidentialPodiumGrader.FindNearestRoad(_scene, x, z) is { } road
            && road.Dist < road.HalfWidth + RoadClearM + extraMarginM;

        internal GodotInlandWater Freshwater { private get; set; }
        internal GodotCoastalBluffs Bluffs { get; set; }

        internal bool ClearForSeaCliff(float x,float z) =>
            !_grid.ContainsKey(Key(Cell(x),Cell(z))) && !IsNearRoad(x,z,18f);

        // The shared 4 m terrain smoother must preserve the low points of roads and natural drainage.
        internal bool ProtectGroundShelf(float x, float z) =>
            _roadShelfIndex.IsOnRoad(x, z) || (Freshwater?.ProtectsBed(x, z) ?? false) || (Bluffs?.Rock(x,z) ?? 0f)>0.02f;

        // Yards between terraces blend adjacent floor elevations while the foundation footprints stay level.
        public float Grade(float x, float z, float rawY) {
            if (Bluffs != null) rawY = Bluffs.Grade(x,z,rawY);
            if (!_grid.TryGetValue(Key(Cell(x), Cell(z)), out var lots)) return rawY;
            if (_roadIndex.IsOnRoad(x, z)) return rawY;
            return BlendPads(x, z, rawY, lots);
        }

        private static float BlendPads(float x, float z, float rawY, List<Lot> lots) {
            float maxInfluence = 0f, sumWeight = 0f, sumDelta = 0f;
            foreach (var lot in lots) {
                var t = Influence(x, z, in lot);
                if (t <= 0f) continue;
                if (t >= 1f) return lot.PadY;
                // Weight approaches infinity at a footprint edge, so even a close uphill neighbour
                // cannot pull the ground away from the wall. A single lot retains its original feather.
                var w = t / (1f - t);
                sumDelta += w * (lot.PadY - rawY);
                sumWeight += w;
                maxInfluence = MathF.Max(maxInfluence, t);
            }
            return sumWeight > 0f ? rawY + maxInfluence * (sumDelta / sumWeight) : rawY;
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
            var terraces = new List<Lot> { lot, new Lot(20f, 0f, 5f, 5f, 0f, 16f) };
            Check(BlendPads(5f, 0f, 13f, terraces) == 10f, "lower foundation edge");
            Check(BlendPads(15f, 0f, 13f, terraces) == 16f, "upper foundation edge");
            Check(MathF.Abs(BlendPads(10f, 0f, 13f, terraces) - 13f) < 0.001f, "terrace midpoint");
            Check(MathF.Abs(BlendPads(10.01f, 0f, 13f, terraces) - BlendPads(9.99f, 0f, 13f, terraces)) < 0.05f,
                "continuous ground between neighbouring terraces");
            var house = new SceneBuildingRec { RectX = 45f, RectZ = 47f, W = 10f, D = 6f, YawRad = MathF.PI * 0.5f };
            var heights = new float[64 * 64];
            var ground = new WorldTerrainSampler(heights, 64, 64, 2f, 0f, 0f);
            const float cap = ResidentialKitScalePolicy.MaxResidentialMod;
            Check(ResidentialKitScalePolicy.FitExpansionToHillside(house, ground, cap) == cap,
                "flat parcel keeps its planned enlargement");
            for (var i = 0; i < heights.Length; i++) heights[i] = i / 64; // 50% uphill grade along world Z
            var hillsideCap = ResidentialKitScalePolicy.FitExpansionToHillside(house, ground, cap);
            var idealCap = 1f + ResidentialStem / (0.5f * house.W * 0.5f);
            Check(hillsideCap <= idealCap && hillsideCap >= idealCap - 0.008f,
                "rotated hillside footprint fits within its foundation stem");
        }
        private static void Check(bool ok, string what) {
            if (!ok) GD.PushError($"[GodotLotGrader] self-check failed: {what}");
        }
#endif
    }
}
