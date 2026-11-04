#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Placement-grid half of the lot-decoration scatter: the layered cell tests and the
    ///     occupancy stamp that keeps trees and yard props from overlapping each other, a driveway
    ///     or a building. Split out of the main partial so that file stays under the repo's
    ///     500-line limit.
    /// </summary>
    internal static partial class CityDistrictLotDecorationScatter
    {
        /// <summary>
        ///     True when the point passes the layered test and its footprint was stamped.
        ///     A yard prop needs lot/park only. A TREE rejects only a trunk inside a building
        ///     footprint and a trunk overlapping an earlier item - canopy over a building is a
        ///     reported defect, not a rejection (the old IsInsideBuilding + HasClearance rule).
        ///     A tree standing on a driveway or a door path is left exactly as P1..P11 placed it.
        /// </summary>
        private static bool GridAllows(in CategoryScatterContext ctx, LotDecorationCategory category,
            Vector2 point)
        {
            var grid = ctx.PlacementGrid;
            if (category != LotDecorationCategory.Tree)
            {
                return StreetPlacementRules.TryPlace(grid, point,
                    StreetPlacementRules.ParkPropRadiusMeters, StreetLayer.Lot | StreetLayer.Park,
                    StreetLayer.None, StreetPlacementRules.BlockedStreetFlags);
            }

            if (!StreetPlacementRules.Allows(grid, point,
                    StreetPlacementRules.TreeTrunkRadiusMeters, StreetLayer.None, StreetLayer.Building,
                    StreetGridFlags.BuildingFootprint))
                return false;

            return StreetPlacementRules.Reserve(grid, point, StreetPlacementRules.TreeTrunkRadiusMeters);
        }
    }
}
#endif
