using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     One driveway's vehicle crossing, as the sidewalk band needs to see it: a world-space XZ
    ///     rect covering the driveway width and reaching outward across the pavement, plus the axis
    ///     the street runs along.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         PRODUCED BY the lot subdivision - <c>CityPrefabResidentialLotBuilder.AddDriveway</c> emits
    ///         one per driveway, from the very rect it hands to <c>MakeSubZone</c>, so the crossing can
    ///         never disagree with the painted driveway. CONSUMED BY <c>ProceduralCityBlockSidewalkBuilder</c>,
    ///         which ramps the band's crown down across it.
    ///     </para>
    ///     <para>
    ///         WHY THE RECT IS ALREADY EXPANDED OUTWARD. The band's stations sit between the lot edge and
    ///         the road edge, i.e. OUTSIDE <c>BoundsXZ</c> as the lot sees it. The expansion has to happen
    ///         at capture, because that is the only place that knows which edge of the rect faces the
    ///         street - and it has to be a 2-D test rather than an along-street range test, or a driveway
    ///         on a block's south face would also dip the north band, whose along-coordinate overlaps.
    ///     </para>
    /// </remarks>
    public readonly struct SidewalkDrivewayCrossing
    {
        /// <summary>
        ///     How far the capture-time expansion reaches past the street edge, across the pavement
        ///     and a little beyond. It only ever has to cover the band (a few metres wide), and
        ///     over-reaching is harmless: the rect is only ever tested against band stations.
        /// </summary>
        public const float OutwardReachMeters = 8f;

        /// <summary>World-space XZ, widened outward past the lot edge to span the pavement.</summary>
        public readonly Rect BoundsXZ;

        /// <summary>
        ///     True when the street runs east-west, so the ramp tapers along X. Mirrors
        ///     <c>CityPrefabResidentialLotBuilder.IsHorizontalFace</c>, and is taken from the SAME face
        ///     the driveway was placed on - which for a corner lot is the secondary street, not the lot's
        ///     primary frontage.
        /// </summary>
        public readonly bool RampAlongX;

        public SidewalkDrivewayCrossing(Rect boundsXZ, bool rampAlongX)
        {
            BoundsXZ = boundsXZ;
            RampAlongX = rampAlongX;
        }

        /// <summary>
        ///     Expands a driveway rect outward, away from the lot, to cover the pavement it crosses.
        /// </summary>
        /// <param name="drivewayRect">The driveway sub-zone rect, whose street edge is its near edge.</param>
        /// <param name="rampAlongX">True when the street runs east-west, so the deep axis is Z.</param>
        /// <param name="intoLotSign">
        ///     Sign of the deep axis that points from the street edge into the lot - the same value the
        ///     caller used to place the driveway's far edge. The street edge is the rect's min when this
        ///     is positive and its max when negative, so the expansion goes the other way.
        /// </param>
        public static SidewalkDrivewayCrossing FromDrivewayRect(Rect drivewayRect, bool rampAlongX, float intoLotSign)
        {
            var rect = drivewayRect;
            if (rampAlongX)
            {
                if (intoLotSign >= 0f)
                    rect.yMin -= OutwardReachMeters;
                else
                    rect.yMax += OutwardReachMeters;
            }
            else
            {
                if (intoLotSign >= 0f)
                    rect.xMin -= OutwardReachMeters;
                else
                    rect.xMax += OutwardReachMeters;
            }

            return new SidewalkDrivewayCrossing(rect, rampAlongX);
        }
    }
}
