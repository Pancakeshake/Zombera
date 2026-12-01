// BuildingKitAssigner.cs — building-lod.js attachBuildings pass: walks buildings in scene order, avoiding the
// kit names and wall tints already used within 28 m (64 m for towers), then grades residential podiums and
// applies hillside residential gable/scale/setback variation + commercial rooftop archetype variety.

using System;
using System.Collections.Generic;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public struct KitAssignment
    {
        public int Kit;           // index into the kit list, -1 = none
        public int Tint;          // RES_WALL_TINTS index
        public float FloorY;      // building base Y after podium grading
        public float HeightMod;
        public float WidthMod;
        public float DepthMod;
        public float YawOffsetRad;
        public float OffsetX;
        public float OffsetZ;
        public int RoofVariant;   // 0..4 commercial rooftop architectural archetype
    }

    public static class BuildingKitAssigner
    {
        public static KitAssignment[] Assign(SceneBuildingRec[] buildings, IReadOnlyList<KitEntry> kits,
            LoadedWorldSimScene scene)
        {
            var byName = new Dictionary<string, KitEntry>(kits.Count);
            var indexOf = new Dictionary<string, int>(kits.Count);
            for (var i = 0; i < kits.Count; i++) { byName[kits[i].Name] = kits[i]; indexOf[kits[i].Name] = i; }
            var poolCache = new Dictionary<string, List<string>>();
            var grid = new Dictionary<long, List<int>>();
            var names = new string[buildings.Length];
            var tints = new int[buildings.Length];
            var avoid = new Dictionary<string, float>();
            var avoidTints = new HashSet<int>();
            var result = new KitAssignment[buildings.Length];
            for (var i = 0; i < buildings.Length; i++)
            {
                ref readonly var b = ref buildings[i];
                var useName = b.UseId >= 0 && b.UseId < BuildingKitMatcher.UseNames.Length ? BuildingKitMatcher.UseNames[b.UseId] : "house";
                var pool = BuildingKitMatcher.CandidatePoolForBuilding(useName, b.District, b.W, b.D, b.H, kits, poolCache);
                CollectNearby(grid, buildings, names, tints, b.Cx, b.Cz, b.H, avoid, avoidTints);
                names[i] = BuildingKitMatcher.PickLayoutForBuilding(pool, byName, b.Cx, b.Cz, b.W, b.D, b.H, avoid);
                tints[i] = BuildingKitMatcher.PickResidentialTintIndex(b.Cx, b.Cz, b.UseId, b.H, avoidTints);
                result[i] = BuildAssignment(i, in b, names[i], tints[i], byName, indexOf, scene);
                if (string.IsNullOrEmpty(names[i])) continue;
                Bucket(grid, b.Cx, b.Cz).Add(i);
            }
            return result;
        }

        private static KitAssignment BuildAssignment(
            int index, in SceneBuildingRec b, string name, int tint,
            Dictionary<string, KitEntry> byName, Dictionary<string, int> indexOf, LoadedWorldSimScene scene)
        {
            var isDetachedRes = b.District == 0 && b.H < BuildingKitMatcher.TowerMinH;
            KitEntry kit = default;
            var hasKit = !string.IsNullOrEmpty(name) && byName.TryGetValue(name, out kit);
            var hMod = ComputeHeightMod(in b);
            var wMod = 1f;
            var dMod = 1f;
            var yawOff = 0f;
            var offX = 0f;
            var offZ = 0f;

            if (isDetachedRes)
                ComputeResidentialVariation(in b, scene, out wMod, out dMod, out yawOff, out offX, out offZ);
            else if (hasKit)
                ComputeCommercialOrientation(index, in b, in kit, out yawOff);

            if (hasKit)
            {
                ClampGabledStretch(in b, in kit, name, yawOff, ref wMod, ref dMod);
                hMod = NormalizeCommercialHeightMod(in b, in kit, yawOff, wMod, dMod, hMod);
            }

            var shifted = b;
            shifted.RectX += offX;
            shifted.RectZ += offZ;
            var roofVar = (int)((BuildingKitMatcher.SpatialHash(b.Cx * 2.3 + index * 7.1, b.Cz * 1.9 - index * 3.7) + (uint)index) % 5u);

            return new KitAssignment
            {
                Kit = name != null && indexOf.TryGetValue(name, out var k) ? k : -1,
                Tint = tint,
                FloorY = GradedY(in shifted, scene),
                HeightMod = hMod,
                WidthMod = MathF.Max(0.65f, wMod),
                DepthMod = MathF.Max(0.65f, dMod),
                YawOffsetRad = yawOff,
                OffsetX = offX,
                OffsetZ = offZ,
                RoofVariant = roofVar,
            };
        }

        // Align elongated commercial/mixed-use kits along the lot's long axis via a 90° quarter-turn when it cuts distortion.
        private static void ComputeCommercialOrientation(int index, in SceneBuildingRec b, in KitEntry kit, out float yawOff)
        {
            yawOff = 0f;
            var lotLong = MathF.Max(b.W, b.D);
            var lotShort = MathF.Max(1f, MathF.Min(b.W, b.D));
            if (lotLong / lotShort <= 1.25f) return;
            if ((b.W < b.D) == (kit.Width < kit.Depth)) return;

            var directStretch = StretchRatio(b.W / MathF.Max(0.5f, kit.Width), b.D / MathF.Max(0.5f, kit.Depth));
            var rotStretch = StretchRatio(b.D / MathF.Max(0.5f, kit.Width), b.W / MathF.Max(0.5f, kit.Depth));
            if (rotStretch < directStretch * 0.92f)
                yawOff = ((index & 1) == 0 ? 1f : -1f) * (MathF.PI * 0.5f);
        }

        // Prevent any gabled house/shed kit from stretching > 1.35x along one axis (keeps mods >= 0.72f for zkit1 cache safety).
        private static void ClampGabledStretch(
            in SceneBuildingRec b, in KitEntry kit, string name, float yawOff, ref float wMod, ref float dMod)
        {
            if (!BuildingKitMatcher.IsGabledKitName(name)) return;
            var qt = MathF.Abs(MathF.Sin(yawOff)) > 0.5f;
            var sx = ((qt ? b.D : b.W) * wMod) / MathF.Max(0.5f, kit.Width);
            var sz = ((qt ? b.W : b.D) * dMod) / MathF.Max(0.5f, kit.Depth);
            const float maxRatio = 1.35f;
            if (sx > sz * maxRatio) wMod = MathF.Max(0.72f, wMod * (sz * maxRatio / sx));
            else if (sz > sx * maxRatio) dMod = MathF.Max(0.72f, dMod * (sx * maxRatio / sz));
        }

        // Keep non-tower commercial kits near the parcel's authored b.H instead of ballooning with (sx + sz)/2 stretch.
        private static float NormalizeCommercialHeightMod(
            in SceneBuildingRec b, in KitEntry kit, float yawOff, float wMod, float dMod, float baseMod)
        {
            if (b.District == 0 || b.H <= 0f || b.H >= 18f || kit.Height <= 0.5f) return baseMod;
            var qt = MathF.Abs(MathF.Sin(yawOff)) > 0.5f;
            var sx = ((qt ? b.D : b.W) * wMod) / MathF.Max(0.5f, kit.Width);
            var sz = ((qt ? b.W : b.D) * dMod) / MathF.Max(0.5f, kit.Depth);
            var naturalH = kit.Height * (sx + sz) * 0.5f;
            var targetH = Math.Clamp(b.H * baseMod, 4.4f, 14.2f);
            return Math.Clamp(targetH / MathF.Max(2.5f, naturalH), 0.58f, 1.32f);
        }

        private static float StretchRatio(float a, float b)
        {
            var lo = MathF.Max(0.05f, MathF.Min(a, b));
            return MathF.Max(a, b) / lo;
        }

        private static void ComputeResidentialVariation(
            in SceneBuildingRec b, LoadedWorldSimScene scene,
            out float wMod, out float dMod, out float yawOff, out float offX, out float offZ)
        {
            var h0 = BuildingKitMatcher.SpatialHash(b.Cx * 1.37 + 19.1, b.Cz * 1.53 - 23.7);
            var h1 = BuildingKitMatcher.SpatialHash(b.Cx * 2.11 - 41.3, b.Cz * 0.97 + 13.9);
            // Subtle ±12% width and ±10% depth variation breaks up repetitive hillside residential silhouettes.
            wMod = 0.88f + ((h0 & 0xFFu) / 255f) * 0.24f;
            dMod = 0.90f + (((h0 >> 8) & 0xFFu) / 255f) * 0.20f;

            var aspect = b.W / MathF.Max(0.5f, b.D);
            var rotSlot = (int)((h1 >> 4) & 3u);
            if (aspect >= 0.78f && aspect <= 1.28f)
                yawOff = rotSlot * (MathF.PI * 0.5f); // 0, 90, 180, 270° ridge-line variety on compact hillside lots
            else
                yawOff = (rotSlot & 1) == 1 ? MathF.PI : 0f; // alternate front/back gable pitch asymmetry

            // Grouped ±1.2 m setback along lot depth while preserving road alignment and staying off pavement.
            var grpX = MathF.Floor(b.Cx / 26f);
            var grpZ = MathF.Floor(b.Cz / 26f);
            var gh = BuildingKitMatcher.SpatialHash(grpX * 31.7, grpZ * 47.3);
            var groupBias = ((gh & 0xFFu) / 255f - 0.5f) * 1.4f;     // ±0.7 m grouped block rhythm
            var lotJitter = (((h1 >> 12) & 0xFFu) / 255f - 0.5f) * 1.0f; // ±0.5 m per-house stagger
            var setback = Math.Clamp(groupBias + lotJitter, -1.2f, 1.2f);

            var dirX = MathF.Sin(b.YawRad);
            var dirZ = MathF.Cos(b.YawRad);
            if (scene != null)
            {
                var near = ResidentialPodiumGrader.FindNearestRoad(scene, b.Cx, b.Cz);
                if (near.HasValue)
                {
                    var r = near.Value;
                    var rx = r.X - b.Cx;
                    var rz = r.Z - b.Cz;
                    var movingTowardRoad = (rx * dirX + rz * dirZ) * setback > 0f;
                    var clearM = r.Dist - r.HalfWidth - MathF.Max(b.W, b.D) * 0.5f;
                    if (movingTowardRoad && clearM < 2.4f) setback = -setback;
                }
            }
            offX = dirX * setback;
            offZ = dirZ * setback;
        }

        private static float ComputeHeightMod(in SceneBuildingRec b)
        {
            if (b.H >= 18f) return TowerHeightMod(b.Cx, b.Cz, b.H);
            var slot = BuildingKitMatcher.SpatialHash(b.Cx * 1.9 + 5.7, b.Cz * 1.4 - 11.3) % 13u;
            var t = slot / 12f;
            return b.District == 0 ? 0.88f + t * 0.24f : 0.92f + t * 0.20f;
        }

        internal static float GradedY(in SceneBuildingRec b, LoadedWorldSimScene scene)
        {
            if (scene?.Terrain == null) return b.Y;
            if (b.District != 0) return scene.Terrain.Sample(b.Cx, b.Cz);   // plant commercial/large floors on the rendered ground
            var road = ResidentialPodiumGrader.FindNearestRoad(scene, b.Cx, b.Cz);
            var floor = ResidentialPodiumGrader.GradedFloorY(b, road, scene.Terrain) ?? b.Y;
            return MathF.Min(floor, scene.Terrain.Sample(b.Cx, b.Cz) + 0.62f);
        }

        public static float TowerHeightMod(float cx, float cz, float h)
        {
            if (h < 18f) return 1f;
            var slot = BuildingKitMatcher.SpatialHash(cx * 1.7 + 11.3, cz * 1.3 - 7.9) % 15;
            return 0.86f + slot / 14f * 0.28f;
        }

        private static long Key(int gx, int gz) => ((long)gx << 32) ^ (uint)gz;

        private static List<int> Bucket(Dictionary<long, List<int>> grid, float x, float z)
        {
            var key = Key((int)MathF.Floor(x / BuildingKitMatcher.NeighborAvoidM), (int)MathF.Floor(z / BuildingKitMatcher.NeighborAvoidM));
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(4);
            return list;
        }

        private static void CollectNearby(Dictionary<long, List<int>> grid, SceneBuildingRec[] all, string[] names, int[] tints,
            float cx, float cz, float h, Dictionary<string, float> outMap, HashSet<int> outTints)
        {
            outMap.Clear();
            outTints.Clear();
            var isTower = h >= BuildingKitMatcher.TowerMinH;
            var r = isTower ? BuildingKitMatcher.TowerAvoidM : BuildingKitMatcher.NeighborAvoidM;
            var span = isTower ? 2 : 1;
            var gx = (int)MathF.Floor(cx / BuildingKitMatcher.NeighborAvoidM);
            var gz = (int)MathF.Floor(cz / BuildingKitMatcher.NeighborAvoidM);
            for (var dx = -span; dx <= span; dx++)
            for (var dz = -span; dz <= span; dz++)
            {
                if (!grid.TryGetValue(Key(gx + dx, gz + dz), out var bucket)) continue;
                foreach (var ni in bucket) AddNeighbour(all[ni], names[ni], tints[ni], cx, cz, r * r, outMap, outTints);
            }
        }

        private static void AddNeighbour(in SceneBuildingRec n, string name, int tint, float cx, float cz, float avoidSq,
            Dictionary<string, float> outMap, HashSet<int> outTints)
        {
            double ddx = n.Cx - cx, ddz = n.Cz - cz; // JS maths is double; float here flips ~1 pick in 20k
            var d2 = (float)(ddx * ddx + ddz * ddz);
            if (ddx * ddx + ddz * ddz > avoidSq) return;
            if (!outMap.TryGetValue(name, out var prev) || d2 < prev) outMap[name] = d2;
            if (tint > 0) outTints.Add(tint);
        }
    }
}
