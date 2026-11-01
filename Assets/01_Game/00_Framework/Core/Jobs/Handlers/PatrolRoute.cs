// Patrol route data: up to 12 waypoints, each with a dwell time, plus a closed flag and worker cap.
// Creation validates and clamps; a route with 0 or more than 12 waypoints is refused, never thrown.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs.Handlers
{
    public readonly struct PatrolWaypoint
    {
        public const float MinDwellMinutes = 0.25f;

        public JobVec2 Point { get; }

        public float DwellMinutes { get; }

        public PatrolWaypoint(JobVec2 point, float dwellMinutes)
        {
            Point = point;
            DwellMinutes = ClampDwell(dwellMinutes);
        }

        public PatrolWaypoint(float x, float z, float dwellMinutes)
            : this(new JobVec2(x, z), dwellMinutes)
        {
        }

        public static float ClampDwell(float minutes)
        {
            if (float.IsNaN(minutes) || float.IsInfinity(minutes) || minutes < MinDwellMinutes)
            {
                return MinDwellMinutes;
            }

            return minutes;
        }
    }

    public sealed class PatrolRoute
    {
        public const int MaxWaypoints = 12;
        public const float ArrivalRadius = 0.75f;
        public const int MaxWorkersLimit = 8;

        private readonly PatrolWaypoint[] _waypoints;

        private PatrolRoute(
            long id,
            PatrolWaypoint[] waypoints,
            bool closed,
            int maxWorkers)
        {
            Id = id;
            _waypoints = waypoints;
            Closed = closed;
            MaxWorkers = ClampWorkers(maxWorkers);
        }

        public long Id { get; }

        public bool Closed { get; }

        public int MaxWorkers { get; }

        public int WaypointCount => _waypoints.Length;

        public PatrolWaypoint WaypointAt(int index)
        {
            if ((uint)index >= (uint)_waypoints.Length)
            {
                return default;
            }

            return _waypoints[index];
        }

        public static bool TryCreate(
            long id,
            IReadOnlyList<PatrolWaypoint> waypoints,
            bool closed,
            int maxWorkers,
            out PatrolRoute route)
        {
            route = null;
            if (id <= 0L || waypoints == null || waypoints.Count == 0 || waypoints.Count > MaxWaypoints)
            {
                return false;
            }

            var copy = new PatrolWaypoint[waypoints.Count];
            for (var i = 0; i < copy.Length; i++)
            {
                var point = waypoints[i].Point;
                if (!IsFinite(point.X) || !IsFinite(point.Z))
                {
                    return false;
                }

                copy[i] = new PatrolWaypoint(point, waypoints[i].DwellMinutes);
            }

            route = new PatrolRoute(id, copy, closed, maxWorkers);
            return true;
        }

        public static PatrolRoute Single(long id, JobVec2 point)
        {
            var waypoint = new PatrolWaypoint(point, PatrolWaypoint.MinDwellMinutes);
            return TryCreate(id, new[] { waypoint }, false, 1, out var route)
                ? route
                : new PatrolRoute(id, new[] { waypoint }, false, 1);
        }

        public static int ClampWorkers(int maxWorkers)
        {
            if (maxWorkers < 1)
            {
                return 1;
            }

            return maxWorkers > MaxWorkersLimit ? MaxWorkersLimit : maxWorkers;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
