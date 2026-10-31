// Pure inclusion, binning and bounds rules for the activation-independent NavMesh blocker registry.
//
// WHY THIS EXISTS. A tile's layer-7 blocker set was decided by Physics.OverlapBoxNonAlloc alone, and physics only
// sees ACTIVE, ENABLED colliders. Three things remove a real blocker from that view while its geometry still
// exists: WorldTileContentIndex / WorldTileContentStreamer SetActive(false) on whole content roots (c2 measured
// 34 of 143 tiles losing sources after a build), FenceProxyManager disabling every fence collider beyond 130 m,
// and a terrain that was streamed off. A rebake from that view bakes the blocker away even though nothing moved.
//
// The fix is a per-tile registry of the blockers the WORLD BUILDER indexed, binned by their COMPUTED world
// bounds, unioned with the live physics query at bake time. This file is the part of that registry that is a
// decision rather than a Unity call: which colliders count, which tile bins a bounds touches, what world AABB a
// local box becomes under a transform, and how two id sets union. Every method takes primitives, so all of it
// runs in the offline NUnitLite host (artifacts/navmesh-fix/stage-c5/tests) without a scene, a NavMesh or an
// editor.
//
// WHY ACTIVATION IS NOT AN INPUT. "Inactive" is exactly the state the registry exists to see through. A collider
// on an inactive GameObject still reports its own `enabled` flag, and its world bounds are still computable from
// its transform and mesh, so the two facts the rule needs are available without asking the object whether it is
// active. Encoding activation here would re-create the bug in a new place.
//
// WHY enabled == false IS NOT "REMOVED" BY ITSELF. StructureNavMeshHost.TrackBroken breaches a player piece with
// `ApplyBlockerColliders(lease, false)` -> `collider.enabled = false`, and Base Building's file is deliberately
// not changed by this work. So a disabled collider normally means "removed by a breach". FenceProxyGroup.SetFar
// produces the SAME flag at 130 m, which is not a removal at all. The caller answers that one narrow question
// (FenceProxyManager.IsLodDisabled) and this rule trusts it: enabled OR lod-disabled is a blocker.

using System;

namespace Zombera.World
{
    /// <summary>
    ///     The pure half of the NavMesh blocker registry: inclusion, tile binning, computed world bounds and the
    ///     union of the registry and the live physics query.
    /// </summary>
    /// <remarks>
    ///     No <c>UnityEngine.AI</c>, no <c>UnityEditor</c>, and no Unity types at all - the caller converts a
    ///     <c>Matrix4x4</c> to the 16 floats this file reads, so a transform mistake is testable offline instead
    ///     of only visible as a wrong NavMesh in a 1.8 GB scene.
    /// </remarks>
    public static class NavMeshBlockerRegistryRules
    {
        /// <summary>
        ///     Largest number of tile bins ONE collider may contribute to. A fence panel touches one or two; a
        ///     bridge touches a handful. The cap only exists so a broken mesh AABB (NaN/sentinel bounds on a kit
        ///     mesh) cannot make the registry allocate millions of list entries before anyone notices.
        /// </summary>
        public const int MaxBinsPerCollider = 4096;

        /// <summary>
        ///     True when a collider is a blocker for the bake right now.
        /// </summary>
        /// <param name="alive">False for a destroyed collider: the registry holds a Unity object reference.</param>
        /// <param name="onBlockerLayer">Current layer test, not the layer at registry-build time.</param>
        /// <param name="isTrigger">Triggers are never blockers, exactly as QueryTriggerInteraction.Ignore means.</param>
        /// <param name="enabled">The collider's own flag. Deliberately ignores gameObject.activeInHierarchy.</param>
        /// <param name="lodDisabled">
        ///     True only when <c>FenceProxyManager</c> disabled this collider for distance LOD. A breach sets
        ///     <paramref name="enabled" /> false and this false, and stays excluded.
        /// </param>
        public static bool IsIncluded(
            bool alive, bool onBlockerLayer, bool isTrigger, bool enabled, bool lodDisabled)
        {
            if (!alive || !onBlockerLayer || isTrigger) return false;
            return enabled || lodDisabled;
        }

        /// <summary>
        ///     Inclusive AABB overlap. Touching counts as intersecting, so a collider exactly on a bake bound is
        ///     still baked rather than dropped by a float hair.
        /// </summary>
        public static bool Intersects(
            float aMinX, float aMinY, float aMinZ, float aMaxX, float aMaxY, float aMaxZ,
            float bMinX, float bMinY, float bMinZ, float bMaxX, float bMaxY, float bMaxZ)
        {
            return aMinX <= bMaxX && aMaxX >= bMinX
                   && aMinY <= bMaxY && aMaxY >= bMinY
                   && aMinZ <= bMaxZ && aMaxZ >= bMinZ;
        }

