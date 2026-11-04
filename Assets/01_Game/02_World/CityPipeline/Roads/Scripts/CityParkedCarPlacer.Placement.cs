using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Placement-grid half of the parked-car placer. Split out of the main partial so that file
    ///     stays under the repo's 500-line limit.
    /// </summary>
    public static partial class CityParkedCarPlacer
    {
        private const float HalfCarLength = 2.25f;

        /// <summary>
        ///     Gates a car on the hard bits only: carriageway / kerb, a door path, and an earlier item
        ///     (occupancy), then reserves its footprint. The footprint is the measured one for the
        ///     prefab actually placed (P14); the three-argument overload keeps P12's 4.5 x 2.4 m assumed
        ///     car for a prefab that exposes no measurable bounds.
        /// </summary>
        private static bool TryReserveCarFootprint(StreetPlacementGrid grid, Vector2 pointXZ, float yaw) =>
            TryReserveCarFootprint(grid, pointXZ, yaw, DefaultCarFootprint);

        internal static bool TryReserveCarFootprint(StreetPlacementGrid grid, Vector2 pointXZ, float yaw,
            ParkedCarFootprint footprint)
        {
            if (grid == null)
                return true;
            var carRect = CarFootprintRect(pointXZ, yaw, footprint);

            const StreetLayer hardRoad = StreetLayer.Carriageway | StreetLayer.Kerb;
            const StreetGridFlags hardFlags = StreetGridFlags.DoorPath | StreetGridFlags.OccupiedGround;
            if (grid.AnyIn(carRect, hardRoad, hardFlags))
                return false;

            grid.OccupyRect(carRect, 0.05f, StreetGridFlags.OccupiedGround);
            return true;
        }

        /// <summary>The car's axis-aligned footprint: its rotated rectangle's extent.</summary>
        internal static Rect CarFootprintRect(Vector2 pointXZ, float yaw, ParkedCarFootprint footprint)
        {
            var half = CarFootprintExtents(footprint, yaw);
            return Rect.MinMaxRect(pointXZ.x - half.x, pointXZ.y - half.y,
                pointXZ.x + half.x, pointXZ.y + half.y);
        }

        /// <summary>
        ///     Half-extents of the footprint's axis-aligned box for a yaw: the car's length lies along
        ///     the direction of travel (the placer's yaw maps local +Z to the outward direction) and
        ///     its width across it.
        /// </summary>
        internal static Vector2 CarFootprintExtents(ParkedCarFootprint footprint, float yaw)
        {
            var radians = yaw * Mathf.Deg2Rad;
            var sin = Mathf.Abs(Mathf.Sin(radians));
            var cos = Mathf.Abs(Mathf.Cos(radians));
            var halfLength = footprint.LengthMeters * 0.5f;
            var halfWidth = footprint.WidthMeters * 0.5f;
            return new Vector2(sin * halfLength + cos * halfWidth,
                cos * halfLength + sin * halfWidth);
        }
    }
}
