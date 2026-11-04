using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Splits a road's polyline where another road crosses it, so two crossing strips stop overlapping
    ///     instead of being laid on top of each other.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A T junction's stem has an end to trim; a CROSSING does not, so both strips would sweep
    ///         through one another and land exactly coplanar (measured y = 0.1300 m, spread 0.0000 m), which
    ///         z-fights and carries each road's painted edge through the intersection. Splitting the ordered
    ///         centreline BEFORE any edge offsetting is what makes a cut safe: every downstream stage sees an
    ///         ordinary road that simply stops short.
    ///     </para>
    ///     <para>
    ///         The cut is computed from the two roads' own centrelines, not from junction outlines, because
    ///         the outline the builder holds and the one the plan reports did not agree in an earlier version.
    ///         Each intersection is expanded by the crossing road's half-width, so the gap is as wide as the
    ///         road passing through.
    ///     </para>
    /// </remarks>
    public static partial class RoadCrossingCutter
    {
        /// <summary>Cut runs shorter than this are dropped rather than emitted as slivers.</summary>
        private const float MinimumSpanMeters = 0.5f;

        /// <summary>Width assumed for a road that does not state one.</summary>
        private const float FallbackWidthMeters = 10f;

        /// <summary>Roads the last build passed through the cutter.</summary>
        internal static int LastRoadsConsidered { get; private set; }

        /// <summary>Crossings cut in the last build; zero means the cutter found nothing to do.</summary>
        internal static int LastCrossingsFound { get; private set; }

        /// <summary>Longest single cut seen in the last build; a cut far wider than any road means the test went wrong.</summary>
        internal static float LastWidestCutMeters { get; private set; }

        /// <summary>Cuts the last build slid off a bend, so a silent zero is visible.</summary>
        internal static int LastCutsShifted { get; private set; }

        /// <summary>How far the worst cut's chord departs from the road it replaces.</summary>
        internal static float LastWorstChordDeviationMeters { get; private set; }

        /// <summary>
        ///     Fills solved by the last <see cref="RoadJunctionPlan.Build" />. The three-argument
        ///     <see cref="SplitAtCrossings(IReadOnlyList{Vector2}, IReadOnlyList{RoadPolyline}, int)" />
        ///     uses these so a caller that holds the plan (the count lab, the mesh shim's rebuild) and one
        ///     that does not still agree. The explicit overload is the one the builder uses, because the
        ///     mesh shim compiles its own cutter copy and a static here would not cross that boundary.
        /// </summary>
        private static IReadOnlyList<RoadJunctionFill> _activeJoinFills =
            System.Array.Empty<RoadJunctionFill>();

        internal static void SetActiveJoinFills(IReadOnlyList<RoadJunctionFill> fills) =>
            _activeJoinFills = fills ?? System.Array.Empty<RoadJunctionFill>();

        public static void ResetDiagnostics()
        {
            LastRoadsConsidered = 0;
            LastCrossingsFound = 0;
            LastWidestCutMeters = 0f;
            LastCutsShifted = 0;
            LastWorstChordDeviationMeters = 0f;
        }

        /// <summary>
        ///     The pieces of <paramref name="points"/> left after removing every crossing with another road.
        /// </summary>
        /// <remarks>
        ///     Returns the input as a single piece when nothing crosses it, so callers need not special-case
        ///     it. Interior vertices are preserved rather than resampled, keeping the along-metre UV channel
        ///     continuous with the uncut case.
        /// </remarks>
        public static List<List<Vector2>> SplitAtCrossings(
            IReadOnlyList<Vector2> points,
            IReadOnlyList<RoadPolyline> roads,
            int selfIndex) =>
            SplitAtCrossings(points, roads, selfIndex, _activeJoinFills);

        /// <summary>
        ///     As the three-argument overload, with the junction fills that must not be cut supplied
        ///     explicitly. This is the form the mesh builder uses: the mesh shim compiles its own copy of
        ///     this class, so a static set by the product plan would not reach it.
        /// </summary>
        public static List<List<Vector2>> SplitAtCrossings(
            IReadOnlyList<Vector2> points,
            IReadOnlyList<RoadPolyline> roads,
            int selfIndex,
            IReadOnlyList<RoadJunctionFill> joinFills)
        {
            var pieces = new List<List<Vector2>>(2);
            if (points == null || points.Count < 2 || roads == null)
                return pieces;

            LastRoadsConsidered++;

            var cumulative = BuildCumulativeLengths(points);
            var total = cumulative[^1];
            if (total < MinimumSpanMeters)
                return pieces;

            var cuts = CollectCrossings(points, cumulative, total, roads, selfIndex, joinFills);
            if (cuts.Count == 0)
            {
                pieces.Add(CopyOf(points));
                return pieces;
            }

            var merged = MergeIntervals(cuts);
            BuildPieces(points, cumulative, total, merged, pieces);
            return pieces;
        }

        /// <summary>
        ///     Every point where another road's centreline crosses this one, expanded to that road's width.
        /// </summary>
        private static List<(float Enter, float Exit)> CollectCrossings(
            IReadOnlyList<Vector2> points,
            IReadOnlyList<float> cumulative,
            float total,
            IReadOnlyList<RoadPolyline> roads,
            int selfIndex,
            IReadOnlyList<RoadJunctionFill> joinFills)
        {
            var cuts = new List<(float Enter, float Exit)>(4);

            for (var o = 0; o < roads.Count; o++)
            {
                if (o == selfIndex)
                    continue;

                var other = roads[o]?.pointsXZ;
                if (other == null || other.Count < 2)
                    continue;

                var halfWidth = Mathf.Max(1f, ResolveWidth(roads[o]) * 0.5f);

                for (var i = 0; i < points.Count - 1; i++)
                {
                    var segLen = cumulative[i + 1] - cumulative[i];
                    if (segLen < 1e-4f)
                        continue;

                    for (var j = 0; j < other.Count - 1; j++)
                    {
                        if (!TrySegmentIntersection(points[i], points[i + 1], other[j], other[j + 1],
                                out var t))
                            continue;

                        var station = cumulative[i] + segLen * t;
                        var crossing = Vector2.Lerp(points[i], points[i + 1], Mathf.Clamp01(t));

                        // A joined terminal is trimmed by the junction plan, not cut here. A join inside
                        // an existing paved mouth cuts nothing at all; a standalone join still cuts the
                        // city through-road, but centred so the join fill covers it exactly.
                        if (TryClassifyJoinCut(
                                joinFills, crossing, station, total, out var keepCentered))
                            continue;

                        // A highway terminal welded onto another highway's vertex is a joined
                        // terminal, not a through-crossing; see RoadCrossingCutter.Welds.cs.
                        if (IsWeldedHighwayTerminal(roads, selfIndex, o, other, crossing))
                            continue;

                        // A symmetric cut of half the crossing road's width either side of the crossing point,
                        // slid clear of any bend it would otherwise shear a chord across.
                        var lo = station - halfWidth;
                        var hi = station + halfWidth;
                        if (!keepCentered &&
                            TryShiftCutClearOfBend(points, cumulative, lo, hi, halfWidth,
                                out var shiftedLo, out var shiftedHi))
                        {
                            LastCutsShifted++;
                            lo = shiftedLo;
                            hi = shiftedHi;
                        }

                        LastCrossingsFound++;
                        LastWidestCutMeters = Mathf.Max(LastWidestCutMeters, hi - lo);
                        RecordChordDeviation(points, cumulative, lo, hi);
                        cuts.Add((lo, hi));
                    }
                }
            }

            return cuts;
        }

        /// <summary>True when this crossing is a joined terminal and its cut must not be emitted.</summary>
        private static bool TryClassifyJoinCut(
            IReadOnlyList<RoadJunctionFill> fills,
            Vector2 point,
            float station,
            float total,
            out bool keepCentered)
        {
            keepCentered = false;
            if (fills == null || fills.Count == 0)
                return false;

            for (var i = 0; i < fills.Count; i++)
            {
                var fill = fills[i];
                if (fill == null || fill.DominantRoadClass != RoadClass.Highway)
                    continue;
                if (!PointInOrNearOutline(point, fill.Outline, 1f))
                    continue;

                // Self is the joined highway (or the other highway at a shared B terminal): its terminal
                // is trimmed by the plan, so no crossing cut here.
                if (station <= 1f || station >= total - 1f)
                    return true;

                // Self is the city through-road. A join inside an existing X mouth cuts nothing: the X
                // fill already covers that ground. A standalone T join keeps its city cut, but centred.
                if (fill.Kind == JunctionKind.X)
                    return true;
                keepCentered = true;
                return false;
            }

            return false;
        }

        private static bool PointInOrNearOutline(Vector2 point, IReadOnlyList<Vector2> outline, float tolerance)
        {
            if (outline == null || outline.Count < 3)
                return false;

            var inside = false;
            for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
            {
                var a = outline[i];
                var b = outline[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;

                if (DistanceToSegment(point, a, b) <= tolerance)
                    return true;
            }

            return inside;
        }

        /// <summary>
        ///     Moves a cut clear of any sharp bend it straddles, sliding it along the bend's bisector.
        /// </summary>
        /// <remarks>
        ///     A cut replaces a run with a straight chord. On a straight road that is invisible; on a BEND
        ///     it shears the corner. The cut is slid so the chord sits inside the two straight arms, at the
        ///     standard <c>halfWidth / cos(a)</c> corner setback along the bisector.
        /// </remarks>
        private static bool TryShiftCutClearOfBend(
            IReadOnlyList<Vector2> points,
            IReadOnlyList<float> cumulative,
            float lo,
            float hi,
            float halfWidth,
            out float shiftedLo,
            out float shiftedHi)
        {
            shiftedLo = lo;
            shiftedHi = hi;

            for (var i = 1; i < points.Count - 1; i++)
            {
                var d = cumulative[i];
                if (d <= lo || d >= hi)
                    continue;                                  // this bend is not inside the cut

                var incoming = points[i] - points[i - 1];
                var outgoing = points[i + 1] - points[i];
                if (incoming.sqrMagnitude < 1e-8f || outgoing.sqrMagnitude < 1e-8f)
                    continue;

                var bisector = incoming.normalized + outgoing.normalized;
                if (bisector.sqrMagnitude < 1e-6f)
                    return false;                              // a reversal; no bisector exists
                bisector.Normalize();

                // cos(half the turn). 1 for a straight run, smaller as the bend sharpens.
                var cosHalf = Mathf.Max(0.2f, Vector2.Dot(bisector, incoming.normalized));
                var offset = halfWidth / cosHalf;

                shiftedLo = lo + offset;
                shiftedHi = hi + offset;
                return true;
            }

            return false;
        }

        // How far the cut's straight chord departs from the road it replaces; above the half-width the
        // chord leaves the road's outline.
        private static void RecordChordDeviation(
            IReadOnlyList<Vector2> points,
            IReadOnlyList<float> cumulative,
            float lo,
            float hi)
        {
            var a = SampleAt(points, cumulative, lo);
            var b = SampleAt(points, cumulative, hi);
            var ab = b - a;
            var lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-6f)
                return;

            var worst = 0f;
            for (var i = 0; i < points.Count; i++)
            {
                var d = cumulative[i];
                if (d <= lo || d >= hi)
                    continue;

                var t = Mathf.Clamp01(Vector2.Dot(points[i] - a, ab) / lenSq);
                worst = Mathf.Max(worst, Vector2.Distance(points[i], a + ab * t));
            }

            LastWorstChordDeviationMeters = Mathf.Max(LastWorstChordDeviationMeters, worst);
        }

        /// <summary>Emits the stretches of the road that fall between the cut intervals.</summary>
        private static void BuildPieces(
            IReadOnlyList<Vector2> points,
            IReadOnlyList<float> cumulative,
            float total,
            List<(float Enter, float Exit)> merged,
            List<List<Vector2>> pieces)
        {
            var current = new List<Vector2>(points.Count);
            var cursor = 0f;

            for (var k = 0; k < merged.Count; k++)
            {
                var enter = Mathf.Clamp(merged[k].Enter, 0f, total);
                var exit = Mathf.Clamp(merged[k].Exit, 0f, total);

                if (enter > cursor + MinimumSpanMeters)
                {
                    pieces.Add(ExtractSpan(points, cumulative, cursor, enter));
                }

                cursor = Mathf.Max(cursor, exit);
            }

            if (total > cursor + MinimumSpanMeters)
                pieces.Add(ExtractSpan(points, cumulative, cursor, total));
        }

        /// <summary>
        ///     The portion of a polyline between two arc lengths, KEEPING the interior vertices.
        /// </summary>
        /// <remarks>
        ///     Interior vertices are essential, not an optimisation. Sampling only the two end points would
        ///     replace every kept run with a straight chord, which is invisible on a straight road and
        ///     shears across the arc on a curve. Same reason <c>TrimPolylineEndsBy</c> preserves them: it
        ///     also keeps the along-metre UV channel continuous.
        /// </remarks>
        private static List<Vector2> ExtractSpan(
            IReadOnlyList<Vector2> points,
            IReadOnlyList<float> cumulative,
            float start,
            float end)
        {
            var span = new List<Vector2>(8);
            AppendSample(span, SampleAt(points, cumulative, start));

            for (var i = 0; i < points.Count; i++)
            {
                var d = cumulative[i];
                if (d <= start + 1e-4f || d >= end - 1e-4f)
                    continue;

                AppendSample(span, points[i]);
            }

            AppendSample(span, SampleAt(points, cumulative, end));
            return span;
        }

        private static float ResolveWidth(RoadPolyline road) =>
            road.widthMeters > 0f ? road.widthMeters : FallbackWidthMeters;

        /// <summary>Segment/segment intersection, as a parameter along the first segment.</summary>
        private static bool TrySegmentIntersection(
            Vector2 a,
            Vector2 b,
            Vector2 c,
            Vector2 d,
            out float t)
        {
            t = 0f;
            var r = b - a;
            var s = d - c;
            var denom = r.x * s.y - r.y * s.x;
            if (Mathf.Abs(denom) < 1e-9f)
                return false;                                  // parallel

            var delta = c - a;
            t = (delta.x * s.y - delta.y * s.x) / denom;
            var u = (delta.x * r.y - delta.y * r.x) / denom;
            return t >= -1e-5f && t <= 1f + 1e-5f && u >= -1e-5f && u <= 1f + 1e-5f;
        }

        /// <summary>Samples a polyline at an arc length, interpolating inside a segment.</summary>
        private static Vector2 SampleAt(
            IReadOnlyList<Vector2> points,
            IReadOnlyList<float> cumulative,
            float distance)
        {
            if (distance <= 0f)
                return points[0];

            for (var i = 0; i < points.Count - 1; i++)
            {
                var segStart = cumulative[i];
                var segEnd = cumulative[i + 1];
                if (distance < segStart || distance > segEnd + 0.0001f)
                    continue;

                var segLen = segEnd - segStart;
                if (segLen < 1e-6f)
                    return points[i];

                return Vector2.Lerp(points[i], points[i + 1], Mathf.Clamp01((distance - segStart) / segLen));
            }

            return points[^1];
        }

        private static List<float> BuildCumulativeLengths(IReadOnlyList<Vector2> points)
        {
            var cumulative = new List<float>(points.Count) { 0f };
            for (var i = 1; i < points.Count; i++)
                cumulative.Add(cumulative[i - 1] + Vector2.Distance(points[i - 1], points[i]));
            return cumulative;
        }

        private static List<Vector2> CopyOf(IReadOnlyList<Vector2> points)
        {
            var copy = new List<Vector2>(points.Count);
            for (var i = 0; i < points.Count; i++)
                copy.Add(points[i]);
            return copy;
        }

        private static void AppendSample(List<Vector2> run, Vector2 point)
        {
            if (run.Count > 0 && (run[^1] - point).sqrMagnitude < 1e-8f)
                return;
            run.Add(point);
        }

        private static void ClosePiece(List<List<Vector2>> pieces, List<Vector2> run)
        {
            if (run.Count >= 2)
                pieces.Add(new List<Vector2>(run));
            run.Clear();
        }

        /// <summary>
        ///     Sorts intervals along a road and merges the ones that touch or overlap.
        /// </summary>
        private static List<(float Enter, float Exit)> MergeIntervals(List<(float Enter, float Exit)> events)
        {
            if (events.Count <= 1)
                return events;

            events.Sort((x, y) => x.Enter.CompareTo(y.Enter));

            var merged = new List<(float, float)>(events.Count);
            var current = events[0];
            for (var i = 1; i < events.Count; i++)
            {
                if (events[i].Enter <= current.Exit + 1e-5f)
                {
                    current.Item2 = Mathf.Max(current.Item2, events[i].Exit);
                    continue;
                }

                merged.Add(current);
                current = events[i];
            }

            merged.Add(current);
            return merged;
        }
    }
}
