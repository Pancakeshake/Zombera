// GodotGameStartDistrictIndex.cs — O(N) 80m spatial hash grid over LoadedWorldSimScene buildings
// computing neighborhood density, fast O(1) building clearance, and 4 guaranteed-distinct district
// anchors (Suburban, Downtown, Rural, Industrial) for GodotGameStartWorldResolver.

using System;
using System.Collections.Generic;
using Zombera.World.Population;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GameStartDistrictIndex
    {
        private const float CellSizeM = 80f;

        public readonly LoadedWorldSimScene Scene;
        public readonly int[] Density80m;
        public readonly float SeaLevelY;
        public readonly float[] AnchorX = new float[4];
        public readonly float[] AnchorZ = new float[4];
        public readonly int[] AnchorBuildingIdx = { -1, -1, -1, -1 };
        private readonly Dictionary<long, List<int>> _grid = new(2048);

        public GameStartDistrictIndex(LoadedWorldSimScene scene)
        {
            Scene = scene;
            var bldgs = scene?.Buildings;
            var n = bldgs?.Count ?? 0;
            Density80m = new int[n];
            SeaLevelY = ComputeSeaLevel(scene);
            if (n == 0) return;

            for (var i = 0; i < n; i++)
            {
                var key = CellKey(bldgs[i].X, bldgs[i].Z);
                if (!_grid.TryGetValue(key, out var cell)) { cell = new List<int>(8); _grid[key] = cell; }
                cell.Add(i);
            }
            ComputeDensitiesFromGrid(bldgs);
            ResolveDistinctDistrictAnchors(bldgs);
        }

        public float ComputeMinBuildingClearanceFast(float x, float z)
        {
            var bldgs = Scene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return 99f;
            var cx = (int)MathF.Floor(x / CellSizeM);
            var cz = (int)MathF.Floor(z / CellSizeM);
            var minClear = float.MaxValue;
            for (var oz = -1; oz <= 1; oz++)
                for (var ox = -1; ox <= 1; ox++)
                {
                    if (!_grid.TryGetValue(PackCell(cx + ox, cz + oz), out var cell)) continue;
                    for (var k = 0; k < cell.Count; k++)
                    {
                        var clear = GodotGameStartWorldResolver.ComputeSingleBuildingClearance(bldgs[cell[k]], x, z);
                        if (clear < minClear) minClear = clear;
                    }
                }
            return minClear;
        }

        public void CollectBuildingsWithinRadius(float x, float z, float radiusM, List<int> dst)
        {
            dst.Clear();
            var bldgs = Scene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return;
            var span = Math.Max(1, (int)MathF.Ceiling(radiusM / CellSizeM));
            var cx = (int)MathF.Floor(x / CellSizeM);
            var cz = (int)MathF.Floor(z / CellSizeM);
            var r2 = radiusM * radiusM;
            for (var oz = -span; oz <= span; oz++)
                for (var ox = -span; ox <= span; ox++)
                {
                    if (!_grid.TryGetValue(PackCell(cx + ox, cz + oz), out var cell)) continue;
                    for (var k = 0; k < cell.Count; k++)
                    {
                        var idx = cell[k];
                        var dx = bldgs[idx].X - x;
                        var dz = bldgs[idx].Z - z;
                        if (dx * dx + dz * dz <= r2) dst.Add(idx);
                    }
                }
        }

        public float SampleY(float x, float z, float fallbackY = 0f) =>
            Scene?.Terrain != null ? Scene.Terrain.Sample(x, z) : fallbackY;

        public float SampleSlopeDeg(float x, float z)
        {
            var t = Scene?.Terrain;
            if (t == null) return 0f;
            const float d = 1.5f;
            var gx = (t.Sample(x + d, z) - t.Sample(x - d, z)) / (2f * d);
            var gz = (t.Sample(x, z + d) - t.Sample(x, z - d)) / (2f * d);
            return MathF.Atan(MathF.Sqrt(gx * gx + gz * gz)) * (180f / MathF.PI);
        }

        private void ComputeDensitiesFromGrid(List<WorldSimBuildingMeta> bldgs)
        {
            const float r2 = 80f * 80f;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var bi = bldgs[i];
                var cx = (int)MathF.Floor(bi.X / CellSizeM);
                var cz = (int)MathF.Floor(bi.Z / CellSizeM);
                var count = 0;
                for (var oz = -1; oz <= 1; oz++)
                    for (var ox = -1; ox <= 1; ox++)
                    {
                        if (!_grid.TryGetValue(PackCell(cx + ox, cz + oz), out var cell)) continue;
                        for (var k = 0; k < cell.Count; k++)
                        {
                            var j = cell[k];
                            if (j == i) continue;
                            var dx = bi.X - bldgs[j].X;
                            var dz = bi.Z - bldgs[j].Z;
                            if (dx * dx + dz * dz <= r2) count++;
                        }
                    }
                Density80m[i] = count;
            }
        }

        private static float ComputeSeaLevel(LoadedWorldSimScene scene)
        {
            var bldgs = scene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return -2.0f;
            var maxY = float.MinValue;
            for (var i = 0; i < bldgs.Count; i++) if (bldgs[i].Y > maxY) maxY = bldgs[i].Y;
            return maxY > 2.0f ? 0.0f : -2.0f;
        }

        private void ResolveDistinctDistrictAnchors(List<WorldSimBuildingMeta> bldgs)
        {
            // Order: 1=Downtown (densest urban core), 2=Rural (lowest-density outskirts),
            // 3=Industrial (fringe/industrial >= 115m away), 0=Suburban (residential >= 105m from all 3).
            AnchorBuildingIdx[1] = PickBestAnchor(bldgs, 1, Array.Empty<int>(), 0f);
            RecordAnchor(bldgs, 1);
            AnchorBuildingIdx[2] = PickBestAnchor(bldgs, 2, new[] { 1 }, 140f);
            RecordAnchor(bldgs, 2);
            AnchorBuildingIdx[3] = PickBestAnchor(bldgs, 3, new[] { 1, 2 }, 115f);
            RecordAnchor(bldgs, 3);
            AnchorBuildingIdx[0] = PickBestAnchor(bldgs, 0, new[] { 1, 2, 3 }, 105f);
            RecordAnchor(bldgs, 0);
        }

        private void RecordAnchor(List<WorldSimBuildingMeta> bldgs, int locIdx)
        {
            var bi = AnchorBuildingIdx[locIdx];
            if (bi >= 0 && bi < bldgs.Count) { AnchorX[locIdx] = bldgs[bi].X; AnchorZ[locIdx] = bldgs[bi].Z; }
        }

        private int PickBestAnchor(List<WorldSimBuildingMeta> bldgs, int locIdx, int[] avoidLocs, float minSepM)
        {
            var bestIdx = -1;
            var bestScore = float.NegativeInfinity;
            for (var i = 0; i < bldgs.Count; i++)
            {
                var b = bldgs[i];
                if (!PassesSeparation(b.X, b.Z, avoidLocs, minSepM)) continue;
                var ty = SampleY(b.X, b.Z, b.Y);
                if (ty <= SeaLevelY + 0.5f || SampleSlopeDeg(b.X, b.Z) > 26f) continue;

                var score = ScoreAnchorBuilding(b, Density80m[i], locIdx);
                if (score > bestScore) { bestScore = score; bestIdx = i; }
            }
            if (bestIdx >= 0) return bestIdx;
            return minSepM > 85f ? PickBestAnchor(bldgs, locIdx, avoidLocs, 85f) : 0;
        }

        private bool PassesSeparation(float x, float z, int[] avoidLocs, float minSepM)
        {
            var minSq = minSepM * minSepM;
            for (var k = 0; k < avoidLocs.Length; k++)
            {
                var a = avoidLocs[k];
                if (AnchorBuildingIdx[a] < 0) continue;
                var dx = x - AnchorX[a];
                var dz = z - AnchorZ[a];
                if (dx * dx + dz * dz < minSq) return false;
            }
            return true;
        }

        private float ScoreAnchorBuilding(WorldSimBuildingMeta b, int density, int locIdx)
        {
            var u = (b.Use ?? "").ToLowerInvariant();
            var isRes = b.Kind == HouseKind.Residential || u.Contains("house") || u.Contains("res");
            var isInd = u.Contains("ind") || u.Contains("ware") || u.Contains("depot") || u.Contains("fact") || u.Contains("garage") || u.Contains("barn");
            var isCom = b.Kind != HouseKind.Residential || u.Contains("com") || u.Contains("shop") || u.Contains("office") || u.Contains("apart") || u.Contains("store");
            var area = b.Width * b.Depth;

            return locIdx switch
            {
                1 => density * 4.5f + (isCom ? 30f : 0f) + b.Height * 3.0f,
                2 => -density * 8.0f + (density <= 6 ? 60f : 0f) + (isRes ? 18f : 0f) + DistFromAnchor(b.X, b.Z, 1) * 0.04f,
                3 => (isInd ? 90f : (isCom ? 28f : 0f)) + MathF.Min(area, 400f) * 0.14f - MathF.Abs(density - 9f) * 1.5f,
                _ => (isRes ? 55f : -25f) - MathF.Abs(density - 12f) * 2.2f + (density >= 4 && density <= 26 ? 25f : 0f)
            };
        }

        private float DistFromAnchor(float x, float z, int locIdx) =>
            AnchorBuildingIdx[locIdx] < 0 ? 0f : MathF.Sqrt((x - AnchorX[locIdx]) * (x - AnchorX[locIdx]) + (z - AnchorZ[locIdx]) * (z - AnchorZ[locIdx]));

        private static long CellKey(float x, float z) => PackCell((int)MathF.Floor(x / CellSizeM), (int)MathF.Floor(z / CellSizeM));
        private static long PackCell(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
    }
}
