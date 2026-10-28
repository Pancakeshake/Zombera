// HomeSpawnExclusion.cs
// Answers "is this point inside a house the player (or anyone) owns?" for the zombie spawn choke point.
// The bounds-plus-margin maths is a pure helper so it can be tested offline; the registry query reuses a
// static buffer and allocates nothing per call.

#region

using UnityEngine;
#if UNITY_5_3_OR_NEWER
using Zombera.Interiors;

#endif

#endregion

namespace Zombera.AI
{
    /// <summary>
    ///     Refuses spawns that land inside an owned house grown by a margin. The house registry is a Core
    ///     service, so this only runs in the game assemblies; the offline harness compiles the pure helper.
    /// </summary>
    public static class HomeSpawnExclusion
    {
        /// <summary>Wider than any dense cluster we expect near one point; the registry caps the write anyway.</summary>
        private const int NearBufferSize = 32;

        /// <summary>Absorbs the difference between "inside the bounds" and "inside the index's XZ radius".</summary>
        private const float NearQuerySlack = 1f;

#if UNITY_5_3_OR_NEWER
        private static readonly HouseHandle[] NearBuffer = new HouseHandle[NearBufferSize];
#endif

        /// <summary>True when <paramref name="position" /> is inside any owned house grown by <paramref name="margin" />.</summary>
        public static bool IsExcluded(Vector3 position, float margin) =>
            TryFindExcludingHouse(position, margin, out _);

        /// <summary>
        ///     Same test as <see cref="IsExcluded" />, also reporting the owned house that caused it so a caller
        ///     can log the id once.
        /// </summary>
        public static bool TryFindExcludingHouse(Vector3 position, float margin, out int houseId)
        {
            houseId = 0;
#if UNITY_5_3_OR_NEWER
            var radius = (margin > 0f ? margin : 0f) + NearQuerySlack;
            var count = HouseRegistry.FindHousesNear(position, radius, NearBuffer);

            for (var i = 0; i < count; i++)
            {
                var house = NearBuffer[i];
                if (!house.IsValid || !HouseRegistry.IsOwned(house.Id)) continue;
                if (!IsWithinExpandedBounds(house.WorldBounds, position, margin)) continue;

                houseId = house.Id;
                return true;
            }
#endif
            return false;
        }

        /// <summary>
        ///     Pure bounds-plus-margin containment: inclusive on every face, negative margins clamp to zero.
        ///     Uses the axis-aligned world bounds rather than <c>ContainsWorld</c>, because a spawn in a wall
        ///     or under a floor is still inside the house as far as this guard is concerned.
        /// </summary>
        public static bool IsWithinExpandedBounds(Bounds bounds, Vector3 position, float margin)
        {
            var grow = margin > 0f ? margin : 0f;
            var min = bounds.min;
            var max = bounds.max;

            return position.x >= min.x - grow && position.x <= max.x + grow
                && position.y >= min.y - grow && position.y <= max.y + grow
                && position.z >= min.z - grow && position.z <= max.z + grow;
        }
    }
}
