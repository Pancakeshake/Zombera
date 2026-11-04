// Converts a landscaping terrain-edit AABB into a region-rebake request on the one
// StreamingNavMeshTileService that drives the runtime NavMesh.
//
// NEVER THROWS. A missing authority and a refused request (-1) are both normal during
// a world load, so each is logged once and the landscaping job carries on: the terrain
// edit has already been written, and a missed rebake must not take the job down.
using System;
using UnityEngine;
using Zombera.Landscaping;
using Zombera.NavMeshRegions;

namespace Zombera.World.Landscaping
{
    public sealed class LandscapeNavRegionPort : INavRegionPort
    {
        private StreamingNavMeshTileService _service;
        private bool _missingLogged;
        private bool _refusedLogged;

        public void RequestRegionRebake(WorldAabb bounds)
        {
            try
            {
                StreamingNavMeshTileService service = ResolveService();
                if (service == null)
                {
                    LogMissingOnce();
                    return;
                }

                int requestId = service.RequestRegionRebake(ToBounds(bounds),
                                                            NavMeshRegionReason.TerrainEdit);
                if (requestId < 0)
                {
                    LogRefusedOnce();
                }
            }
            catch (Exception exception)
            {
                // A service destroyed between the resolve and the call is a null reference here, and a
                // provider bug must never surface as a landscape job failure.
                LogRefusedOnce(exception);
            }
        }

        private StreamingNavMeshTileService ResolveService()
        {
            if (_service != null && _service.IsDrivingRuntimeNavMesh)
            {
                return _service;
            }

            _service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
            return _service;
        }

        private static Bounds ToBounds(WorldAabb bounds)
        {
            return new Bounds(
                new Vector3((bounds.MinX + bounds.MaxX) * 0.5f,
                            (bounds.MinY + bounds.MaxY) * 0.5f,
                            (bounds.MinZ + bounds.MaxZ) * 0.5f),
                new Vector3(bounds.Width, bounds.Height, bounds.Depth));
        }

        private void LogMissingOnce()
        {
            if (_missingLogged)
            {
                return;
            }

            _missingLogged = true;
            Debug.LogWarning("[Landscaping] No runtime NavMesh authority; terrain edits will not rebake " +
                             "NavMesh. Further misses are not logged.");
        }

        private void LogRefusedOnce(Exception exception = null)
        {
            if (_refusedLogged)
            {
                return;
            }

            _refusedLogged = true;
            string why = exception == null
                ? "the service refused the request (-1)"
                : exception.GetType().Name + ": " + exception.Message;
            Debug.LogWarning("[Landscaping] NavMesh region rebake was not accepted (" + why +
                             "). The terrain edit stands; further refusals are not logged.");
        }
    }
}
