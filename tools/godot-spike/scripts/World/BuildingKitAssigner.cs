// BuildingKitAssigner.cs — building-lod.js attachBuildings pass: walks buildings in scene order, avoiding the
// kit names and wall tints already used within 28 m (64 m for towers), then grades residential podiums.

using System;
using System.Collections.Generic;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public struct KitAssignment
    {
        public int Kit;       // index into the kit list, -1 = none
        public int Tint;      // RES_WALL_TINTS index
        public float FloorY;  // building base Y after podium grading
        public float HeightMod;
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
                var pool = BuildingKitMatcher.CandidatePoolFor(useName, b.W, b.D, b.H, kits, poolCache);
                CollectNearby(grid, buildings, names, tints, b.Cx, b.Cz, b.H, avoid, avoidTints);
                names[i] = BuildingKitMatcher.PickLayoutForBuilding(pool, byName, b.Cx, b.Cz, b.W, b.D, b.H, avoid);
                tints[i] = BuildingKitMatcher.PickResidentialTintIndex(b.Cx, b.Cz, b.UseId, b.H, avoidTints);
                result[i] = new KitAssignment
                {
                    Kit = names[i] != null && indexOf.TryGetValue(names[i], out var k) ? k : -1,
                    Tint = tints[i],
                    FloorY = GradedY(b, scene),
                    HeightMod = TowerHeightMod(b.Cx, b.Cz, b.H),
                };
                if (string.IsNullOrEmpty(names[i])) continue;
                Bucket(grid, b.Cx, b.Cz).Add(i);
            }
            return result;
        }

        internal static float GradedY(in SceneBuildingRec b, LoadedWorldSimScene scene)
        {
            if (scene?.Terrain == null) return b.Y;
            if (b.District != 0) return scene.Terrain.Sample(b.Cx, b.Cz);   // plant commercial/large floors on the rendered ground
            var road = ResidentialPodiumGrader.FindNearestRoad(scene, b.Cx, b.Cz);
            var floor = ResidentialPodiumGrader.GradedFloorY(b, road, scene.Terrain) ?? b.Y; return MathF.Min(floor, scene.Terrain.Sample(b.Cx, b.Cz) + 0.62f);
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
