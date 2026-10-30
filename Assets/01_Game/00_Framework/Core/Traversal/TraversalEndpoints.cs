// Traversal endpoint placement and snap validation, all planar in XZ.
using UnityEngine;

namespace Zombera.Traversal
{
    /// <summary>Places a crossing's two endpoints and rejects snaps that are too far or on the wrong side.</summary>
    public static class TraversalEndpoints
    {
        /// <summary>Endpoints sit on opposite sides of the run, ±reach along its normal, at a lateral fraction.</summary>
        public static void ForRun(
            in FenceRun run,
            float lateral01,
            float reach,
            out Vector3 a,
            out Vector3 b)
        {
            var lateral = lateral01 < 0f ? 0f : lateral01 > 1f ? 1f : lateral01;
            var centre = run.Start + ((run.End - run.Start) * lateral);
            var normal = run.Normal;
            a = centre + (normal * reach);
            b = centre - (normal * reach);
        }

        /// <summary>Rejects a snap too far in XZ, a wrong-side sample, or one within 0.5 m of the wall plane.</summary>
        public static bool AcceptSample(
            Vector3 requested,
            Vector3 sampled,
            Vector3 wallPoint,
            Vector3 outwardFromWall,
            float expectedSideSign,
            TraversalTuning tuning)
        {
            var snap = sampled - requested;
            var snapX = snap.x;
            var snapZ = snap.z;
            if ((snapX * snapX) + (snapZ * snapZ) > tuning.MaxSnapDistance * tuning.MaxSnapDistance)
            {
                return false;
            }

            var offset = sampled - wallPoint;
            var planarOutwardX = outwardFromWall.x;
            var planarOutwardZ = outwardFromWall.z;
            var outwardLength = Mathf.Sqrt((planarOutwardX * planarOutwardX) + (planarOutwardZ * planarOutwardZ));
            if (outwardLength < 1e-5f)
            {
                return false;
            }

            var sideDistance = ((offset.x * planarOutwardX) + (offset.z * planarOutwardZ)) / outwardLength;
            if (sideDistance * expectedSideSign <= 0f)
            {
                return false;
            }

            return Mathf.Abs(sideDistance) >= 0.5f;
        }

        /// <summary>Rejects a pair whose two sides differ in height by more than the tuning limit.</summary>
        public static bool AcceptPair(Vector3 a, Vector3 b, TraversalTuning tuning)
        {
            return Mathf.Abs(a.y - b.y) <= tuning.MaxSideHeightDifference;
        }
    }
}
