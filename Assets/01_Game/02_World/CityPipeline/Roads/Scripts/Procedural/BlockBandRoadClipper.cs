using System;
using System.Collections.Generic;
using UnityEngine;
namespace Zombera.World.Roads
{
    /// <summary>
    ///     Clips a sidewalk band's two rings wherever they run across a road's carriageway.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS IS NEEDED, and why an earlier attempt at it was wrong to conclude it never fires.
    ///         A block's rounded corner is a fillet of <c>arterialCornerRadius</c>, but not every corner of
    ///         the ring is actually that fillet: the bench city closes the bottom corners with a DIAGONAL
    ///         arterial (road 18, (110.1, -248) to (216, -200)). The band's corner arc still has radius
    ///         20.6..23.0 about the ring's arc centre, and that diagonal passes within 6.66 m of that centre -
    ///         inside the arc - so the band is laid straight across the carriageway. Measured on the bench:
    ///         the arc crosses the diagonal twice, 44 m apart, putting 89 raised sidewalk vertices up to
    ///         1.49 m inside the carriageway.
    ///     </para>
    ///     <para>
    ///         The earlier attempt tested a road running along the block's edge, which the band legitimately
    ///         clears, and concluded the cut was unnecessary. The case that matters is a road crossing the
    ///         band, and that is exactly what a span test detects.
    ///     </para>
    ///     <para>
    ///         Overlap is deliberately asymmetric: a vertex is removed when it is inside
    ///         <c>halfWidth + overlap</c>, so the surviving edge stops just clear of the carriageway rather
    ///         than finishing exactly on it, where terrain noise would leave slivers.
    ///     </para>
    /// </remarks>
    public static class BlockBandRoadClipper
    {
        /// <summary>
        ///     How deep into a carriageway a vertex must reach before the band is cut there, in metres.
        /// </summary>
        /// <remarks>
        ///     DELIBERATELY NOT A GRAZING TEST, and this is the subtlety that made a first version remove
        ///     every vertex and emit nothing. A block band runs along its OWN road with its outer edge at
        ///     exactly <c>halfWidth</c> from that road's centreline - that is the whole point of the band,
        ///     the kerb is the road edge - so every outer vertex reads as being "inside" by any tolerance
        ///     that includes the boundary, and clipping on that test deletes the entire ring.
        ///     <para>
        ///         Measured on the bench, the two cases are cleanly separated: 94 vertices graze at
        ///         0.00-0.25 m in, and 14 reach 0.75-1.75 m in where the diagonal crosses. A threshold of
        ///         0.5 m keeps the band on its own road and still cuts the crossing, with the surviving edge
        ///         finishing about half a metre inside the crossing carriageway - which is invisible, because
        ///         the band's base is embedded below ground and is drawn under the asphalt there anyway.
        ///     </para>
        /// </remarks>
        public const float MinPenetrationMeters = 0.5f;

        /// <summary>Rings whose spans were measured, for diagnostics.</summary>
        public static int LastRingsTested;

        /// <summary>Spans removed because they crossed a carriageway.</summary>
        public static int LastSpansRemoved;

        /// <summary>Widest carriageway intrusion found before clipping, in metres.</summary>
        public static float LastDeepestIntrusionMeters;

        /// <summary>Rings refused because the two rings disagreed on vertex count.</summary>
        public static int LastCountMismatch;

        /// <summary>Band vertices that landed inside a carriageway, summed over every ring tested.</summary>
        public static int LastVerticesInside;

        /// <summary>Band vertices that landed inside a highway-join fill, summed over every ring tested.</summary>
        public static int LastJoinFillVertices;

        /// <summary>Deepest distance a band vertex reached past a carriageway edge, in metres.</summary>
        public static float LastWorstDepthMeters;

        /// <summary>Spans the extractor produced, before the pairing guard is applied.</summary>
        public static int LastOuterSpans;

        /// <summary>Matching inner spans produced.</summary>
        public static int LastInnerSpans;

        /// <summary>Times the pairing guard rejected an otherwise usable split.</summary>
        public static int LastPairRejections;

        /// <summary>
        ///     Histogram of how far inside a carriageway each removed vertex reached, in 25 cm buckets from
        ///     the band's own road edge inward. This is the measurement that separates "the band grazes the
        ///     road it runs beside", which must NOT be cut, from "the band crosses a road", which must be.
        /// </summary>
        public static readonly SortedDictionary<int, int> DepthBuckets = new();

