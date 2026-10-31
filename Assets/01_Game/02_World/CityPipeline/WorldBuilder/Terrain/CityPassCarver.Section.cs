using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The valley cross-section: the design bed is swept along the corridor centreline, then every cell
    ///     that needs lowering is written to its bed plus the wall rise (flat floor, then the wall slope,
    ///     then a blend back into natural ground). Only ever lowers.
    /// </summary>
    public static partial class CityPassCarver
    {
        private static int CarveCorridor(
            LandformField field,
            CorridorInfo info,
            bool[] blocked,
            bool[] waterMask,
            Report report,
            bool[] coreMask)
        {
            var stations = info.Stations;
            var profile = info.Profile;
            var noCarve = info.NoCarve;
            if (stations == null || profile == null || stations.Length != profile.Length)
                return 0;

            var floorHalf = info.FloorHalfWidthMeters;
            var radius = Mathf.Min(MaxWallRunMeters + floorHalf + WallBlendMeters,
                floorHalf + info.MaxCutMeters / Mathf.Max(0.05f, info.WallTan) + WallBlendMeters);
            Bounds2D(stations, field, radius, out var minX, out var maxX, out var minZ, out var maxZ);
            var cells = new CorridorBed
            {
                MinX = minX,
                MinZ = minZ,
                SpanX = maxX - minX + 1,
                SpanZ = maxZ - minZ + 1
            };
            cells.Target = new float[cells.SpanX * cells.SpanZ];
            cells.Distance = new float[cells.Target.Length];
            for (var i = 0; i < cells.Target.Length; i++)
            {
                cells.Target[i] = float.NaN;
                cells.Distance[i] = float.PositiveInfinity;
            }

            BuildBed(field, stations, profile, noCarve, blocked, waterMask, radius, cells);
            return WriteBed(field, info, cells, report, coreMask);
        }

        private sealed class CorridorBed
        {
            public int MinX;
            public int MinZ;
            public int SpanX;
            public int SpanZ;
            public float[] Target;
            public float[] Distance;

            public int Local(int x, int z) => (z - MinZ) * SpanX + (x - MinX);
        }

        /// <summary>
        ///     Pass 1: the design bed. A cell takes the NEAREST point on the centreline and the profile
        ///     interpolated between that segment's end stations. (Minimum over all segments was tried and is
        ///     wrong: every segment within the flat floor width contributes, so it picks the lowest bed 60 m
        ///     up- or down-slope and the floor saw-tooths.)
        /// </summary>
        private static void BuildBed(
            LandformField field,
            Vector2[] stations,
            float[] profile,
            bool[] noCarve,
            bool[] blocked,
            bool[] waterMask,
            float radius,
            CorridorBed cells)
        {
            var radiusSquared = radius * radius;
            for (var i = 0; i + 1 < stations.Length; i++)
            {
                if (noCarve[i] || noCarve[i + 1])
                    continue;
                var a = stations[i];
                var b = stations[i + 1];
                var ab = b - a;
                var lengthSquared = ab.sqrMagnitude;
                if (lengthSquared < 1e-6f)
                    continue;
                SegmentCells(field, a, b, radius, cells, out var segMinX, out var segMaxX,
                    out var segMinZ, out var segMaxZ);
                for (var z = segMinZ; z <= segMaxZ; z++)
                for (var x = segMinX; x <= segMaxX; x++)
                    ConsiderBedCell(field, a, ab, lengthSquared, profile[i], profile[i + 1],
                        radiusSquared, blocked, waterMask, cells, x, z);
            }
        }

        private static void ConsiderBedCell(
            LandformField field, Vector2 a, Vector2 ab, float lengthSquared, float targetA, float targetB,
            float radiusSquared, bool[] blocked, bool[] waterMask, CorridorBed cells, int x, int z)
        {
            var index = field.Index(x, z);
            if (blocked[index] || (waterMask != null && waterMask[index]))
                return;
            var cell = field.CellCenterXZ(x, z);
            var t = Mathf.Clamp01(Vector2.Dot(cell - a, ab) / lengthSquared);
            var distance = (cell - (a + ab * t)).sqrMagnitude;
            if (distance > radiusSquared)
                return;
            var local = cells.Local(x, z);
            if (distance >= cells.Distance[local])
                return;
            cells.Distance[local] = distance;
            cells.Target[local] = targetA + (targetB - targetA) * t;
        }

        private static void SegmentCells(
            LandformField field, Vector2 a, Vector2 b, float radius, CorridorBed cells,
            out int minX, out int maxX, out int minZ, out int maxZ)
        {
            minX = Mathf.Clamp(
                Mathf.FloorToInt((Mathf.Min(a.x, b.x) - radius - field.OriginXZ.x) / field.CellSize),
                cells.MinX, cells.MinX + cells.SpanX - 1);
            maxX = Mathf.Clamp(
                Mathf.CeilToInt((Mathf.Max(a.x, b.x) + radius - field.OriginXZ.x) / field.CellSize),
                cells.MinX, cells.MinX + cells.SpanX - 1);
            minZ = Mathf.Clamp(
                Mathf.FloorToInt((Mathf.Min(a.y, b.y) - radius - field.OriginXZ.y) / field.CellSize),
                cells.MinZ, cells.MinZ + cells.SpanZ - 1);
            maxZ = Mathf.Clamp(
                Mathf.CeilToInt((Mathf.Max(a.y, b.y) + radius - field.OriginXZ.y) / field.CellSize),
                cells.MinZ, cells.MinZ + cells.SpanZ - 1);
        }

        /// <summary>Pass 2: write each cell to its bed plus the wall rise. Only ever lowers.</summary>
        private static int WriteBed(
            LandformField field, CorridorInfo info, CorridorBed cells, Report report, bool[] coreMask)
        {
            var floorHalf = info.FloorHalfWidthMeters;
            var heights = field.WorldHeights;
            var carved = 0;
            for (var z = 0; z < cells.SpanZ; z++)
            for (var x = 0; x < cells.SpanX; x++)
            {
                var local = z * cells.SpanX + x;
                var target = cells.Target[local];
                if (float.IsNaN(target))
                    continue;
                var index = field.Index(cells.MinX + x, cells.MinZ + z);
                var distance = Mathf.Sqrt(cells.Distance[local]);
                var wallRise = Mathf.Max(0f, distance - floorHalf) * info.WallTan;
                var before = heights[index];
                var drop = before - (target + wallRise);
                if (drop < MinRemovalMeters)
                    continue;
                var weight = BlendWeight(distance, floorHalf);
                var after = before - drop * weight;
                if (after >= before)
                    continue;
                heights[index] = after;
                carved++;
                report.LoweredCells++;
                report.RemovedVolumeCubicMeters += (before - after) * field.CellSize * field.CellSize;
                if (coreMask != null && coreMask[index])
                    report.OrogenCoreLowered++;
            }

            return carved;
        }

        private static float BlendWeight(float distance, float floorHalf)
        {
            if (distance <= floorHalf + MaxWallRunMeters)
                return 1f;
            var weight = 1f - Mathf.SmoothStep(0f, 1f,
                (distance - floorHalf - MaxWallRunMeters) / Mathf.Max(1f, WallBlendMeters));
            return Mathf.Clamp01(weight);
        }

        /// <summary>Cell-space bounding box of the stations, expanded by the carve radius and clamped to the field.</summary>
        private static void Bounds2D(
            Vector2[] stations, LandformField field, float radius,
            out int minX, out int maxX, out int minZ, out int maxZ)
        {
            var minWorldX = float.MaxValue;
            var maxWorldX = float.MinValue;
            var minWorldZ = float.MaxValue;
            var maxWorldZ = float.MinValue;
            for (var i = 0; i < stations.Length; i++)
            {
                minWorldX = Mathf.Min(minWorldX, stations[i].x);
                maxWorldX = Mathf.Max(maxWorldX, stations[i].x);
                minWorldZ = Mathf.Min(minWorldZ, stations[i].y);
                maxWorldZ = Mathf.Max(maxWorldZ, stations[i].y);
            }

            minX = Mathf.Clamp(
                Mathf.FloorToInt((minWorldX - radius - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            maxX = Mathf.Clamp(
                Mathf.CeilToInt((maxWorldX + radius - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            minZ = Mathf.Clamp(
                Mathf.FloorToInt((minWorldZ - radius - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            maxZ = Mathf.Clamp(
                Mathf.CeilToInt((maxWorldZ + radius - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
        }
    }
}
