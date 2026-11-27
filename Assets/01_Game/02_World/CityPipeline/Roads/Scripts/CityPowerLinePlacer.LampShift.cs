using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Pole / lamp separation and the exact ground check a pole base must pass. Lamps are found from the instances
    ///     the builder already placed under its "Road Lamps" container: every ground item stamps the same
    ///     <c>StreetGridFlags.OccupiedGround</c> bit, so a grid hit cannot tell a lamp from another item.
    /// </summary>
    public static partial class CityPowerLinePlacer
    {
        private const string LampsContainerName = "Road Lamps";
        private const float LampClearanceMeters = 1f;

        /// <summary>
        ///     Reads the centres of the lamps the previous stage placed under the road content root.
        ///     A missing container means no lamp was placed, so no pole is moved.
        /// </summary>
        internal static void CollectPlacedLamps(Transform networkRoot, List<Vector2> lamps)
        {
            if (networkRoot == null || lamps == null)
                return;

            var container = networkRoot.Find(LampsContainerName);
            if (container == null)
                return;

            for (var i = 0; i < container.childCount; i++)
            {
                var position = container.GetChild(i).position;
                lamps.Add(new Vector2(position.x, position.z));
            }
        }

        /// <summary>
        ///     A pole base must be clear ground: not on the kerb or
        ///     carriageway, not inside a building footprint, and not on a driveway or door path.
        ///     The EXACT centre kind is used, not the conservative band: the conservative raster
        ///     reports the outer ~0.35 m of the footpath as kerb, which is the pole line itself.
        /// </summary>
        private static bool IsClearOfBlockedGround(StreetPlacementGrid grid, Vector2 position)
        {
            if (grid == null || !grid.BoundsXZ.Contains(position))
                return true;

            var kind = grid.KindAtExact(position);
            if (kind == StreetCellKind.Kerb || kind == StreetCellKind.Carriageway ||
                kind == StreetCellKind.Building || kind == StreetCellKind.Driveway)
                return false;

            var flags = grid.FlagsAt(position);
            return (flags & (StreetGridFlags.BuildingFootprint | StreetGridFlags.DoorPath)) == 0;
        }
    }
}
