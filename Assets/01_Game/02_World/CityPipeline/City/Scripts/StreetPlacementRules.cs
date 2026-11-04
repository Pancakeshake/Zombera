using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     One place for the per-placer placement rules, so a check and the placer agree on the
    ///     required layer, the clearance radius and the occupancy bit. A null grid keeps the legacy
    ///     per-item geometry test: overlay builds without a grid behave exactly as before.
    /// </summary>
    public static class StreetPlacementRules
    {
        public const float LampRadiusMeters = 0.35f;
        /// <summary>
        ///     Footprint radius of a signal / street-sign pole, used only for the occupancy write.
        ///     It was 0.5 m (a clearance, not a footprint) and the conservative cell write widens an
        ///     occupancy disc by half a cell diagonal, so a sign and the signal of the ADJACENT
        ///     approach - measured 1.414 m apart, i.e. not overlapping - shared a cell and the sign
        ///     was rejected. 0.25 m still cannot share a cell with a duplicate at the same point.
        /// </summary>
        public const float SignalRadiusMeters = 0.25f;
        public const float FurnitureRadiusMeters = 0.35f;
        public const float PoleRadiusMeters = 0.3f;
        public const float TreeTrunkRadiusMeters = 0.2f;
        public const float ParkPropRadiusMeters = 0.4f;

        /// <summary>Kinds a street item may never stand on or over.</summary>
        public const StreetLayer BlockedStreetLayers =
            StreetLayer.Carriageway | StreetLayer.Kerb | StreetLayer.Driveway;

        /// <summary>Overlay flags that make a cell unusable for a new ground item.</summary>
        public const StreetGridFlags BlockedStreetFlags =
            StreetGridFlags.Junction | StreetGridFlags.DoorPath | StreetGridFlags.OccupiedGround;

        /// <summary>
        ///     Junction props stand IN the junction mouth, so JUNCTION is not a rejection for them;
        ///     a door path or an earlier item still is.
        /// </summary>
        public const StreetGridFlags SignalBlockedFlags =
            StreetGridFlags.DoorPath | StreetGridFlags.OccupiedGround;

        /// <summary>Kind test at an item's physical radius.</summary>
        public static bool Allows(StreetPlacementGrid grid, Vector2 center, float radius,
            StreetLayer required, StreetLayer blockedKinds = StreetLayer.None,
            StreetGridFlags blockedFlags = StreetGridFlags.None)
        {
            return grid == null || grid.Fits(center, radius, required, blockedKinds, blockedFlags);
        }

        /// <summary>
        ///     Layer test on the EXACT centre kind (the road band under the cell centre without the
        ///     conservative half-cell widening). Use where the pose is derived from the road
        ///     geometry and its foot is known to be inside the band, e.g. a signal on a junction
        ///     corner: the conservative kind reports the outer 0.35 m of the footpath as kerb.
        /// </summary>
        public static bool AllowsCellExact(StreetPlacementGrid grid, Vector2 center,
            StreetLayer required, StreetGridFlags blockedFlags = StreetGridFlags.None)
        {
            if (grid == null)
                return true;
            if (!grid.BoundsXZ.Contains(center))
                return true; // clipped to the city footprint: no evidence, keep the legacy accept
            var kind = grid.KindAtExact(center);
            if (required != StreetLayer.None && !StreetPlacementGrid.Is(kind, required))
                return false;
            return blockedFlags == StreetGridFlags.None || (grid.FlagsAt(center) & blockedFlags) == 0;
        }

        public static bool AllowsRect(StreetPlacementGrid grid, Rect rectXZ, float radius,
            StreetLayer required, StreetLayer blockedKinds = StreetLayer.None,
            StreetGridFlags blockedFlags = StreetGridFlags.None)
        {
            return grid == null || grid.FitsRect(rectXZ, radius, required, blockedKinds, blockedFlags);
        }

        public static bool AllowsSegment(StreetPlacementGrid grid, Vector2 a, Vector2 b, float radius,
            StreetLayer required, StreetLayer blockedKinds = StreetLayer.None,
            StreetGridFlags blockedFlags = StreetGridFlags.None)
        {
            return grid == null || grid.FitsSegment(a, b, radius, required, blockedKinds, blockedFlags);
        }

        /// <summary>
        ///     Layer test on the single cell under the item's centre. Used where the item's base is
        ///     narrow but a disc test would read the neighbouring lot cell (a lamp or bench 1 m onto
        ///     the footpath): occupancy still uses the full radius.
        /// </summary>
        public static bool AllowsCell(StreetPlacementGrid grid, Vector2 center,
            StreetLayer required, StreetLayer blockedKinds = StreetLayer.None,
            StreetGridFlags blockedFlags = StreetGridFlags.None)
        {
            if (grid == null)
                return true;
            if (!grid.BoundsXZ.Contains(center))
                return true; // clipped to the city footprint: no evidence, keep the legacy accept
            var kind = grid.KindAt(center);
            if (required != StreetLayer.None && !StreetPlacementGrid.Is(kind, required))
                return false;
            if (blockedKinds != StreetLayer.None && StreetPlacementGrid.Is(kind, blockedKinds))
                return false;
            return blockedFlags == StreetGridFlags.None || (grid.FlagsAt(center) & blockedFlags) == 0;
        }

        /// <summary>
        ///     Stamp an item's ground footprint WITHOUT any accept/reject test. Used where the P12 grid
        ///     must not change the placer's output (the utility-pole chain, brief 17 §1): the footprint
        ///     still blocks the items placed after it, but the item itself is always kept.
        /// </summary>
        public static void StampOccupancy(StreetPlacementGrid grid, Vector2 center, float radius,
            StreetGridFlags flags = StreetGridFlags.OccupiedGround)
        {
            if (grid != null && flags != StreetGridFlags.None)
                grid.Occupy(center, radius, flags);
        }

        /// <summary>Reserve an item's ground footprint, rejecting an overlap with an earlier item.</summary>
        public static bool Reserve(StreetPlacementGrid grid, Vector2 center, float radius,
            StreetGridFlags flags = StreetGridFlags.OccupiedGround)
        {
            if (grid == null)
                return true;
            if (grid.AnyCircle(center, radius, StreetLayer.None, flags))
                return false;
            grid.Occupy(center, radius, flags);
            return true;
        }

        public static bool ReserveRect(StreetPlacementGrid grid, Rect rectXZ, float radius,
            StreetGridFlags flags = StreetGridFlags.OccupiedGround)
        {
            if (grid == null)
                return true;
            if (grid.AnyIn(rectXZ, StreetLayer.None, flags))
                return false;
            grid.OccupyRect(rectXZ, radius, flags);
            return true;
        }

        public static bool ReserveSegment(StreetPlacementGrid grid, Vector2 a, Vector2 b, float radius,
            StreetGridFlags flags = StreetGridFlags.OccupiedGround)
        {
            if (grid == null)
                return true;
            if (grid.FitsSegment(a, b, radius, StreetLayer.None, StreetLayer.None, flags) == false)
                return false;
            grid.StampFlagsSegment(a, b, radius, flags);
            return true;
        }

        /// <summary>Layer test + occupancy reservation in one call, the form every placer uses.</summary>
        public static bool TryPlace(StreetPlacementGrid grid, Vector2 center, float radius,
            StreetLayer required, StreetLayer blockedKinds, StreetGridFlags blockedFlags,
            StreetGridFlags stamp = StreetGridFlags.OccupiedGround)
        {
            if (grid == null)
                return true;
            return grid.Fits(center, radius, required, blockedKinds, blockedFlags)
                   && Reserve(grid, center, radius, stamp);
        }

        /// <summary>Same for an axis-aligned item footprint (a parked car), plus a canopy flag.</summary>
        public static bool TryPlaceRect(StreetPlacementGrid grid, Rect rectXZ, float radius,
            StreetLayer required, StreetLayer blockedKinds, StreetGridFlags blockedFlags,
            StreetGridFlags stamp = StreetGridFlags.OccupiedGround)
        {
            if (grid == null)
                return true;
            return grid.FitsRect(rectXZ, radius, required, blockedKinds, blockedFlags)
                   && ReserveRect(grid, rectXZ, radius, stamp);
        }
    }
}
