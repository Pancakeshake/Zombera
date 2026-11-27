using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CityLotFlow
    {
        private struct Junction
        {
            public float T;
            public Vector2 Point;
        }

        /// <summary>
        ///     Every street crossing gets a node on both streets: two streets never pass through each
        ///     other, and a street that ends on another becomes a real T junction. Roads before
        ///     <paramref name="from" /> are only touched where a newer road meets them.
        /// </summary>
        public static void SplitStreetCrossings(List<RoadPolyline> roads, int from = 0)
        {
            if (roads == null || roads.Count == 0)
                return;
            if (from == 0)
                DropDuplicateLinks(roads);
            for (var i = 0; i < roads.Count; i++)
            for (var j = i + 1; j < roads.Count; j++)
            {
                if (i < from && j < from)
                    continue;
                SplitPair(roads[i], roads[j]);
            }

            // A contour that loops back over itself has a crossing on one road; it needs the node
            // just as much, or the review reads it as two streets passing through each other.
            for (var i = from; i < roads.Count; i++)
                SplitSelf(roads[i]);

            PruneFloodVertices(roads, from);
        }

        /// <summary>
        ///     A last-resort link whose whole line already lies on a longer street is a duplicate,
        ///     not a connector: it crosses its twin at every sample. The longer street serves both.
        /// </summary>
        private static void DropDuplicateLinks(List<RoadPolyline> roads)
        {
            for (var i = roads.Count - 1; i >= 0; i--)
            {
                var link = roads[i];
                if (link.id < 580000 || link.id >= 590000 || link.pointsXZ.Count < 2)
                    continue;
                for (var j = 0; j < roads.Count; j++)
                {
                    if (j == i || RoadLength(roads[j]) <= RoadLength(link))
                        continue;
                    if (!CoveredBy(link, roads[j], 1f))
                        continue;
                    roads.RemoveAt(i);
                    break;
                }
            }
        }

        private static float RoadLength(RoadPolyline road)
        {
            var points = road.pointsXZ;
            var length = 0f;
            for (var i = 1; i < points.Count; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }

        private static bool CoveredBy(RoadPolyline link, RoadPolyline host, float tolerance)
        {
            var points = link.pointsXZ;
            var hostPoints = host.pointsXZ;
            for (var i = 1; i < points.Count; i++)
                for (var sample = 0; sample <= 2; sample++)
                {
                    var point = sample == 0 ? points[i - 1] : sample == 1 ? points[i] : (points[i - 1] + points[i]) * 0.5f;
                    if (DistanceToPolyline(point, hostPoints) > tolerance)
                        return false;
                }

            return true;
        }

        private static float DistanceToPolyline(Vector2 point, List<Vector2> points)
        {
            var best = float.MaxValue;
            for (var i = 1; i < points.Count; i++)
            {
                var delta = points[i] - points[i - 1];
                var length = delta.sqrMagnitude;
                var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - points[i - 1], delta) / length);
                best = Mathf.Min(best, Vector2.Distance(point, points[i - 1] + delta * t));
            }

            return best;
        }

        /// <summary>
        ///     A near-parallel pair is noded at every half metre sample, which does not change the
        ///     street but makes the shore-alignment measure count each sample as a segment. Keep
        ///     only bends, ends and the vertices at a real crossing or closest approach.
        /// </summary>
        private static void PruneFloodVertices(List<RoadPolyline> roads, int from)
        {
            var hits = new List<Vector2>();
            for (var i = 0; i < roads.Count; i++)
            for (var j = i + 1; j < roads.Count; j++)
                CollectMeetings(roads[i], roads[j], hits);
            for (var i = from; i < roads.Count; i++)
                CollectSelfMeetings(roads[i], hits);
            if (hits.Count == 0)
                return;
            var index = new Dictionary<long, List<Vector2>>();
            for (var h = 0; h < hits.Count; h++)
            {
                var key = HitKey(hits[h]);
                if (!index.TryGetValue(key, out var bucket))
                    index[key] = bucket = new List<Vector2>();
                bucket.Add(hits[h]);
            }

            for (var i = 0; i < roads.Count; i++)
                KeepVerticesNearHits(roads[i], index);
        }

        private static void CollectMeetings(RoadPolyline first, RoadPolyline second, List<Vector2> hits)
        {
            var a = first.pointsXZ;
            var b = second.pointsXZ;
            if (a.Count < 2 || b.Count < 2 || !BoundsTouch(first.BoundsXZ, second.BoundsXZ))
                return;
            var closest = float.MaxValue;
            var bestFirst = Vector2.zero;
            var bestSecond = Vector2.zero;
            for (var i = 1; i < a.Count; i++)
            for (var j = 1; j < b.Count; j++)
            {
                if (CrossesInclusive(a[i - 1], a[i], b[j - 1], b[j], out var hit))
                {
                    hits.Add(hit);
                    continue;
                }

                if (!NearContact(a[i - 1], a[i], b[j - 1], b[j], out var onFirst, out var onSecond,
                        out _, out _))
                    continue;
                var gap = Vector2.Distance(onFirst, onSecond);
                if (gap >= closest)
                    continue;
                closest = gap;
                bestFirst = onFirst;
                bestSecond = onSecond;
            }

            // One node where the pair comes closest keeps a shallow meeting noded without the
            // half-metre flood the old near-parallel pass wrote along the whole overlap.
            if (closest <= 0.6f)
            {
                hits.Add(bestFirst);
                hits.Add(bestSecond);
            }
        }

        private static void CollectSelfMeetings(RoadPolyline road, List<Vector2> hits)
        {
            var points = road.pointsXZ;
            var closest = float.MaxValue;
            var bestFirst = Vector2.zero;
            var bestSecond = Vector2.zero;
            for (var i = 1; i < points.Count; i++)
            for (var j = i + 2; j < points.Count; j++)
            {
                if (CrossesInclusive(points[i - 1], points[i], points[j - 1], points[j], out var hit))
                {
                    hits.Add(hit);
                    continue;
                }

                if (!NearContact(points[i - 1], points[i], points[j - 1], points[j], out var onFirst,
                        out var onSecond, out _, out _))
                    continue;
                var gap = Vector2.Distance(onFirst, onSecond);
                if (gap >= closest)
                    continue;
                closest = gap;
                bestFirst = onFirst;
                bestSecond = onSecond;
            }

            if (closest <= 0.6f)
            {
                hits.Add(bestFirst);
                hits.Add(bestSecond);
            }
        }

        private static bool CrossesInclusive(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 hit)
        {
            hit = a;
            double rx = (double)b.x - a.x, ry = (double)b.y - a.y;
            double sx = (double)d.x - c.x, sy = (double)d.y - c.y;
            var den = rx * sy - ry * sx;
            if (System.Math.Abs(den) < 1e-9)
                return false;
            double caX = (double)c.x - a.x, caY = (double)c.y - a.y;
            var t = (caX * sy - caY * sx) / den;
            var u = (caX * ry - caY * rx) / den;
            if (t < -1e-6 || t > 1 + 1e-6 || u < -1e-6 || u > 1 + 1e-6)
                return false;
            hit = new Vector2((float)(a.x + rx * t), (float)(a.y + ry * t));
            return true;
        }

        private static bool BoundsTouch(Rect a, Rect b)
        {
            const float pad = 1f;
            return a.xMin - pad <= b.xMax && b.xMin - pad <= a.xMax &&
                   a.yMin - pad <= b.yMax && b.yMin - pad <= a.yMax;
        }

        private static long HitKey(Vector2 point) =>
            ((long)Mathf.FloorToInt(point.x / 3f) << 32) ^ (uint)Mathf.FloorToInt(point.y / 3f);

        private static void KeepVerticesNearHits(RoadPolyline road, Dictionary<long, List<Vector2>> index)
        {
            var points = road.pointsXZ;
            if (points.Count <= 2)
                return;
            var profile = road.profileY;
            var hasProfile = profile != null && profile.Count == points.Count;
            var kept = new List<Vector2>(points.Count);
            var keptProfile = hasProfile ? new List<float>(points.Count) : null;
            for (var i = 0; i < points.Count; i++)
            {
                var keep = i == 0 || i == points.Count - 1 ||
                           i > 0 && i + 1 < points.Count &&
                           PerpendicularFromChord(points[i - 1], points[i], points[i + 1]) > 0.02f;
                // A straight run may still carry a grade break; dropping it would change the bed.
                if (!keep && hasProfile && i > 0 && i + 1 < points.Count)
                {
                    var span = Vector2.Distance(points[i - 1], points[i + 1]);
                    var at = span > 1e-6f ? Vector2.Distance(points[i - 1], points[i]) / span : 0.5f;
                    keep = Mathf.Abs(profile[i] - Mathf.Lerp(profile[i - 1], profile[i + 1], at)) > 0.02f;
                }
                if (!keep)
                {
                    var cx = Mathf.FloorToInt(points[i].x / 3f);
                    var cz = Mathf.FloorToInt(points[i].y / 3f);
                    for (var dz = -1; dz <= 1 && !keep; dz++)
                    for (var dx = -1; dx <= 1 && !keep; dx++)
                    {
                        var key = ((long)(cx + dx) << 32) ^ (uint)(cz + dz);
                        if (!index.TryGetValue(key, out var bucket))
                            continue;
                        for (var h = 0; h < bucket.Count; h++)
                            if (Vector2.Distance(points[i], bucket[h]) <= 1.5f)
                            {
                                keep = true;
                                break;
                            }
                    }
                }

                if (!keep)
                    continue;
                kept.Add(points[i]);
                if (hasProfile)
                    keptProfile.Add(profile[i]);
            }

            road.pointsXZ = kept;
            if (hasProfile)
                road.profileY = keptProfile;
        }

        private static float PerpendicularFromChord(Vector2 a, Vector2 b, Vector2 c)
        {
            var dx = c.x - a.x;
            var dz = c.y - a.y;
            var length = Mathf.Sqrt(dx * dx + dz * dz);
            if (length < 1e-6f)
                return Vector2.Distance(a, c);
            return Mathf.Abs(dx * (b.y - a.y) - dz * (b.x - a.x)) / length;
        }

        private static void SplitSelf(RoadPolyline road)
        {
            var points = road.pointsXZ;
            if (points.Count < 4)
                return;
            var hits = new List<Junction>();
            for (var i = 1; i < points.Count; i++)
            for (var j = i + 2; j < points.Count; j++)
            {
                if (Crosses(points[i - 1], points[i], points[j - 1], points[j], out var t, out _))
                {
                    hits.Add(new Junction { T = i - 1 + t, Point = points[i - 1] + (points[i] - points[i - 1]) * t });
                    continue;
                }

                if (!NearContact(points[i - 1], points[i], points[j - 1], points[j], out var nearA,
                        out var nearB, out var alongA, out _))
                    continue;
                hits.Add(new Junction
                {
                    T = i - 1 + alongA, Point = (nearA + nearB) * 0.5f
                });
            }

            InsertJunctions(road, hits);
        }

        private static void SplitPair(RoadPolyline first, RoadPolyline second)
        {
            var a = first.pointsXZ;
            var b = second.pointsXZ;
            if (a.Count < 2 || b.Count < 2)
                return;
            var onFirst = new List<Junction>();
            var onSecond = new List<Junction>();
            for (var i = 1; i < a.Count; i++)
            for (var j = 1; j < b.Count; j++)
            {
                if (Crosses(a[i - 1], a[i], b[j - 1], b[j], out var t, out var u))
                {
                    var point = a[i - 1] + (a[i] - a[i - 1]) * t;
                    onFirst.Add(new Junction { T = i - 1 + t, Point = point });
                    onSecond.Add(new Junction { T = j - 1 + u, Point = point });
                    continue;
                }

                // Two streets laid along the same line meet at a den below float precision; the
                // closest approach is their junction, and both get the node there.
                if (!NearContact(a[i - 1], a[i], b[j - 1], b[j], out var nearA, out var nearB,
                        out var alongA, out var alongB))
                    continue;
                onFirst.Add(new Junction { T = i - 1 + alongA, Point = nearA });
                onSecond.Add(new Junction { T = j - 1 + alongB, Point = nearB });
            }

            AddEndpointJunction(a, b, onSecond);
            AddEndpointJunction(b, a, onFirst);
            InsertJunctions(first, onFirst);
            InsertJunctions(second, onSecond);
            NodeSideChanges(first, second);
        }

        /// <summary>
        ///     Two streets laid along the same line meet at a den the closed form cannot resolve. Walk
        ///     one road and watch which side of the other it is on; a change of side is a crossing,
        ///     and both roads get a node at the samples either side of it.
        /// </summary>
        private static void NodeSideChanges(RoadPolyline first, RoadPolyline second)
        {
            var a = first.pointsXZ;
            var b = second.pointsXZ;
            if (!AnyVertexNear(a, b, 5f))
                return;
            var onFirst = new List<Junction>();
            var onSecond = new List<Junction>();
            for (var i = 1; i < a.Count && onFirst.Count < 2000; i++)
            {
                var run = Vector2.Distance(a[i - 1], a[i]);
                var steps = Mathf.Max(1, Mathf.CeilToInt(run / 0.5f));
                for (var s = 1; s <= steps; s++)
                {
                    var point = Vector2.Lerp(a[i - 1], a[i], s / (float)steps);
                    var best = float.MaxValue;
                    var bestJ = -1;
                    var bestT = 0f;
                    var bestQ = point;
                    for (var j = 1; j < b.Count; j++)
                    {
                        var delta = b[j] - b[j - 1];
                        var length = delta.sqrMagnitude;
                        var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - b[j - 1], delta) / length);
                        var q = b[j - 1] + delta * t;
                        var distance = Vector2.Distance(point, q);
                        if (distance >= best)
                            continue;
                        best = distance;
                        bestJ = j;
                        bestT = t;
                        bestQ = q;
                    }

                    if (bestJ < 0 || best > 1f)
                        continue;
                    // A near-parallel duplicate has no stable intersection; a node at every sample
                    // within half a metre puts one either side of the meeting on both roads.
                    if (best <= 0.5f)
                    {
                        onFirst.Add(new Junction { T = i - 1 + s / (float)steps, Point = point });
                        onSecond.Add(new Junction { T = bestJ - 1 + bestT, Point = bestQ });
                    }
                }
            }

            InsertJunctions(first, onFirst);
            InsertJunctions(second, onSecond);
        }

        private static bool AnyVertexNear(List<Vector2> a, List<Vector2> b, float reach)
        {
            for (var i = 0; i < a.Count; i++)
            for (var j = 1; j < b.Count; j++)
                if (SegmentReach(a[i], b[j - 1], b[j]) <= reach)
                    return true;
            return false;
        }

        private static float SegmentReach(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return Vector2.Distance(point, a + delta * t);
        }

        /// <summary>A street that stops on another street needs the node on the street it stops on.</summary>
        private static void AddEndpointJunction(List<Vector2> ender, List<Vector2> host, List<Junction> into)
        {
            if (ender.Count < 2)
                return;
            for (var end = 0; end < ender.Count; end = end == 0 ? ender.Count - 1 : ender.Count)
            {
                var point = ender[end];
                for (var i = 1; i < host.Count; i++)
                {
                    var delta = host[i] - host[i - 1];
                    var length = delta.sqrMagnitude;
                    if (length <= 1e-6f)
                        continue;
                    var t = Vector2.Dot(point - host[i - 1], delta) / length;
                    if (t <= 1e-3f || t >= 1f - 1e-3f ||
                        Vector2.Distance(point, host[i - 1] + delta * t) > 0.05f)
                        continue;
                    into.Add(new Junction { T = i - 1 + t, Point = point });
                    break;
                }
            }
        }

        private static bool NearContact(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 onFirst,
            out Vector2 onSecond, out float alongFirst, out float alongSecond)
        {
            onFirst = a;
            onSecond = c;
            alongFirst = 0f;
            alongSecond = 0f;
            double ux = (double)b.x - a.x, uy = (double)b.y - a.y;
            double vx = (double)d.x - c.x, vy = (double)d.y - c.y;
            double wx = (double)a.x - c.x, wy = (double)a.y - c.y;
            var aa = ux * ux + uy * uy;
            var bb = ux * vx + uy * vy;
            var cc = vx * vx + vy * vy;
            var dd = ux * wx + uy * wy;
            var ee = vx * wx + vy * wy;
            var den = aa * cc - bb * bb;
            double s;
            double t;
            if (den < 1e-12)
            {
                s = 0;
                t = cc > 1e-12 ? ee / cc : 0;
            }
            else
            {
                s = (bb * ee - cc * dd) / den;
                t = (aa * ee - bb * dd) / den;
            }

            s = System.Math.Max(0, System.Math.Min(1, s));
            t = System.Math.Max(0, System.Math.Min(1, t));
            if (s <= 1e-3 || s >= 1 - 1e-3 || t <= 1e-3 || t >= 1 - 1e-3)
                return false;
            onFirst = new Vector2((float)(a.x + ux * s), (float)(a.y + uy * s));
            onSecond = new Vector2((float)(c.x + vx * t), (float)(c.y + vy * t));
            if (Vector2.Distance(onFirst, onSecond) > 0.6f)
                return false;
            alongFirst = (float)s;
            alongSecond = (float)t;
            return true;
        }

        private static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out float t, out float u)
        {
            t = 0f;
            u = 0f;
            // Double, not float: two long streets meeting at a shallow angle lose the intersection
            // to float cancellation on world-scale coordinates, and the cross survives.
            double rx = (double)b.x - a.x;
            double ry = (double)b.y - a.y;
            double sx = (double)d.x - c.x;
            double sy = (double)d.y - c.y;
            var den = rx * sy - ry * sx;
            if (System.Math.Abs(den) < 1e-9)
                return false;
            double caX = (double)c.x - a.x;
            double caY = (double)c.y - a.y;
            var alongFirst = (caX * sy - caY * sx) / den;
            var alongSecond = (caX * ry - caY * rx) / den;
            if (alongFirst <= 1e-4 || alongFirst >= 1 - 1e-4 ||
                alongSecond <= 1e-4 || alongSecond >= 1 - 1e-4)
                return false;
            t = (float)alongFirst;
            u = (float)alongSecond;
            return true;
        }

        private static void InsertJunctions(RoadPolyline road, List<Junction> hits)
        {
            if (hits.Count == 0)
                return;
            hits.Sort((left, right) => left.T.CompareTo(right.T));
            var points = road.pointsXZ;
            var profile = road.profileY;
            var hasProfile = profile != null && profile.Count == points.Count;
            var nextPoints = new List<Vector2>(points.Count + hits.Count);
            var nextProfile = hasProfile ? new List<float>(points.Count + hits.Count) : null;
            var at = 0;
            for (var i = 0; i < points.Count; i++)
            {
                nextPoints.Add(points[i]);
                if (hasProfile)
                    nextProfile.Add(profile[i]);
                if (i + 1 >= points.Count)
                    break;
                for (; at < hits.Count && hits[at].T < i + 1f; at++)
                {
                    var hit = hits[at];
                    if (hit.T <= i + 1e-4f || Vector2.Distance(hit.Point, nextPoints[^1]) < 0.05f)
                        continue;
                    nextPoints.Add(hit.Point);
                    if (hasProfile)
                        nextProfile.Add(Mathf.Lerp(profile[i], profile[i + 1], hit.T - i));
                }
            }

            road.pointsXZ = nextPoints;
            if (hasProfile)
                road.profileY = nextProfile;
        }
    }
}
