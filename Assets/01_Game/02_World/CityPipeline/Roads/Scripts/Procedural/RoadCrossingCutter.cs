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
    ///         WHY THIS IS NEEDED. <see cref="RoadJunctionPlan"/> trims the END of an arm, which covers a T
    ///         junction's terminating stem. A CROSSING has no end to trim: the road continues on both sides,
    ///         so its trim is zero and both strips sweep straight through one another. Measured on the bench:
    ///         T junctions 14 of 14 had a trimmed arm, X junctions 0 of 12, and every X junction reported
    ///         "arms at this centre = 0" because no road endpoint lies near a mid-span crossing.
    ///     </para>
    ///     <para>
    ///         WHY THAT SHOWS AS FLICKER. Measured at three X junctions, the asphalt inside the crossing
    ///         square sat at y = 0.1300 m with a spread of 0.0000 m - a single 1 mm height bucket, i.e. the
    ///         two strips are EXACTLY coplanar. Coplanar surfaces cannot be depth-resolved, so the winner
    ///         varies per pixel and per frame, and each strip carries its own painted edge line straight
    ///         through the crossing. A junction fill cannot hide it: the fill is coplanar with the strips too,
    ///         so it only adds a third surface to the same tie.
    ///     </para>
    ///     <para>
    ///         WHY THE CUT IS DERIVED FROM ROADS AND NOT FROM JUNCTION OUTLINES. An earlier version cut
    ///         against <see cref="RoadJunctionFill.Outline"/> - which is the right shape, since a junction's
    ///         outline IS the overlap - but the outlines the builder holds did not match the ones the plan
    ///         reports: a 10 m T junction claimed the whole of a 422 m road whose far end lay 427 m from it,
    ///         while a direct inside test on that same point correctly returned False. Rather than keep
    ///         chasing that discrepancy, the crossing is computed from the two roads' own centrelines, which
    ///         is the data a crossing is actually made of and cannot disagree with itself. Each intersection
    ///         point is expanded by the crossing road's own half-width, so the cut is exactly as wide as the
    ///         road passing through.
    ///     </para>
    ///     <para>
    ///         WHY HERE AND NOT IN THE MESH. Splitting has to happen on the ordered centreline BEFORE any
    ///         edge offsetting is derived from it. A previous attempt split an already-offset run and
    ///         corrupted the curved roads at the city edge, because it broke the correspondence between the
    ///         outer and inner edge runs that the bevel and kerb offsetting rely on. This operates on
    ///         <see cref="RoadPolyline.pointsXZ"/> and hands whole sub-polylines to the existing strip
    ///         builder, so every downstream stage sees an ordinary road that simply stops short.
    ///     </para>
    /// </remarks>
    public static class RoadCrossingCutter
    {
        /// <summary>Cut runs shorter than this are dropped rather than emitted as slivers.</summary>
        private const float MinimumSpanMeters = 0.5f;

        /// <summary>Width assumed for a road that does not state one.</summary>
        private const float FallbackWidthMeters = 10f;

        /// <summary>Roads the last build passed through the cutter.</summary>
        internal static int LastRoadsConsidered { get; private set; }

        /// <summary>Crossings cut in the last build; zero means the cutter found nothing to do.</summary>
        internal static int LastCrossingsFound { get; private set; }

        /// <summary>
        ///     Longest single cut, in metres, seen in the last build.
        /// </summary>
        /// <remarks>
        ///     The failure mode of this class is silent - finding no crossing returns the road UNCHANGED,
        ///     which is indistinguishable from a network that has no crossings - so the widest cut is
        ///     recorded and logged. A cut far wider than any road means the intersection test went wrong.
        /// </remarks>
        internal static float LastWidestCutMeters { get; private set; }

        /// <summary>Cuts the last build slid off a bend, so a silent zero is visible.</summary>
        internal static int LastCutsShifted { get; private set; }

        /// <summary>How far the worst cut's chord departs from the road it replaces.</summary>
        internal static float LastWorstChordDeviationMeters { get; private set; }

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
            int selfIndex)
        {
            var pieces = new List<List<Vector2>>(2);
            if (points == null || points.Count < 2 || roads == null)
                return pieces;

            LastRoadsConsidered++;

            var cumulative = BuildCumulativeLengths(points);
            var total = cumulative[^1];
            if (total < MinimumSpanMeters)
                return pieces;

            var cuts = CollectCrossings(points, cumulative, roads, selfIndex);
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
            IReadOnlyList<RoadPolyline> roads,
            int selfIndex)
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
                        if (!TrySegmentIntersection(points[i], points[i + 1], other[j], other[j + 1], out var t))
                            continue;

                        var station = cumulative[i] + segLen * t;

                        // A symmetric cut of half the crossing road's width either side of the crossing point,
                        // slid clear of any bend it would otherwise shear a chord across.
                        var lo = station - halfWidth;
                        var hi = station + halfWidth;
                        if (TryShiftCutClearOfBend(points, cumulative, lo, hi, halfWidth,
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

        /// <summary>
        ///     Moves a cut clear of any sharp bend it straddles, sliding it along the bend's bisector.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         WHY THE CUT HAS TO MOVE AT ALL. The cut removes a run of the road and rejoins the ends, so
        ///         it replaces that run with a straight chord. On a straight road that is invisible; on a
        ///         BEND it shears the corner, and the road's edge line stops following its own sidewalk.
        ///         Measured: cuts run at 52 crossings with a widest cut of 10.0 m, and the city's corner
        ///         radius is the same order, so a cut that lands on a corner subtends 30-40 degrees of it.
        ///     </para>
        ///     <para>
        ///         WHY THE BISECTOR AND NOT A SHIFT. A chord is legitimate exactly where the road IS straight,
        ///         so the cut wants to sit where the two straight arms of the bend would have met. For a bend
        ///         turning by 2a, the straight arms cross at halfWidth / cos(a) from the vertex measured along
        ///         the bisector - the standard corner setback. Offsetting by that puts the whole chord inside
        ///         the two straight runs, which is why the result is clean rather than merely shorter.
        ///         This is also what the city's own ring corners do when they round a bend: a setback arc.
        ///     </para>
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

        /// <summary>
        ///     How far the cut's straight chord departs from the road it replaces.
        /// </summary>
        /// <remarks>
        ///     This is the quantity that decides whether a cut is visible. The cut rejoins its two ends with a
        ///     straight line, so on a bend it replaces an arc with a chord and the road's edge stops following
        ///     its own sidewalk. What matters visually is the deviation measured against the road's own
        ///     HALF-WIDTH: below that the chord is still within the carriageway it is meant to be, above it the
        ///     chord leaves the road's outline. Recorded so the artifact is a number rather than an opinion,
        ///     and because "how bent is this road" is not visible from the cut interval alone.
        /// </remarks>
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
