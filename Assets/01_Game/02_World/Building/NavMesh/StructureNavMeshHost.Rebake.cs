// StructureNavMeshHost.Rebake.cs
// Scope: region-rebake requests and their outcomes for StructureNavMeshHost. Kept out of the lifecycle file
// because this is where the PLAN 5.7 failure rules live and they are easy to get subtly wrong:
//
//   -1 refused      -> keep the carve, retry on the next TileAppliedForGameplay AND on a slow sweep
//   Failed           -> keep the carve, re-request
//   Succeeded        -> remove the carve, raise RebakeSucceededNear for raids
//   Cancelled        -> do nothing (the piece was removed or a newer overlapping request superseded it)
//
// A request is tracked per piece id; a merged region completes every merged id, so the loop simply matches
// ids and the "succeeded near" event fires ONCE per completion.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.NavMeshRegions;

namespace Zombera.World.Building.Navigation
{
    public sealed partial class StructureNavMeshHost
    {
        private StreamingNavMeshTileService ResolveService()
        {
            var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
            if (service == _service) return _service;

            if (_service != null) _service.RegionRebakeCompleted -= HandleRegionRebakeCompleted;
            _service = service;
            if (_service != null) _service.RegionRebakeCompleted += HandleRegionRebakeCompleted;
            return _service;
        }

        private void RequestRebake(PieceLease lease)
        {
            if (lease == null) return;
            if (lease.RegionRequestId >= 0) return;

            var service = ResolveService();
            if (service == null)
            {
                MarkRetry(lease, "no StreamingNavMeshTileService is driving the runtime NavMesh");
                return;
            }

            // The EXPLICIT footprint box, never collider.bounds: that is stale until the physics sync.
            var requestId = service.RequestRegionRebake(
                lease.Footprint.WorldBounds, NavMeshRegionReason.Structure);

            if (requestId < 0)
            {
                MarkRetry(lease, "RequestRegionRebake refused (-1)");
                return;
            }

            lease.RegionRequestId = requestId;
            lease.RetryWanted = false;
            lease.RebakeSettled = false;
            lease.RetryAttempts = 0;

            if (_logLifecycle)
                Debug.Log("[StructureNavMesh] piece#" + lease.StructureId + " rebake requested id=" + requestId,
                    lease.Root);
        }

        private void MarkRetry(PieceLease lease, string reason)
        {
            lease.RegionRequestId = -1;
            lease.RetryAttempts++;

            if (_maxRebakeAttempts > 0 && lease.RetryAttempts >= _maxRebakeAttempts)
            {
                lease.RetryWanted = false;
                if (!lease.FailureLogged)
                {
                    lease.FailureLogged = true;
                    Debug.LogWarning(
                        "[StructureNavMesh] piece#" + lease.StructureId + " gave up after " +
                        lease.RetryAttempts + " region-rebake attempts (" + reason + "); its carve is kept.",
                        lease.Root);
                }

                _hasRetries = AnyRetryWanted();
                return;
            }

            lease.RetryWanted = true;
            lease.NextRetryAt = Time.unscaledTime + Mathf.Max(0.25f, _rebakeRetrySeconds);
            _hasRetries = true;

            if (_logLifecycle)
                Debug.Log("[StructureNavMesh] piece#" + lease.StructureId + " rebake retry " +
                          lease.RetryAttempts + " in " + _rebakeRetrySeconds + "s (" + reason + ")", lease.Root);
        }

        private void RetrySweep(float now)
        {
            foreach (var lease in _leases.Values)
            {
                if (!lease.RetryWanted || lease.RegionRequestId >= 0) continue;
                if (now < lease.NextRetryAt) continue;

                // Clears RetryWanted before re-requesting, so a refusal cannot leave a double entry.
                lease.RetryWanted = false;
                RequestRebake(lease);
            }

            _hasRetries = AnyRetryWanted();
        }

        private void CancelPendingRebake(PieceLease lease)
        {
            var requestId = lease.RegionRequestId;

            // Cleared BEFORE CancelRegionRebake: that call raises RegionRebakeCompleted synchronously and
            // the handler must not treat the cancellation as an outcome of a live request.
            lease.RegionRequestId = -1;
            lease.RetryWanted = false;
            if (requestId < 0) return;

            var service = _service;
            if (service != null && service.IsRegionRebakePending(requestId))
                service.CancelRegionRebake(requestId);
        }

        private void HandleRegionRebakeCompleted(NavMeshRegionResult result)
        {
            var matched = false;

            foreach (var lease in _leases.Values)
            {
                if (lease.RegionRequestId != result.RequestId) continue;

                lease.RegionRequestId = -1;
                matched = true;

                switch (result.Status)
                {
                    case NavMeshRegionStatus.Succeeded:
                        lease.RebakeSettled = true;
                        lease.RetryWanted = false;
                        lease.RetryAttempts = 0;
                        DestroyCarve(lease);
                        break;

                    case NavMeshRegionStatus.Failed:
                        // Keep the carve and ask again; the surface still needs the piece baked away.
                        MarkRetry(lease, string.IsNullOrEmpty(result.FailureReason)
                            ? "region rebake failed"
                            : result.FailureReason);
                        break;

                    default:
                        // Cancelled: a removal landed first or a newer overlapping request won. Retrying here
                        // would resurrect a piece that no longer exists.
                        break;
                }
            }

            if (!matched) return;

            _hasRetries = AnyRetryWanted();
            if (result.Status == NavMeshRegionStatus.Succeeded) FireRebakeSucceededNear(result.Bounds);
        }

        private static void FireRebakeSucceededNear(Bounds bounds)
        {
            var handler = RebakeSucceededNear;
            if (handler == null) return;

            var radius = Mathf.Max(bounds.extents.x, bounds.extents.z) + 2f;
            try
            {
                handler(bounds.center, radius);
            }
            catch (Exception exception)
            {
                // One raid subscriber must not be able to break the NavMesh host that raises this.
                Debug.LogException(exception);
            }
        }
    }
}
