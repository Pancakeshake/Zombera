#region

using UnityEngine;
using Zombera.Debugging;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     ZombieManager nearby-threat accounting. Extracted from ZombieManager.SpawnPolicy.cs so the spawn
    ///     policy stays under the file-length limit; the cached count is shared by the catch-up path there.
    /// </summary>
    public sealed partial class ZombieManager
    {
        private int ResolveNearbyThreatCount(Vector3 centerPosition, float radius)
        {
            if (radius <= 0f) return 0;

            var now = Time.time;
            var centerDelta = centerPosition - _nearbyThreatCachedCenter;
            centerDelta.y = 0f;
            var centerMovedFar = centerDelta.sqrMagnitude > 4f;
            var radiusChanged = Mathf.Abs(radius - _nearbyThreatCachedRadius) > 0.5f;
            var cacheExpired = now >= _nextNearbyThreatRecountAt;
            var registryChanged = _nearbyThreatCacheVersion != _activeZombieRegistryVersion;

            if (!cacheExpired && !centerMovedFar && !radiusChanged && !registryChanged)
                return _cachedNearbyThreatCount;

            _cachedNearbyThreatCount = CountActiveZombiesNearPosition(centerPosition, radius);
            _nearbyThreatCachedCenter = centerPosition;
            _nearbyThreatCachedRadius = radius;
            _nearbyThreatCacheVersion = _activeZombieRegistryVersion;
            _nextNearbyThreatRecountAt = now + Mathf.Max(0.05f, nearbyThreatRecountIntervalSeconds);

            return _cachedNearbyThreatCount;
        }

        private int CountActiveZombiesNearPosition(Vector3 centerPosition, float radius)
        {
            if (radius <= 0f) return 0;

            // A full sweep of _activeZombies with a transform read per entry, re-run whenever the registry
            // version changes - which every successful spawn does.
            using (PerfTrace.Measure("Zombie: nearby threat recount", this, log: false))
            {
                var radiusSqr = radius * radius;
                var count = 0;
                var cx = centerPosition.x;
                var cz = centerPosition.z;

                foreach (var zombie in _activeZombies)
                {
                    if (zombie == null) continue;

                    var p = zombie.transform.position;
                    var dx = p.x - cx;
                    var dz = p.z - cz;
                    if (dx * dx + dz * dz <= radiusSqr) count++;
                }

                return count;
            }
        }
    }
}
