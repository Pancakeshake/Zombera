using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Classifies W5 forest trees that a town layout must clear.</summary>
    public static class ForestTownClearance
    {
        public const byte Keep = 0, OnWater = 1, OnRoad = 2, OnBuilding = 3, OnLot = 4, OnField = 5, OnSlope = 6;

        public static byte[] Classify(
            IReadOnlyList<Vector2> trees, bool[] water, int width, int height, float cellSize,
            Vector2 origin, IReadOnlyList<Vector2[]> roadPoints, IReadOnlyList<float> roadWidths,
            IReadOnlyList<Vector2[]> buildings, IReadOnlyList<Vector2[]> lots, float roadClearanceMeters)
        {
            var reasons = new byte[trees?.Count ?? 0];
            if (trees == null || trees.Count == 0 || width <= 0 || height <= 0 || cellSize <= 0f)
                return reasons;

            var head = new int[width * height];
            var next = new int[trees.Count];
            BucketTrees(trees, head, next, width, height, cellSize, origin);
            MarkWater(reasons, head, next, water);
            MarkRoads(trees, reasons, head, next, roadPoints, roadWidths, width, height, cellSize,
                origin, roadClearanceMeters);
            MarkPolygons(trees, reasons, head, next, buildings, OnBuilding, width, height, cellSize, origin);
            MarkPolygons(trees, reasons, head, next, lots, OnLot, width, height, cellSize, origin);
            return reasons;
        }

        /// <summary>Marks Keep trees on arable or orchard cells OnField, and pasture trees OnField except a hashed keep share.</summary>
        public static void ClassifyFields(IReadOnlyList<Vector2> trees, byte[] result, byte[] uses, int width, int height,
            float cellSize, Vector2 origin, float pastureKeepShare)
        {
            if (trees == null || result == null || uses == null || result.Length != trees.Count ||
                width <= 0 || height <= 0 || cellSize <= 0f || uses.Length != width * height)
                return;
            for (var i = 0; i < trees.Count; i++)
            {
                if (result[i] != Keep || !TryCell(trees[i], width, height, cellSize, origin, out var cell))
                    continue;
                var use = uses[cell];
                if (use == 1 || use == 3 || (use == 2 && Hash01(trees[i]) >= pastureKeepShare))
                    result[i] = OnField;
            }
        }

        /// <summary>Marks Keep trees OnWater where the final ground is below sea level: the game floods it whatever the
        /// hydrology class says. Heights are bilinear between cell centres, the map checks' own sampling.</summary>
        public static void ClassifyBelowSea(IReadOnlyList<Vector2> trees, byte[] result, float[] heights, int width, int height,
            float cellSize, Vector2 origin, float seaLevel)
        {
            if (trees == null || result == null || heights == null || result.Length != trees.Count || width < 2 || height < 2
                || cellSize <= 0f || heights.Length != width * height)
                return;
            for (var i = 0; i < trees.Count; i++)
            {
                if (result[i] == Keep && GroundAt(heights, width, height, cellSize, origin, trees[i]) < seaLevel)
                    result[i] = OnWater;
            }
        }
    
        /// <summary>Marks Keep trees OnSlope where the ground is at least maxSlopeDegrees steep: bare crags, not woods.
        /// From taperStartDegrees up, a hashed share is dropped that grows linearly to all, so woods thin out before the crag.</summary>
        public static void ClassifySteep(IReadOnlyList<Vector2> trees, byte[] result, Func<Vector2, float> slopeDegreesAt,
            float taperStartDegrees, float maxSlopeDegrees)
        {
            if (trees == null || result == null || slopeDegreesAt == null || result.Length != trees.Count)
                return;
            for (var i = 0; i < trees.Count; i++)
            {
                if (result[i] != Keep)
                    continue;
                var slope = slopeDegreesAt(trees[i]);
                if (slope < taperStartDegrees)
                    continue;
                if (slope >= maxSlopeDegrees ||
                    Hash01(trees[i]) >= (maxSlopeDegrees - slope) / (maxSlopeDegrees - taperStartDegrees))
                    result[i] = OnSlope;
            }
        }

        private static double GroundAt(float[] heights, int width, int height, float cellSize, Vector2 origin, Vector2 point)
        {
            var fx = Math.Min(Math.Max((point.x - origin.x) / (double)cellSize - 0.5, 0.0), width - 1);
            var fz = Math.Min(Math.Max((point.y - origin.y) / (double)cellSize - 0.5, 0.0), height - 1);
            var ix = Math.Min((int)fx, width - 2);
            var iz = Math.Min((int)fz, height - 2);
            double tx = fx - ix, tz = fz - iz;
            var row = iz * width + ix;
            var near = heights[row] * (1 - tx) + heights[row + 1] * tx;
            var far = heights[row + width] * (1 - tx) + heights[row + width + 1] * tx;
            return near * (1 - tz) + far * tz;
        }

        private static float Hash01(Vector2 point)
        {
            unchecked
            {
                var x = (uint)(int)Mathf.Floor(point.x * 10f);
                var z = (uint)(int)Mathf.Floor(point.y * 10f);
                var hash = (x * 73856093u) ^ (z * 19349663u);
                hash ^= hash >> 13;
                hash *= 0x5bd1e995u;
                hash ^= hash >> 15;
                return (hash & 0xFFFFFFu) / 16777216f;
            }
        }

        private static void BucketTrees(IReadOnlyList<Vector2> trees, int[] head, int[] next,
            int width, int height, float cellSize, Vector2 origin)
        {
            Array.Fill(head, -1);
            for (var i = 0; i < trees.Count; i++)
            {
                if (!TryCell(trees[i], width, height, cellSize, origin, out var cell))
                    continue;
                next[i] = head[cell];
                head[cell] = i;
            }
        }

        private static void MarkWater(byte[] reasons, int[] head, int[] next, bool[] water)
        {
            if (water == null)
                return;
            var count = Math.Min(water.Length, head.Length);
            for (var cell = 0; cell < count; cell++)
                if (water[cell])
                    MarkCell(reasons, head, next, cell, OnWater);
        }

        private static void MarkRoads(IReadOnlyList<Vector2> trees, byte[] reasons, int[] head, int[] next,
            IReadOnlyList<Vector2[]> roadPoints, IReadOnlyList<float> roadWidths, int width, int height,
            float cellSize, Vector2 origin, float clearance)
        {
            if (roadPoints == null)
                return;
            for (var r = 0; r < roadPoints.Count; r++)
            {
                var points = roadPoints[r];
                if (points == null || points.Length < 2)
                    continue;
                var roadWidth = roadWidths != null && r < roadWidths.Count ? roadWidths[r] : 0f;
                var half = roadWidth * 0.5f + clearance;
                var limit = half * half;
                for (var i = 1; i < points.Length; i++)
                    MarkSegment(trees, reasons, head, next, points[i - 1], points[i], half, limit,
                        width, height, cellSize, origin);
            }
        }

        private static void MarkSegment(IReadOnlyList<Vector2> trees, byte[] reasons, int[] head, int[] next,
            Vector2 a, Vector2 b, float half, float limit, int width, int height, float cellSize,
            Vector2 origin)
        {
            CellRange(Vector2.Min(a, b) - new Vector2(half, half),
                Vector2.Max(a, b) + new Vector2(half, half),
                width, height, cellSize, origin, out var x0, out var x1, out var z0, out var z1);
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    for (var i = head[z * width + x]; i >= 0; i = next[i])
                        if (reasons[i] == Keep && DistanceSq(trees[i], a, b) <= limit)
                            reasons[i] = OnRoad;
                }
            }
        }

        private static void MarkPolygons(IReadOnlyList<Vector2> trees, byte[] reasons, int[] head, int[] next,
            IReadOnlyList<Vector2[]> polygons, byte reason, int width, int height, float cellSize,
            Vector2 origin)
        {
            if (polygons == null)
                return;
            for (var p = 0; p < polygons.Count; p++)
            {
                var polygon = polygons[p];
                if (polygon == null || polygon.Length < 3)
                    continue;
                MarkPolygon(trees, reasons, head, next, polygon, reason, width, height, cellSize, origin);
            }
        }

        private static void MarkPolygon(IReadOnlyList<Vector2> trees, byte[] reasons, int[] head, int[] next,
            Vector2[] polygon, byte reason, int width, int height, float cellSize, Vector2 origin)
        {
            var min = polygon[0];
            var max = polygon[0];
            for (var i = 1; i < polygon.Length; i++)
            {
                min = Vector2.Min(min, polygon[i]);
                max = Vector2.Max(max, polygon[i]);
            }

            // A trunk just outside the edge still stands on the lot or building.
            var margin = StreetPlacementRules.TreeTrunkRadiusMeters;
            var pad = new Vector2(margin, margin);
            CellRange(min - pad, max + pad, width, height, cellSize, origin,
                out var x0, out var x1, out var z0, out var z1);
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    for (var i = head[z * width + x]; i >= 0; i = next[i])
                        if (reasons[i] == Keep && OnPolygon(trees[i], polygon, margin * margin))
                            reasons[i] = reason;
                }
            }
        }

        private static bool OnPolygon(Vector2 point, Vector2[] polygon, float marginSq)
        {
            if (PointInPolygon(point, polygon))
                return true;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
                if (DistanceSq(point, polygon[j], polygon[i]) <= marginSq)
                    return true;
            return false;
        }

        private static void MarkCell(byte[] reasons, int[] head, int[] next, int cell, byte reason)
        {
            for (var i = head[cell]; i >= 0; i = next[i])
                if (reasons[i] == Keep)
                    reasons[i] = reason;
        }

        private static bool TryCell(Vector2 point, int width, int height, float cellSize, Vector2 origin,
            out int cell)
        {
            var x = Mathf.FloorToInt((point.x - origin.x) / cellSize);
            var z = Mathf.FloorToInt((point.y - origin.y) / cellSize);
            cell = z * width + x;
            return x >= 0 && z >= 0 && x < width && z < height;
        }

        private static void CellRange(Vector2 min, Vector2 max, int width, int height, float cellSize,
            Vector2 origin, out int x0, out int x1, out int z0, out int z1)
        {
            x0 = Mathf.Max(0, Mathf.FloorToInt((min.x - origin.x) / cellSize));
            x1 = Mathf.Min(width - 1, Mathf.CeilToInt((max.x - origin.x) / cellSize));
            z0 = Mathf.Max(0, Mathf.FloorToInt((min.y - origin.y) / cellSize));
            z1 = Mathf.Min(height - 1, Mathf.CeilToInt((max.y - origin.y) / cellSize));
        }

        private static float DistanceSq(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq < 1e-6f)
                return (point - a).sqrMagnitude;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return (point - (a + ab * t)).sqrMagnitude;
        }

        private static bool PointInPolygon(Vector2 point, Vector2[] polygon)
        {
            var inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                // Double: in float32 a tree 0.04 mm inside a lot edge at x=10000 m tested outside (P13-R40 s2).
                double ax = polygon[i].x, ay = polygon[i].y, bx = polygon[j].x, by = polygon[j].y;
                if ((ay > point.y) != (by > point.y) &&
                    point.x < (bx - ax) * (point.y - ay) / (by - ay) + ax)
                    inside = !inside;
            }

            return inside;
        }
    }
}
