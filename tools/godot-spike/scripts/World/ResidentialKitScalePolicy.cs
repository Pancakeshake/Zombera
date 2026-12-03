// ResidentialKitScalePolicy.cs — Wave 11 W11-A1b human-scale residential footprint sizing,
// >= 3.2 m/story floor-to-eave height normalization, and pitched gabled roof kit selection
// (blocks flat-roofed house-courtyard on < 14 m lots and starter neighborhood houses).

using System;
using System.Collections.Generic;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal static class ResidentialKitScalePolicy
    {
        public const float MinResidentialMod = 1.12f;
        public const float MaxResidentialMod = 1.24f;
        public const float MinSafeResidentialFloor = 1.00f;
        public const float MinFloorToEaveHeightM = 3.25f;
        public const float CourtyardMinLotSpanM = 14.0f;
        public const int StarterNeighborhoodMaxIdx = 80;
        private const float CellSizeM = 28f;
        private const float MinNeighborGapM = 1.25f;
        private const float MinRoadEdgeGapM = 2.20f;
        private const float CompactLotMaxSpanM = 15.0f;
        private const float GiantKitSpanM = 23.5f;

        public static float[] BuildSafeResidentialScaleCaps(SceneBuildingRec[] buildings, LoadedWorldSimScene scene)
        {
            var caps = new float[buildings.Length];
            var grid = new Dictionary<long, List<int>>(Math.Max(64, buildings.Length / 4));
            for (var i = 0; i < buildings.Length; i++)
            {
                caps[i] = MaxResidentialMod;
                if (buildings[i].District != 0 || buildings[i].H >= BuildingKitMatcher.TowerMinH) continue;
                AddToCell(grid, buildings[i].Cx, buildings[i].Cz, i);
            }

            for (var i = 0; i < buildings.Length; i++)
            {
                ref readonly var b = ref buildings[i];
                if (b.District != 0 || b.H >= BuildingKitMatcher.TowerMinH) continue;
                var cap = ComputeNeighborSafeCap(i, in b, buildings, grid);
                cap = MathF.Min(cap, ComputeRoadSafeCap(in b, scene));
                caps[i] = FitExpansionToHillside(in b, scene?.Terrain,
                    Math.Clamp(cap, MinSafeResidentialFloor, MaxResidentialMod));
            }
            return caps;
        }

        // Keep optional house enlargement within the stem height at the edge of the planned bench.
        // Corners and wall midpoints are sampled in the parcel frame, so a rotated street row fits too.
        internal static float FitExpansionToHillside(in SceneBuildingRec b, WorldTerrainSampler ground, float cap)
        {
            if (ground == null || cap <= MinSafeResidentialFloor) return cap;
            var c = MathF.Cos(b.YawRad);
            var s = MathF.Sin(b.YawRad);
            for (var z = -1; z <= 1; z++)
            for (var x = -1; x <= 1; x++)
            {
                if (x == 0 && z == 0) continue;
                var lx = x * b.W * 0.5f;
                var lz = z * b.D * 0.5f;
                cap = FitWallExtension(ground, b.Cx, b.Cz, c * lx + s * lz, -s * lx + c * lz, cap);
            }
            return cap;
        }

        private static float FitWallExtension(WorldTerrainSampler ground, float cx, float cz, float dx, float dz, float cap)
        {
            var edgeY = ground.Sample(cx + dx, cz + dz);
            bool Fits(float scale) =>
                MathF.Abs(ground.Sample(cx + dx * scale, cz + dz * scale) - edgeY) <= GodotLotGrader.ResidentialStem;
            if (Fits(cap)) return cap;
            var low = MinSafeResidentialFloor;
            var high = cap;
            // Five halvings resolve the allowed 24% expansion to below one percent of the half-span.
            for (var i = 0; i < 5; i++)
            {
                var middle = (low + high) * 0.5f;
                if (Fits(middle)) low = middle;
                else high = middle;
            }
            return low;
        }

        public static void ApplyResidentialFootprintScale(
            int index, in SceneBuildingRec b, float[] safeCaps, uint h0, out float wMod, out float dMod)
        {
            var cap = safeCaps != null && (uint)index < (uint)safeCaps.Length ? safeCaps[index] : MaxResidentialMod;
            var rawW = MinResidentialMod + ((h0 & 0xFFu) / 255f) * (MaxResidentialMod - MinResidentialMod);
            var rawD = MinResidentialMod + (((h0 >> 8) & 0xFFu) / 255f) * (MaxResidentialMod - MinResidentialMod);
            wMod = MathF.Max(MinSafeResidentialFloor, MathF.Min(rawW, cap));
            dMod = MathF.Max(MinSafeResidentialFloor, MathF.Min(rawD, cap));
        }

        public static float NormalizeResidentialHeightMod(
            in SceneBuildingRec b, in KitEntry kit, string name, float yawOff, float wMod, float dMod, float baseMod)
        {
            if (b.District != 0 || b.H >= BuildingKitMatcher.TowerMinH || kit.Height <= 0.5f) return baseMod;
            var qt = MathF.Abs(MathF.Sin(yawOff)) > 0.5f;
            float sx = ((qt ? b.D : b.W) * wMod) / MathF.Max(0.5f, kit.Width);
            float sz = ((qt ? b.W : b.D) * dMod) / MathF.Max(0.5f, kit.Depth);
            float naturalH = kit.Height * ((sx + sz) * 0.5f);

            int recFloors = b.Floors > 0 ? b.Floors : (b.H >= 6.4f ? 2 : 1);
            int kitFloors = kit.Height >= 7.4f ? 2 : 1;
            int stories = Math.Clamp(Math.Max(recFloors, kitFloors), 1, 3);
            bool isPitched = BuildingKitMatcher.IsGabledKitName(name);
            float roofAdd = isPitched ? 2.25f : 0.45f;
            float minTotalH = MathF.Max(stories * MinFloorToEaveHeightM + roofAdd, kit.Height * 0.96f);
            float maxTotalH = MathF.Max(minTotalH * 1.24f, stories * 4.35f + roofAdd);
            float desiredH = Math.Clamp(MathF.Max(b.H * baseMod, minTotalH), minTotalH, maxTotalH);
            return Math.Clamp(desiredH / MathF.Max(1.5f, naturalH), 0.92f, 2.25f);
        }

        public static List<string> FilterResidentialPool(
            List<string> pool, Dictionary<string, KitEntry> byName, int buildingIndex, in SceneBuildingRec b, List<string> scratch)
        {
            if (pool == null || pool.Count <= 1 || b.District != 0 || b.H >= BuildingKitMatcher.TowerMinH) return pool;
            var blockCourtyard = MathF.Min(b.W, b.D) < CourtyardMinLotSpanM || buildingIndex <= StarterNeighborhoodMaxIdx;
            if (!blockCourtyard) return pool;

            var compactLot = MathF.Max(b.W, b.D) < CompactLotMaxSpanM;
            scratch.Clear();
            for (var i = 0; i < pool.Count; i++)
            {
                var name = pool[i];
                if (BuildingKitMatcher.IsFlatCourtyardHouseKit(name) || !BuildingKitMatcher.IsGabledKitName(name)) continue;
                if (compactLot && byName.TryGetValue(name, out var e) && MathF.Max(e.Width, e.Depth) >= GiantKitSpanM) continue;
                scratch.Add(name);
            }
            if (scratch.Count > 0) return scratch;

            for (var i = 0; i < pool.Count; i++)
            {
                var name = pool[i];
                if (!BuildingKitMatcher.IsFlatCourtyardHouseKit(name)) scratch.Add(name);
            }
            return scratch.Count > 0 ? scratch : pool;
        }

        private static float ComputeNeighborSafeCap(
            int idx, in SceneBuildingRec b, SceneBuildingRec[] all, Dictionary<long, List<int>> grid)
        {
            var cap = MaxResidentialMod;
            int gx = (int)MathF.Floor(b.Cx / CellSizeM), gz = (int)MathF.Floor(b.Cz / CellSizeM);
            float hwA = b.W * 0.5f, hdA = b.D * 0.5f, cosA = MathF.Cos(b.YawRad), sinA = MathF.Sin(b.YawRad);

            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                if (!grid.TryGetValue(PackKey(gx + dx, gz + dz), out var bucket)) continue;
                cap = MathF.Min(cap, ScanBucketClearance(idx, in b, hwA, hdA, cosA, sinA, all, bucket));
            }
            return cap;
        }

        private static float ScanBucketClearance(
            int idx, in SceneBuildingRec b, float hwA, float hdA, float cosA, float sinA,
            SceneBuildingRec[] all, List<int> bucket)
        {
            var cap = MaxResidentialMod;
            for (var k = 0; k < bucket.Count; k++)
            {
                var j = bucket[k];
                if (j == idx) continue;
                ref readonly var n = ref all[j];
                float dx = n.Cx - b.Cx, dz = n.Cz - b.Cz;
                float distSq = dx * dx + dz * dz;
                if (distSq < 1e-3f || distSq > CellSizeM * CellSizeM) continue;

                float dist = MathF.Sqrt(distSq);
                float ux = dx / dist, uz = dz / dist;
                float projA = ProjectedHalfExtent(hwA, hdA, cosA, sinA, ux, uz);
                float projB = ProjectedHalfExtent(n.W * 0.5f, n.D * 0.5f, MathF.Cos(n.YawRad), MathF.Sin(n.YawRad), ux, uz);
                float allowed = (dist - MinNeighborGapM) / MathF.Max(0.5f, projA + projB);
                if (allowed < cap) cap = allowed;
            }
            return cap;
        }

        private static float ComputeRoadSafeCap(in SceneBuildingRec b, LoadedWorldSimScene scene)
        {
            if (scene == null || ResidentialPodiumGrader.FindNearestRoad(scene, b.Cx, b.Cz) is not { } road)
                return MaxResidentialMod;
            float dx = road.X - b.Cx, dz = road.Z - b.Cz;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist < 0.5f) return MinSafeResidentialFloor;
            float proj = ProjectedHalfExtent(b.W * 0.5f, b.D * 0.5f, MathF.Cos(b.YawRad), MathF.Sin(b.YawRad), dx / dist, dz / dist);
            return (road.Dist - road.HalfWidth - MinRoadEdgeGapM) / MathF.Max(0.5f, proj);
        }

        private static float ProjectedHalfExtent(float hw, float hd, float cosY, float sinY, float ux, float uz) =>
            hw * MathF.Abs(ux * cosY - uz * sinY) + hd * MathF.Abs(ux * sinY + uz * cosY);

        private static void AddToCell(Dictionary<long, List<int>> grid, float x, float z, int idx)
        {
            var key = PackKey((int)MathF.Floor(x / CellSizeM), (int)MathF.Floor(z / CellSizeM));
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(6);
            list.Add(idx);
        }

        private static long PackKey(int gx, int gz) => ((long)gx << 32) ^ (uint)gz;
    }
}
