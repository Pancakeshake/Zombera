using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Builds a sparse network of two-way services using the same validated road junctions as walking.
    public sealed partial class RegionalJourneyPlanner
    {
        public IReadOnlyList<RegionalBusService> Buses { get; private set; } = Array.Empty<RegionalBusService>();

        private void MakeBusServices()
        {
            var ids = new List<ulong>(_busBays.Keys);
            ids.Sort();
            var candidates = new List<(int A, int B, float Length)>();
            for (var i = 0; i < ids.Count - 1; i++)
                RateBusPairs(ids, i, candidates);
            candidates.Sort((a, b) =>
            {
                var byLength = a.Length.CompareTo(b.Length);
                if (byLength != 0) return byLength;
                var byStart = a.A.CompareTo(b.A);
                return byStart != 0 ? byStart : a.B.CompareTo(b.B);
            });

            var components = new int[ids.Count];
            for (var i = 0; i < components.Length; i++)
                components[i] = i;
            var result = new List<RegionalBusService>();
            foreach (var pair in candidates)
                AddBusService(ids, components, pair, result);
            AddCityInterchangeServices(result);
            SetBayTimetables(result);
            foreach (var bus in result)
                ConnectBus(bus);
            RestoreLegacyBusServices(result);
            Buses = result.AsReadOnly();
        }

        private void RateBusPairs(List<ulong> ids, int from, List<(int, int, float)> candidates)
        {
            var start = _busSites[ids[from]];
            var urban = start.Kind == RegionalSiteKind.UrbanBusStop;
            var roadGroup = UrbanBusStreetPlan.RoadGroup(start.Access[0].RoadId);
            var search = FollowPavedRoads(_busBays[ids[from]].Exit, urban ? roadGroup : null);
            for (var i = from + 1; i < ids.Count; i++)
            {
                var end = _busSites[ids[i]];
                if (urban != (end.Kind == RegionalSiteKind.UrbanBusStop) ||
                    (urban && UrbanBusStreetPlan.RoadGroup(end.Access[0].RoadId) != roadGroup) ||
                    (!urban && !CanPairRegionalBus(start, end)))
                    continue;
                var length = search.Length[_busBays[ids[i]].Entry];
                if (length >= 180f && length <= (urban ? 6500f : 14000f))
                    candidates.Add((from, i, length));
            }
        }

        private static bool CanPairRegionalBus(RegionalSite from, RegionalSite to)
        {
            var kind = RegionalBusVehicleLayout.RegionalLinkPrefix + to.Id.ToString("x16");
            var hasPlannedPairs = false;
            foreach (var access in from.Access)
            {
                if (access.Kind == kind)
                    return true;
                hasPlannedPairs |= RegionalBusVehicleLayout.IsRegionalLink(access);
            }
            return !hasPlannedPairs;
        }

        private void AddBusService(List<ulong> ids, int[] components, (int A, int B, float Length) pair,
            List<RegionalBusService> services)
        {
            var first = Root(components, pair.A);
            var last = Root(components, pair.B);
            if (first == last)
                return;
            var start = ids[pair.A];
            var end = ids[pair.B];
            var from = _busSites[start];
            var to = _busSites[end];
            var urban = from.Kind == RegionalSiteKind.UrbanBusStop;
            int? group = urban ? UrbanBusStreetPlan.RoadGroup(from.Access[0].RoadId) : null;
            var destination = _busBays[end].Entry;
            var origin = _busBays[start].Entry;
            var outbound = FollowPavedRoads(_busBays[start].Exit, group, destination,
                BusMergeDirection(from, "BusBayOut"), BusMergeDirection(to, "BusBayIn"));
            var inbound = FollowPavedRoads(_busBays[end].Exit, group, origin,
                BusMergeDirection(to, "BusBayOut"), BusMergeDirection(from, "BusBayIn"));
            var longest = Mathf.Max(outbound.Length[destination], inbound.Length[origin]);
            if (longest > (urban ? 6500f : 14000f))
                return;

            var roads = new List<int>();
            var outboundPath = BuildBusTrunk(outbound.Previous, destination, roads, out var outboundRoads);
            var inboundPath = BuildBusTrunk(inbound.Previous, origin, roads, out var inboundRoads);
            if (outboundPath.Count < 2 || inboundPath.Count < 2)
                return;
            var service = RegionalBusService.TryCreate(from, to, outboundPath, inboundPath, roads, outboundRoads,
                inboundRoads, longest, urban);
            if (service == null)
                return;
            components[last] = first;
            services.Add(service);
        }

        private static List<Vector2> BuildBusTrunk((int Node, Edge Edge)[] previous, int destination,
            List<int> roads, out List<int> segmentRoads)
        {
            var steps = new List<Edge>();
            for (var at = destination; previous[at].Edge != null; at = previous[at].Node)
                steps.Add(previous[at].Edge);
            steps.Reverse();
            var points = new List<Vector2>();
            segmentRoads = new List<int>();
            foreach (var edge in steps)
                AppendBusSegment(edge, points, roads, segmentRoads);
            return points;
        }

        private static void AppendBusSegment(Edge edge, List<Vector2> points, List<int> roads, List<int> segmentRoads)
        {
            if (!roads.Contains(edge.RoadId))
                roads.Add(edge.RoadId);
            if (edge.OtherRoadId != 0 && !roads.Contains(edge.OtherRoadId))
                roads.Add(edge.OtherRoadId);
            for (var i = points.Count == 0 ? 0 : 1; i < edge.Points.Count; i++)
            {
                if (points.Count > 0)
                {
                    if ((points[points.Count - 1] - edge.Points[i]).sqrMagnitude < 0.000001f)
                        continue;
                    segmentRoads.Add(edge.RoadId);
                }
                points.Add(edge.Points[i]);
            }
        }

        private static int Root(int[] groups, int index)
        {
            while (groups[index] != index)
                index = groups[index];
            return index;
        }

        private (float[] Length, (int Node, Edge Edge)[] Previous) FollowPavedRoads(int start, int? urbanRoadGroup,
            int destination = -1, Vector2 exitDirection = default, Vector2 entryDirection = default)
        {
            var lengths = new float[_edges.Count];
            Array.Fill(lengths, float.PositiveInfinity);
            var parents = new (int Node, Edge Edge)[lengths.Length];
            var queue = new BiomeFrontierHeap();
            var settled = new bool[lengths.Length];
            lengths[start] = 0f;
            queue.Push(start, 0f, (uint)start);
            while (queue.TryPop(out var node))
            {
                if (settled[node])
                    continue;
                settled[node] = true;
                if (node == destination)
                    break;
                RelaxBusEdges(node, start, destination, urbanRoadGroup, exitDirection, entryDirection,
                    lengths, parents, settled, queue);
            }
            return (lengths, parents);
        }

        private void RelaxBusEdges(int node, int start, int destination, int? roadGroup, Vector2 exitDirection,
            Vector2 entryDirection, float[] lengths, (int Node, Edge Edge)[] parents, bool[] settled, BiomeFrontierHeap queue)
        {
            foreach (var edge in _edges[node])
            {
                if (!IsBusTrunkEdge(edge, roadGroup) || settled[edge.To] ||
                    !MatchesBusApproach(edge, node == start ? exitDirection : default,
                        edge.To == destination ? entryDirection : default))
                    continue;
                var distance = lengths[node] + edge.Minutes * WalkingMetersPerMinute;
                if (distance >= lengths[edge.To])
                    continue;
                lengths[edge.To] = distance;
                parents[edge.To] = (node, edge);
                queue.Push(edge.To, -distance, (uint)edge.To);
            }
        }

        private static Vector2 BusMergeDirection(RegionalSite site, string kind)
        {
            foreach (var access in site.Access)
            {
                if (access.Kind != kind || access.PointsXZ.Count < 2)
                    continue;
                var points = access.PointsXZ;
                return (kind == "BusBayOut" ? points[^1] - points[^2] : points[1] - points[0]).normalized;
            }
            return default;
        }

        internal float[] SearchOutboundFromBusBay(ulong id)
        {
            if (!_busBays.TryGetValue(id, out var bay))
                return null;
            var site = _busSites[id];
            return FollowPavedRoads(bay.Exit, null, exitDirection: BusMergeDirection(site, "BusBayOut")).Length;
        }

        internal bool ReachesBusBayEntrance(float[] from, ulong id)
        {
            if (!_busBays.TryGetValue(id, out var bay) || from == null)
                return false;
            var site = _busSites[id];
            var direction = -BusMergeDirection(site, "BusBayIn");
            foreach (var edge in _edges[bay.Entry])
            {
                if (IsBusTrunkEdge(edge, null) && MatchesBusApproach(edge, direction, default) &&
                    from[edge.To] + edge.Minutes * WalkingMetersPerMinute <= 14000f)
                    return true;
            }
            return false;
        }

        private static bool MatchesBusApproach(Edge edge, Vector2 exitDirection, Vector2 entryDirection)
        {
            if ((exitDirection == Vector2.zero && entryDirection == Vector2.zero) || edge.Points.Count < 2)
                return true;
            var run = edge.Points[^1] - edge.Points[0];
            if (run.sqrMagnitude < 0.0001f)
                return true;
            var heading = run.normalized;
            const float minimumDot = 0.34f;
            return (exitDirection == Vector2.zero || Vector2.Dot(exitDirection, heading) >= minimumDot) &&
                (entryDirection == Vector2.zero || Vector2.Dot(entryDirection, heading) >= minimumDot);
        }

        private static bool IsBusTrunkEdge(Edge edge, int? urbanRoadGroup)
        {
            if (edge.Mode != "Road" || !edge.BusAllowed)
                return false;
            if (!urbanRoadGroup.HasValue)
                return true;
            return UrbanBusStreetPlan.RoadGroup(edge.RoadId) == urbanRoadGroup.Value &&
                (edge.OtherRoadId == 0 || UrbanBusStreetPlan.RoadGroup(edge.OtherRoadId) == urbanRoadGroup.Value);
        }

        private void ConnectBus(RegionalBusService bus)
        {
            var start = _stops[bus.FromStopId][0];
            var end = _stops[bus.ToStopId][0];
            var fromPlatform = RegionalBusVehicleLayout.PlatformXZ(_busSites[bus.FromStopId]);
            var toPlatform = RegionalBusVehicleLayout.PlatformXZ(_busSites[bus.ToStopId]);
            _edges[start].Add(new Edge
            {
                To = end, SiteId = bus.FromStopId, Mode = "Bus",
                Points = AddBusPlatformEndpoints(bus.RoadPath, fromPlatform, toPlatform), Bus = bus
            });
            _edges[end].Add(new Edge
            {
                To = start, SiteId = bus.ToStopId, Mode = "Bus",
                Points = AddBusPlatformEndpoints(bus.ReturnRoadPath, toPlatform, fromPlatform), Bus = bus
            });
        }

        private static IReadOnlyList<Vector2> AddBusPlatformEndpoints(IReadOnlyList<Vector2> streetPath,
            Vector2 from, Vector2 to)
        {
            var walkAndRide = new List<Vector2>(streetPath.Count + 2) { from };
            walkAndRide.AddRange(streetPath);
            walkAndRide.Add(to);
            return walkAndRide.AsReadOnly();
        }
    }
}
