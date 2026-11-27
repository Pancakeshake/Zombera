using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public readonly struct RegionalFerryTrip
    {
        public ulong FromLandingId { get; }
        public ulong ToLandingId { get; }
        public int DepartureMinute { get; }
        public int ArrivalMinute { get; }

        internal RegionalFerryTrip(ulong from, ulong to, int departure, int arrival)
        {
            FromLandingId = from;
            ToLandingId = to;
            DepartureMinute = departure;
            ArrivalMinute = arrival;
        }
    }

    /// <summary>A deterministic shuttle between two generated landings, using world-clock minutes.</summary>
    public sealed class RegionalFerryService
    {
        public ulong Id { get; }
        public ulong FromLandingId { get; }
        public ulong ToLandingId { get; }
        public IReadOnlyList<Vector2> WaterPath { get; }
        public int DurationMinutes { get; }
        private readonly float[] _stations;
        public int TurnaroundMinutes => 5;
        public int DepartureIntervalMinutes => 2 * (DurationMinutes + TurnaroundMinutes);

        internal RegionalFerryService(ulong id, ulong fromLanding, ulong toLanding, IReadOnlyList<Vector2> path)
        {
            Id = id;
            FromLandingId = fromLanding;
            ToLandingId = toLanding;
            WaterPath = new List<Vector2>(path).AsReadOnly();
            _stations = new float[WaterPath.Count];
            for (var i = 1; i < WaterPath.Count; i++)
                _stations[i] = _stations[i - 1] + Vector2.Distance(WaterPath[i - 1], WaterPath[i]);
            DurationMinutes = Mathf.Max(2, Mathf.CeilToInt(_stations[^1] / 240f));
        }

        public RegionalFerryBoatPose SampleBoat(double minute)
        {
            minute = double.IsNaN(minute) || double.IsInfinity(minute) ? 0d : Math.Max(0d, minute);
            var cycleStart = Math.Floor(minute / DepartureIntervalMinutes) * DepartureIntervalMinutes;
            var phase = minute - cycleStart;
            var returnAt = DurationMinutes + TurnaroundMinutes;
            if (phase < DurationMinutes)
                return SampleSailing(phase, true, cycleStart + returnAt);
            if (phase < returnAt)
                return SampleDock(false, cycleStart + returnAt);
            if (phase < returnAt + DurationMinutes)
                return SampleSailing(phase - returnAt, false, cycleStart + DepartureIntervalMinutes);
            return SampleDock(true, cycleStart + DepartureIntervalMinutes);
        }

        private RegionalFerryBoatPose SampleDock(bool atOrigin, double departure)
        {
            var direction = atOrigin ? WaterPath[1] - WaterPath[0] : WaterPath[^2] - WaterPath[^1];
            return new RegionalFerryBoatPose(atOrigin ? WaterPath[0] : WaterPath[^1], direction.normalized,
                atOrigin ? FromLandingId : ToLandingId, atOrigin ? ToLandingId : FromLandingId, departure);
        }

        private RegionalFerryBoatPose SampleSailing(double passed, bool outbound, double nextDeparture)
        {
            var progress = (float)(passed / DurationMinutes);
            var distance = _stations[^1] * (outbound ? progress : 1f - progress);
            var point = PointAt(distance);
            var tangent = PointAt(distance + 3f) - PointAt(distance - 3f);
            return new RegionalFerryBoatPose(point, (outbound ? tangent : -tangent).normalized, 0,
                outbound ? ToLandingId : FromLandingId, nextDeparture);
        }

        private Vector2 PointAt(float distance)
        {
            if (distance <= 0f)
                return WaterPath[0];
            for (var i = 1; i < _stations.Length; i++)
            {
                if (_stations[i] < distance)
                    continue;
                var run = _stations[i] - _stations[i - 1];
                if (run > 0.0001f)
                    return Vector2.Lerp(WaterPath[i - 1], WaterPath[i], (distance - _stations[i - 1]) / run);
            }
            return WaterPath[^1];
        }
        public bool TryTravel(ulong originLandingId, int readyMinute, out RegionalFerryTrip trip)
        {
            trip = default;
            if (readyMinute < 0 || (originLandingId != FromLandingId && originLandingId != ToLandingId))
                return false;
            var outbound = originLandingId == FromLandingId;
            var firstDeparture = outbound ? 0 : DurationMinutes + TurnaroundMinutes;
            var passed = Math.Max(0L, (long)readyMinute - firstDeparture);
            var cadence = DepartureIntervalMinutes;
            var departure = firstDeparture + (passed + cadence - 1) / cadence * cadence;
            var arrival = departure + DurationMinutes;
            if (arrival > int.MaxValue)
                return false;
            trip = new RegionalFerryTrip(originLandingId, outbound ? ToLandingId : FromLandingId,
                (int)departure, (int)arrival);
            return true;
        }
    }

    /// <summary>Builds timetable services only from a pair of matching, reciprocal generated landings.</summary>
    public static class RegionalFerryPlanner
    {
        public static IReadOnlyList<RegionalFerryService> BuildServices(IReadOnlyList<RegionalSite> sites)
        {
            var landings = new List<(RegionalSite Site, RegionalAccess Sailing)>();
            if (sites == null)
                return Array.Empty<RegionalFerryService>();
            foreach (var site in sites)
            {
                if (site?.Kind != RegionalSiteKind.FerryLanding)
                    continue;
                var sailing = FerryAccess(site, "FerryRoute");
                if (sailing != null && FerryAccess(site, "FootPath") != null)
                    landings.Add((site, sailing));
            }
            landings.Sort((a, b) => a.Site.Id.CompareTo(b.Site.Id));
            var result = new List<RegionalFerryService>(landings.Count / 2);
            AddFerryServices(landings, result);
            return result.AsReadOnly();
        }

        private static void AddFerryServices(List<(RegionalSite Site, RegionalAccess Sailing)> landings,
            List<RegionalFerryService> result)
        {
            for (var i = 0; i < landings.Count; i++)
            for (var j = i + 1; j < landings.Count; j++)
            {
                var a = landings[i];
                var b = landings[j];
                if (a.Site.Id == b.Site.Id || !ReversesPath(a.Sailing.PointsXZ, b.Sailing.PointsXZ))
                    continue;
                var hash = new StableHash64(a.Site.Id);
                hash.Append("regional-ferry");
                hash.Append(b.Site.Id);
                result.Add(new RegionalFerryService(hash.Finalize(), a.Site.Id, b.Site.Id, a.Sailing.PointsXZ));
            }
        }

        private static bool ReversesPath(IReadOnlyList<Vector2> a, IReadOnlyList<Vector2> b)
        {
            if (a.Count != b.Count || (a[0] - a[^1]).sqrMagnitude < 1f)
                return false;
            for (var i = 0; i < a.Count; i++)
                if ((a[i] - b[b.Count - 1 - i]).sqrMagnitude > 0.001f)
                    return false;
            return true;
        }

        private static RegionalAccess FerryAccess(RegionalSite site, string kind)
        {
            if (site.Access == null)
                return null;
            foreach (var access in site.Access)
                if (access?.Kind == kind && access.PointsXZ is { Count: >= 2 })
                    return access;
            return null;
        }
    }
}
