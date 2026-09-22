using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Relaxes a river ROUTE until no bend is tighter than the ribbon it has to carry.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE OWNER, WITH A RENDER OF THE CENTRE MEANDER: *"the spline gets too wavy and fold on itself making the
    ///     water float."* Measured (`CURV`):
    ///     </para>
    ///     <code>
    ///     minTurnRadius = 17.7 m at control 29  pos=(2676, 6289)
    ///     halfWidthThere = 19.5 m
    ///     controlsTighterThan1.5xHalfWidth = 6
    ///     </code>
    ///     <para>
    ///     THE CENTRELINE TURNS TIGHTER THAN THE RIBBON IS WIDE, which is a geometric impossibility rather than a
    ///     tuning problem. The rendered edge is an OFFSET of the centreline by the half-width; when the turn radius
    ///     falls below that offset the inner offset curve reverses and passes through itself. The result is
    ///     overlapping geometry and water that floats, because part of the ribbon is no longer above the channel
    ///     carved for it.
    ///     </para>
    ///     <para>
    ///     IT ALSO ACCOUNTS FOR THREE NUMBERS THAT EACH SURVIVED SIX TO EIGHT UNRELATED FIXES. (2676, 6289) is within
    ///     ~10 m of all of them: `proud` worst 23.50 m at (2679,6283), the RIBBON curve's 2.01 m chord overshoot at
    ///     (2681,6282), and `step INSIDE the carve` max 4.31 m. All three were treated as BANK problems and none ever
    ///     moved, because the bank rules were being asked to fix a place where the ribbon has passed through itself -
    ///     the EDGE stations there are not sampling the channel's edge, they are sampling a strip of ribbon belonging
    ///     to a different part of the river.
    ///     </para>
    ///     <para>
    ///     IT RELAXES <see cref="HydrologyPlan" />'s ROUTE, NOT THE FOOTPRINT'S POINTS, AND THAT IS THE WHOLE
    ///     CORRECTION. The first attempt relaxed the footprint's controls from inside <c>BuildRiverFeature</c> and
    ///     destroyed the river - `controls 102 -> 3`, the channel flattened to a uniform 5.4 m ditch, `proud` 175 of
    ///     400 - because that build runs INSIDE the repair loop, which rebuilds the footprint up to six times, so a
    ///     Laplacian step was applied six times to its own output. A Laplacian step SHRINKS a curve as well as
    ///     smoothing it, so compounding it does not converge to a straighter course, it collapses the course toward
    ///     its chord. The route array is the one place the loop REBUILDS FROM rather than writes back to, so a change
    ///     here is applied exactly once and every rebuild sees the same corrected course.
    ///     </para>
    ///     <para>
    ///     THE SHRINK GUARD EXISTS BECAUSE OF THAT FAILURE. A relaxation of this kind has one characteristic failure
    ///     mode and it is not subtle, so the pass measures the polyline before and after and REFUSES its own work if
    ///     the route shortened by more than <see cref="RouteMaxShrinkFraction" />. A guard that can reject the whole
    ///     transform is worth more here than a smaller step size, because the failure is a collapse rather than a
    ///     drift.
    ///     </para>
    /// </remarks>
    public static class InlandWaterCurvatureLimit
    {
        /// <summary>
        ///     Minimum turn radius for a route bend, in metres.
        /// </summary>
        /// <remarks>
        ///     AN ABSOLUTE, BECAUSE A ROUTE HAS NO WIDTH. The width-relative form (`2.5 x halfWidth`) is the correct
        ///     rule and it lives on the footprint's controls, but those are exactly what cannot be relaxed here. 50 m
        ///     is that rule evaluated at the measured half-width of 19.5 m, and it is the value the fold is judged
        ///     against.
        /// </remarks>
        public const float RouteMinTurnRadiusMeters = 50f;

        /// <summary>How far each pass moves a violating control toward the midpoint of its neighbours.</summary>
        public const float RouteRelaxWeight = 0.5f;

        /// <summary>Relaxation passes. Six is enough to clear the measured 17.7 m against a 50 m floor.</summary>
        public const int RouteRelaxPasses = 6;

        /// <summary>
        ///     Most of its own length a route may lose to the relaxation before the pass rejects its own work.
        /// </summary>
        /// <remarks>
        ///     THREE PER CENT, and it is a veto rather than a warning. Clearing a 17.7 m bend to 50 m on a 2854 m
        ///     course shortens it by a few metres at most; the collapse that destroyed the river cut the control
        ///     count from 105 to 3. Nothing between those is plausible, so the threshold does not need to be delicate.
        /// </remarks>
        public const float RouteMaxShrinkFraction = 0.03f;

        /// <summary>Controls moved across every route on the last call.</summary>
        public static int LastControlsMoved { get; private set; }

        /// <summary>Tightest bend before the last call, over every route, in metres.</summary>
        public static float LastMinRadiusBefore { get; private set; }

        /// <summary>Tightest bend after the last call, over every route, in metres.</summary>
        public static float LastMinRadiusAfter { get; private set; }

        /// <summary>Routes whose relaxation was refused by the shrink guard on the last call.</summary>
        public static int LastRoutesRefused { get; private set; }

        /// <summary>
        ///     Relaxes every river route in <paramref name="plan" /> in place. Returns how many controls were moved.
        /// </summary>
        /// <remarks>
        ///     Call ONCE, before anything builds a footprint from the route - not from inside a builder the pipeline
        ///     re-runs. See the type remarks for what happened the last time that was got wrong.
        /// </remarks>
        public static int RelaxPlanRoutes(HydrologyPlan plan)
        {
            LastControlsMoved = 0;
            LastMinRadiusBefore = float.PositiveInfinity;
            LastMinRadiusAfter = float.PositiveInfinity;
            LastRoutesRefused = 0;

            if (plan?.Rivers == null)
                return 0;

            for (var r = 0; r < plan.Rivers.Length; r++)
            {
                var river = plan.Rivers[r];
                var route = river?.PointsXZ;
                if (route == null || route.Length < 5)
                    continue;

                var beforeLength = MeasureLength(route);
                var beforeMin = MinTurnRadius(route);
                if (beforeMin < LastMinRadiusBefore)
                    LastMinRadiusBefore = beforeMin;

                var original = (Vector2[])route.Clone();
                var moved = RelaxRoute(route);

                var afterMin = MinTurnRadius(route);
                var shrink = beforeLength > 0.0001f
                    ? (beforeLength - MeasureLength(route)) / beforeLength
                    : 0f;

                if (shrink > RouteMaxShrinkFraction)
                {
                    // REFUSE RATHER THAN WARN. A collapsed route is not a course with a sharp bend in it; it is a
                    // different river, and the rest of the pipeline has no way to notice.
                    System.Array.Copy(original, route, route.Length);
                    LastRoutesRefused++;
                    Debug.LogWarning(
                        $"[CurvatureLimit] route {r} REFUSED: relaxation shortened it by " +
                        $"{shrink * 100f:F2}% (limit {RouteMaxShrinkFraction * 100f:F1}%), restored. " +
                        $"moved={moved} minRadius {beforeMin:F1}m -> {afterMin:F1}m");
                    if (beforeMin < LastMinRadiusAfter)
                        LastMinRadiusAfter = beforeMin;
                    continue;
                }

                LastControlsMoved += moved;
                if (afterMin < LastMinRadiusAfter)
                    LastMinRadiusAfter = afterMin;
            }

            return LastControlsMoved;
        }

        /// <summary>
        ///     Repairs the turn radius around a control that was just INSERTED.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THIS IS WHERE THE FOLD IS MADE, so it is where it has to be prevented. Measured (§7.78): the routed
        ///     course is simplified to **8** controls by `SimplifyFeature` and the repair loop then DENSIFIES it to
        ///     **105** by inserting. The fold at control 29 - 17.7 m radius against a 19.5 m half-width - does not
        ///     exist in the input; the loop builds it in the act of fixing ribbon drift.
        ///     </para>
        ///     <para>
        ///     `HasRoomForInsert` already guards the GAP and nothing guards the SHAPE, so an insert that lands
        ///     laterally off the chord of its neighbours bends the course and the rendered edge passes through
        ///     itself. Three earlier attempts failed by relaxing the course BEFORE the loop - which removes the very
        ///     deviation the simplifier and the drift detector key on, collapsing 209 route points to 3 controls.
        ///     This touches at most three controls, only while they violate, and only at the insert.
        ///     </para>
        /// </remarks>
        public static int RelaxAroundInsert(System.Collections.Generic.List<InlandWaterFootprintPlan.Point> points, int insertAt)
        {
            if (points == null || points.Count < 3)
                return 0;

            var moved = 0;
            var snapshot = new Vector2[points.Count];

            for (var pass = 0; pass < InsertRelaxPasses; pass++)
            {
                for (var i = 0; i < points.Count; i++)
                    snapshot[i] = points[i].CenterXZ;

                var movedThisPass = 0;
                // ONLY THE INSERT AND ITS TWO NEIGHBOURS. An insert can bend the course at itself and at either side
                // of it, and it cannot reach further than that.
                var first = Mathf.Max(1, insertAt - 1);
                var last = Mathf.Min(points.Count - 2, insertAt + 1);
                for (var i = first; i <= last; i++)
                {
                    if (!TryCircumradius(snapshot[i - 1], snapshot[i], snapshot[i + 1], out var radius))
                        continue;

                    var minimum = Mathf.Max(
                        RouteMinTurnRadiusMeters,
                        points[i].TargetWetHalfWidthMeters * ControlMinTurnRadiusHalfWidths);
                    if (radius >= minimum)
                        continue;

                    points[i].CenterXZ = Vector2.Lerp(snapshot[i], (snapshot[i - 1] + snapshot[i + 1]) * 0.5f, RouteRelaxWeight);
                    movedThisPass++;
                }

                moved += movedThisPass;
                if (movedThisPass == 0)
                    break;
            }

            return moved;
        }

        /// <summary>Passes of the local insert repair. Four converges on a three-control window.</summary>
        private const int InsertRelaxPasses = 4;

        /// <summary>Points on the first river route, for instrumenting where a route's control count goes.</summary>
        /// <remarks>
        ///     Added because the curvature relaxation reduced the footprint to 3 controls from BOTH placements and
        ///     nothing said WHICH step did it. `BuildRiverFeature` copies the route 1:1, so comparing this against the
        ///     footprint's control count separates "the route arrived short" from "something consumed it afterwards".
        /// </remarks>
        public static int RoutePointCount(HydrologyPlan plan)
        {
            if (plan?.Rivers == null || plan.Rivers.Length == 0)
                return 0;

            var first = plan.Rivers[0];
            return first?.PointsXZ?.Length ?? 0;
        }

        /// <summary>River control count in a footprint, for the same instrumentation.</summary>
        public static string DescribeControls(InlandWaterFootprintPlan footprint)
        {
            if (footprint?.Features == null)
                return "features=none";

            var riverControls = 0;
            var rivers = 0;
            for (var i = 0; i < footprint.Features.Count; i++)
            {
                var feature = footprint.Features[i];
                if (feature == null || !feature.IsRiver)
                    continue;
                rivers++;
                riverControls += feature.Points.Count;
            }

            return $"features={footprint.Features.Count} rivers={rivers} riverControls={riverControls}";
        }

        /// <summary>One route's relaxation. Returns how many controls it moved in total over every pass.</summary>
        /// <remarks>
        ///     ONLY VIOLATING CONTROLS MOVE, which is what keeps this a correction rather than a re-route: on the
        ///     seed-1 inlet six controls violate and the other ninety-nine are never touched. The ends are pinned -
        ///     index 0 is the source the lake anchor depends on, and the last index is the sea entry.
        /// </remarks>
        private static int RelaxRoute(Vector2[] route)
        {
            var moved = 0;
            var snapshot = new Vector2[route.Length];

            for (var pass = 0; pass < RouteRelaxPasses; pass++)
            {
                // Relax against the PREVIOUS pass, never against controls already rewritten this pass: in place would
                // sweep the change along the course and make the result depend on the iteration direction.
                System.Array.Copy(route, snapshot, route.Length);

                var movedThisPass = 0;
                for (var i = 1; i < route.Length - 1; i++)
                {
                    if (!TryCircumradius(snapshot[i - 1], snapshot[i], snapshot[i + 1], out var radius))
                        continue;
                    if (radius >= RouteMinTurnRadiusMeters)
                        continue;

                    route[i] = Vector2.Lerp(snapshot[i], (snapshot[i - 1] + snapshot[i + 1]) * 0.5f, RouteRelaxWeight);
                    movedThisPass++;
                }

                moved += movedThisPass;
                if (movedThisPass == 0)
                    break;
            }

            return moved;
        }

        /// <summary>
        ///     Radius of the circle through three points, or false when they are collinear - which is a bend of
        ///     infinite radius and therefore never a violation.
        /// </summary>
        private static bool TryCircumradius(Vector2 a, Vector2 b, Vector2 c, out float radius)
        {
            radius = float.PositiveInfinity;
            var cross = Mathf.Abs((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x));
            if (cross < 0.0001f)
                return false;

            radius = (b - a).magnitude * (c - b).magnitude * (a - c).magnitude / (2f * cross);
            return true;
        }

        /// <summary>Tightest bend anywhere on the route, or infinity when it never bends.</summary>
        private static float MinTurnRadius(Vector2[] route)
        {
            var worst = float.PositiveInfinity;
            for (var i = 1; i < route.Length - 1; i++)
            {
                if (!TryCircumradius(route[i - 1], route[i], route[i + 1], out var radius))
                    continue;
                if (radius < worst)
                    worst = radius;
            }

            return worst;
        }

        /// <summary>
        ///     Minimum turn radius as a multiple of a control's own half-width, for the footprint pass.
        /// </summary>
        public const float ControlMinTurnRadiusHalfWidths = 2.5f;

        /// <summary>
        ///     Relaxes the FOOTPRINT's own river controls - and this is the placement that matters, because it runs
        ///     AFTER `SimplifyFeature`.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE TWO EARLIER ATTEMPTS BOTH FAILED AT THE SAME STEP, AND THE INSTRUMENTATION NAMED IT. Relaxing the
        ///     route (before the footprint is built) and relaxing the features (from inside `BuildRiverFeature`) both
        ///     produced `riverControls 3`, and the counts either side of the repair loop settled why:
        ///     </para>
        ///     <code>
        ///     [CurvatureDiag] routePoints=209
        ///     [CurvatureDiag] BEFORE loop: riverControls=3
        ///     [CurvatureDiag] AFTER loop:  riverControls=3  passes=4
        ///     </code>
        ///     <para>
        ///     The collapse happens BEFORE the loop, and `BuildRiverFeature` copies the route 1:1 - so it is
        ///     `InlandWaterFootprintPlan.Adaptive.SimplifyFeature`, which keeps a control only where the course
        ///     deviates laterally by more than `LateralToleranceMeters` (8 m), or in width or height beyond its own
        ///     tolerances. **A relaxation removes precisely the deviation that test keys on.** Smooth the course first
        ///     and the simplifier finds almost nothing worth keeping; hand it an already-simplified course and it has
        ///     nothing left to discard.
        ///     </para>
        ///     <para>
        ///     So the order is: simplify, THEN relax. That is also why the shrink guard could never have caught this -
        ///     the route kept its length throughout, and the loss was in the control COUNT, one step downstream.
        ///     </para>
        /// </remarks>
        public static int RelaxFootprintControls(InlandWaterFootprintPlan footprint)
        {
            LastControlsMoved = 0;
            LastMinRadiusBefore = float.PositiveInfinity;
            LastMinRadiusAfter = float.PositiveInfinity;
            LastRoutesRefused = 0;

            if (footprint?.Features == null)
                return 0;

            for (var f = 0; f < footprint.Features.Count; f++)
            {
                var feature = footprint.Features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 5)
                    continue;

                var points = feature.Points;
                var before = new Vector2[points.Count];
                for (var i = 0; i < points.Count; i++)
                    before[i] = points[i].CenterXZ;

                var beforeLength = MeasureLength(before);
                var beforeMin = MinTurnRadius(before);
                if (beforeMin < LastMinRadiusBefore)
                    LastMinRadiusBefore = beforeMin;

                var moved = RelaxControls(points);

                var after = new Vector2[points.Count];
                for (var i = 0; i < points.Count; i++)
                    after[i] = points[i].CenterXZ;

                var afterMin = MinTurnRadius(after);
                var shrink = beforeLength > 0.0001f
                    ? (beforeLength - MeasureLength(after)) / beforeLength
                    : 0f;

                if (shrink > RouteMaxShrinkFraction)
                {
                    for (var i = 0; i < points.Count; i++)
                        points[i].CenterXZ = before[i];
                    LastRoutesRefused++;
                    Debug.LogWarning(
                        $"[CurvatureLimit] feature {f} REFUSED: relaxation shortened its centreline by " +
                        $"{shrink * 100f:F2}%, restored. minRadius {beforeMin:F1}m -> {afterMin:F1}m");
                    if (beforeMin < LastMinRadiusAfter)
                        LastMinRadiusAfter = beforeMin;
                    continue;
                }

                LastControlsMoved += moved;
                if (afterMin < LastMinRadiusAfter)
                    LastMinRadiusAfter = afterMin;
            }

            return LastControlsMoved;
        }

        /// <summary>One feature's relaxation, with the floor taken from each control's own width.</summary>
        private static int RelaxControls(System.Collections.Generic.List<InlandWaterFootprintPlan.Point> points)
        {
            var moved = 0;
            var snapshot = new Vector2[points.Count];

            for (var pass = 0; pass < RouteRelaxPasses; pass++)
            {
                for (var i = 0; i < points.Count; i++)
                    snapshot[i] = points[i].CenterXZ;

                var movedThisPass = 0;
                // ENDS PINNED: index 0 is the source the lake anchor depends on, the last is the sea entry.
                for (var i = 1; i < points.Count - 1; i++)
                {
                    if (!TryCircumradius(snapshot[i - 1], snapshot[i], snapshot[i + 1], out var radius))
                        continue;

                    var minimum = Mathf.Max(
                        RouteMinTurnRadiusMeters,
                        points[i].TargetWetHalfWidthMeters * ControlMinTurnRadiusHalfWidths);
                    if (radius >= minimum)
                        continue;

                    points[i].CenterXZ = Vector2.Lerp(snapshot[i], (snapshot[i - 1] + snapshot[i + 1]) * 0.5f, RouteRelaxWeight);
                    movedThisPass++;
                }

                moved += movedThisPass;
                if (movedThisPass == 0)
                    break;
            }

            return moved;
        }

        private static float MeasureLength(Vector2[] route)
        {
            var length = 0f;
            for (var i = 1; i < route.Length; i++)
                length += (route[i] - route[i - 1]).magnitude;
            return length;
        }
    }
}
