namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Controls terrain fidelity for the procedural city-road mesh stage.</summary>
    public enum RoadBuildQualityMode
    {
        /// <summary>Uses the already baked city pads and post-refinement highway corridors.</summary>
        FastIteration,

        /// <summary>Applies the road-stage terrain conformance pass.</summary>
        FullFidelity
    }

    /// <summary>
    /// Natural alphamap paint fidelity. Independent of <see cref="RoadBuildQualityMode"/> /
    /// Fast Roads headless sync.
    /// </summary>
    public enum SurfacePaintQualityMode
    {
        /// <summary>32×32 coarse + block replicate; skip soften. Hub Fast Build iteration.</summary>
        Fast = 0,

        /// <summary>
        /// 128×128 coarse + bilinear preserve weights + SoftRadiusForGrid soft edges.
        /// Mid-tier when Quality is too slow for Hub iteration.
        /// </summary>
        Balanced = 1,

        /// <summary>Full alphamap stride-2 + multi-pass soft edges. Acceptance / coastal verify.</summary>
        Quality = 2
    }

    /// <summary>Optional flags controlling a world-build run.</summary>
    public sealed class WorldBuildRunOptions
    {
        public bool FastRoads { get; set; }

        /// <summary>
        /// Natural surface paint fidelity. Default <see cref="SurfacePaintQualityMode.Quality"/>
        /// for soft blends; Hub Fast Build sets <see cref="SurfacePaintQualityMode.Fast"/>.
        /// </summary>
        public SurfacePaintQualityMode SurfacePaintQuality { get; set; } = SurfacePaintQualityMode.Quality;

        /// <summary>
        /// Legacy bool bridge: true maps to Fast, false to Quality.
        /// Prefer <see cref="SurfacePaintQuality"/>.
        /// </summary>
        public bool FastSurfacePaint
        {
            get => SurfacePaintQuality == SurfacePaintQualityMode.Fast;
            set => SurfacePaintQuality = value
                ? SurfacePaintQualityMode.Fast
                : SurfacePaintQualityMode.Quality;
        }

        /// <summary>Reduced noise octaves during landform synthesis (editor iteration).</summary>
        public bool FastLandforms { get; set; }

        /// <summary>Reduced biome noise octaves during classification (editor iteration).</summary>
        public bool FastBiomeClassify { get; set; }
        public bool RecordTerrainUndo { get; set; }
        public bool ReuseCachedRoads { get; set; }
        public bool ForceRebuild { get; set; }

        /// <summary>
        ///     Terrain fidelity for city-road meshes. Fast iteration fails closed to full fidelity
        ///     unless the city pads and refined highway-corridor bake are available.
        /// </summary>
        public RoadBuildQualityMode RoadBuildQuality { get; set; } = RoadBuildQualityMode.FastIteration;

        public WorldResetMode ResetMode { get; set; } = WorldResetMode.ContentOnly;

        /// <summary>
        ///     Lets the reset skip tearing down generated water, because the run will reach
        ///     <see cref="WorldBuildStageId.BuildOceanSurfaces"/> and that stage clears and rebuilds the water
        ///     itself.
        ///     <para>
        ///     WHY THIS EXISTS: destroying the generated Crest water is measured at 1.6-19.5 s - or 1-6 ms,
        ///     depending on state this code cannot see - and doing it twice per run is pure duplicated cost. The
        ///     water is not left stale: <c>BuildOceanSurfaces</c> calls <c>Clear</c> + <c>DestroyOceanInstance</c>
        ///     before rebuilding, and <c>BuildWaterSurfaces</c> clears the inland roots, so whatever the reset
        ///     leaves behind is removed two stages later regardless.
        ///     </para>
        ///     <para>
        ///     Default false on purpose: a reset that is NOT followed by the water stages must still tear the
        ///     water down, or "reset" would stop meaning reset. The section runner sets this only when its plan
        ///     actually contains the ocean stage.
        ///     </para>
        /// </summary>
        public bool DeferWaterTeardownToWaterStages { get; set; }

        /// <summary>
        ///     Runs the Quickplay trim: keep the city the player spawns in and delete every other city,
        ///     prop and outlying terrain tile. Default false - an ordinary world build wants the whole map.
        ///
        ///     WHY A RUN OPTION AND NOT A READINESS CHECK. The registry has no notion of an optional stage:
        ///     a registered stage always runs, and <c>readinessCheck</c> is a REFUSAL - returning a reason
        ///     marks the stage Failed and RunRange aborts the entire remaining run. There is also a
        ///     <c>SkippedCached</c> status in the enum, but nothing in the project ever assigns it. So the
        ///     stage is always registered and no-ops itself, which is the convention the seven existing
        ///     "Skipped (...)" stages use and the same shape as DeferWaterTeardownToWaterStages above.
        /// </summary>
        public bool TrimForQuickplay { get; set; }

        /// <summary>
        ///     How far from the spawn city's centre the Quickplay trim keeps. The spawn point itself is
        ///     chosen at RUNTIME, so the trim keys on the city, not the point - see QuickplayTrimUtility.
        /// </summary>
        public float QuickplayKeepRadiusMeters { get; set; } = 1500f;

        /// <summary>
        ///     Deactivates every world tile outside the spawn region just before the world is published, so the
        ///     saved world opens with only the spawn region active. The runtime WorldTileContentStreamer switches
        ///     the rest on by distance, and Tools &gt; World &gt; City Pipeline &gt; World Tiles &gt; Reactivate All
        ///     Tiles restores everything in the editor. Nothing is deleted.
        ///     Default true - a published world ships in the spawn-region state.
        /// </summary>
        public bool DeactivateOutsideSpawnRegion { get; set; } = true;

        /// <summary>
        ///     How far from the spawn city's centre the spawn region reaches. Matches the Quickplay keep radius,
        ///     so the build-time region is the same city the runtime spawner picks.
        /// </summary>
        public float SpawnRegionRadiusMeters { get; set; } = 1500f;
    }
}
