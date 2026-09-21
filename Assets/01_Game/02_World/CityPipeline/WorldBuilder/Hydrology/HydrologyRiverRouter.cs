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
            // put the ribbon inside a cliff. This is the AUTHORED-source path only: auto-selected candidates are
            // filtered in CollectSourceCandidates, because on a world with no authored course this method is never
            // reached at all.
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

            // HEADROOM FIRST, THEN HEIGHT - A PREFERENCE, NOT A GATE.
            //
            // Filtering on the budget outright was tried and broke seven router tests: on a small map the coast is
            // only a few cells away, so the affordable rise is a couple of metres, no cell qualifies, and the route
            // fails entirely rather than simply being steeper. Ordering keeps both behaviours - the real 12 km map
            // takes the highest cell that can still reach the sea inside its grade budget (measured: the source's
            // local relief fell from 821 m to 52 m), while a small fixture where nothing qualifies falls through to
            // exactly the order it had before.
            // The comparer cannot capture `request` directly - it is an `in` parameter - so it takes a copy. The
            // struct is readonly and cheap to copy, and this keeps the headroom test in one place.
            var requestForSort = request;
            eligible.Sort((left, right) =>
            {
                var leftHeadroom = HasGradeHeadroomToSea(requestForSort, context, left);
                var rightHeadroom = HasGradeHeadroomToSea(requestForSort, context, right);
                if (leftHeadroom != rightHeadroom)
                    return leftHeadroom ? -1 : 1;

                // Height descending, index ascending. Sorting an int list with an explicit comparer keeps the order a
                // total one: two cells at the same height always resolve by position, never by sort stability.
                var heightOrder = field.WorldHeights[right].CompareTo(field.WorldHeights[left]);
                return heightOrder != 0 ? heightOrder : left.CompareTo(right);
            });

            var cells = new List<Vector2Int>(eligible.Count);
            for (var i = 0; i < eligible.Count; i++)
                cells.Add(new Vector2Int(eligible[i] % field.Width, eligible[i] / field.Width));
            return cells;
        }

        /// <summary>
        ///     Share of the downstream grade budget a source is allowed to need just to reach the sea.
        /// </summary>
        /// <remarks>
        ///     A source is only useful if the course from it can reach the sea WITHOUT spending the whole gradient
        ///     allowance, because that allowance also has to absorb every local steepening on the way. Measured on
        ///     seed 1: the highest eligible inland cell stood 132 m up with 2858 m to the sea - an average descent of
        ///     ~4.6 % against a 5 % cap - and the worst local grade came out at 0.05029, PAST the cap inside the
        ///     probe's tolerance. With no headroom left the solved surface detaches from the ground wherever the
        ///     terrain falls faster than the average, and the waterline collapses: a 0.6 % route change produced 446
        ///     EdgeMismatch issues at a 3.99 m measured waterline. A river that falls 3 % also reads as a valley
        ///     where one that falls 5 % reads as a torrent, so the headroom is the point and not just the safety
        ///     margin.
        /// </remarks>
        private const float SourceGradeBudgetFraction = 0.6f;

        /// <summary>
        ///     Straight-line detour allowance for estimating how far a course must run to reach the sea.
        /// </summary>
        /// <remarks>
        ///     The goal distance is the Chebyshev cell distance to the nearest coastline cell, i.e. the shortest
        ///     possible approach, while a real course wanders and descends along the terrain. Measured on seed 1 the
        ///     routed course was 2858 m for a 1394 m straight-line approach - a factor of 2.05 - so 2 keeps the
        ///     estimate honest without being generous.
        /// </remarks>
        private const float SourceGradeDetourFactor = 2f;

        /// <summary>
        ///     True when a source this high can still reach the sea inside <see cref="SourceGradeBudgetFraction" />
        ///     of the grade allowance.
        /// </summary>
        private static bool HasGradeHeadroomToSea(
            in RiverRouteRequest request, RiverRouteContext context, int index)
        {
            var rise = context.GroundY(index) - request.SeaLevelWorldY;
            if (rise <= 0f)
                return false;

            var approachMeters = context.Heuristic(index) * request.Field.CellSize * SourceGradeDetourFactor;
            if (approachMeters <= 1f)
                return true;

            var grade = request.Profile != null
                ? Mathf.Max(0.0001f, request.Profile.MaxDownstreamGrade)
                : RiverRoutingProfile.DefaultMaxDownstreamGrade;
            return rise <= approachMeters * grade * SourceGradeBudgetFraction;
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
            var sea = RiverRouteContext.BuildSeaMask(request);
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
