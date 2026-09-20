using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// What the water stages actually did, published so the pipeline can record it without referencing the water
    /// renderer's assembly.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The assembly direction is why this type lives here and not with the renderer: the City assembly cannot
    ///     reference the water implementation (which references City), so the numerical surface has to be plain data on
    ///     the City side that the renderer fills in. <c>IWorldWaterRenderer.LastMetrics</c> is the seam.
    ///     </para>
    ///     <para>
    ///     Field names are camelCase to match the hub perf report's existing JSON shape, and every field is
    ///     optional/zero-able so a report written before these metrics existed still deserializes.
    ///     </para>
    /// </remarks>
    [Serializable]
    public struct WorldWaterBuildMetrics
    {
        // Subphase timings, in milliseconds. Named per phase rather than "other" so a slow build can be attributed to a
        // phase instead of a total.
        public long oceanMs;
        public long lakeMs;
        public long riverMs;
        public long registryMs;
        public long reconcileMs;
        public long totalMs;

        // What the water consists of, by body kind and by generated mesh size. Together these answer "how much water did
        // this build actually produce", which a body count alone does not: one lake can be a hundred times the geometry
        // of another.
        public int oceanBodyCount;
        public int lakeBodyCount;
        public int riverBodyCount;
        public int vertexCount;
        public int triangleCount;

        /// <summary>
        ///     Bodies that were generated but rejected for having no usable geometry - a river with one control, a lake
        ///     with a degenerate outline, or a polygon the triangulator refused.
        /// </summary>
        /// <remarks>
        ///     Reported rather than silently dropped. A non-zero value is not necessarily a bug (an authored course may
        ///     legitimately be too short to be water), but a build whose body count collapsed is explained by this number
        ///     and by nothing else.
        /// </remarks>
        public int invalidBodySkips;

        // Reconciliation outcome. These are the four numbers that answer "did this build do anything?".
        public int createdBodies;
        public int updatedBodies;
        public int unchangedBodies;
        public int removedBodies;

        /// <summary>
        ///     Configured control spacing, in metres; 0 means the profile did not configure one. Reported as configured
        ///     rather than "achieved", because a metric that claims more than it measured is worse than no metric.
        /// </summary>
        public float minPointSpacingMeters;
        public float maxPointSpacingMeters;

        /// <summary>Total bodies registered and queryable after the build.</summary>
        public int BodyCount => oceanBodyCount + lakeBodyCount + riverBodyCount;

        /// <summary>
        ///     True when reconciliation created, changed and removed nothing, so the build performed no scene mutation at
        ///     all. This is the property the no-op budget is about, and the reason the fingerprint gate exists.
        /// </summary>
        public bool IsNoOp => createdBodies == 0 && updatedBodies == 0 && removedBodies == 0;

        /// <summary>True when any timing was recorded, so a reader can tell "no run" from "a zero-length run".</summary>
        public bool HasRun => totalMs > 0;

        public override string ToString() =>
            $"bodies ocean={oceanBodyCount} lake={lakeBodyCount} river={riverBodyCount} " +
            $"verts={vertexCount} tris={triangleCount} skips={invalidBodySkips} " +
            $"created={createdBodies} updated={updatedBodies} unchanged={unchangedBodies} removed={removedBodies} " +
            $"total={totalMs}ms";
    }
}
