// Pure accept/reject rules for a zombie spawn path that only reaches the house the player is inside.
//
// Why this exists: a closed ground-floor door is a carving NavMeshObstacle that owns NO off-mesh link
// (see HouseDoorRuntime.Links.cs, "Closed doors keep their persistent obstacle and own no link"), so a
// closed house is a sealed NavMesh island. The player spawns in their home bedroom, every outdoor spawn
// candidate therefore ends as PathPartial, and waves logged "path=3 ... spawned=0" with zero zombies placed.
//
// The decision is kept here, free of UnityEngine.AI and of ZombieManager, so the rotated-footprint case can be
// exercised by an offline NUnitLite host instead of only in a running editor.

using UnityEngine;

namespace Zombera.Systems
{
    /// <summary>
    ///     The whole accept/reject decision for a spawn-path result, plus the rotated-footprint containment it
    ///     needs. No NavMesh type is referenced, so every rule is testable without a running editor.
    /// </summary>
    public static class SpawnPathEnclosureRules
    {
        /// <summary>
        ///     A complete path is accepted (the original contract). A partial path is accepted only when the TARGET
        ///     is inside a registered house AND the path's last corner is at that same house. Anything else -
        ///     including PathInvalid - is rejected.
        /// </summary>
        public static bool IsAcceptable(bool complete, bool partial, bool targetInHouse,
            bool lastCornerInGrownFootprint)
        {
            if (complete) return true;
            if (!partial) return false;

            return targetInHouse && lastCornerInGrownFootprint;
        }

        /// <summary>
        ///     True when <paramref name="point" /> lies inside a rectangular footprint centred on
        ///     <paramref name="centre" /> (XZ), half-sized by <paramref name="halfExtents" />, rotated by
        ///     <paramref name="yawDegrees" /> about world Y and grown by <paramref name="margin" /> metres on every
        ///     side. A negative margin is treated as zero, matching HomeSpawnExclusion's bounds-plus-margin test.
        /// </summary>
        public static bool ContainsInFootprint(Vector3 point, Vector2 centre, Vector2 halfExtents,
            float yawDegrees, float margin)
        {
            if (halfExtents.x <= 0f || halfExtents.y <= 0f) return false;

            var radians = yawDegrees * Mathf.Deg2Rad;
            var cos = Mathf.Cos(radians);
            var sin = Mathf.Sin(radians);

            var deltaX = point.x - centre.x;
            var deltaZ = point.z - centre.y;

            // Inverse of Unity's yaw rotation (world = R(yaw) * local). Testing in the footprint's own frame
            // keeps a rotated house from being approximated by its larger world AABB, which would accept a
            // corner that is outside the house and outside the margin.
            var localX = deltaX * cos - deltaZ * sin;
            var localZ = deltaX * sin + deltaZ * cos;

            var grow = margin > 0f ? margin : 0f;

            return Mathf.Abs(localX) <= halfExtents.x + grow
                && Mathf.Abs(localZ) <= halfExtents.y + grow;
        }
    }
}
