// Pure rule for keeping a door-link endpoint clear of an internal NavMesh bake-tile border.
//
// WHY. NavMesh.SamplePosition returns the point on the polygon nearest the requested point. When the
// requested endpoint sits on a bake-tile border the returned point can land exactly on the border edge,
// which is shared by two tiles. The engine may then attach the link endpoint to the other tile, where no
// polygon is close enough to join, and the link never becomes traversable. Moving the sampled point a
// little further along its own side of the border puts it clearly inside one tile's polygon.
//
// Kept free of UnityEngine so tools/offline/logic-tests/door-link-border can link and test it. Tile size is
// passed in: the caller resolves it from the active bake profile (tile voxels x voxel size), so this class
// does not duplicate a second source of truth.

using System;

namespace Zombera.Interiors
{
    public static class HouseDoorLinkBorderRules
    {
        /// <summary>Fallback bake-tile side measured in the live world: 256 voxels x 0.35 m = 89.6 m.</summary>
        public const float DefaultTileSizeMeters = 89.6f;

        /// <summary>A sampled endpoint this close to a tile line is treated as sitting on it.</summary>
        public const float BorderToleranceMeters = 0.2f;

        /// <summary>How far past the line the endpoint is pushed. Must exceed the tolerance, or it stays "near".</summary>
        public const float NudgeMeters = 0.3f;

        private const float Epsilon = 0.0001f;

        /// <summary>True when <paramref name="value"/> lies within tolerance of a multiple of the tile side.</summary>
        public static bool IsNearBorder(float value, float tileSizeMeters, float toleranceMeters)
        {
            if (!(tileSizeMeters > 0f) || toleranceMeters < 0f) return false;

            return Math.Abs(value - NearestLine(value, tileSizeMeters)) <= toleranceMeters;
        }

        /// <summary>
        ///     Nudges each coordinate that sits on a tile line to <c>line +/- nudgeMeters</c> on the side the
        ///     endpoint belongs to. <paramref name="awayX"/>/<paramref name="awayZ"/> is the XZ direction from the
        ///     door centre towards this endpoint (outward for the far endpoint, -outward for the near one);
        ///     where that component is ~0 the point's own side of the line decides. Returns false when nothing
        ///     moved, so the caller can keep its original sample untouched.
        /// </summary>
        public static bool TryAdjust(
            float x, float z, float awayX, float awayZ,
            float tileSizeMeters, float toleranceMeters, float nudgeMeters,
            out float adjustedX, out float adjustedZ)
        {
            adjustedX = x;
            adjustedZ = z;
            if (!(tileSizeMeters > 0f) || !(nudgeMeters > toleranceMeters) || toleranceMeters < 0f) return false;

            var moved = false;
            if (IsNearBorder(x, tileSizeMeters, toleranceMeters))
            {
                moved |= TryMoveOffLine(x, tileSizeMeters, awayX, nudgeMeters, out adjustedX);
            }

            if (IsNearBorder(z, tileSizeMeters, toleranceMeters))
            {
                moved |= TryMoveOffLine(z, tileSizeMeters, awayZ, nudgeMeters, out adjustedZ);
            }

            return moved;
        }

        private static bool TryMoveOffLine(
            float value, float tileSizeMeters, float away, float nudgeMeters, out float moved)
        {
            moved = value;
            var side = SideOf(value, NearestLine(value, tileSizeMeters), away);
            if (side == 0) return false;

            moved = NearestLine(value, tileSizeMeters) + side * nudgeMeters;
            return true;
        }

        private static int SideOf(float value, float line, float away)
        {
            if (away > Epsilon) return 1;
            if (away < -Epsilon) return -1;

            var delta = value - line;
            if (delta > Epsilon) return 1;
            if (delta < -Epsilon) return -1;
            return 0;
        }

        private static float NearestLine(float value, float tileSizeMeters) =>
            (float)Math.Round(value / tileSizeMeters) * tileSizeMeters;
    }
}
