using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Polygon and offset-line geometry for the perimeter sidewalk band.
    /// </summary>
    /// <remarks>
    ///     Split out of <see cref="CityPerimeterSidewalkJunctionGapUtility"/> to keep that file focused on the
    ///     gap rule (which highways get cut, and where) rather than on the primitive it needs to express the
    ///     cut. The band is the strip between <c>roadHalf</c> and <c>roadHalf + bandWidth</c> on the OUTWARD
    ///     side of a span, so every operation here is either "where does this segment meet that strip" or
    ///     "which span edge is this point over".
    /// </remarks>
    internal static class CityPerimeterBandGeometry
    {
        private const float OriginDistanceSquaredTolerance = 1e-6f;

        /// <summary>
        ///     Why the last crossing attempt was rejected, or empty when it produced a cut.
        /// </summary>
        /// <remarks>
        ///     The failure mode of this method is a silent fallback to the cruder anchor cut in
        ///     <see cref="CityPerimeterSidewalkSpanSplitter"/>, which looks exactly like success except that
        ///     the cut is the wrong width. Measured once already: the fallback regressed the highway
        ///     intrusion from 78 vertices to 174 without a single warning anywhere.
        /// </remarks>
        internal static string LastReject { get; private set; } = "";

        internal static int LastSwept { get; private set; }

        internal static int LastHits { get; private set; }

        /// <summary>
        ///     Arc-length span of the band that the nominated highway's carriageway crosses.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         The band is built OFFSET OUTWARD from the span by innerOffset..outerOffset, so the highway's
        ///         centreline does not touch the span itself and any intersection test against the span finds
        ///         nothing. This therefore clips the carriageway against the BAND and reports the result in the
        ///         span's station units.
        ///     </para>
        ///     <para>
        ///         The cut is a perpendicular CROSS-SECTION sweep, not a pad on a projected point. A pad cannot
        ///         express this cut: the required width is the carriageway's half-width either side of the
        ///         centreline along the span, while the natural pad on an offset line (outerOffset - innerOffset)
        ///         is the band's thickness. That was the bug - it padded by the band THICKNESS (2.4 m) instead of
        ///         the carriageway's HALF-WIDTH (5 m), so the cut came out at 8 m measured along the highway
        ///         where 10 m was needed, and the sidewalk still clipped the carriageway's outer edge.
        ///     </para>
        /// </remarks>
        public static bool TryBandCrossing(
            IReadOnlyList<Vector2> span,
            IReadOnlyList<float> cumulative,
            CityPerimeterSidewalkJunctionGapUtility.HighwayExitGap gap,
            IReadOnlyList<RoadPolyline> roads,
            float innerOffset,
            float outerOffset,
            out float entry,
            out float exit)
        {
            entry = 0f;
            exit = 0f;

            var highway = FindNearestHighway(roads, gap.Position);
            if (highway == null)
            {
                LastReject = "no highway within anchor match";
                return false;
            }

            // The carriageway is half the highway's width to each side of its CENTRELINE, so the nominal
            // width is what has to be cut - not the highway mesh's extent, which is what a road mesh happens
            // to have been built with.
            var halfWidth = Mathf.Max(0.5f, gap.GapWidthMeters * 0.5f);
            var band = BuildBandEdges(span, innerOffset, outerOffset);
            if (band.Count == 0)
            {
                LastReject = "band has no edges";
                return false;
            }

            // Any point of the band lies within the band's own thickness of the span by construction, plus
            // the half-width the carriageway can reach. A fixed tolerance here silently rejects legitimate
            // cuts on a wide band, which is how the previous version failed closed.
            var maxDistance = outerOffset + halfWidth + 2f;

            // Only sweep stations that can intersect the band. Unbounded, this walks the highway's whole
            // 129-345 m length for a 5 m crossing; bounded, it costs a couple of dozen steps.
            var bounds = ResolveBounds(band);
            bounds = Rect.MinMaxRect(
                bounds.xMin - halfWidth * 2f,
                bounds.yMin - halfWidth * 2f,
                bounds.xMax + halfWidth * 2f,
                bounds.yMax + halfWidth * 2f);

            var found = false;
            var swept = 0;
            var hits = 0;
            var firstReject = (string)null;
            var axis = highway.pointsXZ;
            for (var s = 0; s < axis.Count - 1; s++)
            {
                var a = axis[s];
                var b = axis[s + 1];
                var seg = Vector2.Distance(a, b);
                if (seg < 1e-4f)
                    continue;

                var dir = (b - a) / seg;
                var normal = new Vector2(-dir.y, dir.x) * halfWidth;
                var steps = Mathf.Max(2, Mathf.CeilToInt(seg / 0.5f));

                for (var k = 0; k <= steps; k++)
                {
                    var p = Vector2.Lerp(a, b, k / (float)steps);
                    if (!bounds.Contains(p))
                        continue;

                    swept++;
                    var c0 = p - normal;
                    var c1 = p + normal;
                    if (!TryClipSegmentToBand(c0, c1, band, out var lo, out var hi))
                        continue;

                    hits++;

                    // Both ends resolve against the SAME edge, or a station near a corner would land on two
                    // different edges and the interval would be nonsense.
                    if (!TryResolveStations(span, cumulative, lo, hi, (lo + hi) * 0.5f, maxDistance,
                            out var stationA, out var stationB))
                    {
                        firstReject ??= "edge resolve: " + DescribeRejection(span, (lo + hi) * 0.5f, maxDistance);
                        continue;
                    }

                    if (!found)
                    {
                        entry = Mathf.Min(stationA, stationB);
                        exit = Mathf.Max(stationA, stationB);
                        found = true;
                        continue;
                    }

                    entry = Mathf.Min(entry, Mathf.Min(stationA, stationB));
                    exit = Mathf.Max(exit, Mathf.Max(stationA, stationB));
                }
            }

            LastSwept = swept;
            LastHits = hits;

            if (!found)
            {
                LastReject = firstReject ?? (swept == 0
                    ? "no stations in band bounds"
                    : "no cross-section clipped to the band (hits=0)");
                return false;
            }

            var width = exit - entry;
            if (width <= 0.05f)
            {
                LastReject = "degenerate cut w=" + width.ToString("F3");
                return false;
            }

            if (width > gap.GapWidthMeters * CityPerimeterSidewalkGapConstants.MaxCutWidthFactor)
            {
                LastReject = "cut too wide w=" + width.ToString("F2") + " (cap " +
                             (gap.GapWidthMeters * CityPerimeterSidewalkGapConstants.MaxCutWidthFactor)
                             .ToString("F2") + ")";
                return false;
            }

            // A cut may overhang the span's ends; the caller clamps, so stop it at a sane width here rather
            // than letting a degenerate clip remove the whole span.
            var totalLen = cumulative[^1];
            entry = Mathf.Max(0f, entry);
            exit = Mathf.Min(totalLen, exit);
            if (exit - entry <= 0.05f)
            {
                LastReject = "cut empty after clamping to span";
                return false;
            }

            LastReject = "";
            CityPerimeterSidewalkSpanSplitter.LastCuts.Add(
                "road " + highway.id + ": " + entry.ToString("F2") + ".." + exit.ToString("F2") +
                " w=" + (exit - entry).ToString("F2") + " (carriageway " +
                gap.GapWidthMeters.ToString("F2") + " m)");
            return true;
        }

        private static string DescribeRejection(IReadOnlyList<Vector2> span, Vector2 reference, float maxDistance)
        {
            FindNearestSpanEdge(span, reference, out var distance);
            return "nearest span edge " + distance.ToString("F2") + " m > " + maxDistance.ToString("F2") + " m";
        }

        /// <summary>
        ///     One span edge swept between the inner and outer offsets, as a quad.
        /// </summary>
        /// <remarks>
        ///     The band is tested as a UNION of these quads, not as one closed polygon. Building a single
        ///     polygon by tracing the inner ring then the outer ring leaves the corner region between
        ///     consecutive edges uncovered, which is exactly where a highway crossing at a block corner
        ///     lands - measured: that version clipped to nothing, fell back to the old anchor cut, and
        ///     regressed the intrusion from 78 vertices back to 174.
        /// </remarks>
        private readonly struct BandEdge
        {
            public BandEdge(Vector2 innerA, Vector2 innerB, Vector2 outerA, Vector2 outerB)
            {
                InnerA = innerA;
                InnerB = innerB;
                OuterA = outerA;
                OuterB = outerB;
            }

            public Vector2 InnerA { get; }
            public Vector2 InnerB { get; }
            public Vector2 OuterA { get; }
            public Vector2 OuterB { get; }
        }

        private static List<BandEdge> BuildBandEdges(
            IReadOnlyList<Vector2> span,
            float innerOffset,
            float outerOffset)
        {
            var edges = new List<BandEdge>(span.Count);
            var centroid = ResolveSpanCentroid(span);

            for (var i = 0; i < span.Count - 1; i++)
            {
                var a = span[i];
                var b = span[i + 1];
                var outward = OutwardNormal(a, b, centroid);
                if (outward.sqrMagnitude < 1e-8f)
                    continue;

                edges.Add(new BandEdge(
                    a + outward * innerOffset,
                    b + outward * innerOffset,
                    a + outward * outerOffset,
                    b + outward * outerOffset));
            }

            return edges;
        }

        private static RoadPolyline FindNearestHighway(IReadOnlyList<RoadPolyline> roads, Vector2 position)
        {
            var best = float.MaxValue;
            RoadPolyline highway = null;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var pts = road.pointsXZ;
                var endpointGap = Mathf.Min(
                    Vector2.Distance(pts[0], position),
                    Vector2.Distance(pts[^1], position));
                if (endpointGap > CityPerimeterSidewalkGapConstants.HighwayAnchorMatchMeters ||
                    endpointGap >= best)
                {
                    continue;
                }

                best = endpointGap;
                highway = road;
            }

            return highway;
        }

        /// <summary>
        ///     Resolves both clipped ends to stations on one span edge, chosen from the crossing's midpoint.
        /// </summary>
        private static bool TryResolveStations(
            IReadOnlyList<Vector2> span,
            IReadOnlyList<float> cumulative,
            Vector2 lo,
            Vector2 hi,
            Vector2 reference,
            float maxDistance,
            out float stationA,
            out float stationB)
        {
            stationA = 0f;
            stationB = 0f;

            var edge = FindNearestSpanEdge(span, reference, out var distance);
            if (edge < 0 || distance > maxDistance)
                return false;

            var a = span[edge];
            var ab = span[edge + 1] - a;
            var lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-8f)
                return false;

            // Clamped to the edge, so a cut that runs off the end of an edge simply ends at the vertex.
            var ta = Mathf.Clamp01(Vector2.Dot(lo - a, ab) / lenSq);
            var tb = Mathf.Clamp01(Vector2.Dot(hi - a, ab) / lenSq);
            var len = Mathf.Sqrt(lenSq);
            stationA = cumulative[edge] + ta * len;
            stationB = cumulative[edge] + tb * len;
            return true;
        }

        private static int FindNearestSpanEdge(
            IReadOnlyList<Vector2> span,
            Vector2 point,
            out float distance)
        {
            distance = float.MaxValue;
            var best = -1;

            for (var i = 0; i < span.Count - 1; i++)
            {
                var a = span[i];
                var ab = span[i + 1] - a;
                var lenSq = ab.sqrMagnitude;
                if (lenSq < 1e-8f)
                    continue;

                var clamped = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lenSq);
                var d = Vector2.Distance(point, a + ab * clamped);
                if (d >= distance)
                    continue;

                distance = d;
                best = i;
            }

            return best;
        }

        private static Rect ResolveBounds(IReadOnlyList<BandEdge> band)
        {
            var min = band[0].InnerA;
            var max = band[0].InnerA;
            for (var i = 0; i < band.Count; i++)
            {
                var e = band[i];
                min = Vector2.Min(min, Vector2.Min(Vector2.Min(e.InnerA, e.InnerB), Vector2.Min(e.OuterA, e.OuterB)));
                max = Vector2.Max(max, Vector2.Max(Vector2.Max(e.InnerA, e.InnerB), Vector2.Max(e.OuterA, e.OuterB)));
            }

            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>
        ///     Clips a segment to the band, where the band is the union of its per-edge quads.
        /// </summary>
        /// <remarks>
        ///     Unions the quad hits rather than testing one closed outline, so a cross-section that spans a
        ///     corner - where two quads overlap - is handled without any special case.
        /// </remarks>
        private static bool TryClipSegmentToBand(
            Vector2 a,
            Vector2 b,
            IReadOnlyList<BandEdge> band,
            out Vector2 lo,
            out Vector2 hi)
        {
            lo = a;
            hi = b;
            var found = false;

            for (var i = 0; i < band.Count; i++)
            {
                var e = band[i];
                if (!TryClipSegmentToQuad(a, b, e.InnerA, e.OuterA, e.OuterB, e.InnerB, out var qlo, out var qhi))
                    continue;

                if (!found)
                {
                    lo = qlo;
                    hi = qhi;
                    found = true;
                    continue;
                }

                // Union: the quad hits are ordered along a-b, so compare by projection onto it.
                var ab = b - a;
                var lenSq = Mathf.Max(1e-8f, ab.sqrMagnitude);
                var tLo = Vector2.Dot(lo - a, ab) / lenSq;
                var tHi = Vector2.Dot(hi - a, ab) / lenSq;
                var tQlo = Vector2.Dot(qlo - a, ab) / lenSq;
                var tQhi = Vector2.Dot(qhi - a, ab) / lenSq;
                if (tQlo < tLo)
                    lo = qlo;
                if (tQhi > tHi)
                    hi = qhi;
            }

            return found;
        }

        /// <summary>
        ///     Clips a segment to one convex quad, returning the inside portion.
        /// </summary>
        private static bool TryClipSegmentToQuad(
            Vector2 a,
            Vector2 b,
            Vector2 p0,
            Vector2 p1,
            Vector2 p2,
            Vector2 p3,
            out Vector2 lo,
            out Vector2 hi)
        {
            lo = a;
            hi = b;

            var aInside = IsPointInQuad(a, p0, p1, p2, p3);
            var bInside = IsPointInQuad(b, p0, p1, p2, p3);
            if (aInside && bInside)
                return true;

            var tEnter = 0f;
            var tExit = 1f;
            var crossings = 0;

            AccumulateQuadCrossing(a, b, p0, p1, ref tEnter, ref tExit, ref crossings);
            AccumulateQuadCrossing(a, b, p1, p2, ref tEnter, ref tExit, ref crossings);
            AccumulateQuadCrossing(a, b, p2, p3, ref tEnter, ref tExit, ref crossings);
            AccumulateQuadCrossing(a, b, p3, p0, ref tEnter, ref tExit, ref crossings);

            if (aInside)
                tEnter = 0f;
            else if (bInside)
                tExit = 1f;
            else if (crossings < 2)
                return false;

            if (tExit - tEnter <= 1e-4f)
                return false;

            lo = Vector2.Lerp(a, b, tEnter);
            hi = Vector2.Lerp(a, b, tExit);
            return true;
        }

        private static void AccumulateQuadCrossing(
            Vector2 a,
            Vector2 b,
            Vector2 c,
            Vector2 d,
            ref float tEnter,
            ref float tExit,
            ref int crossings)
        {
            if (!TrySegmentIntersectionParam(a, b, c, d, out var t))
                return;

            if (t < tEnter || t > tExit)
                return;

            if (t < 0.5f)
                tEnter = Mathf.Max(tEnter, t);
            else
                tExit = Mathf.Min(tExit, t);
            crossings++;
        }

        private static bool IsPointInQuad(Vector2 point, Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3)
        {
            // Sign-agnostic, so the quad's winding does not have to be known: every edge must put the point
            // on the same side, whichever that is.
            var c0 = Cross(p0, p1, point);
            var c1 = Cross(p1, p2, point);
            var c2 = Cross(p2, p3, point);
            var c3 = Cross(p3, p0, point);
            var positive = c0 >= 0f && c1 >= 0f && c2 >= 0f && c3 >= 0f;
            var negative = c0 <= 0f && c1 <= 0f && c2 <= 0f && c3 <= 0f;
            return positive || negative;
        }

        private static float Cross(Vector2 a, Vector2 b, Vector2 point)
        {
            return (b.x - a.x) * (point.y - a.y) - (b.y - a.y) * (point.x - a.x);
        }

        /// <summary>
        ///     Segment/segment intersection as a parameter along <paramref name="a"/>-<paramref name="b"/>.
        /// </summary>
        private static bool TrySegmentIntersectionParam(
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
                return false;

            var delta = c - a;
            t = (delta.x * s.y - delta.y * s.x) / denom;
            var u = (delta.x * r.y - delta.y * r.x) / denom;

            return t >= -1e-5f && t <= 1f + 1e-5f && u >= -1e-5f && u <= 1f + 1e-5f;
        }

        private static Vector2 ResolveSpanCentroid(IReadOnlyList<Vector2> span)
        {
            var sum = Vector2.zero;
            for (var i = 0; i < span.Count; i++)
                sum += span[i];
            return sum / Mathf.Max(1, span.Count);
        }

        /// <summary>
        ///     Normal pointing away from the span's centroid, matching how the band is offset outward.
        /// </summary>
        private static Vector2 OutwardNormal(Vector2 a, Vector2 b, Vector2 centroid)
        {
            var edge = b - a;
            if (edge.sqrMagnitude < 1e-8f)
                return Vector2.zero;

            var normal = new Vector2(-edge.y, edge.x).normalized;
            var mid = (a + b) * 0.5f;
            return Vector2.Dot(normal, mid - centroid) >= 0f ? normal : -normal;
        }

        public static float DistancePointToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lenSq = ab.sqrMagnitude;
            if (lenSq < OriginDistanceSquaredTolerance)
                return Vector2.Distance(point, a);

            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lenSq);
            return Vector2.Distance(point, a + ab * t);
        }
    }
}
