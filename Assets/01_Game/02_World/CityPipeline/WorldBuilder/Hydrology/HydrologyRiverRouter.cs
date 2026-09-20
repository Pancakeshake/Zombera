using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Routes a river's WHOLE course across the landform: from an inland source, around city pads and
    ///     mountains, down to the ocean's coastline frontier.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THIS REPLACES THE TWO-POINT DIAGONAL. The placeholder course ran corner to corner and was then
    ///     "rerouted" one pad-obstructed span at a time, which could only ever move the line sideways: it had no
    ///     notion of a destination, so it never descended, never reached a coast it did not happen to end on, and
    ///     reported a mouth on dry ground. A river needs a gradient and an outlet, and both are cheaper to find
    ///     once, for the whole course, than to patch afterwards.
    ///     </para>
    ///     <para>
    ///     AUTHORED COURSES GO THROUGH THE SAME PATH. An authored control that is valid is preserved - the search
    ///     pays no lateral penalty on it - but an authored course is not exempt from the hard exclusions, so a
    ///     spline drawn across a city pad is rerouted around it exactly as an invented one would be. Preserving the
    ///     author's shape and honouring pad protection are not in conflict: only the obstructed spans move.
    ///     </para>
    ///     <para>
    ///     FAILURE OMITS THE RIVER. If no source can reach the sea, the caller is told why and renders no water,
    ///     rather than shipping a course that stops in a field.
    ///     </para>
    /// </remarks>
    public static class HydrologyRiverRouter
    {
        /// <summary>
        ///     How many source candidates one solve may try. A high inland cell can be landlocked - behind a ridge,
        ///     or in a basin with no downhill path to the coast - and the next highest is often perfectly routable,
        ///     so a single attempt would omit rivers that a bounded, still-deterministic retry recovers.
        /// </summary>
        private const int MaxSourceAttempts = 4;

        private const int ShorelineBisectionSteps = 24;

        /// <summary>
        ///     Finds one continuous downhill course from an inland source to the ocean, or reports why it could not.
        /// </summary>
        public static bool TryRoute(in RiverRouteRequest request, out RiverRoute route, out string error)
        {
            route = default;
            error = null;
            if (request.Field == null || request.Profile == null)
            {
                error = "router needs a landform field and a hydrology profile";
                return false;
            }

            var context = RiverRouteContext.Create(request);
            if (context.GoalCount == 0)
            {
                error = "no ocean frontier exists, so no course can reach the sea";
                return false;
            }

            var candidates = CollectSourceCandidates(request, context);
            if (candidates.Count == 0)
            {
                error = "no inland source exists below the " +
                        request.WaterCeilingWorldY.ToString("F0") + "m water ceiling";
                return false;
            }

            var lateral = HydrologyRiverPath.BuildLateralField(request.Field, request.AuthoredCourse);
            var attempts = Mathf.Min(MaxSourceAttempts, candidates.Count);
            for (var i = 0; i < attempts; i++)
            {
                if (TryRouteFrom(request, context, lateral, candidates[i], out route, out var attemptError))
                    return true;
                error = attemptError;
            }

            return false;
        }

        private readonly struct SourceCandidate
        {
            public readonly Vector2 PositionXZ;
            public readonly string Description;

            public SourceCandidate(Vector2 positionXZ, string description)
            {
                PositionXZ = positionXZ;
                Description = description;
            }
        }

        /// <summary>
        ///     The authored source when it is valid, then the highest inland cells below the ceiling, in a total
        ///     order (height descending, then cell index ascending) so the choice never depends on iteration order.
        /// </summary>
        private static List<SourceCandidate> CollectSourceCandidates(
            in RiverRouteRequest request, RiverRouteContext context)
        {
            var candidates = new List<SourceCandidate>(MaxSourceAttempts + 1);
            var authored = TryTakeAuthoredSource(request, context);
            if (authored.HasValue)
                candidates.Add(authored.Value);

            foreach (var cell in EnumerateHighInlandCells(request, context))
            {
                if (candidates.Count > MaxSourceAttempts)
                    break;
                var position = context.CellCenterXZ(cell.x, cell.y);
                if (authored.HasValue && Vector2.Distance(position, authored.Value.PositionXZ) < 0.01f)
                    continue;
                candidates.Add(new SourceCandidate(position, "auto-selected high inland cell"));
            }

            return candidates;
        }

        private static SourceCandidate? TryTakeAuthoredSource(
            in RiverRouteRequest request, RiverRouteContext context)
        {
            var course = request.AuthoredCourse;
            if (course == null || course.Length == 0)
                return null;
            if (!IsUsableSource(request, context, course[0]))
                return null;
            return new SourceCandidate(course[0], "authored source");
        }

        private static bool IsUsableSource(
            in RiverRouteRequest request, RiverRouteContext context, Vector2 worldXZ)
        {
            var field = request.Field;
            var x = Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize);
            if (!context.InField(x, z))
                return false;
            var index = context.Index(x, z);
            if (context.IsHard(index))
                return false;
            if (IsOcean(request, index))
                return false;
            if (context.GroundY(index) <= request.SeaLevelWorldY)
                return false;

            // THE CELL IS NOT ENOUGH. The swept trench is ~44 m across, so a source whose own cell is clear can still
            // put the ribbon inside a cliff. Requiring the whole ribbon to clear makes the router fall through to the
            // next-highest source instead, which is how "run the river on ground that can hold it" is actually
            // enforced - and a gentler source is what makes the carve a valley rather than a notch.
            return context.IsRibbonClear(worldXZ);
        }

        /// <summary>
        ///     Inland cells below the ceiling, highest first. "Inland" excludes any cell touching the ocean, so the
        ///     source is not merely a coastal cell that makes the course degenerate.
        /// </summary>
        private static IEnumerable<Vector2Int> EnumerateHighInlandCells(
            in RiverRouteRequest request, RiverRouteContext context)
        {
            var field = request.Field;
            var count = field.Width * field.Height;
            var eligible = new List<int>();
            for (var i = 0; i < count; i++)
            {
                if (context.IsHard(i) || IsOcean(request, i))
                    continue;
                if (context.GroundY(i) <= request.SeaLevelWorldY)
                    continue;
                if (TouchesOcean(request, field, i))
                    continue;
                eligible.Add(i);
            }

            // Height descending, index ascending. Sorting an int list with an explicit comparer keeps the order a
            // total one: two cells at the same height always resolve by position, never by sort stability.
            eligible.Sort((left, right) =>
            {
                var heightOrder = field.WorldHeights[right].CompareTo(field.WorldHeights[left]);
                return heightOrder != 0 ? heightOrder : left.CompareTo(right);
            });

            var cells = new List<Vector2Int>(eligible.Count);
            for (var i = 0; i < eligible.Count; i++)
                cells.Add(new Vector2Int(eligible[i] % field.Width, eligible[i] / field.Width));
            return cells;
        }

        private static bool IsOcean(in RiverRouteRequest request, int index) =>
            request.OceanMask != null && index < request.OceanMask.Length && request.OceanMask[index];

        private static bool TouchesOcean(in RiverRouteRequest request, LandformField field, int index)
        {
            var x = index % field.Width;
            var z = index / field.Width;
            if (x > 0 && IsOcean(request, field.Index(x - 1, z))) return true;
            if (x < field.Width - 1 && IsOcean(request, field.Index(x + 1, z))) return true;
            if (z > 0 && IsOcean(request, field.Index(x, z - 1))) return true;
            if (z < field.Height - 1 && IsOcean(request, field.Index(x, z + 1))) return true;
            return false;
        }

        private static bool TryRouteFrom(
            in RiverRouteRequest request,
            RiverRouteContext context,
            float[] lateral,
            in SourceCandidate source,
            out RiverRoute route,
            out string error)
        {
            route = default;
            var field = request.Field;
            var sourceCell = new Vector2Int(
                Mathf.FloorToInt((source.PositionXZ.x - field.OriginXZ.x) / field.CellSize),
                Mathf.FloorToInt((source.PositionXZ.y - field.OriginXZ.y) / field.CellSize));

            var window = ResolveWindow(request, context, sourceCell);
            if (!HydrologyRiverSearch.TryFindRoute(
                    context, request, lateral, sourceCell, window, out var result, out error))
                return false;

            var controls = BuildControls(request, context, source.PositionXZ, result.Path, out var retained);
            if (controls.Count < 2)
            {
                error = "routed course collapsed to fewer than two controls";
                return false;
            }

            if (!TryResolveMouth(request, context, controls, out var points, out var inOcean, out var mouth))
            {
                error = "routed course reached a goal cell but no sub-cell shoreline crossing was found";
                return false;
            }

            route = new RiverRoute(
                points,
                inOcean,
                mouth,
                true,
                source.Description,
                RiverRoute.MeasureLength(points),
                MeasureMinObstacleClearance(context, points),
                result.Expanded,
                retained,
                context.Relief(context.Index(sourceCell.x, sourceCell.y)));
            return true;
        }

        /// <summary>
        ///     The region the search may expand into. With an authored course the window hugs it, which is what keeps
        ///     a long course affordable; without one - or when the window turns out to contain no coastline at all -
        ///     the whole field is searched, because a bound that excludes every goal is a bound that fails a
        ///     routable world.
        /// </summary>
        private static HydrologyRiverSearch.SearchWindow ResolveWindow(
            in RiverRouteRequest request, RiverRouteContext context, Vector2Int sourceCell)
        {
            var field = request.Field;
            var whole = new HydrologyRiverSearch.SearchWindow(0, 0, field.Width - 1, field.Height - 1);
            var course = request.AuthoredCourse;
            if (course == null || course.Length == 0)
                return whole;

            var minX = sourceCell.x;
            var maxX = sourceCell.x;
            var minZ = sourceCell.y;
            var maxZ = sourceCell.y;
            for (var i = 0; i < course.Length; i++)
            {
                var x = Mathf.FloorToInt((course[i].x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((course[i].y - field.OriginXZ.y) / field.CellSize);
                minX = Mathf.Min(minX, x);
                maxX = Mathf.Max(maxX, x);
                minZ = Mathf.Min(minZ, z);
                maxZ = Mathf.Max(maxZ, z);
            }

            var margin = Mathf.CeilToInt(request.Profile.RouteDetourWindowMeters / field.CellSize);
            var window = new HydrologyRiverSearch.SearchWindow(
                Mathf.Max(0, minX - margin),
                Mathf.Max(0, minZ - margin),
                Mathf.Min(field.Width - 1, maxX + margin),
                Mathf.Min(field.Height - 1, maxZ + margin));

            return WindowContainsGoal(context, field, window) ? window : whole;
        }

        private static bool WindowContainsGoal(
            RiverRouteContext context, LandformField field, in HydrologyRiverSearch.SearchWindow window)
        {
            for (var z = window.MinZ; z <= window.MaxZ; z++)
            {
                for (var x = window.MinX; x <= window.MaxX; x++)
                {
                    if (context.IsGoal(field.Index(x, z)))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        ///     World controls from the grid path: the exact source, then cell centres, simplified, smoothed, and
        ///     resampled at no more than one cell.
        /// </summary>
        private static List<Vector2> BuildControls(
            in RiverRouteRequest request,
            RiverRouteContext context,
            Vector2 sourceXZ,
            List<Vector2Int> path,
            out int retainedUnsmoothed)
        {
            var field = request.Field;
            var raw = new List<Vector2>(path.Count + 1) { sourceXZ };
            for (var i = 1; i < path.Count; i++)
                raw.Add(field.CellCenterXZ(path[i].x, path[i].y));

            if (raw.Count < 2)
            {
                retainedUnsmoothed = 0;
                return raw;
            }

            var simplified = HydrologyRiverPath.Simplify(raw, field.CellSize * 0.75f);
            var reduced = new List<Vector2>(simplified.Count);
            for (var i = 0; i < simplified.Count; i++)
                reduced.Add(raw[simplified[i]]);

            if (reduced.Count < 2)
            {
                retainedUnsmoothed = 0;
                return raw;
            }

            return HydrologyRiverPath.SmoothAndResample(
                reduced, field.CellSize, context, out retainedUnsmoothed);
        }

        private static Vector2Int ToCell(LandformField field, Vector2 worldXZ) => new(
            Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize),
            Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize));        /// <summary>
        ///     Resolves the mouth at the sub-cell land/ocean crossing and appends one rendered half-width of overlap
        ///     inside the ocean, so the crest ribbon joins the sea without a gap.
        /// </summary>
        private static bool TryResolveMouth(
            in RiverRouteRequest request,
            RiverRouteContext context,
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
            var direction = ResolveSeawardDirection(crossing, seaward, landControl);

            // Everything BEFORE the raw frontier cell is land; the frontier cell itself is replaced by the exact
            // crossing, so the course does not overshoot into the sea before the ribbon even starts.
            var landCount = Mathf.Max(1, last);
            var total = landCount + 2;
            points = new Vector2[total];
            inOcean = new bool[total];
            for (var i = 0; i < landCount; i++)
                points[i] = controls[i];

            points[landCount] = crossing;
            points[landCount + 1] = crossing +
                                    direction * Mathf.Max(1f, request.WetHalfWidthMeters);
            inOcean[landCount + 1] = true;
            mouthXZ = crossing;
            return true;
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

        /// <summary>
        ///     Smallest distance from any control to an un-inflated obstacle cell, in metres, searched out to the
        ///     swept radius. A route with no obstacle anywhere near it reports the search radius, which is the
        ///     honest lower bound rather than a claim of infinite clearance.
        /// </summary>
        private static float MeasureMinObstacleClearance(RiverRouteContext context, Vector2[] points)
        {
            var field = context.Field;
            var radius = context.SweptRadiusCells + 2;
            var radiusSq = radius * radius;
            var best = float.MaxValue;

            for (var p = 0; p < points.Length; p++)
            {
                var cx = Mathf.FloorToInt((points[p].x - field.OriginXZ.x) / field.CellSize);
                var cz = Mathf.FloorToInt((points[p].y - field.OriginXZ.y) / field.CellSize);
                var found = float.MaxValue;
                for (var dz = -radius; dz <= radius; dz++)
                {
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        if (dx * dx + dz * dz > radiusSq)
                            continue;
                        var x = cx + dx;
                        var z = cz + dz;
                        if (!context.InField(x, z))
                            continue;
                        var index = context.Index(x, z);
                        if (!context.IsPadCore(index) && !context.IsBarrier(index))
                            continue;
                        var distance = Vector2.Distance(points[p], context.CellCenterXZ(x, z));
                        if (distance < found)
                            found = distance;
                    }
                }

                if (found == float.MaxValue)
                    found = radius * field.CellSize;
                if (found < best)
                    best = found;
            }

            return best == float.MaxValue ? 0f : best;
        }
    }
}
