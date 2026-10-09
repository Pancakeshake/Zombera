using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Splits a perimeter sidewalk span into the runs left after removing each highway exit gap.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A span is the block cell outline the band is offset outward from. A gap is where a highway's
    ///         carriageway crosses that band, expressed as an arc-length interval.
    ///     </para>
    ///     <para>
    ///         The diagnostics exist because the failure mode here is silent: with no gap matched, this
    ///         returns the span UNCHANGED, which is indistinguishable from "no highway here" unless the
    ///         caller can see the counts. Two consecutive fixes measured as exact no-ops before these were
    ///         added, and the counts then showed the input list was empty rather than the cut being wrong.
    ///     </para>
    /// </remarks>
    internal static class CityPerimeterSidewalkSpanSplitter
    {
        /// <summary>
        ///     Gaps offered to the last span split, and how many produced a cut.
        /// </summary>
        internal static int LastGapsConsidered { get; private set; }

        internal static int LastGapsApplied { get; private set; }

        /// <summary>
        ///     Arc-length intervals cut out of the last span, with the highway that caused each.
        /// </summary>
        /// <remarks>
        ///     The cut's WIDTH is the whole point of this utility and it has been wrong in both directions
        ///     (too narrow to see, then present but undersized) without anything recording what was actually
        ///     emitted. Each entry is "<c>road 21: 216.00..226.00 w=10.00</c>", in the span's own station
        ///     units, so the next reader can compare the number against the carriageway width instead of
        ///     inferring it from a vertex count.
        /// </remarks>
        internal static List<string> LastCuts { get; } = new(4);

        internal static List<List<Vector2>> SplitAtHighwayExitGaps(
            IReadOnlyList<Vector2> polyline,
            IReadOnlyList<CityPerimeterSidewalkJunctionGapUtility.HighwayExitGap> gaps,
            Vector2 cityCenter,
            IReadOnlyList<RoadPolyline> roads = null,
            float bandInnerOffset = 0f,
            float bandOuterOffset = 0f)
        {
            var spans = new List<List<Vector2>>(2);
            LastGapsConsidered = 0;
            LastGapsApplied = 0;
            LastCuts.Clear();

            if (polyline == null || polyline.Count < 2)
                return spans;
            if (gaps == null || gaps.Count == 0)
            {
                spans.Add(new List<Vector2>(polyline));
                return spans;
            }

            var cumulative = BuildCumulativeLengths(polyline);
            var totalLen = cumulative[^1];
            if (totalLen < CityPerimeterSidewalkGapConstants.MinEdgeSpanMeters)
                return spans;

            var blocked = CollectBlockedIntervals(
                polyline, cumulative, totalLen, gaps, cityCenter, roads, bandInnerOffset, bandOuterOffset);

            if (blocked.Count == 0)
            {
                spans.Add(new List<Vector2>(polyline));
                return spans;
            }

            return ExtractRuns(polyline, cumulative, totalLen, blocked);
        }

        /// <summary>
        ///     Turns each nearby gap into the arc-length interval it removes.
        /// </summary>
        private static List<Vector2> CollectBlockedIntervals(
            IReadOnlyList<Vector2> polyline,
            IReadOnlyList<float> cumulative,
            float totalLen,
            IReadOnlyList<CityPerimeterSidewalkJunctionGapUtility.HighwayExitGap> gaps,
            Vector2 cityCenter,
            IReadOnlyList<RoadPolyline> roads,
            float bandInnerOffset,
            float bandOuterOffset)
        {
            _ = cityCenter;
            var blocked = new List<Vector2>(gaps.Count);
            var canUseBand = roads != null && bandOuterOffset > bandInnerOffset;

            for (var i = 0; i < gaps.Count; i++)
            {
                var gap = gaps[i];

                // Match the gap to this span SPATIALLY, not by comparing city centres.
                //
                // This used to require |gap.CityCenter - cityCenter| <= 1 m, where the two centres are
                // derived independently: CollectHighwayExitGaps reads blocks[].cityCenterXZ, while the
                // builder passes ResolveBlockCityCenter(block). They are different computations, so the
                // test passed only by luck. Measured: EVERY span reported "highway gaps considered=0",
                // i.e. not one gap ever survived this line, which is why three separate attempts to fix
                // the anchoring (endpoint projection, oblique widening, band intersection) each measured
                // as an exact no-op - they were all downstream of a filter that had already discarded
                // the input.
                //
                // Proximity expresses the original intent ("cut only at the right city's edge") without
                // depending on two separately-computed centres agreeing to the centimetre.
                if (!IsGapNearSpan(polyline, gap))
                    continue;

                LastGapsConsidered++;

                // Cut where the highway's CARRIAGEWAY crosses the BAND. The band is offset OUTWARD from
                // the span, so the highway never touches the span polyline at all and any intersection
                // test against it returns nothing - which is why an earlier attempt measured as a no-op.
                if (canUseBand &&
                    CityPerimeterBandGeometry.TryBandCrossing(
                        polyline, cumulative, gap, roads, bandInnerOffset, bandOuterOffset,
                        out var entry, out var exit))
                {
                    blocked.Add(new Vector2(entry, exit));
                    LastGapsApplied++;
                    continue;
                }

                // Fallback: no band information, so cut a carriageway width around the highway's endpoint
                // projected onto the span. Less accurate (the endpoint is not where the carriageway crosses
                // the band) but better than paving over the road entirely.
                if (!TryProjectAnchorDistance(polyline, cumulative, gap.Position, out var distance))
                    continue;

                var halfGap = Mathf.Max(1.5f, gap.GapWidthMeters * 0.5f);
                blocked.Add(new Vector2(
                    Mathf.Max(0f, distance - halfGap),
                    Mathf.Min(totalLen, distance + halfGap)));
                LastGapsApplied++;
            }

            blocked.Sort((x, y) => x.x.CompareTo(y.x));
            return blocked;
        }

        private static List<List<Vector2>> ExtractRuns(
            IReadOnlyList<Vector2> polyline,
            IReadOnlyList<float> cumulative,
            float totalLen,
            List<Vector2> blocked)
        {
            var spans = new List<List<Vector2>>(2);
            var minSpan = CityPerimeterSidewalkGapConstants.MinEdgeSpanMeters;
            var cursor = 0f;

            for (var i = 0; i < blocked.Count; i++)
            {
                var start = blocked[i].x;
                var end = blocked[i].y;
                if (start > cursor + minSpan)
                    spans.Add(ExtractSubPolyline(polyline, cumulative, cursor, start));
                cursor = Mathf.Max(cursor, end);
            }

            if (totalLen > cursor + minSpan)
                spans.Add(ExtractSubPolyline(polyline, cumulative, cursor, totalLen));

            return spans;
        }

        private static List<float> BuildCumulativeLengths(IReadOnlyList<Vector2> polyline)
        {
            var cumulative = new List<float>(polyline.Count) { 0f };
            for (var i = 1; i < polyline.Count; i++)
                cumulative.Add(cumulative[i - 1] + Vector2.Distance(polyline[i - 1], polyline[i]));
            return cumulative;
        }

        /// <summary>
        ///     True when the highway's mouth is close enough to this span to be its exit.
        /// </summary>
        private static bool IsGapNearSpan(
            IReadOnlyList<Vector2> polyline,
            CityPerimeterSidewalkJunctionGapUtility.HighwayExitGap gap)
        {
            var reach = CityPerimeterSidewalkGapConstants.GapReachMeters;
            var reachSq = reach * reach;

            for (var i = 0; i < polyline.Count - 1; i++)
            {
                if (CityPerimeterBandGeometry.DistancePointToSegment(gap.Position, polyline[i], polyline[i + 1]) <= reach)
                    return true;
            }

            for (var i = 0; i < polyline.Count; i++)
            {
                if ((polyline[i] - gap.Position).sqrMagnitude <= reachSq)
                    return true;
            }

            return false;
        }

        private static bool TryProjectAnchorDistance(
            IReadOnlyList<Vector2> polyline,
            IReadOnlyList<float> cumulative,
            Vector2 anchor,
            out float distance)
        {
            distance = 0f;
            var bestDist = CityPerimeterSidewalkGapConstants.HighwayAnchorMatchMeters;
            var found = false;

            for (var i = 0; i < polyline.Count - 1; i++)
            {
                var a = polyline[i];
                var b = polyline[i + 1];
                var projectedDist = CityPerimeterBandGeometry.DistancePointToSegment(anchor, a, b);
                if (projectedDist >= bestDist)
                    continue;

                var ab = b - a;
                var lenSq = ab.sqrMagnitude;
                if (lenSq < 1e-6f)
                    continue;

                var t = Mathf.Clamp01(Vector2.Dot(anchor - a, ab) / lenSq);
                bestDist = projectedDist;
                distance = cumulative[i] + Vector2.Distance(a, b) * t;
                found = true;
            }

            if (found)
                return true;

            for (var i = 0; i < polyline.Count; i++)
            {
                var vertexDist = Vector2.Distance(polyline[i], anchor);
                if (vertexDist >= bestDist)
                    continue;

                bestDist = vertexDist;
                distance = cumulative[i];
                found = true;
            }

            return found;
        }

        private static List<Vector2> ExtractSubPolyline(
            IReadOnlyList<Vector2> polyline,
            IReadOnlyList<float> cumulative,
            float startDistance,
            float endDistance)
        {
            var span = new List<Vector2>(8);
            span.Add(SamplePolylineAtDistance(polyline, cumulative, startDistance));

            for (var i = 0; i < polyline.Count; i++)
            {
                var d = cumulative[i];
                if (d > startDistance + 0.001f && d < endDistance - 0.001f)
                    AppendPoint(span, polyline[i]);
            }

            AppendPoint(span, SamplePolylineAtDistance(polyline, cumulative, endDistance));
            DedupeConsecutive(span);
            return span;
        }

        private static Vector2 SamplePolylineAtDistance(
            IReadOnlyList<Vector2> polyline,
            IReadOnlyList<float> cumulative,
            float distance)
        {
            for (var i = 0; i < polyline.Count - 1; i++)
            {
                var segStart = cumulative[i];
                var segEnd = cumulative[i + 1];
                if (distance < segStart || distance > segEnd + 0.0001f)
                    continue;

                var segLen = segEnd - segStart;
                if (segLen < 1e-6f)
                    return polyline[i];

                var t = Mathf.Clamp01((distance - segStart) / segLen);
                return Vector2.Lerp(polyline[i], polyline[i + 1], t);
            }

            return polyline[^1];
        }

        private static void AppendPoint(List<Vector2> run, Vector2 point)
        {
            if (run.Count > 0 && (run[^1] - point).sqrMagnitude < 0.0001f)
                return;
            run.Add(point);
        }

        private static void DedupeConsecutive(List<Vector2> points)
        {
            for (var i = points.Count - 1; i > 0; i--)
            {
                if ((points[i] - points[i - 1]).sqrMagnitude < 0.0001f)
                    points.RemoveAt(i);
            }
        }
    }
}