        /// <summary>
        ///     The inclusive tile-coordinate range a collider's XZ bounds touch, with the bake padding applied.
        /// </summary>
        /// <remarks>
        ///     THE PADDING IS THE SEAM RULE. A bake volume is the tile rect grown by
        ///     <c>NavMeshTileBoundsPadding</c> (16 m), so a collider 10 m outside a tile is inside that tile's bake
        ///     bounds and must be in its bin. Growing the bounds by the same padding before flooring is what puts
        ///     a near-seam collider in BOTH neighbours' bins - one bin would lose it from one of the two bakes.
        ///     THE LOWER EDGE IS CLOSED. A bound that sits exactly on a tile boundary is inside the tile BELOW as
        ///     well, because that tile's padded limit is that boundary and the live overlap query counts a touch
        ///     as overlap. Flooring alone put such a bound one tile too high: the measured PlanEdge boxes at
        ///     x == 1016.00 (tile 0's padded limit) were binned in tile 1 only, so tile (0,1) never offered them
        ///     to a rebake. Only the lower edge needs the extra tile; the upper edge already floors
        ///     <c>max + padding</c>, which is the closed condition.
        /// </remarks>
        /// <param name="tileSizeMeters">Tile side. Not positive means "no bins", reported as 0,0.</param>
        /// <param name="paddingMeters">Bake padding; negative is treated as zero.</param>
        public static void TileSpan(
            float minX, float maxX, float minZ, float maxZ,
            float originX, float originZ, float tileSizeMeters, float paddingMeters,
            out int minTileX, out int maxTileX, out int minTileZ, out int maxTileZ)
        {
            minTileX = 0;
            maxTileX = 0;
            minTileZ = 0;
            maxTileZ = 0;

            if (!(tileSizeMeters > 0f)) return;
            if (!IsFinite(minX) || !IsFinite(maxX) || !IsFinite(minZ) || !IsFinite(maxZ)
                || !IsFinite(originX) || !IsFinite(originZ))
            {
                return;
            }

            var padding = paddingMeters > 0f ? paddingMeters : 0f;
            minTileX = FloorToTileOnLowerEdge(minX - padding, originX, tileSizeMeters);
            maxTileX = FloorToTile(maxX + padding, originX, tileSizeMeters);
            minTileZ = FloorToTileOnLowerEdge(minZ - padding, originZ, tileSizeMeters);
            maxTileZ = FloorToTile(maxZ + padding, originZ, tileSizeMeters);
        }

        /// <summary>
        ///     World AABB of a local box (centre + extents) through a 4x4 matrix.
        /// </summary>
        /// <remarks>
        ///     A rotated box's world AABB is NOT <c>center +/- extents</c>: it is the min/max of its eight
        ///     transformed corners. Getting that wrong is silent - the box still lands in a plausible place - and
        ///     only shows up as a blocker missing from the tile it should have been baked into.
        /// </remarks>
        /// <param name="matrix16">
        ///     <c>Matrix4x4</c>'s own column-major order: <c>m[0]=m00, m[1]=m10, m[4]=m01, m[12]=m03</c>. A short or
        ///     null array is treated as identity so the caller cannot get a zero-size bounds by accident.
        /// </param>
        public static void TransformLocalBoxAabb(
            float centerX, float centerY, float centerZ,
            float extentsX, float extentsY, float extentsZ,
            float[] matrix16,
            out float minX, out float minY, out float minZ,
            out float maxX, out float maxY, out float maxZ)
        {
            // Identity is the fallback: a missing matrix still produces the box's own local AABB (the corners carry
            // the centre) instead of a point at the origin, so a caller bug shows up as "unrotated" and not
            // "no blocker".
            var m00 = 1f; var m10 = 0f; var m20 = 0f;
            var m01 = 0f; var m11 = 1f; var m21 = 0f;
            var m02 = 0f; var m12 = 0f; var m22 = 1f;
            var m03 = 0f; var m13 = 0f; var m23 = 0f;

            if (matrix16 != null && matrix16.Length >= 16)
            {
                m00 = matrix16[0]; m10 = matrix16[1]; m20 = matrix16[2];
                m01 = matrix16[4]; m11 = matrix16[5]; m21 = matrix16[6];
                m02 = matrix16[8]; m12 = matrix16[9]; m22 = matrix16[10];
                m03 = matrix16[12]; m13 = matrix16[13]; m23 = matrix16[14];
            }

            var aabb = new WorldAabb();
            aabb.Reset();

            for (var corner = 0; corner < 8; corner++)
            {
                var localX = centerX + ((corner & 1) == 0 ? -extentsX : extentsX);
                var localY = centerY + ((corner & 2) == 0 ? -extentsY : extentsY);
                var localZ = centerZ + ((corner & 4) == 0 ? -extentsZ : extentsZ);

                aabb.Include(
                    m00 * localX + m01 * localY + m02 * localZ + m03,
                    m10 * localX + m11 * localY + m12 * localZ + m13,
                    m20 * localX + m21 * localY + m22 * localZ + m23);
            }

            minX = aabb.MinX;
            minY = aabb.MinY;
            minZ = aabb.MinZ;
            maxX = aabb.MaxX;
            maxY = aabb.MaxY;
            maxZ = aabb.MaxZ;
        }

