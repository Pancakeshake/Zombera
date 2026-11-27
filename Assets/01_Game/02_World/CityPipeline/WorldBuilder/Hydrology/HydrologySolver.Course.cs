// HydrologySolver partial: the course of a drainage river, laid in a corridor of low ground.
using System.Globalization;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     A drainage walk steps from cell centre to cell centre, so its course is a list of grid directions.
    ///     Once the hollows are filled, the corridor is the ground within 80 m of that walk that is at most
    ///     2 m above the walk's own ground at the nearest path point. The course is resampled every 50 m,
    ///     relaxed inside the corridor and given the seed's meander where the corridor is wide; the first and
    ///     the last controls are exact, so a confluence, lake or sea join keeps its point.
    /// </summary>
    public static partial class HydrologySolver
    {
        private const int MinCoursePoints = 3;

        /// <summary>Shapes every finished drainage course and exports the share of line with a wide corridor.</summary>
        public static void ShapeCourses(
            RiverPolyline[] rivers, LandformField field, float[] drainage, bool[] protectedPads, bool[] lakes,
            bool[] ocean, int seed)
        {
            if (rivers == null || field == null)
                return;
            var surface = drainage != null && drainage.Length == field.WorldHeights.Length
                ? drainage
                : field.WorldHeights;
            // A cell of another river is not corridor: the last writer owns a shared cell, so a confluence
            // cell counts for one river only, and each course is kept off the others.
            var owner = new int[field.Width * field.Height];
            for (var i = 0; i < rivers.Length; i++)
                if (CanShape(rivers[i]))
                    MarkCourse(owner, field, rivers[i].PointsXZ, i + 1);
            var corridor = new CourseCorridor(field);
            var wide = 0f;
            var total = 0f;
            for (var i = 0; i < rivers.Length; i++)
            {
                var river = rivers[i];
                if (!CanShape(river))
                    continue;
                corridor.Begin(river.PointsXZ, surface, protectedPads, lakes, ocean, owner, i);
                river.PointsXZ = ShapeInCorridor(river.PointsXZ, corridor, seed, river.StableId, out var share);
                var length = PolylineLength(river.PointsXZ);
                wide += share * length;
                total += length;
                ResizePerPoint(river);
            }

            if (total > 0f)
                WorldFeatureExport.Write("p3_corridor", "{\"wideShare\":" +
                    (wide / total).ToString("0.000", CultureInfo.InvariantCulture) + "}");
        }

        /// <summary>One course, for the tests and for a caller that already has the corridor.</summary>
        public static Vector2[] ShapeCourse(
            Vector2[] points, LandformField field, float[] drainage, bool[] protectedPads, int seed,
            ulong stableId, out float freeLength)
        {
            freeLength = 0f;
            if (points == null || points.Length < 2 || field == null)
                return points ?? System.Array.Empty<Vector2>();
            var surface = drainage != null && drainage.Length == field.WorldHeights.Length
                ? drainage
                : field.WorldHeights;
            var corridor = new CourseCorridor(field);
            corridor.Begin(points, surface, protectedPads, null, null, null, 0);
            var shaped = ShapeInCorridor(points, corridor, seed, stableId, out var share);
            freeLength = share * PolylineLength(shaped);
            return shaped;
        }

        /// <summary>True when the river carries no authored per-point data that a new control count would desync.</summary>
        private static bool CanShape(RiverPolyline river) =>
            river?.PointsXZ != null && river.PointsXZ.Length >= MinCoursePoints &&
            river.WidthMeters.Length == river.PointsXZ.Length &&
            river.DepthMeters.Length == river.PointsXZ.Length &&
            river.SurfaceWorldYMeters.Length == 0 && river.WaterfallAtPoint.Length == 0 &&
            river.InOceanAtPoint.Length == 0;

        /// <summary>Rasterizes a course's cells so another river's corridor can leave them out.</summary>
        private static void MarkCourse(int[] owner, LandformField field, Vector2[] points, int value)
        {
            for (var i = 1; i < points.Length; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / (field.CellSize * 0.5f)));
                for (var s = 0; s <= steps; s++)
                {
                    var p = Vector2.Lerp(a, b, s / (float)steps);
                    var x = CellX(field, p.x);
                    var z = CellZ(field, p.y);
                    if (x >= 0 && z >= 0 && x < field.Width && z < field.Height)
                        owner[z * field.Width + x] = value;
                }
            }
        }

        /// <summary>A width and depth per control, linearly resampled when the course gained or lost controls.</summary>
        private static void ResizePerPoint(RiverPolyline river)
        {
            river.WidthMeters = ResampleScalars(river.WidthMeters, river.PointsXZ.Length);
            river.DepthMeters = ResampleScalars(river.DepthMeters, river.PointsXZ.Length);
        }

        private static float[] ResampleScalars(float[] values, int count)
        {
            var result = new float[count];
            if (values == null || values.Length == 0)
                return result;
            for (var i = 0; i < count; i++)
            {
                var at = count == 1 ? 0f : i / (float)(count - 1) * (values.Length - 1);
                var left = Mathf.FloorToInt(at);
                var right = Mathf.Min(left + 1, values.Length - 1);
                result[i] = Mathf.Lerp(values[left], values[right], at - left);
            }

            return result;
        }

        private static float PolylineLength(Vector2[] points)
        {
            var length = 0f;
            for (var i = 1; i < points.Length; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }
    }
}
