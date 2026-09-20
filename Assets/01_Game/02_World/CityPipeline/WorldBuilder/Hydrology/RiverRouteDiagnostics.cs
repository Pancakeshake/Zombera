using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     What the river router did, as plain data, so the build report can answer "where did the river go, and if
    ///     it did not, why not" without a reader having to re-derive it from the polyline.
    /// </summary>
    /// <remarks>
    ///     Field names are camelCase to match the hub perf report's existing JSON shape, and every field is
    ///     zero-able so a report written before these metrics existed still deserializes.
    /// </remarks>
    [Serializable]
    public struct RiverRouteDiagnostics
    {
        /// <summary>True when a course was routed. False means no water was produced and the reason is below.</summary>
        public bool routed;

        /// <summary>How the source was chosen: an authored spline, or an auto-selected high inland cell.</summary>
        public string source;

        /// <summary>Sub-cell land/ocean crossing the mouth was resolved at, as "x,z", or empty when unrouted.</summary>
        public string mouth;

        public float lengthMeters;
        public float maxGrade;
        public float minObstacleClearanceMeters;
        public float renderedWidthMeters;
        public float carveWidthMeters;
        public int controlCount;
        public int searchStatesExpanded;

        /// <summary>Local relief at the chosen source, in metres, as the router's own mask measured it.</summary>
        public float sourceReliefMeters;

        /// <summary>Spans whose smoothing would have entered an obstacle and were kept unsmoothed.</summary>
        public int spansRetainedUnsmoothed;

        /// <summary>Why no river was routed; empty on success.</summary>
        public string omissionReason;

        public bool HasRun => routed || !string.IsNullOrEmpty(omissionReason);
    }

    /// <summary>
    ///     Holds the most recent route diagnostics for the build report.
    /// </summary>
    /// <remarks>
    ///     A static cache rather than a field threaded through every stage, following the existing
    ///     <c>MountainTunnelBuildCache</c> and <c>WaterCrossingBuildCache</c> precedent: the route is produced in
    ///     the Planning Field section and reported in the Water section, and the pipeline deliberately has no
    ///     channel between them other than the artifacts. Cleared with the rest of the generated world.
    /// </remarks>
    public static class RiverRouteDiagnosticsCache
    {
        public static RiverRouteDiagnostics Last { get; private set; }

        public static void Set(in RiverRouteDiagnostics diagnostics) => Last = diagnostics;

        public static void Clear() => Last = default;
    }
}
