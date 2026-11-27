using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed class RegionalJourney
    {
        public int ArrivalMinute { get; }
        public IReadOnlyList<RegionalJourneyLeg> Legs { get; }

        internal RegionalJourney(int arrivalMinute, IReadOnlyList<RegionalJourneyLeg> legs)
        {
            ArrivalMinute = arrivalMinute;
            Legs = legs;
        }
    }

    public sealed class RegionalJourneyLeg
    {
        public string Mode { get; }
        public int RoadId { get; }
        public IReadOnlyList<Vector2> PointsXZ { get; }
        public int DepartureMinute { get; }
        public int ArrivalMinute { get; }
        public ulong ServiceId { get; }

        internal RegionalJourneyLeg(string mode, int roadId, IReadOnlyList<Vector2> points, int departure, int arrival,
            ulong serviceId = 0)
        {
            Mode = mode;
            RoadId = roadId;
            PointsXZ = points;
            DepartureMinute = departure;
            ArrivalMinute = arrival;
            ServiceId = serviceId;
        }
    }

    /// <summary>Pedestrian routing on generated road centerlines, access paths, bridges and scheduled ferries.</summary>
    public sealed partial class RegionalJourneyPlanner
    {
        private const float WalkingMetersPerMinute = 78f;
        private readonly Dictionary<(int, int), int> _nodes = new();
        private readonly Dictionary<ulong, List<int>> _stops = new();
        private readonly List<List<Edge>> _edges = new();
        private readonly List<Vector2> _dryJunctions = new();
        internal IReadOnlyList<Vector2> DryJunctions => _dryJunctions;

        private sealed class Edge
        {
            public int To;
            public int RoadId;
            public int OtherRoadId;
            public ulong SiteId;
            public string Mode;
            public IReadOnlyList<Vector2> Points;
            public float Minutes;
            public RegionalFerryService Ferry;
            public RegionalBusService Bus;
            public RegionalRailService Train;
            public bool BusAllowed;
        }

        public static RegionalJourneyPlanner Build(IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<RegionalSite> sites, IReadOnlyList<RegionalFerryService> ferries,
            IReadOnlyList<MountainTunnel> tunnels = null, IReadOnlyList<WaterCrossing> crossings = null,
            HydrologyPlan hydrology = null) => BuildGraph(roads, sites, ferries, tunnels, crossings, hydrology, null);

        public static RegionalJourneyPlanner Build(IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<RegionalSite> sites, IReadOnlyList<RegionalFerryService> ferries,
            IReadOnlyList<MountainTunnel> tunnels, IReadOnlyList<WaterCrossing> crossings,
            HydrologyPlan hydrology, IReadOnlyList<RoadPolyline> cityRoads) =>
            BuildGraph(UrbanBusStreetPlan.MergeRoads(roads, cityRoads), sites, ferries, tunnels, crossings, hydrology, null);

        public static RegionalJourneyPlanner Build(IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<RegionalSite> sites, IReadOnlyList<RegionalFerryService> ferries,
            IReadOnlyList<MountainTunnel> tunnels, IReadOnlyList<WaterCrossing> crossings,
            HydrologyPlan hydrology, IReadOnlyList<RoadPolyline> cityRoads, IReadOnlyList<RegionalRailService> railServices) =>
            BuildGraph(UrbanBusStreetPlan.MergeRoads(roads, cityRoads), sites, ferries, tunnels, crossings,
                hydrology, null, railServices);

        internal static RegionalJourneyPlanner BuildGraph(IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<RegionalSite> sites, IReadOnlyList<RegionalFerryService> ferries,
            IReadOnlyList<MountainTunnel> tunnels, IReadOnlyList<WaterCrossing> crossings,
            HydrologyPlan hydrology, IReadOnlyList<Vector2> savedJunctions, IReadOnlyList<RegionalRailService> railServices = null,
            bool planLegacyBusTargets = false, bool transitPlacementOnly = false)
        {
            var result = new RegionalJourneyPlanner();
            var segments = IndexRoads(roads);
            result.ConnectRoadJunctions(segments, tunnels, crossings, hydrology, savedJunctions);
            var trailAnchors = IndexTrailAnchors(sites);
            foreach (var site in sites ?? Array.Empty<RegionalSite>())
                result.ConnectSite(site, segments, trailAnchors, savedJunctions != null || planLegacyBusTargets);
            if (!transitPlacementOnly)
                result.ConnectRailServices(railServices, segments);
            foreach (var road in segments.Values)
                foreach (var segment in road)
                    result.ConnectRoad(segment);
            if (!transitPlacementOnly)
            {
                foreach (var ferry in ferries ?? Array.Empty<RegionalFerryService>())
                    result.ConnectFerry(ferry);
                result.MakeBusServices();
            }
            return result;
        }

        public RegionalJourney Find(ulong from, ulong to, int readyMinute,
            IReadOnlyCollection<ulong> blockedSiteIds = null, IReadOnlyCollection<int> closedRoadIds = null)
        {
            var blocked = blockedSiteIds == null ? null : new HashSet<ulong>(blockedSiteIds);
            if (readyMinute < 0 || blocked?.Contains(from) == true || blocked?.Contains(to) == true ||
                !_stops.TryGetValue(from, out var origins) || !_stops.TryGetValue(to, out var destinations))
                return null;

            var search = new Search(_edges.Count, readyMinute, blocked, closedRoadIds);
            foreach (var start in origins)
                search.Visit(start, 0, -1, null, readyMinute);
            var targets = new HashSet<int>(destinations);
            while (search.Queue.TryPop(out var current))
            {
                if (search.Settled[current])
                    continue;
                if (targets.Contains(current))
                    return search.Finish(current);
                search.Settled[current] = true;
                foreach (var edge in _edges[current])
                    search.Relax(current, edge);
            }

            return null;
        }

        private sealed class Search
        {
            public readonly BiomeFrontierHeap Queue = new();
            public readonly bool[] Settled;
            private readonly int _start;
            private readonly HashSet<ulong> _blocked;
            private readonly HashSet<int> _closed;
            private readonly float[] _time;
            private readonly (int Previous, Edge Edge, int Departure)[] _steps;

            public Search(int count, int start, HashSet<ulong> blocked, IReadOnlyCollection<int> closed)
            {
                _start = start;
                _blocked = blocked;
                _closed = closed == null ? null : new HashSet<int>(closed);
                Settled = new bool[count];
                _time = new float[count];
                _steps = new (int, Edge, int)[count];
                Array.Fill(_time, float.PositiveInfinity);
            }

            public void Relax(int current, Edge edge)
            {
                if (Settled[edge.To] || (edge.RoadId != 0 && _closed?.Contains(edge.RoadId) == true) ||
                    (edge.OtherRoadId != 0 && _closed?.Contains(edge.OtherRoadId) == true) ||
                    (edge.SiteId != 0 && _blocked?.Contains(edge.SiteId) == true))
                    return;
                var departure = ToMinute(_time[current]);
                var arrival = _time[current] + edge.Minutes;
                if (!TryTransit(edge, ref departure, ref arrival))
                    return;
                if (arrival < _time[edge.To] && arrival <= int.MaxValue - (double)_start)
                    Visit(edge.To, arrival, current, edge, departure);
            }

            private bool TryTransit(Edge edge, ref int departure, ref float arrival)
            {
                if (edge.Train != null)
                    return TryTrain(edge, ref departure, ref arrival);
                if (edge.Bus != null)
                {
                    if (!CanTakeBus(edge) || !edge.Bus.TryTravel(edge.SiteId, departure, out var ride))
                        return false;
                    departure = ride.DepartureMinute;
                    arrival = ride.ArrivalMinute - _start;
                    return true;
                }
                if (edge.Ferry == null)
                    return true;
                var ferry = edge.Ferry;
                var other = edge.SiteId == ferry.FromLandingId ? ferry.ToLandingId : ferry.FromLandingId;
                if (_blocked?.Contains(other) == true || !ferry.TryTravel(edge.SiteId, departure, out var trip))
                    return false;
                departure = trip.DepartureMinute;
                arrival = trip.ArrivalMinute - _start;
                return true;
            }

            private bool TryTrain(Edge edge, ref int departure, ref float arrival)
            {
                var train = edge.Train;
                var other = edge.SiteId == train.FromStationId ? train.ToStationId : train.FromStationId;
                if (_blocked?.Contains(other) == true ||
                    !train.TryTravel(edge.SiteId, departure, out var leave, out var arrive))
                    return false;
                departure = leave;
                arrival = arrive - _start;
                return true;
            }

            private bool CanTakeBus(Edge edge)
            {
                var bus = edge.Bus;
                var other = edge.SiteId == bus.FromStopId ? bus.ToStopId : bus.FromStopId;
                if (_blocked?.Contains(other) == true)
                    return false;
                if (_closed != null)
                    foreach (var road in bus.RoadIds)
                        if (_closed.Contains(road))
                            return false;
                return true;
            }
            public void Visit(int node, float arrival, int previous, Edge edge, int departure)
            {
                _time[node] = arrival;
                _steps[node] = (previous, edge, departure);
                Queue.Push(node, -arrival, (uint)node);
            }

            public RegionalJourney Finish(int destination)
            {
                var legs = new List<RegionalJourneyLeg>();
                for (var node = destination; _steps[node].Previous >= 0; node = _steps[node].Previous)
                {
                    var step = _steps[node];
                    legs.Add(new RegionalJourneyLeg(step.Edge.Mode, step.Edge.RoadId, step.Edge.Points,
                        step.Departure, ToMinute(_time[node]),
                        step.Edge.Bus?.Id ?? step.Edge.Train?.Id ?? step.Edge.Ferry?.Id ?? 0));
                }
                legs.Reverse();
                return new RegionalJourney(ToMinute(_time[destination]), legs.AsReadOnly());
            }

            private int ToMinute(float minutes) => checked(_start + (int)Math.Ceiling(minutes));
        }
    }
}
