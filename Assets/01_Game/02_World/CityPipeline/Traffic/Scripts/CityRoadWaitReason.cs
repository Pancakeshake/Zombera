namespace Zombera.World.Roads
{
    /// <summary>
    ///     Why <see cref="CityRoadSource" /> cannot hand out road polylines yet. The first value that
    ///     applies wins, so a caller always has one actionable reason instead of a silent early return.
    /// </summary>
    public enum CityRoadWaitReason
    {
        /// <summary>Polylines are available; there is nothing to wait for.</summary>
        Ready = 0,

        /// <summary>No <c>GameManager</c> exists in the process yet.</summary>
        NoGameState = 1,

        /// <summary>The game exists but is not in <c>GameState.Playing</c>.</summary>
        NotPlaying = 2,

        /// <summary>No <c>CityPrefabRoadNetworkBuilder</c> in the loaded scenes.</summary>
        NoBuilder = 3,

        /// <summary>No <c>RoadGameplayService</c> in the loaded scenes and the builder had no polylines.</summary>
        NoRoadService = 4,

        /// <summary>The gameplay road graph exists but has no segments to convert.</summary>
        RoadGraphEmpty = 5,

        /// <summary>
        ///     A source exists but produced no usable polylines: the builder cache is empty and the
        ///     gameplay graph's segments do not carry enough data (points and width) to convert.
        /// </summary>
        NoPolylines = 6,

        /// <summary>The road polylines are resolved; the lane/sidewalk graph is building off-thread.</summary>
        Building = 7
    }

    /// <summary>
    ///     Pure wait-reason rule shared by the two road consumers. Kept free of Unity types so the
    ///     transition table is covered by EditMode tests with fake inputs.
    /// </summary>
    public static class CityRoadReadiness
    {
        /// <summary>
        ///     Decides the wait reason from what the resolver found. Builder polylines win over the
        ///     gameplay graph; the graph is only a fallback, and only when it converted.
        /// </summary>
        public static CityRoadWaitReason Decide(
            bool hasGameState,
            bool isPlaying,
            bool hasBuilder,
            bool hasBuilderPolylines,
            bool hasRoadService,
            bool graphHasSegments,
            bool graphConversionProducedPolylines)
        {
            if (!hasGameState) return CityRoadWaitReason.NoGameState;
            if (!isPlaying) return CityRoadWaitReason.NotPlaying;
            if (hasBuilderPolylines) return CityRoadWaitReason.Ready;
            if (graphHasSegments && graphConversionProducedPolylines) return CityRoadWaitReason.Ready;
            if (!hasBuilder) return CityRoadWaitReason.NoBuilder;
            if (!hasRoadService) return CityRoadWaitReason.NoRoadService;
            if (!graphHasSegments) return CityRoadWaitReason.RoadGraphEmpty;
            return CityRoadWaitReason.NoPolylines;
        }
    }
}
