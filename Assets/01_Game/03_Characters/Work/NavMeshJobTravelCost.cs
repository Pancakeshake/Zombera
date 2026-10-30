// Runtime NavMesh travel cost for the jobs board: one reused NavMeshPath, one corner buffer, a 10 s
// per-(worker, target) cache and at most two path solves per scheduler tick. Beyond the budget it answers
// with straight-line distance and leaves the cache untouched, so the fallback never sticks.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Jobs;

namespace Zombera.Characters.Work
{
    public sealed class NavMeshJobTravelCost : IJobTravelCost
    {
        private const float CacheSeconds = 10f;
        private const float SampleRadius = 2f;
        private const float MetersPerSecond = 3.5f;
        private const int MaxPathsPerSchedulerTick = 2;
        private const int CornerCapacity = 128;
        private const int CacheClearThreshold = 512;

        private readonly NavMeshPath _path = new NavMeshPath();
        private readonly Vector3[] _corners = new Vector3[CornerCapacity];
        private readonly Dictionary<TravelKey, CacheEntry> _cache = new();

        private int _pathsThisTick;

        public int PathsThisTick => _pathsThisTick;

        public void BeginSchedulerTick()
        {
            _pathsThisTick = 0;
            if (_cache.Count > CacheClearThreshold)
            {
                _cache.Clear();
            }
        }

        public TravelEstimate Estimate(long workerId, JobVec2 from, JobVec2 to)
        {
            var key = new TravelKey(workerId, to.X, to.Z);
            var now = Time.unscaledTime;
            if (_cache.TryGetValue(key, out var cached) && now - cached.CachedAt < CacheSeconds)
            {
                return cached.Estimate;
            }

            if (_pathsThisTick >= MaxPathsPerSchedulerTick)
            {
                return StraightLine(in from, in to, true);
            }

            _pathsThisTick++;
            var estimate = CalculatePath(in from, in to);
            _cache[key] = new CacheEntry(now, estimate);
            return estimate;
        }

        private TravelEstimate CalculatePath(in JobVec2 from, in JobVec2 to)
        {
            if (!TrySample(in from, out var start) || !TrySample(in to, out var end))
            {
                return StraightLine(in from, in to, true);
            }

            if (!NavMesh.CalculatePath(start, end, NavMesh.AllAreas, _path) ||
                _path.status != NavMeshPathStatus.PathComplete)
            {
                return TravelEstimate.Unreachable;
            }

            var count = _path.GetCornersNonAlloc(_corners);
            if (count <= 1)
            {
                return new TravelEstimate(0f, 0f, true);
            }

            var meters = 0f;
            for (var i = 1; i < count; i++)
            {
                var dx = _corners[i].x - _corners[i - 1].x;
                var dz = _corners[i].z - _corners[i - 1].z;
                meters += Mathf.Sqrt((dx * dx) + (dz * dz));
            }

            return new TravelEstimate(meters, meters / MetersPerSecond, true);
        }

        private static bool TrySample(in JobVec2 point, out Vector3 sampled)
        {
            var probe = new Vector3(point.X, 0f, point.Z);
            if (NavMesh.SamplePosition(probe, out var hit, SampleRadius, NavMesh.AllAreas))
            {
                sampled = hit.position;
                return true;
            }

            sampled = probe;
            return false;
        }

        private static TravelEstimate StraightLine(in JobVec2 from, in JobVec2 to, bool reachable)
        {
            var meters = from.Distance(to);
            return new TravelEstimate(meters, meters / MetersPerSecond, reachable);
        }

        private readonly struct TravelKey : System.IEquatable<TravelKey>
        {
            private readonly long _workerId;
            private readonly int _xHalfMeters;
            private readonly int _zHalfMeters;

            public TravelKey(long workerId, float x, float z)
            {
                _workerId = workerId;
                _xHalfMeters = Mathf.RoundToInt(x * 2f);
                _zHalfMeters = Mathf.RoundToInt(z * 2f);
            }

            public bool Equals(TravelKey other) =>
                _workerId == other._workerId &&
                _xHalfMeters == other._xHalfMeters &&
                _zHalfMeters == other._zHalfMeters;

            public override bool Equals(object obj) => obj is TravelKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = _workerId.GetHashCode();
                    hash = (hash * 397) ^ _xHalfMeters;
                    return (hash * 397) ^ _zHalfMeters;
                }
            }
        }

        private readonly struct CacheEntry
        {
            public readonly float CachedAt;
            public readonly TravelEstimate Estimate;

            public CacheEntry(float cachedAt, TravelEstimate estimate)
            {
                CachedAt = cachedAt;
                Estimate = estimate;
            }
        }
    }
}
