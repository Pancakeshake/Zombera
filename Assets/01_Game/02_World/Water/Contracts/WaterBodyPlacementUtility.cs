using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Decides whether a lake is presentable and at what surface height.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Replaces the previous backend's lake placement utility. That one existed to decide whether a lake needed a
    ///     separate height spline in a third-party water body - a concept the owned system does not have, because every
    ///     lake is generated at its own recorded surface height with no shared sea plane to differ from.
    ///     </para>
    ///     <para>
    ///     What survives is the part that was never about the backend: eligibility (does this lake have usable geometry)
    ///     and scope (is it inside the build region). Those are still worth checking before generating a body, because a
    ///     degenerate lake record would otherwise produce a rejected mesh and an invalid-body skip.
    ///     </para>
    /// </remarks>
    public static class WaterBodyPlacementUtility
    {
        /// <summary>
        ///     Surface difference below which a lake is treated as sitting at sea level rather than as an elevated body.
        /// </summary>
        public const float DefaultSeaLevelToleranceMeters = 0.05f;

        /// <summary>Smallest usable lake extent in metres. Below this a lake is a puddle with no interior to render.</summary>
        public const float MinExtentMeters = 8f;

        /// <summary>
        ///     Placement decision for one lake: where it sits and whether it is elevated above the sea.
        /// </summary>
        public readonly struct LakePlacement
        {
            public readonly ulong StableId;
            public readonly float SurfaceWorldY;

            /// <summary>
            ///     True when this lake's surface differs from sea level by more than the tolerance.
            /// </summary>
            /// <remarks>
            ///     Retained from the previous backend because it is a useful classification - an elevated lake is one a
            ///     river can descend from or spill into, and a sea-level lake is one the ocean's own surface can meet. The
            ///     owned renderer does not need it to RENDER, since each lake carries its own height, but hydrology-adjacent
            ///     tooling and tests still read it.
            /// </remarks>
            public readonly bool IsElevated;

            public LakePlacement(ulong stableId, float surfaceWorldY, bool isElevated)
            {
                StableId = stableId;
                SurfaceWorldY = surfaceWorldY;
                IsElevated = isElevated;
            }
        }

        /// <summary>
        ///     True when a lake has the geometry needed to generate a body: a record, a usable outline or basin, and a
        ///     finite surface height.
        /// </summary>
        public static bool IsEligible(LakeRecord lake, float seaLevelWorldY, float toleranceMeters = DefaultSeaLevelToleranceMeters)
        {
            _ = seaLevelWorldY;
            _ = toleranceMeters;
            if (lake == null || !float.IsFinite(lake.SurfaceWorldY))
                return false;
            return TryComputeBoundsXZ(lake, out _);
        }

        /// <summary>
        ///     Computes a lake's XZ bounds, preferring its stored bounds and falling back to its outline or basin cells.
        /// </summary>
        /// <remarks>
        ///     Enforces <see cref="MinExtentMeters"/> on both axes so a lake whose geometry collapsed to a line or a point
        ///     is rejected here rather than generating a sliver body and an invalid-body skip downstream.
        /// </remarks>
        public static bool TryComputeBoundsXZ(LakeRecord lake, out Rect boundsXZ)
        {
            boundsXZ = default;
            if (lake == null)
                return false;

            var bounds = lake.BoundsXZ;
            if (bounds.width <= 0f || bounds.height <= 0f)
            {
                if (!TryComputeBoundsFromPoints(lake.OutlineXZ, out bounds) &&
                    !TryComputeBoundsFromPoints(lake.BasinCellCentersXZ, out bounds))
                    return false;
            }

            if (bounds.width < MinExtentMeters || bounds.height < MinExtentMeters)
                return false;

            boundsXZ = bounds;
            return true;
        }

        private static bool TryComputeBoundsFromPoints(Vector2[] points, out Rect bounds)
        {
            bounds = default;
            if (points == null || points.Length == 0)
                return false;

            var minX = float.PositiveInfinity;
            var minZ = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxZ = float.NegativeInfinity;
            for (var i = 0; i < points.Length; i++)
            {
                var p = points[i];
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.y < minZ) minZ = p.y;
                if (p.y > maxZ) maxZ = p.y;
            }

            bounds = new Rect(minX, minZ, maxX - minX, maxZ - minZ);
            return true;
        }

        /// <summary>
        ///     True when a lake falls inside a build scope. A full-map scope always contains everything, which is the only
        ///     scope the water stages run in.
        /// </summary>
        public static bool IsInScope(WorldBuildScope scope, LakeRecord lake)
        {
            if (lake == null)
                return false;
            if (scope.Kind == WorldBuildScopeKind.FullMap)
                return true;
            if (!TryComputeBoundsXZ(lake, out var bounds))
                return false;
            // Generous overlap test rather than full containment: a lake straddling the scope edge is part of the build,
            // and excluding it would leave half a body.
            return bounds.Overlaps(scope.BoundsXZ);
        }

        /// <summary>
        ///     Builds a placement decision, or returns false when the lake cannot be placed.
        /// </summary>
        public static bool TryBuildPlacement(
            LakeRecord lake,
            float seaLevelWorldY,
            float toleranceMeters,
            WorldBuildScope scope,
            out LakePlacement placement)
        {
            placement = default;
            if (!IsInScope(scope, lake))
                return false;
            if (!IsEligible(lake, seaLevelWorldY, toleranceMeters))
                return false;

            // Tolerance is floored rather than clamped to zero: an exact-equality test against sea level would classify a
            // lake as elevated because of a last-bit difference and then treat a sea-level lake as an inland basin.
            var tolerance = Mathf.Max(0.05f, toleranceMeters);
            var elevated = Mathf.Abs(lake.SurfaceWorldY - seaLevelWorldY) > tolerance;

            // A sea-level lake is reported AT sea level rather than at its own recorded height. The two are within the
            // tolerance by definition, and snapping removes the sub-tolerance step a lake would otherwise have against the
            // ocean it meets - which reads as a hairline ledge where the two surfaces join.
            var surface = elevated ? lake.SurfaceWorldY : seaLevelWorldY;
            placement = new LakePlacement(lake.StableId, surface, elevated);
            return true;
        }
    }
}
