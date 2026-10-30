using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Kerb section dimensions and the driveway-crossing dip, split out of
    ///     <c>RoadMeshBuilder.BeveledBand</c>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Split out when the kerb profile and the crossing apron took that file past the 500-line
    ///         limit. It is also a genuine seam: none of this touches the sweep. It is the section
    ///         being swept - how tall a kerb is, how wide its face is, and how a driveway crossing
    ///         takes height out of the band - and the sweep itself only needs to ask for those
    ///         numbers.
    ///     </para>
    ///     <para>
    ///         EVERY DIMENSION HERE IS IN METRES AND COME FROM WHAT A KERB IS, not from what looked
    ///         right on one band. That is deliberate: the band's width is tunable
    ///         (<c>proceduralSidewalkExtraWidthMeters</c>), so anything expressed as a fraction of the
    ///         band would slide every time the band changed. The U datum in the sweep follows the same
    ///         rule for the same reason.
    ///     </para>
    /// </remarks>
    public static partial class RoadMeshBuilder
    {
        /// <summary>
        ///     Segments per curved edge. Four, not three.
        /// </summary>
        /// <remarks>
        ///     The road side needs four to carry a vertical kerb FACE plus a chamfer onto the top.
        ///     At three segments there was one vertex at grade and one at the roll and nothing
        ///     between, so the kerb could only ever be a straight ramp - measured on the built mesh,
        ///     a 35 degree slope over the full 0.3 m bevel, which reads as a rolled curb ramp rather
        ///     than as a kerb. The lot side keeps the same count so both rings stay matched.
        /// </remarks>
        private const int KerbCurveSegments = 4;

        /// <summary>
        ///     Vertices appended to one station's ring: 2 * <see cref="KerbCurveSegments" />.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         The lot loop emits S+1 points (k = 0..S, ending at the LOT-side top edge) and the road
        ///         loop emits S-1 points (k = 0..S-2, starting near the ROAD-side top edge), so the ring
        ///         is S+1 + S-1 = 2S. It is NOT 2S+1: the two loops do not overlap, because their end
        ///         points are the two different edges of the slab top, not the same vertex.
        ///     </para>
        ///     <para>
        ///         That off-by-one is not cosmetic. This constant is the TRIANGULATION STRIDE
        ///         (<c>ringCount = verts.Count / BeveledBandProfilePoints</c>, <c>i0 = i * ...</c>), so a
        ///         9-wide stride over 8-wide rings connects profile point k of one station to point k-1
        ///         of the next. Measured on a 55-station band: every top quad became a sheared sliver,
        ///         mean face-normal 76.9 degrees off +Y and 47.6 % of the top footprint's area facing
        ///         DOWN (backface-culled: that is the grass showing through the pavement).
        ///     </para>
        /// </remarks>
        internal const int BeveledBandProfilePoints = 2 * KerbCurveSegments;

        /// <summary>Ring index of the lot-side slab-top edge (the lot loop's last point).</summary>
        internal const int LotTopProfileIndex = KerbCurveSegments;

        /// <summary>Ring index of the road-side slab-top edge (the road loop's first point).</summary>
        internal const int RoadTopProfileIndex = KerbCurveSegments + 1;

        /// <summary>Ring quad that spans the slab top; replaced by the dedicated top ribbon.</summary>
        internal const int TopFaceProfileIndex = KerbCurveSegments;

        /// <summary>
        ///     Thickness of the kerb's vertical face at the base, in metres.
        /// </summary>
        /// <remarks>
        ///     This is the one dimension that makes a kerb read as a kerb. A real cast kerb face
        ///     leans by roughly 1:20; used as a pure vertical here because the profile has no
        ///     vertex to spare for a batter, and a true vertical at this width is indistinguishable
        ///     from a 1:20 lean at any distance a player sees it from.
        /// </remarks>
        private const float KerbFaceThicknessMeters = 0.020f;

        /// <summary>
        ///     The 45 degree arris between the kerb's face and its top.
        /// </summary>
        /// <remarks>
        ///     Deliberately a chamfer and not a round-over. A real kerb's top edge is cast against a
        ///     mould and takes a small flat chamfer, and that flat is what catches a highlight and
        ///     makes the edge legible; a rounded edge spreads the same highlight and reads soft.
        /// </remarks>
        private const float KerbArrisMeters = 0.006f;

        /// <summary>
        ///     How much of the crown is squashed away at the centre of a driveway crossing. Capped
        ///     below 1 so the crossing stays a surface rather than collapsing the profile.
        /// </summary>
        private const float MinCrossingCrownScale = 0.05f;

        /// <summary>
        ///     How far in from the lot edge a driveway crossing holds FULL pavement height.
        /// </summary>
        /// <remarks>
        ///     This is what makes a dropped kerb a dropped kerb. The crossing used to squash the whole
        ///     profile uniformly, so the road side and the lot side fell by the same 0.12 m and the
        ///     pavement became a saucer: measured, the lot edge of a dipped station sat at +0.020
        ///     against its full +0.120. A real vehicle crossing keeps the footway at grade for the
        ///     width a pedestrian walks on and puts the whole fall into the kerb and apron.
        /// </remarks>
        private const float CrossingGradeHoldMeters = 0.60f;

        /// <summary>
        ///     How far in from the road edge the crossing reaches its deepest point.
        /// </summary>
        /// <remarks>
        ///     Matched to the bevel so the kerb face and the apron immediately behind it take the full
        ///     drop while the crossing blends out over the flat top rather than creasing at the kerb
        ///     line. A crease there would read as a gutter rather than as an apron.
        /// </remarks>
        private const float CrossingApronWidthMeters = 0.30f;

        /// <summary>
        ///     The fraction of the crossing's full drop applied at a distance
        ///     <paramref name="fromRoadMeters"/> in from the road edge.
        /// </summary>
        /// <remarks>
        ///     Returns 1 (no drop) at the lot edge, 0 (full drop) at the road edge, and eases between
        ///     over the band. Both ends are clamped so a kerb, a driveway or a narrow band can never
        ///     draw the profile outside its own section.
        /// </remarks>
        private static float ResolveCrossingDipBlend(float fromRoadMeters)
        {
            var apron = fromRoadMeters - CrossingApronWidthMeters;
            if (apron <= 0f)
                return 0f;
            var span = Mathf.Max(CrossingGradeHoldMeters - CrossingApronWidthMeters, 0.01f);
            return Mathf.Clamp01(apron / span);
        }

        /// <summary>
        ///     Stations last squashed by a driveway crossing. A diagnostic, and the only way to tell
        ///     "the crossings never reached the band" apart from "they reached it and landed between
        ///     stations" — both of which render as a flat pavement. Reset by the caller.
        /// </summary>
        public static int LastCrossingStationsDipped;

        /// <summary>
        ///     Drop applied to the LOT-side top at the last dipped station. Expected to be 0.
        /// </summary>
        /// <remarks>
        ///     The apron change exists to make this number zero. Before it, a dipped station sank the
        ///     lot side by the same 0.12 m as the kerb, so the pavement became a saucer and the
        ///     crossing had no apron in it - the footway fell to grade along with the kerb. A
        ///     non-zero value here means the fall is being shared across the band again.
        /// </remarks>
        public static float LastCrossingLotTopDropMeters;

        /// <summary>
        ///     Drop applied to the ROAD-side top at the last dipped station. Expected to be the full
        ///     fall, about 0.10 m.
        /// </summary>
        public static float LastCrossingRoadTopDropMeters;
    }
}
