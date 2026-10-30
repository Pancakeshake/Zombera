// WantedTrafficRouteSource: the road-distance adapter for the wanted host. Delivered by the separate
// w3a-traffic patch (artifacts/wanted/w3/w3a-traffic.diff) and applied only after grandplan's Traffic lands:
// LIVE has no TrafficSystem.Active / RouteLengthMeters, so the main w3a stack must not reference this file.
// TrafficSystem.RouteLengthMeters returns -1 when the live lane graph has no route; the core then falls back.
using UnityEngine;
using Zombera.World.Traffic;

namespace Zombera.Wanted.Host
{
    public sealed class WantedTrafficRouteSource : IWantedRouteSource
    {
        private readonly TrafficRoute _scratch = new(64);

        public bool TryMeasureRoute(Vector3 from, Vector3 to, out float meters)
        {
            meters = -1f;
            TrafficSystem traffic = TrafficSystem.Active;
            if (traffic == null) return false;

            meters = traffic.RouteLengthMeters(from, to, _scratch);
            return meters >= 0f;
        }
    }
}
