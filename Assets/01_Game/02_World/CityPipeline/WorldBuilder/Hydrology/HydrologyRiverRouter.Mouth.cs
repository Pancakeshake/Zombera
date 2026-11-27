using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Resolves the shoreline and extends the routed course into open sea.
    public static partial class HydrologyRiverRouter
    {
        private static bool MeetsTarget(in RiverRouteRequest request, Vector2[] points, bool[] inOcean,
            Vector2 mouth, out string error)
        {
            error = null;
            if (request.MouthBounds.HasValue && !request.MouthBounds.Value.Contains(mouth))
            {
                error = "river mouth is outside the requested coastline";
                return false;
            }
            if (!request.RequiredTransitBounds.HasValue ||
                MeetsTransit(points, inOcean, request.RequiredTransitBounds.Value))
                return true;

            error = "river does not reach the requested inland corridor";
            return false;
        }

        private static bool MeetsTransit(Vector2[] points, bool[] inOcean, Rect bounds)
        {
            // The router resamples the final inland course at no more than one planning cell.
            for (var i = 1; i < points.Length && !inOcean[i]; i++)
                if (bounds.Contains(points[i]))
                    return true;
            return false;
        }

        private const int ShorelineBisectionSteps = 24;

        /// <summary>
        ///     Steps the straight seaward run may take past the shoreline crossing before it stops reaching.
        /// </summary>
        /// <remarks>
        ///     A cap rather than a distance, because the step is the wet half-width and the run is a geometric
        ///     append with no search behind it: 32 steps of a 20 m river is 640 m of shelf, which covers the
        ///     measured worst case (301 m) with room, and cannot walk off the map.
        /// </remarks>
        private const int MaxSeawardRunSteps = 32;

        /// <summary>Radius searched outward from the crossing for open sea, in metres.</summary>
        private const float SeawardSearchRadiusMeters = 480f;

        /// <summary>
        ///     Resolves the mouth at the sub-cell land/ocean crossing and RUNS THE SHELF OUT to open sea, so the
        ///     course ends in the sea rather than in the first gap between two shoals.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY IT RUNS STRAIGHT. A river mouth cuts out through its own shallows; it does not meander around
        ///     them. The search stops at the coastline frontier - it has to, because every non-goal ocean cell is
        ///     blocked - so everything seaward of the crossing is appended here, on one bearing, out to the
        ///     nearest sea cell deep enough to be open water.
        ///     </para>
        ///     <para>
        ///     AND THE BEARING COMES FROM THE SEA, not from the last two controls. It used to be
        ///     <c>controls[last] - controls[last-1]</c>, and on a course whose terminal run is a knot of
        ///     repair-inserted controls those two are metres apart in an arbitrary direction - measured on seed 1,
        ///     the 20 m mouth overlap pointed north-east while the sea lay east.
        ///     </para>
        /// </remarks>
        private static bool TryResolveMouth(
            in RiverRouteRequest request,
            List<Vector2> controls,
            out Vector2[] points,
            out bool[] inOcean,
            out Vector2 mouthXZ)
        {
            points = null;
            inOcean = null;
            mouthXZ = default;

            var last = controls.Count - 1;
            var landControl = controls[Mathf.Max(0, last - 1)];
            var seaward = controls[last];
            var crossing = FindShorelineCrossing(request, landControl, seaward);

            // Everything BEFORE the raw frontier cell is land; the frontier cell itself is replaced by the exact
            // crossing, so the course does not overshoot into the sea before the ribbon even starts.
            var landCount = Mathf.Max(1, last);
            var run = BuildSeawardRun(request, crossing, landControl, seaward);
            var total = landCount + 1 + run.Count;
            points = new Vector2[total];
            inOcean = new bool[total];
            for (var i = 0; i < landCount; i++)
                points[i] = controls[i];

            points[landCount] = crossing;
            for (var k = 0; k < run.Count; k++)
            {
                points[landCount + 1 + k] = run[k];
                inOcean[landCount + 1 + k] = true;
            }

            mouthXZ = crossing;
            return true;
        }

        /// <summary>
        ///     The seaward controls appended past the crossing: a straight run, spaced one wet half-width apart, to
        ///     the nearest sea cell at least <see cref="RiverRouteRequest.MinMouthDepthMeters" /> below sea level.
        /// </summary>
        /// <remarks>
        ///     WHEN NO SUCH CELL EXISTS the run degrades to the single overlap control the mouth always had, on the
        ///     old control-derived bearing - so a course that meets a sea this logic cannot find still renders a
        ///     joined mouth rather than stopping dead at the shoreline.
        /// </remarks>
        private static List<Vector2> BuildSeawardRun(
            in RiverRouteRequest request, Vector2 crossing, Vector2 landControl, Vector2 seaward)
        {
            var step = Mathf.Max(1f, request.WetHalfWidthMeters);
            var run = new List<Vector2>(4);
            if (TryResolveOpenSeaGoal(request, crossing, out var goal))
            {
                var span = Vector2.Distance(crossing, goal);
                var steps = Mathf.Clamp(Mathf.CeilToInt(span / step), 1, MaxSeawardRunSteps);
                for (var k = 1; k <= steps; k++)
                    run.Add(Vector2.Lerp(crossing, goal, k / (float)steps));
                return run;
            }

            run.Add(crossing + ResolveSeawardDirection(crossing, seaward, landControl) * step);
            return run;
        }

        /// <summary>
        ///     Nearest SEA cell whose ground is at least the configured depth below sea level, searched outward from
        ///     the crossing within <see cref="SeawardSearchRadiusMeters" />.
        /// </summary>
        /// <remarks>
        ///     The search is a bounded box, not a sweep: at the planning cell size a 480 m radius is a 65x65 window,
        ///     so this costs nothing next to the route search that produced the crossing.
        /// </remarks>
        private static bool TryResolveOpenSeaGoal(
            in RiverRouteRequest request, Vector2 crossing, out Vector2 goal)
        {
            goal = crossing;
            var field = request.Field;
            var sea = RiverRouteContext.BuildSeaMask(field, request.OceanMask);
            var minGroundY = request.SeaLevelWorldY - Mathf.Max(0f, request.MinMouthDepthMeters);
            var cell = field.CellSize;
            var radiusCells = Mathf.CeilToInt(Mathf.Max(cell, SeawardSearchRadiusMeters) / cell);

            var cx = Mathf.FloorToInt((crossing.x - field.OriginXZ.x) / cell);
            var cz = Mathf.FloorToInt((crossing.y - field.OriginXZ.y) / cell);
            var bestSq = Mathf.Max(cell, SeawardSearchRadiusMeters);
            bestSq *= bestSq;
            var found = false;
            for (var dz = -radiusCells; dz <= radiusCells; dz++)
            {
                var z = cz + dz;
                if (z < 0 || z >= field.Height)
                    continue;
                for (var dx = -radiusCells; dx <= radiusCells; dx++)
                {
                    var x = cx + dx;
                    if (x < 0 || x >= field.Width)
                        continue;
                    var i = field.Index(x, z);
                    if (!sea[i] || field.WorldHeights[i] > minGroundY)
                        continue;
                    var centre = field.CellCenterXZ(x, z);
                    var sq = (centre - crossing).sqrMagnitude;
                    if (sq >= bestSq)
                        continue;
                    bestSq = sq;
                    goal = centre;
                    found = true;
                }
            }

            return found;
        }

        private static Vector2 ResolveSeawardDirection(Vector2 crossing, Vector2 seaward, Vector2 landward)
        {
            var direction = seaward - crossing;
            if (direction.sqrMagnitude <= 0.0001f)
                direction = seaward - landward;
            return direction.sqrMagnitude <= 0.0001f ? Vector2.right : direction.normalized;
        }

        /// <summary>
        ///     Bisects the segment for the point where the landform reaches sea level. The ocean mask is built from
        ///     the same predicate, so the crossing found here is the coastline the mask itself believes in.
        /// </summary>
        private static Vector2 FindShorelineCrossing(
            in RiverRouteRequest request, Vector2 landward, Vector2 seaward)
        {
            var field = request.Field;
            var seaLevel = request.SeaLevelWorldY;
            if (LandformFieldSampling.SampleBilinear(field, landward.x, landward.y) <= seaLevel)
                return landward;
            if (LandformFieldSampling.SampleBilinear(field, seaward.x, seaward.y) > seaLevel)
                return seaward;

            var low = 0f;
            var high = 1f;
            for (var i = 0; i < ShorelineBisectionSteps; i++)
            {
                var mid = (low + high) * 0.5f;
                var probe = Vector2.Lerp(landward, seaward, mid);
                if (LandformFieldSampling.SampleBilinear(field, probe.x, probe.y) <= seaLevel)
                    high = mid;
                else
                    low = mid;
            }

            return Vector2.Lerp(landward, seaward, high);
        }

    }
}
