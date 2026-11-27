using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Joins T intersections where a generated road endpoint meets another road at ground level.
    public sealed partial class RegionalJourneyPlanner
    {
        private void ConnectRoadJunctions(Dictionary<int, List<Segment>> roads,
            IReadOnlyList<MountainTunnel> tunnels, IReadOnlyList<WaterCrossing> crossings, HydrologyPlan hydrology, IReadOnlyList<Vector2> savedJunctions)
        {
            const int bucketMeters = 64;
            var allowedJunctions = savedJunctions == null ? null : new HashSet<Vector2>(savedJunctions);
            var endpoints = new Dictionary<(int, int), List<(Vector2 Point, int RoadId, bool BusAllowed)>>();
            foreach (var pair in roads)
            {
                var segments = pair.Value;
                if (segments.Count == 0)
                    continue;
                IndexEndpoint(endpoints, segments[0].Start, segments[0].Road, bucketMeters);
                IndexEndpoint(endpoints, segments[^1].End, segments[^1].Road, bucketMeters);
            }

            foreach (var segments in roads.Values)
                foreach (var segment in segments)
                    JoinEndpointBuckets(endpoints, segment, bucketMeters, tunnels, crossings, hydrology, allowedJunctions);
        }

        private static void IndexEndpoint(Dictionary<(int, int), List<(Vector2, int, bool)>> endpoints,
            Vector2 point, Zombera.World.Roads.RoadPolyline road, int meters)
        {
            var key = (Mathf.FloorToInt(point.x / meters), Mathf.FloorToInt(point.y / meters));
            if (!endpoints.TryGetValue(key, out var bucket))
                endpoints.Add(key, bucket = new List<(Vector2, int, bool)>());
            bucket.Add((point, road.id, !road.isDirtTrack && road.widthMeters >= 5.5f));
        }

        private void JoinEndpointBuckets(Dictionary<(int, int), List<(Vector2 Point, int RoadId, bool BusAllowed)>> endpoints,
            Segment segment, int meters, IReadOnlyList<MountainTunnel> tunnels, IReadOnlyList<WaterCrossing> crossings, HydrologyPlan hydrology,
            HashSet<Vector2> allowedJunctions)
        {
            const float tolerance = 0.2f;
            var min = Vector2.Min(segment.Start, segment.End) - Vector2.one * tolerance;
            var max = Vector2.Max(segment.Start, segment.End) + Vector2.one * tolerance;
            for (var x = Mathf.FloorToInt(min.x / meters); x <= Mathf.FloorToInt(max.x / meters); x++)
            for (var z = Mathf.FloorToInt(min.y / meters); z <= Mathf.FloorToInt(max.y / meters); z++)
            {
                if (endpoints.TryGetValue((x, z), out var bucket))
                    JoinEndpoints(bucket, segment, tolerance, tunnels, crossings, hydrology, allowedJunctions);
            }
        }

        private void JoinEndpoints(List<(Vector2 Point, int RoadId, bool BusAllowed)> endpoints, Segment segment, float tolerance,
            IReadOnlyList<MountainTunnel> tunnels, IReadOnlyList<WaterCrossing> crossings, HydrologyPlan hydrology,
            HashSet<Vector2> allowedJunctions)
        {
            var run = segment.End - segment.Start;
            foreach (var endpoint in endpoints)
            {
                if (endpoint.RoadId == segment.Road.id)
                    continue;
                var t = Mathf.Clamp01(Vector2.Dot(endpoint.Point - segment.Start, run) / run.sqrMagnitude);
                var projected = segment.Start + run * t;
                if ((projected - endpoint.Point).sqrMagnitude > tolerance * tolerance ||
                    (allowedJunctions?.Contains(projected) == false) || !IsDryJunction(projected, hydrology) ||
                    IsGradeSeparated(projected, segment.Road.id, tunnels, crossings) ||
                    IsGradeSeparated(endpoint.Point, endpoint.RoadId, tunnels, crossings))
                    continue;
                segment.Cuts.Add(t);
                _dryJunctions.Add(projected);
                Connect(new[] { endpoint.Point, projected }, segment.Road.id, 0, "Road", endpoint.RoadId,
                    endpoint.BusAllowed && !segment.Road.isDirtTrack && segment.Road.widthMeters >= 5.5f);
            }
        }

        private static bool IsDryJunction(Vector2 point, HydrologyPlan hydrology)
        {
            if (hydrology == null)
                return true;
            var cell = (point - hydrology.OriginXZ) / hydrology.CellSizeMeters;
            var x = Mathf.FloorToInt(cell.x);
            var z = Mathf.FloorToInt(cell.y);
            if (!hydrology.TrySampleCell(x, z, out var water))
                return false;
            return water.Class == WorldWaterClass.None && water.DepthMeters <= 0f &&
                !hydrology.IsMouthKeepOpen(hydrology.Index(x, z));
        }
        private static bool IsGradeSeparated(Vector2 point, int roadId, IReadOnlyList<MountainTunnel> tunnels,
            IReadOnlyList<WaterCrossing> crossings)
        {
            if (tunnels != null)
            {
                foreach (var tunnel in tunnels)
                    if (tunnel.RoadId == roadId && tunnel.ContainsPointOnInteriorSpan(point, 2f))
                        return true;
            }
            if (crossings != null)
            {
                foreach (var crossing in crossings)
                    if (crossing.RoadId == roadId && OnCrossingInterior(point, crossing))
                        return true;
            }

            return false;
        }

        private static bool OnCrossingInterior(Vector2 point, WaterCrossing crossing)
        {
            var run = crossing.ExitXZ - crossing.EntryXZ;
            var relative = point - crossing.EntryXZ;
            if (run.sqrMagnitude < 1f)
                return false;
            var t = Vector2.Dot(relative, run) / run.sqrMagnitude;
            return t > 0f && t < 1f && (relative - run * t).sqrMagnitude <= 4f;
        }
    }
}
