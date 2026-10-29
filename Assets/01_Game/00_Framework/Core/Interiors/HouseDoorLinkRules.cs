// Pure rules for the door NavMesh link: where its endpoints sit relative to the opening and when a door
// should own one. Kept free of UnityEngine.AI so tools/offline/house-tests/doors can link and test it;
// the runtime does the sampling and the NavMeshLinkInstance handle bookkeeping.

using UnityEngine;

namespace Zombera.Interiors
{
    public static class HouseDoorLinkRules
    {
        /// <summary>Each endpoint sits this far either side of the door centre — inside each room.</summary>
        public const float ReachMeters = 0.75f;

        /// <summary>NavMesh.SamplePosition radius for each endpoint.</summary>
        public const float SnapRadiusMeters = 0.6f;

        public const float WidthMeters = 0.9f;

        /// <summary>Unity's "no cost change" value for NavMeshLinkData.costModifier.</summary>
        public const float NeutralCostModifier = -1f;

        /// <summary>Unity's built-in Walkable area is index 0.</summary>
        public const int WalkableAreaIndex = 0;

        /// <summary>
        ///     start = centre − outward × reach, end = centre + outward × reach. The outward vector is
        ///     flattened to XZ first; a degenerate vector falls back to +Z so the maths never returns NaNs.
        /// </summary>
        public static void Endpoints(Vector3 center, Vector3 outward, out Vector3 start, out Vector3 end)
        {
            var direction = new Vector3(outward.x, 0f, outward.z);
            direction = direction.sqrMagnitude > 0.000001f ? direction.normalized : Vector3.forward;

            start = center - direction * ReachMeters;
            end = center + direction * ReachMeters;
        }

        /// <summary>Open means link on; closed, or either side off the NavMesh, means no link.</summary>
        public static bool ShouldLink(bool open, bool startOnNavMesh, bool endOnNavMesh) =>
            open && startOnNavMesh && endOnNavMesh;
    }
}
