using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    public static partial class HillsideDistrictPlanner
    {
        private static Rect BlockBounds(IReadOnlyList<CityNamedArea> blocks)
        {
            var result = blocks[0].boundsXZ;
            for (var i = 1; i < blocks.Count; i++)
            {
                var b = blocks[i].boundsXZ;
                result = Rect.MinMaxRect(Mathf.Min(result.xMin, b.xMin), Mathf.Min(result.yMin, b.yMin),
                    Mathf.Max(result.xMax, b.xMax), Mathf.Max(result.yMax, b.yMax));
            }

            return result;
        }

        private static bool NearBlocks(Vector2 point, IReadOnlyList<CityNamedArea> blocks, float margin)
        {
            for (var i = 0; i < blocks.Count; i++)
            {
                var bounds = blocks[i].boundsXZ;
                if (point.x >= bounds.xMin - margin && point.x <= bounds.xMax + margin &&
                    point.y >= bounds.yMin - margin && point.y <= bounds.yMax + margin)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     A hillside lot may not take ground a town block or an earlier hillside lot already
        ///     holds: the benches are added after the town's pieces, so this is where a strip would
        ///     otherwise be laid over them.
        /// </summary>
        private static bool LotBlocked(Vector2[] corners, IReadOnlyList<CityNamedArea> blocks, Plan plan)
        {
            var min = corners[0];
            var max = corners[0];
            for (var i = 1; i < corners.Length; i++)
            {
                min = Vector2.Min(min, corners[i]);
                max = Vector2.Max(max, corners[i]);
            }

            for (var i = 0; i < blocks.Count; i++)
                if (Overlaps(min, max, blocks[i].boundsXZ, 0.05f))
                    return true;
            for (var p = 0; p < plan.Planned.Count; p++)
            {
                var lots = plan.Planned[p].Lots;
                for (var l = 0; l < lots.Count; l++)
                {
                    var outline = lots[l].Outline;
                    if (outline == null || outline.Length < 3)
                        continue;
                    var low = new Vector2(outline[0][0], outline[0][1]);
                    var high = low;
                    for (var i = 1; i < outline.Length; i++)
                    {
                        low = Vector2.Min(low, new Vector2(outline[i][0], outline[i][1]));
                        high = Vector2.Max(high, new Vector2(outline[i][0], outline[i][1]));
                    }

                    if (Overlaps(min, max, low, high, 0.05f))
                        return true;
                }
            }

            return false;
        }

        private static bool Overlaps(Vector2 minA, Vector2 maxA, Rect b, float margin) =>
            Mathf.Max(0f, Mathf.Min(maxA.x, b.xMax) - Mathf.Max(minA.x, b.xMin)) *
            Mathf.Max(0f, Mathf.Min(maxA.y, b.yMax) - Mathf.Max(minA.y, b.yMin)) > 1f;

        private static bool Overlaps(Vector2 minA, Vector2 maxA, Vector2 minB, Vector2 maxB, float margin) =>
            Mathf.Max(0f, Mathf.Min(maxA.x, maxB.x) - Mathf.Max(minA.x, minB.x)) *
            Mathf.Max(0f, Mathf.Min(maxA.y, maxB.y) - Mathf.Max(minA.y, minB.y)) > 1f;

        private static bool NearRoads(Vector2 point, IReadOnlyList<RoadPolyline> roads, float margin)
        {
            if (roads == null)
                return false;
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                for (var i = 1; i < points.Count; i++)
                    if (SegmentDistance(point, points[i - 1], points[i]) <= margin)
                        return true;
            }

            return false;
        }

        private static bool InField(LandformField field, Vector2 point) =>
            point.x >= field.OriginXZ.x && point.y >= field.OriginXZ.y &&
            point.x <= field.OriginXZ.x + (field.Width - 1) * field.CellSize &&
            point.y <= field.OriginXZ.y + (field.Height - 1) * field.CellSize;

        private static bool DryLine(Vector2 a, Vector2 b, InlandWaterFootprintPlan water, LandformField field,
            float seaLevel)
        {
            var length = Vector2.Distance(a, b);
            var steps = Mathf.Max(1, Mathf.CeilToInt(length / 8f));
            for (var s = 0; s <= steps; s++)
            {
                var point = Vector2.Lerp(a, b, s / (float)steps);
                if (Sample(field, point) <= seaLevel + 0.2f || Wet(water, point))
                    return false;
            }

            return true;
        }

        private static bool Wet(InlandWaterFootprintPlan water, Vector2 point)
        {
            var plan = water?.SourcePlan;
            if (plan?.WaterClass == null)
                return false;
            var x = Mathf.FloorToInt((point.x - plan.OriginXZ.x) / plan.CellSizeMeters);
            var z = Mathf.FloorToInt((point.y - plan.OriginXZ.y) / plan.CellSizeMeters);
            if (x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                return false;
            return plan.WaterClass[plan.Index(x, z)] != WorldWaterClass.None;
        }

        private static bool NearWater(InlandWaterFootprintPlan water, Vector2 point, float reach)
        {
            var plan = water?.SourcePlan;
            if (plan?.WaterClass == null)
                return false;
            var cells = Mathf.CeilToInt(reach / plan.CellSizeMeters);
            var cx = Mathf.FloorToInt((point.x - plan.OriginXZ.x) / plan.CellSizeMeters);
            var cz = Mathf.FloorToInt((point.y - plan.OriginXZ.y) / plan.CellSizeMeters);
            for (var dz = -cells; dz <= cells; dz++)
            for (var dx = -cells; dx <= cells; dx++)
            {
                var x = cx + dx;
                var z = cz + dz;
                if (x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                    continue;
                var cls = plan.WaterClass[plan.Index(x, z)];
                if (cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake)
                    return true;
            }

            return false;
        }

        private static float Slope(LandformField field, Vector2 point) =>
            GradientAt(field, point, Mathf.Max(4f, field.CellSize)).magnitude;

        private static float Sample(LandformField field, Vector2 point) =>
            LandformFieldSampling.SampleBilinear(field, point.x, point.y);

        private static void Project(List<Vector2> points, Vector2 contour, Vector2 downhill,
            out float minC, out float maxC, out float minD, out float maxD)
        {
            minC = maxC = Vector2.Dot(points[0], contour);
            minD = maxD = Vector2.Dot(points[0], downhill);
            for (var i = 1; i < points.Count; i++)
            {
                var c = Vector2.Dot(points[i], contour);
                var d = Vector2.Dot(points[i], downhill);
                minC = Mathf.Min(minC, c);
                maxC = Mathf.Max(maxC, c);
                minD = Mathf.Min(minD, d);
                maxD = Mathf.Max(maxD, d);
            }
        }

        private static float Project(Vector2 point, Vector2 axis) => Vector2.Dot(point, axis);

        private static long Key(Vector2 point, float step) =>
            ((long)Mathf.RoundToInt(point.x / step) << 32) ^
            (uint)Mathf.RoundToInt(point.y / step);

        private static float SegmentDistance(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return Vector2.Distance(point, a + delta * t);
        }

        private static float[] BoundsOf(Vector2[] points)
        {
            var min = points[0];
            var max = points[0];
            for (var i = 1; i < points.Length; i++)
            {
                min = Vector2.Min(min, points[i]);
                max = Vector2.Max(max, points[i]);
            }

            return new[] { min.x, min.y, max.x, max.y };
        }

        private static float[][] Jagged(Vector2[] points)
        {
            var result = new float[points.Length][];
            for (var i = 0; i < points.Length; i++)
                result[i] = new[] { points[i].x, points[i].y };
            return result;
        }

        private static string Cardinal(Vector2 outward) =>
            Mathf.Abs(outward.x) > Mathf.Abs(outward.y)
                ? (outward.x > 0f ? "East" : "West")
                : (outward.y > 0f ? "North" : "South");

        private sealed class Component
        {
            public readonly List<Vector2> Points = new List<Vector2>();
            public int BuildableCount;
        }
    }
}