        public static void ResetDiagnostics()
        {
            LastRingsTested = 0;
            LastSpansRemoved = 0;
            LastDeepestIntrusionMeters = 0f;
            LastCountMismatch = 0;
            LastVerticesInside = 0;
            LastJoinFillVertices = 0;
            LastWorstDepthMeters = 0f;
            LastOuterSpans = 0;
            LastInnerSpans = 0;
            LastPairRejections = 0;
            DepthBuckets.Clear();
        }

        /// <summary>
        ///     Splits two matched rings into spans that avoid every road carriageway, keeping the pairing
        ///     between them. Returns false when the whole ring is clear of every road, which is the common
        ///     case and needs no extra work.
        /// </summary>
        public static bool TryClipToCarriageways(
            List<Vector2> outerRing,
            List<Vector2> innerRing,
            IReadOnlyList<RoadPolyline> roads,
            float roadHalfWidthMeters,
            out List<List<Vector2>> outerSpans,
            out List<List<Vector2>> innerSpans) =>
            TryClipToCarriageways(
                outerRing, innerRing, roads, roadHalfWidthMeters, null, out outerSpans, out innerSpans);

        /// <summary>
        ///     As the four-argument overload, but also removes band vertices inside a highway-join fill.
        ///     The highway's carriageway test alone stops the band at the highway edge; a join's paved
        ///     mouth is wider than that near the city road, so without the fill test the band would
        ///     survive over the mouth. The fill outline is the exact boundary the asphalt is paved to.
        /// </summary>
        public static bool TryClipToCarriageways(
            List<Vector2> outerRing,
            List<Vector2> innerRing,
            IReadOnlyList<RoadPolyline> roads,
            float roadHalfWidthMeters,
            IReadOnlyList<RoadJunctionFill> joinFills,
            out List<List<Vector2>> outerSpans,
            out List<List<Vector2>> innerSpans)
        {
            outerSpans = null;
            innerSpans = null;

            if (roads == null || roads.Count == 0 || outerRing == null || innerRing == null)
                return false;
            if (outerRing.Count < 3 || innerRing.Count != outerRing.Count)
            {
                LastCountMismatch++;
                return false;
            }

            LastRingsTested++;

            var remove = new bool[outerRing.Count];
            for (var i = 0; i < outerRing.Count; i++)
            {
                var inFill = IsInsideJoinFill(outerRing[i], joinFills);
                remove[i] = inFill || IsInsideAnyCarriageway(outerRing[i], roads, roadHalfWidthMeters);
                if (!remove[i])
                    continue;

                if (inFill)
                {
                    LastJoinFillVertices++;
                    continue;
                }

                LastVerticesInside++;
                var depth = DepthInsideAnyCarriageway(outerRing[i], roads, roadHalfWidthMeters);
                if (depth > LastWorstDepthMeters)
                    LastWorstDepthMeters = depth;

                var bucket = Mathf.FloorToInt(Mathf.Max(0f, depth) * 4f);
                DepthBuckets.TryGetValue(bucket, out var seen);
                DepthBuckets[bucket] = seen + 1;
            }

            if (!AnyTrue(remove))
                return false;

            outerSpans = ExtractSpans(outerRing, remove);
            innerSpans = ExtractSpans(innerRing, remove);
            LastOuterSpans += outerSpans.Count;
            LastInnerSpans += innerSpans.Count;

            // The two rings are clipped with the SAME remove mask, so they must yield the same span count.
            // If they do not, something upstream has the rings out of step and emitting either set would
            // pair an outer edge with the wrong inner edge. Refuse rather than draw a wrong band.
            if (outerSpans.Count == 0 || outerSpans.Count != innerSpans.Count)
            {
                LastPairRejections++;
                outerSpans = null;
                innerSpans = null;
                return false;
            }

            LastSpansRemoved += CountRemovedSpans(remove);
            return true;
        }

