// P9 R75: river-end bridges and dry ends that would tangle with streets are not added; dry ends left without their bridge are dropped.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        private const float TangleNodeMeters = 3f;
        private const float TangleTouchMeters = 1.5f;
        private const float ParallelMeters = 8f;
        private const float ParallelDegrees = 20f;
        private const float ParallelShare = 0.5f;
        private const float ShallowDegrees = 25f;
        private const float ShallowSnapMeters = 20f;
        private const float SampleMeters = 3f;

        // shortcut: regional roads near the site, set per call by BridgeFacingRiverEnds instead of threaded through three methods.
        [System.ThreadStatic] private static IReadOnlyList<RoadPolyline> _regionalRoads;

        private static bool PieceTangles(List<RoadPolyline> roads, Vector2 a, Vector2 b,
            RoadPolyline skipA, RoadPolyline skipB, HydrologyPlan water)
        {
            var samples = ParallelSamples(a, b);
            return TanglesWith(roads, samples, a, b, skipA, skipB, water) ||
                   _regionalRoads != null && TanglesWith(_regionalRoads, samples, a, b, skipA, skipB, water);
        }

        private static bool TanglesWith(IReadOnlyList<RoadPolyline> roads, List<Vector2> samples, Vector2 a, Vector2 b,
            RoadPolyline skipA, RoadPolyline skipB, HydrologyPlan water)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (!IsOtherRoad(road, skipA, skipB)) continue;
                if (CrossesRoad(road, a, b) || TouchesEnd(road, a, b)) return true;
                if (samples.Count > 0 && IsParallel(road, samples, b - a) && ReachesWater(water, road)) return true;
            }
            return false;
        }

        private static bool IsOtherRoad(RoadPolyline road, RoadPolyline skipA, RoadPolyline skipB) =>
            road != null && road != skipA && road != skipB && road.pointsXZ != null && road.pointsXZ.Count >= 2;

        private static bool CrossesRoad(RoadPolyline road, Vector2 a, Vector2 b)
        {
            var points = road.pointsXZ;
            for (var i = 0; i + 1 < points.Count; i++)
                if (CrossesAt(a, b, points[i], points[i + 1], out var hit) && ClearOfNodes(points, a, b, hit))
                    return true;
            return false;
        }

        // Proper crossing of two segments; touching at an endpoint is filtered by ClearOfNodes.
        private static bool CrossesAt(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 hit)
        {
            hit = default;
            var r = b - a;
            var s = d - c;
            var denom = r.x * s.y - r.y * s.x;
            if (Mathf.Abs(denom) < 1e-6f) return false;
            var offset = c - a;
            var t = (offset.x * s.y - offset.y * s.x) / denom;
            var u = (offset.x * r.y - offset.y * r.x) / denom;
            if (t < 0f || t > 1f || u < 0f || u > 1f) return false;
            hit = a + r * t;
            return true;
        }

        private static bool ClearOfNodes(List<Vector2> points, Vector2 a, Vector2 b, Vector2 hit)
        {
            if (Vector2.Distance(a, hit) <= TangleNodeMeters || Vector2.Distance(b, hit) <= TangleNodeMeters)
                return false;
            foreach (var point in points)
                if (Vector2.Distance(point, hit) <= TangleNodeMeters) return false;
            return true;
        }

        private static bool TouchesEnd(RoadPolyline road, Vector2 a, Vector2 b) =>
            TouchesAt(road, a, b - a) || TouchesAt(road, b, b - a);

        private static bool TouchesAt(RoadPolyline road, Vector2 origin, Vector2 direction)
        {
            var points = road.pointsXZ;
            for (var i = 0; i + 1 < points.Count; i++)
            {
                var touch = ClosestOnSegment(origin, points[i], points[i + 1]);
                if (Vector2.Distance(origin, touch) > TangleTouchMeters) continue;
                if (!ClearOfRoadEnds(points, touch)) continue;
                if (UndirectedDegrees(direction, points[i + 1] - points[i]) < ShallowDegrees) return true;
            }
            return false;
        }

        private static bool ClearOfRoadEnds(List<Vector2> points, Vector2 touch) =>
            Vector2.Distance(touch, points[0]) > TangleNodeMeters &&
            Vector2.Distance(touch, points[^1]) > TangleNodeMeters;

        // Midpoints of SampleMeters steps, with the first and last ParallelMeters left out.
        private static List<Vector2> ParallelSamples(Vector2 a, Vector2 b)
        {
            var samples = new List<Vector2>();
            var length = Vector2.Distance(a, b);
            for (var d = SampleMeters * 0.5f; d < length; d += SampleMeters)
                if (d >= ParallelMeters && length - d >= ParallelMeters)
                    samples.Add(a + (b - a) * (d / length));
            return samples;
        }

        private static bool IsParallel(RoadPolyline road, List<Vector2> samples, Vector2 direction)
        {
            var points = road.pointsXZ;
            var close = 0;
            foreach (var sample in samples)
                if (NearParallelSegment(sample, direction, points)) close++;
            return close >= ParallelShare * samples.Count;
        }

        private static bool NearParallelSegment(Vector2 sample, Vector2 direction, List<Vector2> points)
        {
            for (var i = 0; i + 1 < points.Count; i++)
            {
                if (DistanceToSegment(sample, points[i], points[i + 1]) > ParallelMeters) continue;
                if (UndirectedDegrees(direction, points[i + 1] - points[i]) < ParallelDegrees) return true;
            }
            return false;
        }

        private static bool ReachesWater(HydrologyPlan water, RoadPolyline road)
        {
            if (road.isOrganicRiverBridge) return true;
            if (water?.WaterClass == null) return false;
            foreach (var point in road.pointsXZ)
                if (NearRiver(water, point)) return true;
            return false;
        }

        // Undirected angle in degrees, 0..90.
        private static float UndirectedDegrees(Vector2 a, Vector2 b)
        {
            var scale = a.magnitude * b.magnitude;
            if (scale < 1e-6f) return 90f;
            return Mathf.Acos(Mathf.Clamp01(Mathf.Abs(Vector2.Dot(a, b)) / scale)) * Mathf.Rad2Deg;
        }

        private static Vector2 ClosestOnSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            return a + delta * (length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length));
        }

        // The dry street lands on a regional road it would cross (R75g), then must miss lots and stay under the grade limit.
        private static bool DryApproachClear(Dictionary<Vector2Int, List<Vector2[]>> outlines, FacingEnd end, Vector2 split,
            ref Vector2 hit, RoadPolyline hitRoad, int hitSegment, float hitU, HydrologyPlan water)
        {
            hit = LandOnRegional(split, hit);
            return !CrossesLot(outlines, split, hit, water) &&
                   !TooSteep(end, hitRoad, hitSegment, hitU, Vector2.Distance(split, hit));
        }

        // Shallow joins are refused (a dry one may snap to the hit street's end), then any tangled piece is.
        private static bool LandingRejected(List<RoadPolyline> roads, FacingEnd end, Vector2 split, Vector2 direction, bool dry,
            RoadPolyline hitRoad, ref Vector2 hit, ref int hitSegment, ref float hitU, HydrologyPlan water)
        {
            var along = hitRoad.pointsXZ[hitSegment + 1] - hitRoad.pointsXZ[hitSegment];
            if (UndirectedDegrees(direction, along) < ShallowDegrees &&
                (!dry || !SnapShallowHit(hitRoad, ref hit, ref hitSegment, ref hitU))) return true;
            if (PieceTangles(roads, end.XZ, split, end.Road, null, water)) return true;
            return dry && PieceTangles(roads, split, hit, end.Road, null, water); // R75c: running along the hit street counts
        }

        // P9 R75g: a dry street that would cross a regional road ends on it; the far street's height still sets the profile.
        private static Vector2 LandOnRegional(Vector2 split, Vector2 hit)
        {
            if (_regionalRoads == null) return hit;
            var landing = hit;
            foreach (var road in _regionalRoads)
                if (IsOtherRoad(road, null, null)) landing = NearestCrossing(road.pointsXZ, split, hit, landing);
            return landing;
        }

        private static Vector2 NearestCrossing(List<Vector2> points, Vector2 a, Vector2 b, Vector2 best)
        {
            for (var i = 0; i + 1 < points.Count; i++)
                if (CrossesAt(a, b, points[i], points[i + 1], out var at) && Vector2.Distance(a, at) > TangleNodeMeters &&
                    Vector2.Distance(a, at) < Vector2.Distance(a, best)) best = at;
            return best;
        }

        // A dry street meeting a street at a shallow angle lands on that street's near end instead.
        private static bool SnapShallowHit(RoadPolyline hitRoad, ref Vector2 hit, ref int hitSegment, ref float hitU)
        {
            var points = hitRoad.pointsXZ;
            var first = Vector2.Distance(points[0], hit) <= Vector2.Distance(points[^1], hit);
            var near = first ? points[0] : points[^1];
            if (Vector2.Distance(near, hit) > ShallowSnapMeters) return false;
            hit = near;
            hitSegment = first ? 0 : points.Count - 2;
            hitU = first ? 0f : 1f;
            return true;
        }

        // Removes 975xxx streets with an end that touches no other road (its bridge or its street is gone).
        // A regional road counts as a neighbour: R75g dry streets end on one.
        public static int DropOrphanDryEnds(List<RoadPolyline> roads, IReadOnlyList<RoadPolyline> regional = null)
        {
            if (roads == null) return 0;
            var removed = 0;
            for (var i = roads.Count - 1; i >= 0; i--)
            {
                var road = roads[i];
                if (!IsDryEnd(road) || Joined(roads, regional, i, road.pointsXZ[0]) && Joined(roads, regional, i, road.pointsXZ[^1])) continue;
                roads.RemoveAt(i);
                removed++;
            }
            return removed;
        }

        private static bool IsDryEnd(RoadPolyline road) =>
            road?.pointsXZ != null && road.pointsXZ.Count > 0 && road.id >= 975000 && road.id < 976000;

        private static bool Joined(List<RoadPolyline> roads, IReadOnlyList<RoadPolyline> regional, int self, Vector2 point) =>
            HasNeighbour(roads, self, point) || regional != null && HasNeighbour(regional, -1, point);

        private static bool HasNeighbour(IReadOnlyList<RoadPolyline> roads, int self, Vector2 point)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                if (i == self || roads[i]?.pointsXZ == null) continue;
                var points = roads[i].pointsXZ;
                if (Vector2.Distance(points[0], point) <= TangleNodeMeters) return true;
                for (var j = 0; j + 1 < points.Count; j++)
                    if (DistanceToSegment(point, points[j], points[j + 1]) <= TangleNodeMeters) return true;
            }
            return false;
        }
    }
}
