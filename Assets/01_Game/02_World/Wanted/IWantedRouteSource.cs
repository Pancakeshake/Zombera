// The route-distance seam of the wanted host. LIVE has no Traffic system, so the host starts with this
// null: the pure core then falls back to straight-line distance. WantedTrafficRouteSource (the separate
// w3a-traffic patch, applied after grandplan's Traffic lands) supplies the road-aware implementation.
using UnityEngine;

namespace Zombera.Wanted.Host
{
    public interface IWantedRouteSource
    {
        /// <summary>Road distance in metres between two XZ points, or false when no route exists.</summary>
        bool TryMeasureRoute(Vector3 from, Vector3 to, out float meters);
    }
}
