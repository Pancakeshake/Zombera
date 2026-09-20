using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// What the water stage actually did, published so the pipeline can record it without referencing the
    /// renderer's assembly.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The assembly direction is why this type lives here and not with the renderer: the City assembly cannot
    ///     reference Crest (Crest references City), so the numerical surface has to be plain data on the City
    ///     side that the Crest renderer fills in. <c>IWorldWaterRenderer.LastMetrics</c> is the seam.
    ///     </para>
    ///     <para>
    ///     Field names are camelCase to match the hub perf report's existing JSON shape, and every field is
    ///     optional/zero-able so a report written before these metrics existed still deserializes.
    ///     </para>
    /// </remarks>
    [Serializable]
    public struct WorldWaterBuildMetrics
    {
        // Subphase timings, in milliseconds. Named per phase rather than "other" so a slow build can be
        // attributed to a phase instead of a total.
        public long ensureSimulatorMs;
        public long specBuildMs;
        public long reconcileMs;
        public long depthRenderMs;
        public long totalMs;

        // What the water consists of.
        public int specCount;
        public int lakeSpecCount;
        public int rootCount;
        public int pointCount;
        public int transformCount;

        // Reconciliation outcome. These are the four numbers that answer "did this build do anything?".
        public int createdRoots;
        public int updatedRoots;
        public int unchangedRoots;
        public int removedRoots;

        /// <summary>
        ///     Configured control spacing, in metres; 0 means the profile did not configure one. Reported as
        ///     configured rather than "achieved", because a metric that claims more than it measured is worse than
        ///     no metric.
        /// </summary>
        public float minPointSpacingMeters;
        public float maxPointSpacingMeters;

        /// <summary>
        ///     True when reconciliation created, changed and removed nothing, so the build performed no scene
        ///     mutation at all. This is the property the no-op budget is about, and the reason the fingerprint
        ///     gate exists.
        /// </summary>
        public bool IsNoOp => createdRoots == 0 && updatedRoots == 0 && removedRoots == 0;

        /// <summary>True when any timing was recorded, so a reader can tell "no run" from "a zero-length run".</summary>
        public bool HasRun => totalMs > 0;
    }
}
