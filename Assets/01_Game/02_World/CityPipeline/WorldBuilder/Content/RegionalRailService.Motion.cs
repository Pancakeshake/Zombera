using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public readonly struct RegionalTrainPose
    {
        public Vector3 Position { get; }
        public Vector3 Forward { get; }
        public Vector2 ForwardXZ { get; }
        public ulong StationId { get; }
        public ulong DestinationStationId { get; }
        public bool DoorsOpen => StationId != 0;
        public double NextDepartureMinute { get; }
        public float DistanceMeters { get; }

        internal RegionalTrainPose(Vector3 position, Vector3 forward, Vector2 direction, ulong station, ulong destination,
            double departure, float distance)
        {
            Position = position;
            Forward = forward;
            ForwardXZ = direction;
            StationId = station;
            DestinationStationId = destination;
            NextDepartureMinute = departure;
            DistanceMeters = distance;
        }
    }

    // A double-ended railcar keeps the same body orientation when the driving cab changes.
    public sealed partial class RegionalRailService
    {
        private const int DwellMinutes = 4;
        private readonly float[] _stations;
        private int DepartureOffset => (int)(Id % (uint)HeadwayMinutes);
        public IReadOnlyList<Vector3> TrackCenterline { get; }
        public bool HasPhysicalVehicle => TrackCenterline?.Count == TrackPath.Count &&
            FromAccess.ApproachPath is { Count: >= 2 } && ToAccess.ApproachPath is { Count: >= 2 };

        public RegionalTrainPose SampleVehicle(double minute)
        {
            if (!HasPhysicalVehicle || double.IsNaN(minute) || double.IsInfinity(minute))
                return default;
            var cycle = DepartureOffset + Math.Floor((minute - DepartureOffset) / HeadwayMinutes) * HeadwayMinutes;
            var elapsed = minute - cycle;
            var returnDeparture = DurationMinutes + DwellMinutes;
            var length = _stations[^1];
            if (elapsed < DurationMinutes)
                return Pose(length * Progress(elapsed), false, 0, cycle);
            if (elapsed < returnDeparture)
                return Pose(length, true, ToStationId, cycle + returnDeparture);
            if (elapsed < returnDeparture + DurationMinutes)
                return Pose(length * (1f - Progress(elapsed - returnDeparture)), true, 0, cycle + returnDeparture);
            return Pose(0f, false, FromStationId, cycle + HeadwayMinutes);
        }

        private float Progress(double elapsed) => Mathf.SmoothStep(0f, 1f, (float)(elapsed / DurationMinutes));

        private RegionalTrainPose Pose(float distance, bool reverse, ulong station, double departure)
        {
            var nose = TrackPoint(Mathf.Min(distance + 3f, _stations[^1]));
            var tail = TrackPoint(Mathf.Max(distance - 3f, 0f));
            var forward = (nose - tail).normalized;
            var direction = new Vector2(forward.x, forward.z).normalized * (reverse ? -1f : 1f);
            return new RegionalTrainPose(TrackPoint(distance), forward, direction, station,
                reverse ? FromStationId : ToStationId, departure, distance);
        }

        private Vector3 TrackPoint(float station)
        {
            var search = Array.BinarySearch(_stations, station);
            var segment = Mathf.Clamp(search < 0 ? ~search : search, 1, _stations.Length - 1);
            var progress = Mathf.InverseLerp(_stations[segment - 1], _stations[segment], station);
            return Vector3.Lerp(TrackCenterline[segment - 1], TrackCenterline[segment], progress);
        }
    }
}
