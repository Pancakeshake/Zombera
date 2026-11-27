using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Links the existing railway centerline and its passenger platforms to paved frontage.
    public sealed partial class RegionalJourneyPlanner
    {
        public IReadOnlyList<RegionalRailService> RailServices { get; private set; } = Array.Empty<RegionalRailService>();

        private void ConnectRailServices(IReadOnlyList<RegionalRailService> lines, Dictionary<int, List<Segment>> roads)
        {
            if (lines == null)
                return;
            var stations = new Dictionary<ulong, int>();
            var connected = new List<RegionalRailService>();
            foreach (var line in lines)
            {
                var start = ConnectRailStation(line.FromAccess, roads, stations);
                var end = ConnectRailStation(line.ToAccess, roads, stations);
                if (start < 0 || end < 0 || start == end)
                    continue;
                ConnectTrain(start, end, line, line.FromAccess, line.ToAccess, line.TrackPath);
                ConnectTrain(end, start, line, line.ToAccess, line.FromAccess, Reverse(line.TrackPath));
                connected.Add(line);
            }
            RailServices = connected.AsReadOnly();
        }

        private int ConnectRailStation(RegionalRailAccess access, Dictionary<int, List<Segment>> roads,
            Dictionary<ulong, int> stations)
        {
            if (stations.TryGetValue(access.StationId, out var existing))
                return existing;
            var points = access.PointsXZ;
            if (!TryProject(points[0], roads, access.FrontageRoadId, out var junction))
                return -1;
            Connect(new[] { junction, points[0] }, access.FrontageRoadId, access.StationId, "Walk");
            Connect(points, 0, access.StationId, "Walk");
            var node = Node(points[^1]);
            AddStop(access.StationId, node);
            stations.Add(access.StationId, node);
            return node;
        }

        private void ConnectTrain(int from, int to, RegionalRailService line, RegionalRailAccess origin,
            RegionalRailAccess destination, IReadOnlyList<Vector2> track)
        {
            var path = new List<Vector2>(track.Count + 2) { origin.PointsXZ[^1] };
            path.AddRange(track);
            path.Add(destination.PointsXZ[^1]);
            _edges[from].Add(new Edge { To = to, SiteId = origin.StationId, Mode = "Train", Points = path.AsReadOnly(), Train = line });
        }
    }
}
