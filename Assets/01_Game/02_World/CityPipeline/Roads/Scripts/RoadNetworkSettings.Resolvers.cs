using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     The resolvers that read <see cref="RoadNetworkSettings" />' serialized values: which width a road
    ///     class uses, how far a city block is inset from a street centreline, and the per-class pathfinding
    ///     strides.
    /// </summary>
    /// <remarks>
    ///     Split out of RoadNetworkSettings.cs, which had grown past its length budget on serialized fields
    ///     alone. The fields stay in the main file next to the headers that group them; only the arithmetic
    ///     that reads them lives here.
    /// </remarks>
    public sealed partial class RoadNetworkSettings
    {
        // ── Helpers ───────────────────────────────────────────
        public bool UsesMapMagicSplineLayout =>
            useMapMagicSplineOutput || roadLayoutSource == RoadLayoutSource.MapMagicSplinesLegacy;

        public bool UsesMathematicalWorldMapLayout => !UsesMapMagicSplineLayout;

        public int ResolvePathfindingAnchorStride(RoadClass roadClass)
        {
            return roadClass switch
            {
                RoadClass.Highway => Mathf.Max(1, highwayPathfindingAnchorStride),
                RoadClass.Arterial => Mathf.Max(1, arterialPathfindingAnchorStride),
                RoadClass.Local => Mathf.Max(1, localPathfindingAnchorStride),
                _ => Mathf.Max(1, localPathfindingAnchorStride)
            };
        }

        public float ResolveWidthMeters(RoadClass roadClass)
        {
            return roadClass switch
            {
                RoadClass.Highway => highwayWidth,
                RoadClass.Arterial => arterialWidth,
                RoadClass.Local => localWidth,
                _ => localWidth
            };
        }

        /// <summary>
        ///     Half the carriageway width for a road class - the distance from its centreline to its edge,
        ///     which is where asphalt stops and sidewalk begins.
        /// </summary>
        /// <remarks>
        ///     Single owner on purpose. The block grid insets its cells by this value (via the district inset)
        ///     and the sidewalk band starts at it, so if the two ever resolved it differently the band would
        ///     land short of the road or buried under it, with nothing in the log to say why. <c>1.5 m</c> is
        ///     the floor: a narrower carriageway is not something the grid can lay out blocks around.
        /// </remarks>
        public float ResolveCarriagewayHalfWidthMeters(RoadClass roadClass = RoadClass.Local)
        {
            return Mathf.Max(1.5f, ResolveWidthMeters(roadClass) * 0.5f);
        }

        public float ResolveHighwayPathfindingMaxSlopeDegrees()
        {
            var planning = highwayPathfindingMaxSlopeDegrees;
            if (planning < 1f)
                planning = 22f;
            // R208: highways cut through ridges, so A* only walls ground over the cut ceiling; the grade penalty steers.
            return Mathf.Max(Mathf.Max(maxHighwayRoadSlopeDegrees, planning), HighwayCutCeilingDegrees);
        }

        // shortcut: overrides the asset's 22° wall; move into the asset once the cut ceiling is tuned.
        private const float HighwayCutCeilingDegrees = 45f;
    }
}
