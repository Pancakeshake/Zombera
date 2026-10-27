using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    // Duplicate-polyline removal: canonical (direction-independent) ordering, then geometric dedupe.
    public static partial class TrafficLaneGraphBuilder
    {
        private sealed class CanonicalRoadPlan
        {
            public RoadPlan Plan;
            public List<Vector2> Points;
        }

        /// <summary>
        ///     Sorts the vehicle roads by a direction-independent canonical signature, then drops every road
        ///     that duplicates an earlier kept one. Because the sort decides what "earlier" means, the kept
        ///     road (and therefore lane/node output) does not depend on the caller's input order.
        /// </summary>
        private static int RemoveDuplicateRoads(List<RoadPlan> roads, TrafficLaneGraphSettings settings)
        {
            var ordered = SortCanonically(roads);
            var kept = new List<RoadPlan>(ordered.Count);
            var candidates = new EndpointCandidates(Mathf.Max(0.01f, settings.WeldRadiusMeters));
            var dropped = 0;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (candidates.HasDuplicateOf(ordered[i], kept, settings))
                {
                    dropped++;
                    continue;
                }

                kept.Add(ordered[i]);
                candidates.Add(kept.Count - 1, ordered[i].Road.pointsXZ);
            }

            roads.Clear();
            roads.AddRange(kept);
            return dropped;
        }

        private static List<RoadPlan> SortCanonically(List<RoadPlan> roads)
        {
            var keys = new List<CanonicalRoadPlan>(roads.Count);
            for (var i = 0; i < roads.Count; i++) keys.Add(BuildKey(roads[i]));
            keys.Sort(CompareCanonicalPlans);

            var ordered = new List<RoadPlan>(keys.Count);
            for (var i = 0; i < keys.Count; i++) ordered.Add(keys[i].Plan);
            return ordered;
        }

        private static CanonicalRoadPlan BuildKey(RoadPlan plan)
        {
            var points = plan.Road.pointsXZ;
            return new CanonicalRoadPlan
            {
                Plan = plan,
                Points = IsForwardCanonical(points) ? new List<Vector2>(points) : ReverseCopy(points)
            };
        }

        private static bool IsForwardCanonical(IReadOnlyList<Vector2> points)
        {
            var last = points.Count - 1;
            for (var i = 0; i < points.Count; i++)
            {
                var compare = ComparePoint(points[i], points[last - i]);
                if (compare != 0) return compare < 0;
            }

            return true;
        }

        private static List<Vector2> ReverseCopy(IReadOnlyList<Vector2> points)
        {
            var reversed = new List<Vector2>(points.Count);
            for (var i = points.Count - 1; i >= 0; i--) reversed.Add(points[i]);
            return reversed;
        }

        private static int CompareCanonicalPlans(CanonicalRoadPlan first, CanonicalRoadPlan second)
        {
            var shared = Mathf.Min(first.Points.Count, second.Points.Count);
            for (var i = 0; i < shared; i++)
            {
                var compare = ComparePoint(first.Points[i], second.Points[i]);
                if (compare != 0) return compare;
            }

            var countCompare = first.Points.Count.CompareTo(second.Points.Count);
            if (countCompare != 0) return countCompare;

            var idCompare = first.Plan.Road.id.CompareTo(second.Plan.Road.id);
            return idCompare != 0
                ? idCompare
                : first.Plan.SourceIndex.CompareTo(second.Plan.SourceIndex);
        }

        private static int ComparePoint(Vector2 a, Vector2 b)
        {
            var compare = a.x.CompareTo(b.x);
            return compare != 0 ? compare : a.y.CompareTo(b.y);
        }

        /// <summary>
        ///     Hash of kept-road endpoints so a candidate is only compared against roads that could pass
        ///     the duplicate endpoint test (both endpoints within the weld radius, in either order).
        ///     Roads kept elsewhere are never touched, which turns the pair scan from O(roads^2) into a
        ///     near-linear spatial lookup; the geometric answer is still decided by <see cref="IsDuplicate" />.
        /// </summary>
        private sealed class EndpointCandidates
        {
            private readonly float _cellSize;
            private readonly Dictionary<long, List<int>> _cells = new();
            private readonly HashSet<int> _startHits = new();
            private readonly HashSet<int> _endHits = new();
            private readonly List<int> _hits = new();

            public EndpointCandidates(float weldRadiusMeters)
            {
                // One cell per weld radius keeps any endpoint within the radius inside the 3x3 block.
                _cellSize = Mathf.Max(0.01f, weldRadiusMeters);
            }

            public void Add(int keptIndex, IReadOnlyList<Vector2> points)
            {
                AddEndpoint(keptIndex, points[0]);
                AddEndpoint(keptIndex, points[^1]);
            }

            public bool HasDuplicateOf(
                RoadPlan candidate,
                List<RoadPlan> kept,
                TrafficLaneGraphSettings settings)
            {
                var points = candidate.Road.pointsXZ;
                CollectNear(points[0], _startHits);
                if (_startHits.Count == 0) return false;
                CollectNear(points[^1], _endHits);
                if (_endHits.Count == 0) return false;

                _hits.Clear();
                foreach (var keptIndex in _startHits)
                {
                    if (_endHits.Contains(keptIndex)) _hits.Add(keptIndex);
                }

                if (_hits.Count == 0) return false;
                // Kept order decides which road survives, so evaluate candidates in that same order.
                _hits.Sort();
                for (var i = 0; i < _hits.Count; i++)
                {
                    if (IsDuplicate(candidate.Road, kept[_hits[i]].Road, settings)) return true;
                }

                return false;
            }

            private void AddEndpoint(int keptIndex, Vector2 position)
            {
                var key = CellKey(position);
                if (!_cells.TryGetValue(key, out var bucket))
                {
                    bucket = new List<int>(4);
                    _cells[key] = bucket;
                }

                bucket.Add(keptIndex);
            }

            private void CollectNear(Vector2 position, HashSet<int> hits)
            {
                hits.Clear();
                var cellX = Mathf.FloorToInt(position.x / _cellSize);
                var cellZ = Mathf.FloorToInt(position.y / _cellSize);
                for (var dz = -1; dz <= 1; dz++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        if (!_cells.TryGetValue(CellKey(cellX + dx, cellZ + dz), out var bucket)) continue;
                        for (var i = 0; i < bucket.Count; i++) hits.Add(bucket[i]);
                    }
                }
            }

            private long CellKey(Vector2 position)
            {
                return CellKey(
                    Mathf.FloorToInt(position.x / _cellSize),
                    Mathf.FloorToInt(position.y / _cellSize));
            }

            private static long CellKey(int x, int z)
            {
                return ((long)x << 32) | (uint)z;
            }
        }

        private static bool IsDuplicate(
            RoadPolyline candidate,
            RoadPolyline existing,
            TrafficLaneGraphSettings settings)
        {
            var a = candidate.pointsXZ;
            var b = existing.pointsXZ;
            var weldRadius = Mathf.Max(0.01f, settings.WeldRadiusMeters);
            var sameDirection = Near(a[0], b[0], weldRadius) && Near(a[^1], b[^1], weldRadius);
            var reversedDirection = Near(a[0], b[^1], weldRadius) && Near(a[^1], b[0], weldRadius);
            if (!sameDirection && !reversedDirection) return false;

            var tolerance = Mathf.Max(0.01f, settings.DuplicateToleranceMeters);
            var toleranceSq = tolerance * tolerance;
            return AllPointsNearPolyline(a, b, toleranceSq)
                   && AllPointsNearPolyline(b, a, toleranceSq);
        }

        private static bool Near(Vector2 a, Vector2 b, float radius)
        {
            return (a - b).sqrMagnitude <= radius * radius;
        }

        private static bool AllPointsNearPolyline(
            IReadOnlyList<Vector2> points,
            IReadOnlyList<Vector2> polyline,
            float toleranceSq)
        {
            for (var i = 0; i < points.Count; i++)
            {
                if (DistanceToPolylineSq(points[i], polyline) > toleranceSq) return false;
            }

            return true;
        }

        private static float DistanceToPolylineSq(Vector2 point, IReadOnlyList<Vector2> polyline)
        {
            var best = float.MaxValue;
            for (var i = 1; i < polyline.Count; i++)
            {
                var distance = DistanceToSegmentSq(point, polyline[i - 1], polyline[i]);
                if (distance < best) best = distance;
            }

            return best;
        }

        private static float DistanceToSegmentSq(Vector2 point, Vector2 a, Vector2 b)
        {
            var segment = b - a;
            var lengthSq = segment.sqrMagnitude;
            if (lengthSq < 1e-8f) return (point - a).sqrMagnitude;

            var t = Mathf.Clamp01(Vector2.Dot(point - a, segment) / lengthSq);
            var closest = a + segment * t;
            return (point - closest).sqrMagnitude;
        }
    }
}
