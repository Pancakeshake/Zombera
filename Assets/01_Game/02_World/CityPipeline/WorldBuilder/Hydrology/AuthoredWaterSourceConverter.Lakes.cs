using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Closed authored courses to <see cref="LakeRecord" />: the lake half of the authored-water contract.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A closed course is a lake OUTLINE. The author draws the water's edge, so the ring is the waterline and
    ///     its fill is the basin to excavate - a different reading of the same point list a river uses, where the
    ///     points are a CENTRELINE and the width is authored per control. That difference is why the two halves are
    ///     built by separate methods rather than by one that branches.
    ///     </para>
    ///     <para>
    ///     BOTH representations are published, because two consumers need different ones and neither can derive the
    ///     other cheaply. <see cref="LakeRecord.OutlineXZ" /> is the ordered waterline that the renderer meshes and
    ///     that <c>WaterVolumeRegistry</c> tests point containment against; <see cref="LakeRecord.BasinCellCentersXZ" />
    ///     is the rasterised fill that <c>HydrologySolver.RasterizeLakes</c> stamps <see cref="WorldWaterClass.Lake" />
    ///     from. A record carrying only the outline stamps NO cells - and the pre-carve biome, city-pad and
    ///     heightmap-overlay passes all read that classification, so every one of them would see dry ground under the
    ///     lake while the carve dug it anyway.
    ///     </para>
    ///     <para>
    ///     AUTHORED LAKES ARE STRAIGHT CAPSULES BY DESIGN - this converter does not change that. The carve takes one
    ///     uniform half-width from <c>HydrologyProfile.LakeWidthMeters</c> and fits a four-control straight spine
    ///     along the outline's principal axis (<c>InlandWaterFootprintPlan.Lake.cs</c>), while the rendered mesh
    ///     follows <see cref="LakeRecord.OutlineXZ" /> exactly. A drawn outline that is much wider or much more
    ///     irregular than a <c>LakeWidthMeters</c>-wide capsule therefore renders water over undug ground. Draw the
    ///     lake as a capsule, or move <c>LakeWidthMeters</c> to match its width, until the carve is taught to follow
    ///     the outline itself.
    ///     </para>
    /// </remarks>
    public static partial class AuthoredWaterSourceConverter
    {
        /// <summary>Ring vertices closer than this are the same vertex, in metres squared.</summary>
        private const float DuplicateVertexSqr = 0.0001f;

        /// <summary>
        ///     Shallowest bed a lake may author, in metres. Mirrors the carve's own lake floor
        ///     (<c>max(0.5, MinLakeBedDepthBelowSea)</c>) so a course cannot ask for a basin the bathymetry pass
        ///     will refuse to dig.
        /// </summary>
        private const float MinLakeDepthMeters = 0.5f;

        /// <summary>
        ///     Shortest lake bounds edge, in metres. Below this on either axis the body fails
        ///     <c>WaterBodyPlacementUtility.IsEligible</c> and is skipped without ever being rendered.
        /// </summary>
        private const float MinLakeExtentMeters = 1f;

        /// <summary>
        ///     Builds one <see cref="LakeRecord" /> per CLOSED authored course, reporting anything it had to drop.
        /// </summary>
        /// <remarks>
        ///     Open courses are skipped silently rather than rejected: they are rivers, and
        ///     <see cref="BuildRivers" /> is the method that wants them. Rejecting them here would report a fault
        ///     for every correctly authored river in the map.
        /// </remarks>
        public static LakeRecord[] BuildLakes(
            IReadOnlyList<AuthoredWaterCourse> courses,
            LandformField field,
            List<string> rejected)
        {
            if (courses == null || courses.Count == 0)
                return System.Array.Empty<LakeRecord>();

            var lakes = new List<LakeRecord>(courses.Count);
            var ids = new HashSet<ulong>();
            for (var i = 0; i < courses.Count; i++)
            {
                var course = courses[i];
                if (course == null || !course.Closed)
                    continue;

                var lake = BuildLake(course, field, ids, rejected);
                if (lake != null)
                    lakes.Add(lake);
            }

            return lakes.ToArray();
        }

        private static LakeRecord BuildLake(
            AuthoredWaterCourse course,
            LandformField field,
            HashSet<ulong> ids,
            List<string> rejected)
        {
            var ring = BuildRing(course.PointsXZ);
            if (ring.Length < 3)
            {
                rejected?.Add(
                    "authored lake has " + ring.Length +
                    " distinct outline vertices; a closed course needs at least 3");
                return null;
            }

            if (string.IsNullOrEmpty(course.SourceGuid))
            {
                rejected?.Add("authored lake has no source GUID, so it has no stable identity");
                return null;
            }

            var id = DeriveStableId(course.SourceGuid, course.SplineIndex);
            if (id == 0UL || !ids.Add(id))
            {
                rejected?.Add(
                    "authored lake " + course.SourceGuid + "#" + course.SplineIndex +
                    " has a duplicate or degenerate stable id");
                return null;
            }

            var bounds = CityNamedAreaPolygonUtility.ComputeBounds(ring);
            if (bounds.width < MinLakeExtentMeters || bounds.height < MinLakeExtentMeters)
            {
                rejected?.Add(
                    "authored lake " + course.SourceGuid + "#" + course.SplineIndex + " spans " +
                    bounds.width.ToString("F1") + "x" + bounds.height.ToString("F1") +
                    "m, under the " + MinLakeExtentMeters.ToString("F1") + "m the renderer needs");
                return null;
            }

            var surface = ResolveLakeSurfaceWorldY(course, field, ring);
            var depth = ResolveLakeMaxDepthMeters(course);
            var area = CityNamedAreaPolygonUtility.ComputePolygonArea(ring);

            return new LakeRecord
            {
                StableId = id,
                CenterXZ = AverageOf(ring),
                SurfaceWorldY = surface,
                AreaMetersSq = area,
                MaxDepthMeters = depth,
                BoundsXZ = bounds,
                OutlineXZ = ring,
                // A cone-ish estimate, not a survey: it exists so a consumer that wants a rough volume has one, and
                // nothing in the pipeline reads it.
                EstimatedVolumeMetersCubed = area * depth * 0.5f,
                BasinCellCentersXZ = RasterizeBasinCells(field, ring, bounds)
            };
        }

        /// <summary>
        ///     The authored ring as a clean, implicitly closed loop: non-finite vertices dropped, consecutive
        ///     duplicates collapsed, and any trailing repeat of the first vertex removed.
        /// </summary>
        /// <remarks>
        ///     The de-duplication is load-bearing rather than cosmetic. The footprint's principal-axis fit warns
        ///     that a repeated closing vertex "would skew the principal axis and the extent", and a repeated vertex
        ///     also adds a zero-area triangle to the render mesh's triangulation.
        /// </remarks>
        private static Vector2[] BuildRing(Vector2[] points)
        {
            if (points == null || points.Length < 3)
                return System.Array.Empty<Vector2>();

            var ring = new List<Vector2>(points.Length);
            for (var i = 0; i < points.Length; i++)
            {
                var point = points[i];
                if (float.IsNaN(point.x) || float.IsNaN(point.y) ||
                    float.IsInfinity(point.x) || float.IsInfinity(point.y))
                    continue;

                if (ring.Count > 0 && (ring[ring.Count - 1] - point).sqrMagnitude <= DuplicateVertexSqr)
                    continue;

                ring.Add(point);
            }

            // A ring closes implicitly, so a trailing repeat of the first vertex is a duplicate too.
            while (ring.Count >= 2 && (ring[ring.Count - 1] - ring[0]).sqrMagnitude <= DuplicateVertexSqr)
                ring.RemoveAt(ring.Count - 1);

            return ring.Count >= 3 ? ring.ToArray() : System.Array.Empty<Vector2>();
        }

        /// <summary>
        ///     The lake's water level: the LOWEST authored control level, or - when none is authored - the lowest
        ///     ground on the ring.
        /// </summary>
        /// <remarks>
        ///     Nothing downstream derives or clamps a lake's level. <c>SolveRiverElevations</c>,
        ///     <c>EnforceTerrainLevel</c> and <c>EnforceDownstreamGrade</c> are all reachable only from the RIVER
        ///     builder, because a lake's surface is deliberately level rather than terrain-following. A level guessed
        ///     too high here is therefore never repaired - it stands the water above its own shore and floods the
        ///     basin's surroundings.
        ///     <para>
        ///     The lowest authored control is the right choice for the same reason: the water cannot sit above the
        ///     lowest point of the edge the author drew, whatever the rest of the ring does.
        ///     </para>
        /// </remarks>
        private static float ResolveLakeSurfaceWorldY(
            AuthoredWaterCourse course,
            LandformField field,
            IReadOnlyList<Vector2> ring)
        {
            var authored = float.PositiveInfinity;
            for (var i = 0; i < course.PointCount; i++)
            {
                var level = course.ValueAt(course.SurfaceWorldYMeters, i, float.NaN);
                if (float.IsNaN(level) || float.IsInfinity(level))
                    continue;
                authored = Mathf.Min(authored, level);
            }

            if (!float.IsPositiveInfinity(authored))
                return authored;

            if (field == null)
                return 0f;

            var ground = float.PositiveInfinity;
            for (var i = 0; i < ring.Count; i++)
                ground = Mathf.Min(ground, LandformFieldSampling.SampleBilinear(field, ring[i].x, ring[i].y));
            return float.IsPositiveInfinity(ground) ? 0f : ground;
        }

        /// <summary>
        ///     Deepest bed the author asked for anywhere on the ring, floored at the carve's own lake floor.
        /// </summary>
        /// <remarks>
        ///     The maximum rather than the mean, because this value is what the rendered lake mesh is built from and
        ///     what <c>RasterizeLakes</c> halves into a stamped depth. Taking a mean would make a lake with one deep
        ///     hole render shallower than that hole.
        /// </remarks>
        private static float ResolveLakeMaxDepthMeters(AuthoredWaterCourse course)
        {
            var depth = 0f;
            for (var i = 0; i < course.PointCount; i++)
                depth = Mathf.Max(depth, course.ValueAt(course.DepthMeters, i, 0f));
            return Mathf.Max(MinLakeDepthMeters, depth);
        }

        /// <summary>
        ///     Every planning-grid cell centre inside the ring - the basin the pre-carve passes classify as lake.
        /// </summary>
        /// <remarks>
        ///     Bounded by the lake's own bounds rather than by the map, and the containment test is a ray cast, so the
        ///     cost is
        ///     <c>O(cells under the lake x ring vertices)</c>. That is a few thousand operations for a kilometre-scale
        ///     lake at the 15 m planning cell, run once per solve.
        /// </remarks>
        private static Vector2[] RasterizeBasinCells(
            LandformField field,
            IReadOnlyList<Vector2> ring,
            Rect bounds)
        {
            if (field == null)
                return System.Array.Empty<Vector2>();

            var minX = Mathf.Max(0, Mathf.FloorToInt((bounds.xMin - field.OriginXZ.x) / field.CellSize));
            var maxX = Mathf.Min(field.Width - 1, Mathf.CeilToInt((bounds.xMax - field.OriginXZ.x) / field.CellSize));
            var minZ = Mathf.Max(0, Mathf.FloorToInt((bounds.yMin - field.OriginXZ.y) / field.CellSize));
            var maxZ = Mathf.Min(field.Height - 1, Mathf.CeilToInt((bounds.yMax - field.OriginXZ.y) / field.CellSize));
            if (maxX < minX || maxZ < minZ)
                return System.Array.Empty<Vector2>();

            var cells = new List<Vector2>();
            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    var center = field.CellCenterXZ(x, z);
                    if (CityNamedAreaPolygonUtility.ContainsPoint(ring, center))
                        cells.Add(center);
                }
            }

            return cells.ToArray();
        }

        private static Vector2 AverageOf(IReadOnlyList<Vector2> ring)
        {
            var sum = Vector2.zero;
            for (var i = 0; i < ring.Count; i++)
                sum += ring[i];
            return sum / ring.Count;
        }
    }
}
