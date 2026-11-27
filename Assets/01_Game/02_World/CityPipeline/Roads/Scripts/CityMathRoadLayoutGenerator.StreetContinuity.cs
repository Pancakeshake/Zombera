using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Joins the organic layout's dangling street ends to the nearest street so a town reads as one
    // network: local cuts, cul-de-sacs, outlying frontage rows, river banks and the shore esplanade.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float JoinReachMeters = 70f;
        private const float JoinCellMeters = 24f;
        private const float JoinTouchMeters = 2.5f;

        private readonly struct JoinSegment
        {
            public JoinSegment(Vector2 a, Vector2 b, int road, bool detail, bool first, bool last)
            {
                A = a;
                B = b;
                Road = road;
                Detail = detail;
                First = first;
                Last = last;
            }

            public Vector2 A { get; }
            public Vector2 B { get; }
            public int Road { get; }
            public bool Detail { get; }
            public bool First { get; }
            public bool Last { get; }
        }

        private static void JoinOrganicStreetNetwork(OrganicStreetLayout streets, float width)
        {
            if (streets == null)
                return;

            CleanOrganicBacktracks(streets);
            var segments = CollectJoinSegments(streets);
            if (segments.Count == 0)
                return;
            var buckets = BucketJoinSegments(segments);
            var connectors = new List<(Vector2 Start, Vector2 End)>();

            for (var r = 0; r < streets.DetailStreets.Count; r++)
            {
                var road = streets.DetailStreets[r];
                if (road.isShoreAccess)
                    continue;
                var points = road.pointsXZ;
                if (points == null || points.Count < 2)
                    continue;
                points[0] = NearestJoinPoint(points[0], r, true, true, segments, buckets);
                points[^1] = NearestJoinPoint(points[^1], r, true, false, segments, buckets);
            }

            for (var s = 0; s < streets.Streets.Count; s++)
            {
                var street = streets.Streets[s];
                var start = NearestJoinPoint(street.Start, s, false, true, segments, buckets);
                var end = NearestJoinPoint(street.End, s, false, false, segments, buckets);
                if ((start - street.Start).sqrMagnitude > 0.25f)
                    connectors.Add((street.Start, start));
                if ((end - street.End).sqrMagnitude > 0.25f)
                    connectors.Add((street.End, end));
            }

            for (var i = 0; i < connectors.Count; i++)
            {
                var (start, end) = connectors[i];
                if ((end - start).sqrMagnitude < 0.25f)
                    continue;
                streets.Streets.Add((start, end));
            }
        }

        /// <summary>Drops the hairpin vertices the shore snap can leave on a short street.</summary>
        private static void CleanOrganicBacktracks(OrganicStreetLayout streets)
        {
            for (var r = 0; r < streets.DetailStreets.Count; r++)
            {
                if (streets.DetailStreets[r].isShoreAccess)
                    continue;
                var points = streets.DetailStreets[r].pointsXZ;
                if (points == null)
                    continue;
                for (var i = points.Count - 2; i > 0; i--)
                {
                    var incoming = points[i] - points[i - 1];
                    var outgoing = points[i + 1] - points[i];
                    if (incoming.sqrMagnitude >= 100f || outgoing.sqrMagnitude >= 100f ||
                        incoming.sqrMagnitude < 1e-4f || outgoing.sqrMagnitude < 1e-4f)
                        continue;
                    if (Vector2.Dot(incoming.normalized, outgoing.normalized) < -0.85f)
                        points.RemoveAt(i);
                }
            }
        }

        private static List<JoinSegment> CollectJoinSegments(OrganicStreetLayout streets)
        {
            var segments = new List<JoinSegment>(streets.Streets.Count + streets.DetailStreets.Count * 2);
            for (var s = 0; s < streets.Streets.Count; s++)
                segments.Add(new JoinSegment(streets.Streets[s].Start, streets.Streets[s].End, s, false, true, true));
            for (var r = 0; r < streets.DetailStreets.Count; r++)
            {
                var points = streets.DetailStreets[r].pointsXZ;
                if (points == null)
                    continue;
                for (var i = 1; i < points.Count; i++)
                    segments.Add(new JoinSegment(points[i - 1], points[i], r, true,
                        i == 1, i == points.Count - 1));
            }
            return segments;
        }

        private static Dictionary<long, List<int>> BucketJoinSegments(List<JoinSegment> segments)
        {
            var buckets = new Dictionary<long, List<int>>(segments.Count * 2);
            for (var i = 0; i < segments.Count; i++)
            {
                var a = segments[i].A;
                var b = segments[i].B;
                var x0 = Mathf.FloorToInt(Mathf.Min(a.x, b.x) / JoinCellMeters);
                var x1 = Mathf.FloorToInt(Mathf.Max(a.x, b.x) / JoinCellMeters);
                var z0 = Mathf.FloorToInt(Mathf.Min(a.y, b.y) / JoinCellMeters);
                var z1 = Mathf.FloorToInt(Mathf.Max(a.y, b.y) / JoinCellMeters);
                for (var x = x0; x <= x1; x++)
                for (var z = z0; z <= z1; z++)
                {
                    var key = ((long)x << 32) ^ (uint)z;
                    if (!buckets.TryGetValue(key, out var list))
                        buckets[key] = list = new List<int>(4);
                    list.Add(i);
                }
            }
            return buckets;
        }

        private static Vector2 NearestJoinPoint(Vector2 point, int road, bool detail, bool first,
            List<JoinSegment> segments, Dictionary<long, List<int>> buckets, bool skipWholeRoad = false)
        {
            var best = JoinReachMeters * JoinReachMeters;
            var target = point;
            var found = false;
            var reach = Mathf.CeilToInt(JoinReachMeters / JoinCellMeters);
            var gx = Mathf.FloorToInt(point.x / JoinCellMeters);
            var gz = Mathf.FloorToInt(point.y / JoinCellMeters);
            for (var x = gx - reach; x <= gx + reach; x++)
            for (var z = gz - reach; z <= gz + reach; z++)
            {
                if (!buckets.TryGetValue(((long)x << 32) ^ (uint)z, out var list))
                    continue;
                for (var i = 0; i < list.Count; i++)
                {
                    var segment = segments[list[i]];
                    // The endpoint lies on its own segment; skipping it is what lets the endpoint
                    // reach a different street instead of projecting onto itself.
                    if (detail)
                    {
                        if (segment.Detail && segment.Road == road &&
                            (skipWholeRoad || segment.First || segment.Last))
                            continue;
                    }
                    else if (!segment.Detail && segment.Road == road)
                    {
                        continue;
                    }
                    var candidate = ClosestPointOnSegment(point, segment.A, segment.B);
                    var distance = (candidate - point).sqrMagnitude;
                    if (distance >= best)
                        continue;
                    best = distance;
                    target = candidate;
                    found = true;
                }
            }

            return found && best > JoinTouchMeters * JoinTouchMeters ? target : point;
        }

    }
}
