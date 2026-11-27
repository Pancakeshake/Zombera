using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Assembles connectivity from the generated road and access geometry.
    public sealed partial class RegionalJourneyPlanner
    {
        private sealed class Segment
        {
            public RoadPolyline Road;
            public Vector2 Start;
            public Vector2 End;
            public readonly List<float> Cuts = new() { 0f, 1f };
        }

        private readonly Dictionary<ulong, (int Entry, int Exit)> _busBays = new();
        private readonly Dictionary<ulong, RegionalSite> _busSites = new();

        private static Dictionary<int, List<Segment>> IndexRoads(IReadOnlyList<RoadPolyline> roads)
        {
            var result = new Dictionary<int, List<Segment>>();
            foreach (var road in roads ?? Array.Empty<RoadPolyline>())
            {
                if (road?.pointsXZ is not { Count: >= 2 })
                    continue;
                if (!result.TryGetValue(road.id, out var segments))
                    result.Add(road.id, segments = new List<Segment>());
                for (var i = 1; i < road.pointsXZ.Count; i++)
                {
                    var start = road.pointsXZ[i - 1];
                    var end = road.pointsXZ[i];
                    if ((end - start).sqrMagnitude > 0.0001f)
                        segments.Add(new Segment { Road = road, Start = start, End = end });
                }
            }
            return result;
        }

        private void ConnectSite(RegionalSite site, Dictionary<int, List<Segment>> roads,
            Dictionary<int, List<Vector2>> trailAnchors, bool restoreSavedLayout)
        {
            if (site?.Access == null)
                return;
            if (RegionalBusVehicleLayout.IsBusStop(site.Kind))
                RegisterBusBay(site, roads);
            foreach (var access in site.Access)
                ConnectSiteAccess(site, access, roads, trailAnchors, restoreSavedLayout);
        }

        private void ConnectSiteAccess(RegionalSite site, RegionalAccess access, Dictionary<int, List<Segment>> roads,
            Dictionary<int, List<Vector2>> trailAnchors, bool restoreSavedLayout)
        {
            if (access?.PointsXZ is not { Count: >= 2 } points || RegionalBusVehicleLayout.IsNetworkTag(access) ||
                access.Kind is "FerryRoute" or "FerryDriveway" or "FerryTerminalWalk" or "FerryShelterWalk" or "BusBayIn" or "BusBayOut")
                return;
            if (access.Kind == "FootConnector")
            {
                ConnectFootConnector(site, access, roads);
                return;
            }
            ConnectAccessFrontage(site, access, roads, restoreSavedLayout);
            if (access.Kind == "FootTrail")
                ConnectTrail(points, site.Id, site.Kind == RegionalSiteKind.Overlook
                    ? trailAnchors.GetValueOrDefault(access.RoadId) : null);
            else
                Connect(points, 0, site.Id, "Walk");
            if (access.Kind != "FerryBoardwalk" &&
                (site.Kind != RegionalSiteKind.PedestrianCrossing || access.Kind == "FootBridge"))
                AddStop(site.Id, Node(points[^1]));
        }

        private void ConnectAccessFrontage(RegionalSite site, RegionalAccess access, Dictionary<int, List<Segment>> roads,
            bool restoreSavedLayout)
        {
            var origin = access.PointsXZ[0];
            if (access.Kind is "FootTrail" or "FootBridge" or "FerryBoardwalk" ||
                !TryProject(origin, roads, access.RoadId, out var junction))
                return;
            Connect(new[] { junction, origin }, 0, site.Id, "Walk");
            if (restoreSavedLayout && site.Kind == RegionalSiteKind.BusStop && access.Kind == "BusStopWalk" &&
                !_busBays.ContainsKey(site.Id) && !RegionalBusVehicleLayout.TryGetBay(site, out _))
                _legacyBusFrontages[site.Id] = Node(junction);
        }

        private void RegisterBusBay(RegionalSite site, Dictionary<int, List<Segment>> roads)
        {
            if (!RegionalBusVehicleLayout.TryGetBay(site, out var bay) ||
                !TryProject(bay.Entry.PointsXZ[0], roads, bay.Entry.RoadId, out var entry) ||
                !TryProject(bay.Exit.PointsXZ[^1], roads, bay.Exit.RoadId, out var exit))
                return;
            _busSites[site.Id] = site;
            _busBays[site.Id] = (Node(entry), Node(exit));
        }

        private void ConnectFootConnector(RegionalSite site, RegionalAccess access, Dictionary<int, List<Segment>> roads)
        {
            var path = access.PointsXZ;
            var sourceRoad = site.Access[0].RoadId;
            if (!TryProject(path[0], roads, sourceRoad, out var from) ||
                !TryProject(path[^1], roads, access.RoadId, out var to))
                return;
            Connect(new[] { from, path[0] }, 0, site.Id, "Walk", sourceRoad);
            Connect(path, 0, site.Id, "Walk");
            Connect(new[] { path[^1], to }, 0, site.Id, "Walk", access.RoadId);
        }
        private static Dictionary<int, List<Vector2>> IndexTrailAnchors(IReadOnlyList<RegionalSite> sites)
        {
            var anchors = new Dictionary<int, List<Vector2>>();
            foreach (var site in sites ?? Array.Empty<RegionalSite>())
            {
                if (site?.Access == null || site.Kind == RegionalSiteKind.Overlook)
                    continue;
                foreach (var access in site.Access)
                {
                    if (access?.Kind != "FootTrail" || access.PointsXZ is not { Count: >= 2 } points)
                        continue;
                    if (!anchors.TryGetValue(access.RoadId, out var list))
                        anchors.Add(access.RoadId, list = new List<Vector2>());
                    list.Add(points[0]);
                }
            }
            return anchors;
        }

        private void ConnectTrail(IReadOnlyList<Vector2> path, ulong siteId, List<Vector2> anchors)
        {
            for (var i = 1; i < path.Count; i++)
                ConnectTrailSegment(path[i - 1], path[i], siteId, anchors);
        }

        private void ConnectTrailSegment(Vector2 start, Vector2 end, ulong siteId, List<Vector2> anchors)
        {
            if (anchors == null || (end - start).sqrMagnitude <= 0.0001f)
            {
                Connect(new[] { start, end }, 0, siteId, "Walk");
                return;
            }

            var cuts = new List<(float T, Vector2 Point)>();
            var delta = end - start;
            foreach (var anchor in anchors)
            {
                var t = Vector2.Dot(anchor - start, delta) / delta.sqrMagnitude;
                if (t > 0f && t < 1f && (anchor - (start + delta * t)).sqrMagnitude <= 0.0025f)
                    cuts.Add((t, anchor));
            }
            cuts.Sort((a, b) => a.T.CompareTo(b.T));
            var previous = start;
            foreach (var cut in cuts)
            {
                Connect(new[] { previous, cut.Point }, 0, siteId, "Walk");
                previous = cut.Point;
            }
            Connect(new[] { previous, end }, 0, siteId, "Walk");
        }

        private void AddStop(ulong siteId, int node)
        {
            if (!_stops.TryGetValue(siteId, out var destination))
                _stops.Add(siteId, destination = new List<int>());
            if (!destination.Contains(node))
                destination.Add(node);
        }

        private static bool TryProject(Vector2 point, Dictionary<int, List<Segment>> roads, int roadId,
            out Vector2 junction)
        {
            junction = default;
            if (!roads.TryGetValue(roadId, out var segments))
                return false;
            float bestDistance = float.PositiveInfinity;
            Segment bestSegment = null;
            float bestT = 0f;
            foreach (var segment in segments)
            {
                var delta = segment.End - segment.Start;
                var t = Mathf.Clamp01(Vector2.Dot(point - segment.Start, delta) / delta.sqrMagnitude);
                var projected = segment.Start + delta * t;
                var distance = (point - projected).sqrMagnitude;
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                bestSegment = segment;
                bestT = t;
                junction = projected;
            }
            if (bestSegment == null || bestDistance > 2.25f)
                return false;
            bestSegment.Cuts.Add(bestT);
            return true;
        }

        private void ConnectRoad(Segment segment)
        {
            segment.Cuts.Sort();
            var mode = segment.Road.isDirtTrack ? "DirtRoad" : "Road";
            for (var i = 1; i < segment.Cuts.Count; i++)
                Connect(new[] { Vector2.Lerp(segment.Start, segment.End, segment.Cuts[i - 1]),
                    Vector2.Lerp(segment.Start, segment.End, segment.Cuts[i]) }, segment.Road.id, 0, mode, busAllowed: segment.Road.widthMeters >= 5.5f);
        }

        private void ConnectFerry(RegionalFerryService ferry)
        {
            var path = ferry.WaterPath;
            var start = Node(path[0]);
            var end = Node(path[^1]);
            if (_edges[start].Count == 0 || _edges[end].Count == 0)
                return;
            _edges[start].Add(new Edge
            {
                To = end, SiteId = ferry.FromLandingId, Mode = "Ferry", Points = path, Ferry = ferry
            });
            _edges[end].Add(new Edge
            {
                To = start, SiteId = ferry.ToLandingId, Mode = "Ferry", Points = Reverse(path), Ferry = ferry
            });
        }

        private void Connect(IReadOnlyList<Vector2> points, int roadId, ulong siteId, string mode, int otherRoadId = 0, bool busAllowed = false)
        {
            var from = Node(points[0]);
            var to = Node(points[^1]);
            if (from == to)
                return;
            var distance = 0f;
            for (var i = 1; i < points.Count; i++)
                distance += Vector2.Distance(points[i - 1], points[i]);
            var minutes = distance / WalkingMetersPerMinute;
            _edges[from].Add(new Edge { To = to, RoadId = roadId, OtherRoadId = otherRoadId, BusAllowed = busAllowed, SiteId = siteId, Mode = mode, Points = points, Minutes = minutes });
            _edges[to].Add(new Edge { To = from, RoadId = roadId, OtherRoadId = otherRoadId, BusAllowed = busAllowed, SiteId = siteId, Mode = mode, Points = Reverse(points), Minutes = minutes });
        }

        private int Node(Vector2 point)
        {
            var key = (Mathf.RoundToInt(point.x * 10f), Mathf.RoundToInt(point.y * 10f));
            if (_nodes.TryGetValue(key, out var index))
                return index;
            index = _edges.Count;
            _nodes.Add(key, index);
            _edges.Add(new List<Edge>());
            return index;
        }

        private static Vector2[] Reverse(IReadOnlyList<Vector2> points)
        {
            var path = new Vector2[points.Count];
            for (var i = 0; i < path.Length; i++)
                path[i] = points[path.Length - 1 - i];
            return path;
        }
    }
}