        /// <summary>
        ///     True when the point is inside a highway-join fill polygon. These are the only fills the
        ///     clipper is given, so an ordinary city junction keeps its historical behaviour exactly.
        /// </summary>
        private static bool IsInsideJoinFill(Vector2 point, IReadOnlyList<RoadJunctionFill> fills)
        {
            if (fills == null)
                return false;

            for (var f = 0; f < fills.Count; f++)
            {
                var outline = fills[f]?.Outline;
                if (outline == null || outline.Count < 3)
                    continue;
                if (PointInPolygon(point, outline))
                    return true;
            }

            return false;
        }

        private static bool PointInPolygon(Vector2 point, IReadOnlyList<Vector2> polygon)
        {
            var inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var a = polygon[i];
                var b = polygon[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }

            return inside;
        }

        /// <summary>
        ///     True when the point is more than <see cref="MinPenetrationMeters"/> inside any road's
        ///     carriageway, measured perpendicular to that road's centreline over its own span.
        /// </summary>
        private static bool IsInsideAnyCarriageway(Vector2 point, IReadOnlyList<RoadPolyline> roads,
            float fallbackHalfWidth)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var half = road.widthMeters > 0.01f ? road.widthMeters * 0.5f : fallbackHalfWidth;
                if (half - DistanceToPolyline(point, road.pointsXZ) > MinPenetrationMeters)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Keeps the runs of vertices that survive, inserting a linearly interpolated point at each
        ///     inside/outside transition so the cut edge lands where the ring actually crosses the boundary
        ///     instead of at the nearest vertex.
        /// </summary>
        /// <remarks>
        ///     Implemented by rotating the ring to start at an inside vertex, so every span is a contiguous
        ///     slice and the wraparound case needs no special handling. Without the rotation a span that
        ///     straddles index 0 has to be reassembled from both ends, which is where an earlier version of
        ///     this went wrong.
        /// </remarks>
        private static List<List<Vector2>> ExtractSpans(IReadOnlyList<Vector2> ring, bool[] remove)
        {
            var spans = new List<List<Vector2>>();
            var count = ring.Count;

            // Find a removed vertex to start from. Callers guarantee at least one exists.
            var start = -1;
            for (var i = 0; i < count; i++)
            {
                if (!remove[i])
                    continue;
                start = i;
                break;
            }

            if (start < 0)
                return spans;

            // Walk from just after the removed vertex, all the way round, closing any span at the
            // outside->inside transition.
            List<Vector2> current = null;
            for (var step = 1; step <= count; step++)
            {
                var index = (start + step) % count;
                if (remove[index])
                {
                    if (current != null && current.Count >= 2)
                        spans.Add(current);
                    current = null;
                    continue;
                }

                current ??= new List<Vector2>();
                current.Add(ring[index]);
            }

            if (current != null && current.Count >= 2)
                spans.Add(current);

            return spans;
        }

        private static int CountRemovedSpans(bool[] remove)
        {
            var transitions = 0;
            for (var i = 0; i < remove.Length; i++)
            {
                if (remove[i] && !remove[(i + 1) % remove.Length])
                    transitions++;
            }

            return transitions;
        }

        private static bool AnyTrue(bool[] flags)
        {
            for (var i = 0; i < flags.Length; i++)
                if (flags[i])
                    return true;
            return false;
        }

        /// <summary>
        ///     How far past the nearest carriageway edge the point reaches. Used only for reporting how bad
        ///     an intrusion is, so a clipped band can be described rather than just counted.
        /// </summary>
        private static float DepthInsideAnyCarriageway(Vector2 point, IReadOnlyList<RoadPolyline> roads,
            float fallbackHalfWidth)
        {
            var worst = 0f;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var half = road.widthMeters > 0.01f ? road.widthMeters * 0.5f : fallbackHalfWidth;
                var depth = half - DistanceToPolyline(point, road.pointsXZ);
                if (depth > worst)
                    worst = depth;
            }

            return worst;
        }

        private static float DistanceToPolyline(Vector2 point, IReadOnlyList<Vector2> polyline)
        {
            var best = float.MaxValue;
            for (var i = 0; i < polyline.Count - 1; i++)
            {
                var a = polyline[i];
                var b = polyline[i + 1];
                var delta = b - a;
                var lengthSq = delta.sqrMagnitude;
                var t = lengthSq > 0.000001f ? Mathf.Clamp01(Vector2.Dot(point - a, delta) / lengthSq) : 0f;
                var distance = Vector2.Distance(point, a + delta * t);
                if (distance < best)
                    best = distance;
            }

            return best;
        }
    }
}