        /// <summary>
        ///     Merges two id segments into <paramref name="destination" /> as a sorted, duplicate-free set.
        /// </summary>
        /// <remarks>
        ///     THE REFERENCE SEMANTICS OF "REGISTRY UNION LIVE QUERY". The bake must emit each collider once even
        ///     when the registry and the physics query both found it, and the result must not depend on the order
        ///     physics happened to return. The Unity side uses a HashSet for O(1) membership in the per-tile hot
        ///     path - the same set, just without the sort - and this is the definition the offline test pins.
        ///     Both segments are sorted IN PLACE, so the caller must not need their original order afterwards.
        /// </remarks>
        public static int UnionSorted(
            int[] first, int firstCount, int[] second, int secondCount, int[] destination)
        {
            if (destination == null || destination.Length == 0) return 0;

            firstCount = ClampCount(firstCount, first);
            secondCount = ClampCount(secondCount, second);

            if (firstCount > 1) Array.Sort(first, 0, firstCount);
            if (secondCount > 1) Array.Sort(second, 0, secondCount);

            var write = 0;
            var i = 0;
            var j = 0;
            while (i < firstCount && j < secondCount)
            {
                var value = first[i] <= second[j] ? first[i++] : second[j++];
                write = AppendDistinct(destination, write, value);
            }

            while (i < firstCount) write = AppendDistinct(destination, write, first[i++]);
            while (j < secondCount) write = AppendDistinct(destination, write, second[j++]);

            return write;
        }

        /// <summary>Appends one value when it differs from the previous one and the destination has room.</summary>
        private static int AppendDistinct(int[] destination, int write, int value)
        {
            if (write > 0 && destination[write - 1] == value) return write;
            if (write >= destination.Length) return write;

            destination[write] = value;
            return write + 1;
        }

        /// <summary>Min/max accumulator for the eight transformed corners.</summary>
        /// <remarks>
        ///     A struct with methods rather than six ref locals: the corner loop then reads as one call and the
        ///     six comparisons live in one small method instead of inflating the public entry point's complexity.
        /// </remarks>
        private struct WorldAabb
        {
            public float MinX;
            public float MinY;
            public float MinZ;
            public float MaxX;
            public float MaxY;
            public float MaxZ;

            public void Reset()
            {
                MinX = MinY = MinZ = float.PositiveInfinity;
                MaxX = MaxY = MaxZ = float.NegativeInfinity;
            }

            public void Include(float x, float y, float z)
            {
                if (x < MinX) MinX = x;
                if (x > MaxX) MaxX = x;
                if (y < MinY) MinY = y;
                if (y > MaxY) MaxY = y;
                if (z < MinZ) MinZ = z;
                if (z > MaxZ) MaxZ = z;
            }
        }

        private static int ClampCount(int count, int[] values)
        {
            if (values == null || count <= 0) return 0;
            return count <= values.Length ? count : values.Length;
        }

        private static int FloorToTile(float value, float origin, float tileSize)
        {
            var tile = Math.Floor((value - origin) / (double)tileSize);

            // Clamped so an absurd bound cannot overflow the int cast or make the caller's bin loop spin for
            // billions of entries. Real tile coordinates are far inside this range (a 1 km grid over 12 km).
            if (tile < -1000000d) return -1000000;
            if (tile > 1000000d) return 1000000;
            return (int)tile;
        }

        /// <summary>
        ///     <see cref="FloorToTile" /> for the LOWER edge of a padded bound: one tile lower when the value lands
        ///     exactly on a tile boundary, because the tile below's padded volume ends on that boundary and the
        ///     overlap test is closed.
        /// </summary>
        /// <remarks>
        ///     The comparison is against the same double the floor used, so 1016.00 - 16.00 = 1000.00 over a 1000 m
        ///     tile takes the branch (quotient 1.0), while the next float down (quotient 0.99999994) and the next
        ///     float up (1.00000006) do not. That is deliberate: the extra bin exists for touching, not for a
        ///     near miss in either direction.
        /// </remarks>
        private static int FloorToTileOnLowerEdge(float value, float origin, float tileSize)
        {
            var quotient = (value - origin) / (double)tileSize;
            var tile = Math.Floor(quotient);

            if (tile == quotient) tile -= 1d;

            // Same clamp as FloorToTile, applied AFTER the decrement so an exact boundary at the clamp cannot
            // escape the range the caller's bin loop can survive.
            if (tile < -1000000d) return -1000000;
            if (tile > 1000000d) return 1000000;
            return (int)tile;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
