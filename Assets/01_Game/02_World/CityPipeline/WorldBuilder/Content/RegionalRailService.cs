using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed class RegionalRailAccess
    {
        public ulong StationId { get; }
        public int FrontageRoadId { get; }
        public IReadOnlyList<Vector2> PointsXZ { get; }
        public string Name { get; }
        public IReadOnlyList<Vector3> ApproachPath { get; }
        public Vector3 BoardingPosition => ApproachPath[^1];
        public Vector3 TrackStation { get; }
        public Vector2 PlatformAxis { get; }

        internal RegionalRailAccess(ulong id, int roadId, IReadOnlyList<Vector2> points, string name = null,
            IReadOnlyList<Vector3> approach = null, Vector3 station = default, Vector2 axis = default)
        {
            StationId = id;
            FrontageRoadId = roadId;
            PointsXZ = points;
            Name = string.IsNullOrEmpty(name) ? "Rail station" : name.Replace('_', ' ');
            ApproachPath = approach;
            TrackStation = station;
            PlatformAxis = axis;
        }
    }

    /// <summary>Scheduled regional service over an existing World Builder railway link.</summary>
    public sealed partial class RegionalRailService
    {
        public ulong Id { get; }
        public ulong FromStationId => FromAccess.StationId;
        public ulong ToStationId => ToAccess.StationId;
        public RegionalRailAccess FromAccess { get; }
        public RegionalRailAccess ToAccess { get; }
        public IReadOnlyList<Vector2> TrackPath { get; }
        public IReadOnlyList<float> TrackGroundHeights { get; }
        public IReadOnlyList<WorldRailBridge> RoadOverpasses { get; }
        public IReadOnlyList<WorldRailPlaceholder> Tunnels { get; }
        public int DurationMinutes { get; }
        public int HeadwayMinutes { get; }

        internal RegionalRailService(RegionalRailAccess from, RegionalRailAccess to, IReadOnlyList<Vector2> path,
            IReadOnlyList<Vector3> physicalTrack = null, IReadOnlyList<float> trackGroundHeights = null,
            IReadOnlyList<WorldRailBridge> roadOverpasses = null, IReadOnlyList<WorldRailPlaceholder> tunnels = null)
        {
            FromAccess = from;
            ToAccess = to;
            TrackPath = path;
            TrackCenterline = physicalTrack;
            TrackGroundHeights = trackGroundHeights;
            RoadOverpasses = roadOverpasses ?? Array.Empty<WorldRailBridge>();
            Tunnels = tunnels ?? Array.Empty<WorldRailPlaceholder>();
            var hash = new StableHash64(from.StationId);
            hash.Append("regional-rail");
            hash.Append(to.StationId);
            Id = hash.Finalize();
            _stations = new float[path.Count];
            for (var i = 1; i < path.Count; i++)
                _stations[i] = _stations[i - 1] + Vector2.Distance(path[i - 1], path[i]);
            var length = _stations[^1];
            DurationMinutes = Mathf.Max(3, Mathf.CeilToInt(length / 1300f) + 2);
            HeadwayMinutes = Mathf.Max(30, 2 * (DurationMinutes + 4));
        }

        internal bool IsRoadOverpass(Vector2 point)
        {
            foreach (var span in RoadOverpasses)
                if (span.Contains(point))
                    return true;
            return false;
        }

        public bool TryTravel(ulong fromStationId, int readyMinute, out int departureMinute, out int arrivalMinute)
        {
            departureMinute = arrivalMinute = 0;
            if (readyMinute < 0 || (fromStationId != FromStationId && fromStationId != ToStationId))
                return false;
            var offset = DepartureOffset;
            if (fromStationId == ToStationId)
                offset += DurationMinutes + DwellMinutes;
            var wait = (offset - readyMinute % HeadwayMinutes + HeadwayMinutes) % HeadwayMinutes;
            var departure = (long)readyMinute + wait;
            var arrival = departure + DurationMinutes;
            if (arrival > int.MaxValue)
                return false;
            departureMinute = (int)departure;
            arrivalMinute = (int)arrival;
            return true;
        }
    }

    public static class RegionalRailServicePlanner
    {
        public static IReadOnlyList<RegionalRailService> Build(WorldRailPlan rail, IReadOnlyList<RoadPolyline> roads,
            LandformField terrain = null, HydrologyPlan water = null)
        {
            if (rail == null || roads == null)
                return Array.Empty<RegionalRailService>();
            var access = new Dictionary<ulong, RegionalRailAccess>();
            foreach (var station in rail.Stations)
                if (FindFrontage(station, roads, terrain, rail.IsInterchangePlan) is { } frontage)
                    access[station.SiteId] = frontage;

            var services = new List<RegionalRailService>();
            foreach (var link in rail.Links)
            {
                if (link.Centerline.Count < 2 || !access.TryGetValue(link.FromSiteId, out var start) ||
                    !access.TryGetValue(link.ToSiteId, out var end))
                    continue;
                var path = new List<Vector2>(link.Centerline.Count);
                foreach (var point in link.Centerline)
                    path.Add(new Vector2(point.x, point.z));
                var physical = RegionalTrainLayout.FitsStationTrack(start, end, link, water);
                var ground = physical && terrain != null ? RegionalTrainLayout.SampleTrackGround(link.Centerline, terrain) : null;
                services.Add(new RegionalRailService(start, end, path.AsReadOnly(), physical ? link.Centerline : null,
                    ground, physical ? link.RoadOverpasses : null, physical ? link.Tunnels : null));
            }
            return services.AsReadOnly();
        }

        private static RegionalRailAccess FindFrontage(WorldRailStation station, IReadOnlyList<RoadPolyline> roads,
            LandformField terrain, bool gradeApproach)
        {
            var roadId = 0;
            var projected = station.FrontageXZ;
            var best = 0.25f;
            foreach (var road in roads)
            {
                if (road == null || road.isDirtTrack || road.pointsXZ == null)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    RateFrontage(station, road, i, ref best, ref projected, ref roadId);
            }
            return roadId == 0 ? null : RegionalTrainLayout.CreateAccess(station, roadId, projected, terrain, gradeApproach);
        }

        private static void RateFrontage(WorldRailStation station, RoadPolyline road, int index, ref float best,
            ref Vector2 projected, ref int roadId)
        {
            var start = road.pointsXZ[index - 1];
            var run = road.pointsXZ[index] - start;
            if (run.sqrMagnitude < 0.01f || Mathf.Abs(Vector2.Dot(run.normalized, station.ForwardXZ)) < 0.9f)
                return;
            var point = start + run * Mathf.Clamp01(Vector2.Dot(station.FrontageXZ - start, run) / run.sqrMagnitude);
            var distance = (point - station.FrontageXZ).sqrMagnitude;
            if (distance >= best)
                return;
            best = distance;
            projected = point;
            roadId = road.id;
        }
    }
}
