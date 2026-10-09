namespace Zombera.World.Roads
{
    /// <summary>
    ///     Shared tolerances for the perimeter sidewalk's highway-exit gaps.
    /// </summary>
    /// <remarks>
    ///     These live in their own file because the gap rule spans three collaborators - collecting the gaps
    ///     (<see cref="CityPerimeterSidewalkJunctionGapUtility"/>), splitting the spans by them
    ///     (<see cref="CityPerimeterSidewalkSpanSplitter"/>), and the geometry that measures a crossing
    ///     (<see cref="CityPerimeterBandGeometry"/>) - and a constant copied into two of those is a constant
    ///     that will drift.
    /// </remarks>
    internal static class CityPerimeterSidewalkGapConstants
    {
        /// <summary>
        ///     How close a highway endpoint must be to a gap for that highway to be the one that caused it.
        /// </summary>
        /// <remarks>
        ///     A highway endpoint sits on the carriageway centreline while the gap is recorded at the city
        ///     edge, so the two are a band radius apart rather than coincident. Generous on purpose: this is
        ///     a "is this the right road" filter, and the precise cut is computed separately.
        /// </remarks>
        public const float HighwayAnchorMatchMeters = 8f;

        /// <summary>
        ///     Spans shorter than this are dropped rather than emitted as a sliver of paving.
        /// </summary>
        public const float MinEdgeSpanMeters = 1f;

        /// <summary>
        ///     Widest carriageway footprint that will be cut in one piece, as a multiple of the highway width.
        /// </summary>
        /// <remarks>
        ///     A guard against a degenerate clip producing a cut hundreds of metres long. An oblique crossing
        ///     legitimately cuts wider than the carriageway, so the cap is generous rather than tight.
        /// </remarks>
        public const float MaxCutWidthFactor = 4f;

        /// <summary>
        ///     How far from a span a highway endpoint may sit and still be considered its exit.
        /// </summary>
        /// <remarks>
        ///     A highway endpoint sits on the carriageway centreline and the span is the outline the band is
        ///     offset FROM, so the two are a band radius apart rather than coincident. This is the "is this the
        ///     right place" filter; the precise cut is measured downstream.
        /// </remarks>
        public const float GapReachMeters = 30f;
    }
}
