// Pure edge table for the cut-away interior focus publication. The view host applies a transition, then asks
// this rules object whether the weather-time environment should be told about a NEW (inside, houseId) pair.
// Keeping the decision here is what makes the "repeat makes no call" rule testable without Unity.

namespace Zombera.Interiors
{
    /// <summary>
    ///     Maps an <see cref="InteriorViewTransitionKind" /> plus the chunk-sync outcome to the interior-focus pair
    ///     the environment should receive, suppressing a call when the pair is unchanged.
    /// </summary>
    public static class HouseInteriorFocusRules
    {
        /// <summary>The house id published when focused outside; weather-time's contract.</summary>
        public const int OutsideHouseId = -1;

        /// <summary>
        ///     Resolves a real transition. Returning false means no publication at all: a no-transition tick, or a
        ///     transition that resolves to the pair already published.
        /// </summary>
        public static bool TryResolve(
            InteriorViewTransitionKind kind,
            int houseId,
            bool chunksSynced,
            bool lastInside,
            int lastHouseId,
            out bool inside,
            out int focusHouseId)
        {
            if (!TryResolveTarget(kind, houseId, chunksSynced, out inside, out focusHouseId)) return false;
            return inside != lastInside || focusHouseId != lastHouseId;
        }

        /// <summary>
        ///     Resolves the leave edge for a disabled/destroyed service or a released view. The cut-away is gone, so
        ///     the focus is always outside; true means this is a real change worth publishing.
        /// </summary>
        public static bool TryResolveOutside(bool lastInside, int lastHouseId, out bool inside, out int focusHouseId)
        {
            inside = false;
            focusHouseId = OutsideHouseId;
            return lastInside || lastHouseId != OutsideHouseId;
        }

        private static bool TryResolveTarget(
            InteriorViewTransitionKind kind,
            int houseId,
            bool chunksSynced,
            out bool inside,
            out int focusHouseId)
        {
            switch (kind)
            {
                case InteriorViewTransitionKind.Entered:
                case InteriorViewTransitionKind.StoreyChanged:
                    // The boost only applies while the cut-away actually shows: a failed chunk sync restores the
                    // shell, so the focus stays (or returns) outside even though the controller says "inside".
                    inside = chunksSynced;
                    focusHouseId = inside ? houseId : OutsideHouseId;
                    return true;
                case InteriorViewTransitionKind.Exited:
                    inside = false;
                    focusHouseId = OutsideHouseId;
                    return true;
                default:
                    inside = false;
                    focusHouseId = OutsideHouseId;
                    return false;
            }
        }
    }
}
