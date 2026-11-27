// What a sight-portal structure (a wall piece or a proxy shell whose surface carries window openings)
// contributes to one sight ray. Pure: no UnityEngine, so the host, the parity probe and the EditMode tests
// all decide identically. The provider answers in WORLD space and by POINT, never per collider.
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    /// <summary>
    ///     A ray can cross several walls (a house has more than one), and each wall is ONE crossing even though it has
    ///     an entry face and an exit face. Each crossing is either an opening (its own transmission) or the wall
    ///     itself (0, opaque), and the crossings multiply. This type owns both rules so the host and
    ///     <c>LosParityProbe</c> cannot drift apart.
    /// </summary>
    public static class SightPortalCombine
    {
        /// <summary>A wall face of a portal structure: this single crossing blocks sight.</summary>
        public const float WallCrossing01 = 0f;

        /// <summary>
        ///     The largest gap between the two faces of ONE wall that still counts as a single crossing: 0.5 m.
        ///     A wall has two faces 0.10 m apart (the SM_Wall kit) or 0.20 m apart (the proxy plan blocker), and the
        ///     portal provider locates an opening with a ±0.15 m band, so the same wall's far face can fall up to
        ///     0.5 m short of the segment length. Walls and rooms of DIFFERENT structures are ≥ ~1 m apart, so they
        ///     never land inside this tolerance and stay a second (or third) crossing. The boundary is inclusive:
        ///     a gap of exactly 0.5 m is still the same wall.
        /// </summary>
        public const float MaxWallThickness = 0.5f;

        /// <summary>
        ///     Asks the provider about one WORLD point. False means the point is on the structure's wall (no portal,
        ///     so the hit blocks sight); true returns the opening's clamped transmission (which may itself be 0).
        /// </summary>
        public static bool TryCrossingFactor(
            ISightPortalSet portals,
            float worldX,
            float worldY,
            float worldZ,
            out float factor01)
        {
            factor01 = WallCrossing01;
            if (portals == null) return false;
            if (!portals.TryGetSightPortal(worldX, worldY, worldZ, out var transmission01)) return false;

            factor01 = Clamp01(transmission01);
            return true;
        }

        /// <summary>Contribution of one world point: the opening's transmission, or 0 when it is the wall.</summary>
        public static float CrossingFactor(ISightPortalSet portals, float worldX, float worldY, float worldZ)
        {
            return TryCrossingFactor(portals, worldX, worldY, worldZ, out var factor01) ? factor01 : WallCrossing01;
        }

        /// <summary>Multiplies one crossing into a running transmission; a wall crossing collapses it to 0.</summary>
        public static float Combine(float transmission01, float crossingFactor01)
        {
            var running = Clamp01(transmission01);
            if (running <= 0f) return 0f;
            return running * Clamp01(crossingFactor01);
        }

        /// <summary>
        ///     True when a reversed cast on the SAME collider reported the wall the forward cast entered, so it is one
        ///     crossing and must not be counted twice: the two faces of one wall are at most
        ///     <see cref="MaxWallThickness" /> apart, so their hit distances add up to the segment length within that
        ///     tolerance. A different collider is never merged here — the caller gates on the collider id, and walls of
        ///     different structures are metres apart anyway.
        /// </summary>
        public static bool IsSameCrossing(float forwardDistance, float reverseDistance, float segmentLength)
        {
            if (segmentLength <= 0f) return true;
            return forwardDistance + reverseDistance >= segmentLength - MaxWallThickness;
        }

        private static float Clamp01(float value)
        {
            if (value <= 0f) return 0f;
            if (value >= 1f) return 1f;
            return value;
        }
    }
}
