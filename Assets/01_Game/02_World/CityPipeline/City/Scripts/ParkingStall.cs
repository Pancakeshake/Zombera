using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     One commercial car-park stall a car can occupy, in world XZ.
    /// </summary>
    /// <remarks>
    ///     Produced by <see cref="CityCommercialParkingStripes.AppendStallSlots"/> from the same
    ///     stall rows the bay paint is drawn from, so a car placed at <see cref="CenterXZ"/> and
    ///     yawed to <see cref="NoseXZ"/> sits between the two dividers that bracket the bay — the
    ///     paint and the cars cannot drift apart, because they share one layout calculation.
    /// </remarks>
    public readonly struct ParkingStall
    {
        /// <summary>Midpoint of the stall, across both its width and its depth.</summary>
        public readonly Vector2 CenterXZ;

        /// <summary>
        ///     Direction the car noses into the stall — toward the head/stop line, which is the
        ///     closed end. Mirrors the edge <c>AppendHeadLine</c> picks for each face, so a car
        ///     always noses the same way its bay is painted.
        /// </summary>
        public readonly Vector2 NoseXZ;

        public ParkingStall(Vector2 centerXZ, BlockFace facing)
        {
            CenterXZ = centerXZ;
            NoseXZ = facing switch
            {
                BlockFace.South => new Vector2(0f, -1f),
                BlockFace.North => new Vector2(0f, 1f),
                BlockFace.West => new Vector2(-1f, 0f),
                _ => new Vector2(1f, 0f)
            };
        }
    }
}
