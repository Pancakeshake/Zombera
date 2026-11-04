using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Uniform-grid index over road polyline segments for the street-lamp guard. Each segment is
    ///     deposited into every cell of its AABB expanded by that segment's own guard (half the road
    ///     width plus the kerb), so a query at one point only has to test the segments that can
    ///     possibly be within guard distance. The predicate itself is still the exact point-segment
    ///     distance the linear scan uses, so the accept/reject result is identical — the index only
    ///     removes evaluations it can prove cannot be within range. Pure data + maths, no Unity objects.
    /// </summary>
    internal sealed class RoadSegmentGridIndex
    {
        private const float MinCellMeters = 8f;
        private const float DefaultGuardMeters = 4f;

        private readonly struct Segment
        {
            internal readonly Vector2 A;
            internal readonly Vector2 B;
            internal readonly float GuardMeters;

            internal Segment(Vector2 a, Vector2 b, float guardMeters)
            {
                A = a;
                B = b;
                GuardMeters = guardMeters;
            }
        }

        private readonly float _cell;
        private readonly Dictionary<long, List<Segment>> _cells = new();

        /// <summary>Diagnostic count of point-segment tests performed; not part of the predicate.</summary>
        internal int EvaluationCount;

        private RoadSegmentGridIndex(float cell)
        {
            _cell = Mathf.Max(1f, cell);
        }

        /// <summary>
        ///     One pass over the roads. The grid is sized from the widest guard so every segment's
        ///     expanded AABB lands in whole cells; building it once per placement call is what the
        ///     per-slot query then reuses.
        /// </summary>
        internal static RoadSegmentGridIndex Build(IReadOnlyList<RoadPolyline> roads, float kerbWidth)
        {
            var maxGuard = DefaultGuardMeters;
            if (roads != null)
            {
                for (var r = 0; r < roads.Count; r++)
                {
                    var road = roads[r];
                    if (road?.pointsXZ == null)
                        continue;
                    maxGuard = Mathf.Max(maxGuard, ResolveGuard(road, kerbWidth));
                }
            }

            var index = new RoadSegmentGridIndex(Mathf.Max(MinCellMeters, maxGuard));
            if (roads == null)
                return index;

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                var points = road?.pointsXZ;
                if (points == null || points.Count < 2)
                    continue;

                var guard = ResolveGuard(road, kerbWidth);
                for (var i = 1; i < points.Count; i++)
                    index.Insert(new Segment(points[i - 1], points[i], guard));
            }

            return index;
        }

        /// <summary>True when any indexed segment is closer than its own guard.</summary>
        internal bool TooClose(Vector2 point)
        {
            if (!_cells.TryGetValue(Key(CellOf(point.x), CellOf(point.y)), out var bucket))
                return false;

            for (var i = 0; i < bucket.Count; i++)
            {
                EvaluationCount++;
                if (DistanceToSegment(point, bucket[i].A, bucket[i].B) < bucket[i].GuardMeters)
                    return true;
            }

            return false;
        }

        private void Insert(Segment segment)
        {
            var guard = segment.GuardMeters;
            var x0 = CellOf(Mathf.Min(segment.A.x, segment.B.x) - guard);
            var x1 = CellOf(Mathf.Max(segment.A.x, segment.B.x) + guard);
            var z0 = CellOf(Mathf.Min(segment.A.y, segment.B.y) - guard);
            var z1 = CellOf(Mathf.Max(segment.A.y, segment.B.y) + guard);
            for (var x = x0; x <= x1; x++)
            for (var z = z0; z <= z1; z++)
            {
                var key = Key(x, z);
                if (!_cells.TryGetValue(key, out var bucket))
                    _cells[key] = bucket = new List<Segment>(4);
                bucket.Add(segment);
            }
        }

        private static float ResolveGuard(RoadPolyline road, float kerbWidth)
        {
            if (road == null || road.widthMeters <= 0.5f)
                return DefaultGuardMeters;
            return road.widthMeters * 0.5f + Mathf.Max(0f, kerbWidth);
        }

        private int CellOf(float coordinate) => Mathf.FloorToInt(coordinate / _cell);

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = Vector2.Dot(point - a, ab) / Mathf.Max(0.0001f, Vector2.Dot(ab, ab));
            t = Mathf.Clamp01(t);
            return Vector2.Distance(point, a + t * ab);
        }
    }
}
