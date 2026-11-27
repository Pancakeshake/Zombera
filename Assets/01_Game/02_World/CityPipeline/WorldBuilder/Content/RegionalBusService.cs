using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public readonly struct RegionalBusPose
    {
        public Vector2 PositionXZ { get; }
        public Vector2 ForwardXZ { get; }
        public ulong StopId { get; }
        public ulong DestinationStopId { get; }
        public double NextDepartureMinute { get; }
        public bool DoorsOpen { get; }
        public float RoadDistanceMeters { get; }
        public int RoadId { get; }

        internal RegionalBusPose(Vector2 position, Vector2 heading, ulong stop, ulong destination, double departure,
            bool doorsOpen, float roadDistance, int roadId)
        {
            PositionXZ = position;
            ForwardXZ = heading;
            StopId = stop;
            DestinationStopId = destination;
            NextDepartureMinute = departure;
            DoorsOpen = doorsOpen;
            RoadDistanceMeters = roadDistance;
            RoadId = roadId;
        }
    }

    public readonly struct RegionalBusTrip
    {
        public readonly int DepartureMinute;
        public readonly int ArrivalMinute;

        internal RegionalBusTrip(int departureMinute, int arrivalMinute)
        {
            DepartureMinute = departureMinute;
            ArrivalMinute = arrivalMinute;
        }
    }

    /// <summary>A two-way scheduled service along one connected, paved corridor.</summary>
    public sealed partial class RegionalBusService
    {
        internal const int StopMinutes = 2;
        internal const int BayTravelMinutes = 1;
        private readonly VehiclePath _outbound;
        private readonly VehiclePath _inbound;
        internal int Offset { get; private set; }

        public ulong Id { get; }
        public ulong FromStopId { get; }
        public ulong ToStopId { get; }
        public IReadOnlyList<Vector2> RoadPath => _outbound.Points;
        public IReadOnlyList<Vector2> ReturnRoadPath => _inbound.Points;
        public IReadOnlyList<int> RoadIds { get; }
        public int DurationMinutes { get; private set; }
        public int HeadwayMinutes { get; private set; }
        public bool IsUrban { get; }
        public bool HasPhysicalVehicle { get; }

        private RegionalBusService(ulong from, ulong to, VehiclePath outbound, VehiclePath inbound,
            List<int> roads, float trunkDistance, bool urban, bool physical = true)
        {
            var hash = new StableHash64(from);
            hash.Append("regional-bus");
            hash.Append(to);
            Id = hash.Finalize();
            FromStopId = from;
            ToStopId = to;
            _outbound = outbound;
            _inbound = inbound;
            RoadIds = roads.AsReadOnly();
            IsUrban = urban;
            HasPhysicalVehicle = physical;
            DurationMinutes = Mathf.Max(2, Mathf.CeilToInt(trunkDistance / (urban ? 440f : 680f)) + 1);
            if (physical)
                SetSchedule(Mathf.Max(DurationMinutes, urban ? 4 : 3), 0);
            else
            {
                HeadwayMinutes = Math.Max(20, 2 * (DurationMinutes + StopMinutes));
                Offset = (int)(Id % (uint)HeadwayMinutes);
            }
        }

        internal void SetSchedule(int duration, int offset, int minimumHeadway = 0)
        {
            DurationMinutes = duration;
            HeadwayMinutes = Math.Max(minimumHeadway, 2 * (duration + StopMinutes));
            Offset = offset;
        }

        internal static RegionalBusService TryCreate(RegionalSite from, RegionalSite to, List<Vector2> outbound,
            List<Vector2> inbound, List<int> roads, List<int> outboundRoads, List<int> inboundRoads,
            float longestDistance, bool urban = false)
        {
            if (!RegionalBusVehicleLayout.TryGetBay(from, out var start) ||
                !RegionalBusVehicleLayout.TryGetBay(to, out var end))
                return null;
            return new RegionalBusService(from.Id, to.Id,
                new VehiclePath(start.Exit.PointsXZ, outbound, outboundRoads, end.Entry.PointsXZ),
                new VehiclePath(end.Exit.PointsXZ, inbound, inboundRoads, start.Entry.PointsXZ),
                roads, longestDistance, urban);
        }

        public RegionalBusPose SampleVehicle(double minute)
        {
            if (!HasPhysicalVehicle)
                return default;
            var cycle = Offset + Math.Floor((minute - Offset) / HeadwayMinutes) * HeadwayMinutes;
            var phase = minute - cycle;
            var returnDeparture = DurationMinutes + StopMinutes;
            if (phase < DurationMinutes)
                return Driving(_outbound, phase, ToStopId, cycle);
            if (phase < returnDeparture)
                return Parked(_outbound, ToStopId, FromStopId, cycle + returnDeparture);
            if (phase < returnDeparture + DurationMinutes)
                return Driving(_inbound, phase - returnDeparture, FromStopId, cycle + returnDeparture);
            return Parked(_inbound, FromStopId, ToStopId, cycle + HeadwayMinutes);
        }

        private RegionalBusPose Driving(VehiclePath path, double elapsed, ulong destination, double departure)
        {
            var distance = path.DistanceAt((float)elapsed, DurationMinutes);
            return path.Pose(distance, 0, destination, departure);
        }

        private static RegionalBusPose Parked(VehiclePath path, ulong stop, ulong destination, double departure) =>
            path.Pose(path.Length, stop, destination, departure);

        private sealed class VehiclePath
        {
            private readonly float[] _stations;
            private readonly int[] _roads;
            private readonly float _exitDistance;
            private readonly float _entryDistance;
            public IReadOnlyList<Vector2> Points { get; }
            public float Length => _stations[^1];

            public VehiclePath(IReadOnlyList<Vector2> exit, List<Vector2> trunk, List<int> roadIds,
                IReadOnlyList<Vector2> entry)
            {
                var points = new List<Vector2> { exit[0] };
                var roads = new List<int>();
                Append(exit, points, roads, null);
                var exitStation = points.Count - 1;
                Append(trunk, points, roads, roadIds);
                var entryStation = points.Count - 1;
                Append(entry, points, roads, null);
                Points = points.AsReadOnly();
                _roads = roads.ToArray();
                _stations = new float[points.Count];
                for (var i = 1; i < points.Count; i++)
                    _stations[i] = _stations[i - 1] + Vector2.Distance(points[i - 1], points[i]);
                _exitDistance = _stations[exitStation];
                _entryDistance = _stations[entryStation];
            }

            private static void Append(IReadOnlyList<Vector2> input, List<Vector2> points, List<int> roads,
                List<int> segmentRoads)
            {
                for (var i = 0; i < input.Count; i++)
                {
                    if ((points[^1] - input[i]).sqrMagnitude < 0.0025f)
                        continue;
                    points.Add(input[i]);
                    roads.Add(i > 0 && segmentRoads != null ? segmentRoads[i - 1] : RegionalBusVehicleLayout.BayRoadId);
                }
            }

            public float DistanceAt(float minute, int duration)
            {
                if (minute < BayTravelMinutes)
                {
                    var progress = minute / BayTravelMinutes;
                    return _exitDistance * progress * progress;
                }
                if (minute >= duration - BayTravelMinutes)
                {
                    var remaining = (duration - minute) / BayTravelMinutes;
                    return Mathf.Lerp(Length, _entryDistance, remaining * remaining);
                }
                return Mathf.Lerp(_exitDistance, _entryDistance,
                    Mathf.InverseLerp(BayTravelMinutes, duration - BayTravelMinutes, minute));
            }

            public RegionalBusPose Pose(float distance, ulong stop, ulong destination, double departure)
            {
                var segment = SegmentAt(_stations, distance);
                return new RegionalBusPose(PointAt(distance, segment), HeadingAt(distance), stop, destination,
                    departure, stop != 0, distance, _roads[segment - 1]);
            }

            private static int SegmentAt(float[] stations, float distance)
            {
                var segment = Array.BinarySearch(stations, distance);
                return Mathf.Clamp(segment < 0 ? ~segment : segment, 1, stations.Length - 1);
            }

            private Vector2 PointAt(float distance, int segment) => Vector2.Lerp(Points[segment - 1],
                Points[segment], Mathf.InverseLerp(_stations[segment - 1], _stations[segment], distance));

            private Vector2 HeadingAt(float distance)
            {
                var ahead = Mathf.Min(distance + 1.5f, Length);
                var behind = Mathf.Max(distance - 1.5f, 0f);
                var heading = PointAt(ahead, SegmentAt(_stations, ahead)) - PointAt(behind, SegmentAt(_stations, behind));
                if (heading.sqrMagnitude > 0.0001f)
                    return heading.normalized;
                var segment = SegmentAt(_stations, distance);
                return (Points[segment] - Points[segment - 1]).normalized;
            }
        }

        public bool TryTravel(ulong origin, int readyMinute, out RegionalBusTrip trip)
        {
            trip = default;
            if (readyMinute < 0 || (origin != FromStopId && origin != ToStopId))
                return false;
            var offset = Offset;
            if (origin == ToStopId)
                offset = (offset + DurationMinutes + StopMinutes) % HeadwayMinutes;
            var wait = (offset - readyMinute % HeadwayMinutes + HeadwayMinutes) % HeadwayMinutes;
            var departure = (long)readyMinute + wait;
            var arrival = departure + DurationMinutes;
            if (arrival > int.MaxValue)
                return false;
            trip = new RegionalBusTrip((int)departure, (int)arrival);
            return true;
        }
    }
}
