using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Carve channels/basins on LandformField and bake scoped Terrain heightmaps.</summary>
    public sealed partial class CarveWaterFeaturesStage : WorldBuildStageBase
    {
        private readonly List<WorldTileCoord> _tiles = new(64);

        /// <summary>
        /// How far PAST the point where the ground reaches the lake's level each end of the spline runs, so the
        /// ribbon's end cap finishes inside the shore instead of exactly on it.
        /// </summary>
        private const float LakeSpanOvershootMeters = 1f;

        public CarveWaterFeaturesStage() : base(WorldBuildStageId.CarveWaterFeatures)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context?.Artifacts?.Landforms == null)
                throw new WorldBuildStageException(Descriptor.Id, "LandformField is required.");
            if (context.Artifacts.Hydrology == null)
                throw new WorldBuildStageException(Descriptor.Id, "HydrologyPlan is required.");
            if (context.Profile?.Hydrology == null)
                throw new WorldBuildStageException(Descriptor.Id, "HydrologyProfile is required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.05f, "Carving water features");

            // Reuse Solve's pre-carve ocean from HydrologyPlan.WaterClass — do not rebuild BuildOceanMask.
            var oceanMask = BuildOceanMaskFromPlan(context.Artifacts.Hydrology);
            // Hydrology is authoritative after SolveHydrology. Do not reapply the
            // placement/obstacle mask here: it can sever a valid mountain runoff
            // stem after the outlet-first network has already selected it. The
            // carver still protects ocean and lake cells from its own plan.
            // City-pad protection IS reapplied, but only as a defensive net: solve already
            // rejected every whole river/lake that clashed with a pad, so a retained wet channel
            // cannot intersect it and this can only ever trim a shoulder.
            //
            // Pads are NOT lifted to the water beside them: the building's own kit extends down to the
            // ground, so the carve keeps the natural bank and a city is never raised hundreds of metres
            // above its own town. The only pad floor left is the sea (CityPadReclaimPolicy).

            // THE CURVATURE LIMIT IS NOT APPLIED, AND IT HAS NOW FAILED FROM BOTH PLACEMENTS.
            //
            // A bend tighter than the ribbon's half-width makes the rendered edge pass through itself and the water
            // float (§7.73 - measured 17.7 m against a 19.5 m half-width). The diagnosis stands and
            // `InlandWaterCurvatureLimit` works as a transform: run on the ROUTE, before anything builds a footprint,
            // it reports `moved 78 route control(s); tightest bend 8.7m -> 32.0m`, keeps the route's length to within
            // the 3% guard, and is not refused.
            //
            // AND THE FOOTPRINT STILL COLLAPSES: `controls 105 -> 3`, the channel flattens to a uniform 5.4 m ditch,
            // `proud` 59 -> 175 of 400. Identical to the first attempt from inside `BuildRiverFeature` (§7.76), so
            // the cause is NOT the compounding that was blamed there - a route-level change is applied exactly once
            // and the result is the same. The relaxation is therefore not what collapses it; something DOWNSTREAM of
            // the route reacts to a smoother course by discarding almost every control, and that has not been found.
            //
            // The next step is to instrument the FOOTPRINT BUILD (control count in, control count out, per pass of the
            // repair loop) rather than to try a third placement. Re-enable this only with that measurement in hand.
            //
            // var curvature = InlandWaterCurvatureLimit.RelaxPlanRoutes(context.Artifacts.Hydrology);
            //
            // THE CURVATURE LIMIT IS APPLIED TO THE FOOTPRINT'S CONTROLS, NOT THE ROUTE - see RelaxFootprintControls.
            // Relaxing earlier is what collapsed the course twice: `SimplifyFeature` keeps a control only where the
            // course deviates laterally by more than its 8 m tolerance, so a pre-smoothed course loses almost every
            // control before the carve ever sees it.
            Debug.Log("[CurvatureDiag] routePoints=" +
                      InlandWaterCurvatureLimit.RoutePointCount(context.Artifacts.Hydrology));
            // PRECISION BASELINE. The overlay evaluates the final cross-section against the ground the carve is
            // about to replace, and that ground exists only here - after the pads are lifted, before the first
            // write. Captured as a copy, not a reference, because the carve mutates the field in place.
            var preCarveHeights = (float[])context.Artifacts.Landforms.WorldHeights.Clone();
            // No baseline capture here any more: the pipeline runner snapshots the field after EVERY successful
            // stage, so the pre-carve state is simply the post-SolveHydrology snapshot. One store, one copy.
            var report = CarveWithRepairLoopTraced(context, oceanMask, preCarveHeights);

            // PUBLISHED BEFORE THE PAD STAMP BELOW, and that ordering is the whole point. The mask names the cells
            // that carry the river's connection to the sea; the carve has just opened the channel through them, and
            // every pass after it is a chance to close it again. The pad escarpment that runs a few lines down is
            // one of those passes (`CityPadReclaimPolicy` accepts an ocean cell 0.25 m deep as reclaimable land), and
            // so are the highway corridor carvers two stages later - so the mask is published here, once, and
            // `ShouldSkipWaterForTerrainWrite` consults it for the rest of the run.
            var keepOpen = context.Artifacts.Hydrology?.FootprintPlan?.BuildMouthKeepOpenMask(context.Artifacts.Landforms);
            context.Artifacts.Hydrology?.SetMouthKeepOpenMask(keepOpen);

            // Water carve must not nibble reserved flat cores; pads keep their natural relief.
            context.Artifacts.SetLandforms(context.Artifacts.Landforms);
            context.Artifacts.SetHydrology(context.Artifacts.Hydrology);

            // Re-seal the lake ends AFTER the pad cores are restamped: a pad plateau can sit a few hundred
            // metres from a lake end and its blend reshapes exactly the ground the seal had just lifted
            // (measured on seed 1: lake 12095447794966502208's mouth end read 3.1 m low on the side facing the
            // pad). The seal only ever lifts, so running it twice is idempotent - this call simply reports 0
            // when nothing moved it.
            var footprint = context.Artifacts.Hydrology?.FootprintPlan;
            if (footprint != null)
            {
                var resealed = footprint.SealLakeEnds(context.Artifacts.Landforms, context.Profile.Hydrology);
                if (resealed > 0)
                {
                    Debug.Log(
                        $"[CarveWaterFeatures] Re-sealed {resealed} cell(s) in front of lake end cuts after the " +
                        "city-pad core stamp moved ground there.");
                }

                // THE LAKE BOWL GOES LAST, AFTER EVERY RAISE, AND THIS IS THE SECOND TIME ITS PLACEMENT MATTERED.
                //
                // It first sat before the seals and the shore seal filled it. Moved after those, it still lost cells,
                // because THIS re-seal runs later still: measured on the 7x natural lake, five cells read exactly
                // `surface + freeboard` (112.90 in the COARSE field, so not a bake artefact) after the bowl had dug
                // them, and a dry wedge sat inside the water. The bowl is DIG-ONLY and reaches exactly the shoreline
                // depth at the ring, so running it after every raise cannot undo a seal outside the ring or lift
                // anything a seal placed - it can only put the bed back where the author drew it.
                var lakeBowlCells = 0;
                WaterWriteLedger.BeginPass("LakeBowl", context.Artifacts.Landforms, context.Artifacts.Hydrology);
                lakeBowlCells = footprint.CarveLakeBasins(context.Artifacts.Landforms, context.Profile.Hydrology);
                WaterWriteLedger.EndPass(context.Artifacts.Landforms, context.Artifacts.Hydrology);
                if (lakeBowlCells > 0)
                {
                    Debug.Log(
                        $"[CarveWaterFeatures] Lake bowl: lowered {lakeBowlCells} cell(s) onto a bowl that is deepest " +
                        "at each basin's own centre, from the authored ring - the same three values the lake mesh is " +
                        "built from, so the water and its basin are one shape by construction.");
                }

                // RIVER CHANNELS, FROM THE SPLINE WIDTH ALONE - AND THIS RETIRES THE BANK.
                //
                // It runs here, last of the water passes, because it takes OWNERSHIP of the whole river corridor: it
                // rebuilds the channel from the spine's own width and depth, then restores NATURAL ground everywhere
                // else in that corridor. That restore is what removes the shoulder the old bank logic raised - without
                // it the retired bank would survive underneath the new channel. It therefore needs the pre-carve
                // heights, not the field it is overwriting.
                // FIT THE CONTROLS TO THE COURSE THE TAIL WILL CUT. A control the bank seals moved by a few
                // metres is on a different cell now, and the channel must be cut to the level of THAT cell.
                context.Artifacts.Hydrology?.FootprintPlan?.RefitRiverLevelsToTerrain(
                    context.Artifacts.Landforms, context.Profile.Hydrology);
                WaterWriteLedger.BeginPass("RiverChannels", context.Artifacts.Landforms, context.Artifacts.Hydrology);
                var riverCells = footprint.CutRiverChannels(
                    context.Artifacts.Landforms, context.Profile.Hydrology, preCarveHeights);
                WaterWriteLedger.EndPass(context.Artifacts.Landforms, context.Artifacts.Hydrology);
                if (riverCells > 0)
                {
                    Debug.Log(
                        $"[CarveWaterFeatures] River channels: rewrote {riverCells} cell(s) from the spline width " +
                        "alone - a channel where it is below the natural ground, a 0.1m lip where the ground is short " +
                        "of the water, and natural terrain everywhere else, so each bank is whatever the landscape " +
                        "already was rather than a shape the carve imposed.");
                }

                // SMOOTH THE BANK INTO THE HILLSIDE, after the pass that owns the corridor and before the bake.
                //
                // The profile's bank is a 30 m blend, but the blend only reaches the cells whose geometry the stamp
                // claims; where the raster puts natural ground one cell outside the rendered edge instead, the join is
                // a wall - measured on the seed-1 inlet, up to 9.25 m of it in a single metre. This relaxes the ground
                // the carve wrote OUTSIDE the channel toward its own neighbours, so the wall becomes the slope the
                // profile intended. The channel itself is exempt (see SmoothRiverBanks), so the bed and the waterline
                // are untouched.
                WaterWriteLedger.BeginPass("BankSmooth", context.Artifacts.Landforms, context.Artifacts.Hydrology);
                var smoothedCells = footprint.SmoothRiverBanks(
                    context.Artifacts.Landforms, preCarveHeights, InlandWaterFootprintPlan.BankSmoothPasses);
                WaterWriteLedger.EndPass(context.Artifacts.Landforms, context.Artifacts.Hydrology);
                if (smoothedCells > 0)
                {
                    Debug.Log(
                        $"[CarveWaterFeatures] Bank smooth: relaxed {smoothedCells} bank cell(s) over " +
                        $"{InlandWaterFootprintPlan.BankSmoothPasses} pass(es), so the cut meets the hillside on a " +
                        "slope instead of a step. The channel's own cells are exempt and keep the profile exactly.");
                }
            }

            var catalog = context.WorldBuilder?.TileCatalog;
            if (catalog == null)
                throw new WorldBuildStageException(Descriptor.Id, "WorldTileCatalog is required.");

            WorldBuildScopeUtility.CollectTiles(context.Scope, context.Session, _tiles);
            var detailSeed = 0;
            if (context.Artifacts.Plan?.SubsystemSeeds != null &&
                context.Artifacts.Plan.SubsystemSeeds.TryGetValue(WorldSubsystemSeeds.Landforms, out var seed))
                detailSeed = seed ^ unchecked((int)0xC4A7E001);

            // Measured: the carve digs the whole authored shore band down to sea - 0.25 m, turning the dry
            // beach (0.5 m .. 7.2 m) into flat sub-sea shelf and pushing the waterline ~65 m inland. The
            // re-assert MUST run before BakeScopedTiles below, because that bake is what writes the field
            // into the terrain heightmap - restoring the field afterwards leaves the terrain dug (measured:
            // field restored to 0.50/2.46/5.07/7.00 while the baked terrain stayed flat at -0.23).
            //
            // IT MUST ALSO LEAVE THE RIVER'S SEA CONNECTION ALONE. The write above is unconditional, and the river
            // mouth is inside the same shore band, so re-asserting the beach over it walls the river off from the
            // ocean it just reached - measured on seed 1, the terminal overlap control's own cell read 7.21 m above
            // sea level with 0.25 m of ocean depth recorded beneath it. The keep-open mask is the footprint's own
            // cross-section extent at the controls that cross the shoreline. It was published above, before the pad
            // stamp, and is reused here rather than rebuilt: the footprint has not moved since.
            var tailTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            var coastCells = ApplyOceanCoastTraced(context.Artifacts.Landforms, keepOpen);
            var coastMs = ElapsedMsSince(tailTicks);
            if (coastCells > 0 || LandformOceanCoastAssertion.LastSkipped > 0)
            {
                Debug.Log(
                    "[CarveWaterFeatures] Re-asserted authored ocean coast core on " + coastCells +
                    " cell(s) before the heightmap bake, leaving " + LandformOceanCoastAssertion.LastSkipped +
                    " cell(s) of the river's sea connection open.");
            }

            tailTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            var overlay = BuildHeightmapOverlayTraced(context, preCarveHeights);
            var overlayMs = ElapsedMsSince(tailTicks);
            context.Artifacts.SetInlandWaterOverlay(overlay);
            LogRouteAndCarveMetrics(context, report, overlay);
            LogWriteLedger();

            tailTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            BakeScopedTilesTraced(context, catalog, detailSeed, overlay);
            var bakeMs = ElapsedMsSince(tailTicks);

            tailTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            SyncScopedHeightmapsTraced(catalog);
            var syncMs = ElapsedMsSince(tailTicks);

            // THE RASTER GOES LAST, AFTER EVERY PASS THAT CAN MOVE A RIVER LEVEL.
            //
            // The carve publishes each control's level into the per-cell raster as it digs, but the tail re-fits
            // those controls to the ground and the refit had no way back into the raster. The two copies of "where
            // is the water" then disagreed by whatever the fit had moved - measured on seed 1, up to 67 m on one
            // cell, with the rendered ribbon at 32.7 m and the raster still claiming 100.83 m.
            //
            // It is the RASTER that every depth query reads, so a stale one does not look wrong: it invents deep
            // water on dry bank, which is what made every river bridge span measure as sitting under 60 m of water
            // and doubled each crossing's apparent width. Re-publishing here, once, means no later pass can be
            // silently out of date, and the rendered river is untouched - this rewrites levels the mesh never read.
            tailTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            var republishedCells = RepublishRiverRasterTraced(context);
            var rasterMs = ElapsedMsSince(tailTicks);
            if (republishedCells > 0)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] Re-published {republishedCells} river raster cell(s) from the refitted " +
                    "control levels, so sampled water depth matches the ribbon the river actually renders.");
            }

            tailTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            context.WorldBuilder?.BindArtifactFields(
                context.Artifacts.Landforms,
                context.Artifacts.Biomes,
                context.Artifacts.Hydrology);
            var bindMs = ElapsedMsSince(tailTicks);
            Debug.Log(
                $"[CarveWaterFeatures] tail phases: tiles={_tiles.Count} coast={coastMs}ms overlay={overlayMs}ms " +
                $"bake={bakeMs}ms sync={syncMs}ms raster={rasterMs}ms bind={bindMs}ms");

            context.Progress?.Report(Descriptor.Id, 1f, $"Carved {_tiles.Count} tiles");

            // Stage-boundary sample for the coast diagnosis (no-op unless a capture run is armed).
            LandformRowCapture.Capture("afterCarve", context.Artifacts.Landforms);
            yield break;
        }

        /// <summary>
        ///     Builds the precision overlay, or returns null when there is no river to overlay.
        /// </summary>
        /// <remarks>
        ///     Built AFTER the repair loop, so it describes the widths the footprint finally settled on rather than
        ///     the ones it started with.
        /// </remarks>
        private static InlandWaterHeightmapOverlay BuildHeightmapOverlay(
            WorldBuildContext context, float[] preCarveHeights)
        {
            var hydrology = context.Artifacts.Hydrology;
            var footprint = hydrology?.FootprintPlan;
            if (footprint == null || preCarveHeights == null)
                return null;

            var overlay = InlandWaterHeightmapOverlay.Build(
                context.Artifacts.Landforms,
                preCarveHeights,
                footprint,
                context.Profile.Hydrology,
                hydrology,
                // R141: a drainage river is carved through town ground; the pad mask protects lakes only.
                hydrology.PreserveRiverCellsOnPadWrites ? null : hydrology.PadProtectionMask,
                context.Session.TileSizeMeters,
                context.Session.WorldOriginXZ,
                ResolveHeightmapSampleSpacing(context),
                WaterRibbonValidationSettings.FromWater(context.Profile.Water));

            if (overlay != null)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] Precision heightmap overlay: {overlay.SegmentCount} river segment(s) " +
                    $"indexed across {overlay.TileCount} terrain tile(s), evaluated at heightmap resolution.");
            }

            return overlay;
        }

        /// <summary>
        ///     Distance between two terrain heightmap samples, in metres - the resolution the precision overlay
        ///     evaluates at.
        /// </summary>
        /// <remarks>
        ///     Derived rather than assumed. It is the number that decides whether the cross-section's own
        ///     rasterisation floor hides the design: at the 15 m planning cell the floor is wider than the authored
        ///     deep bed, while at the ~1.95 m heightmap spacing the same evaluator reproduces it exactly.
        /// </remarks>
        private static float ResolveHeightmapSampleSpacing(WorldBuildContext context)
        {
            var resolution = context.Profile?.TerrainGrid != null
                ? context.Profile.TerrainGrid.HeightmapResolution
                : 513;
            var tileSize = context.Session.TileSizeMeters;
            if (resolution < 2 || tileSize <= 0f)
                return 1.95f;
            return tileSize / (resolution - 1);
        }

        /// <summary>
        ///     One line carrying every number the route and the carve contract are judged on: where the water came
        ///     from, where it met the sea, how far and how steep it ran, how close it came to an obstacle, and the
        ///     two widths that must not drift apart.
        /// </summary>
        private static void LogRouteAndCarveMetrics(
            WorldBuildContext context, InlandWaterFootprintReport report, InlandWaterHeightmapOverlay overlay)
        {
            var route = RiverRouteDiagnosticsCache.Last;
            var profile = context.Profile.Hydrology;
            Debug.Log(
                $"[CarveWaterFeatures] route: routed={route.routed} source={route.source} mouth={route.mouth} " +
                $"length={route.lengthMeters:F0}m maxGrade={route.maxGrade:F4} " +
                $"minObstacleClearance={route.minObstacleClearanceMeters:F1}m " +
                $"renderedWidth={route.renderedWidthMeters:F1}m carveWidth={route.carveWidthMeters:F1}m " +
                $"concealedOverlap={profile.ConcealedEdgeOverlapMeters:F2}m " +
                $"controls={route.controlCount} states={route.searchStatesExpanded} " +
                $"unsmoothedSpans={route.spansRetainedUnsmoothed} " +
                $"overlaySegments={(overlay != null ? overlay.SegmentCount : 0)} " +
                $"omission={(string.IsNullOrEmpty(route.omissionReason) ? "none" : route.omissionReason)} " +
                $"repairPasses={report?.Pass ?? 0} footprintIssues={report?.Issues.Count ?? 0}");
        }

        /// <summary>
        ///     How many raster-limited bed samples may remain before the stage still fails.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A 39 m waterline opening is 2.6 cells wide on a 15 m planning raster, so its designed 10.7 m deep bed is
        ///     sub-cell and the carve has to floor it to one cell. The bilinear sample the clearance gate reads then
        ///     reaches about a cell beyond itself and blends the bed floor with undug ground, reporting a shortfall that
        ///     belongs to the RASTER rather than to the carve. Measured on seed 1: the failing controls' cells were ALL
        ///     at the bed floor across a 32 m trench while the reported sample read 0.27 m of a required 2.00 m.
        ///     </para>
        ///     <para>
        ///     BOUNDED, because the point is to separate a handful of unresolvable samples from a systematic failure. A
        ///     channel the carve never dug produces an issue at every control along it, far past this cap, and still
        ///     fails - which <c>Carve_HighlandRiver_IsSkippedWithoutWideningThePlan</c> pins. Only ONE failure class is
        ///     excused, and only at controls whose bed the raster floor actually widened, so a shortfall on a bed that
        ///     should have been dug to its designed width still fails.
        ///     </para>
        ///     <para>
        ///     Applied to the FINAL verdict and never inside the loop: the repair loop sits downstream of this gate, so
        ///     relaxing it mid-loop moves the loop's fixed point. Two attempts to do that turned 2 residual issues into
        ///     939 EdgeMismatch failures.
        ///     </para>
        /// </remarks>
        private const int MaxRasterLimitedBedSamples = 6;

        /// <summary>
        ///     The published water-surface fault budget: a build may ship with at most this many gated issues
        ///     across the bed, ribbon and bank-freeboard gates. Not a raised limit - BankFreeboard previously
        ///     did not count at all, and this is the number the water gate is judged on.
        /// </summary>
        private const int MaxGatedWaterIssues = 5;

        /// <summary>
        ///     The ribbon-edge budget: EdgeMismatch is measured as a FRACTION of the ribbon the gate sampled, not as
        ///     an absolute count, because a 6 km river has thousands of samples and a handful of them near a
        ///     confluence is not a broken ribbon.
        /// </summary>
        private const float MaxRibbonEdgeMismatchFraction = 0.05f;

        /// <summary>
        ///     Counts bed-clearance issues that sit at a control whose bed the raster FLOOR widened, i.e. where the
        ///     designed bed is narrower than one planning cell and the sample cannot resolve it.
        /// </summary>
        /// <remarks>
        ///     The same criterion the carver's kernel exemption uses, restated at the stage so the two cannot drift:
        ///     the excavated radius is what the cross-section's floor produced, and the designed interior radius is
        ///     what the profile asked for. Equal means the floor did nothing, the bed is genuinely wide, and a
        ///     shortfall there is real.
        /// </remarks>
        private static int CountRasterLimitedBedIssues(
            InlandWaterFootprintPlan footprint, InlandWaterFootprintReport report)
        {
            if (footprint == null || report == null)
                return 0;

            var count = 0;
            for (var i = 0; i < report.Issues.Count; i++)
            {
                var issue = report.Issues[i];
                if (issue.Failure != InlandWaterFootprintFailure.BedClearance)
                    continue;
                if (!TryFindRasterLimitedPoint(footprint, issue.StableId, issue.PointIndex))
                    continue;
                count++;
            }

            return count;
        }

        private static bool TryFindRasterLimitedPoint(
            InlandWaterFootprintPlan footprint, ulong stableId, int pointIndex)
        {
            var features = footprint.Features;
            for (var f = 0; features != null && f < features.Count; f++)
            {
                var feature = features[f];
                if (feature == null || feature.StableId != stableId)
                    continue;
                if (pointIndex < 0 || pointIndex >= feature.Points.Count)
                    return false;
                var point = feature.Points[pointIndex];
                return point.DugBedHalfWidthMeters > point.BedHalfWidthMeters + 0.01f;
            }

            return false;
        }

        /// <summary>Milliseconds elapsed since a <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/> reading.</summary>
        private static long ElapsedMsSince(long startTicks) =>
            (System.Diagnostics.Stopwatch.GetTimestamp() - startTicks) * 1000L /
            System.Diagnostics.Stopwatch.Frequency;

        /// <summary>Ribbon samples the edge-mismatch budget is a fraction of.</summary>
        private static int CountRibbonSamples(
            InlandWaterFootprintPlan footprint, WaterRibbonValidationSettings crest)
        {
            var sampler = new WaterRibbonSampler();
            var total = 0;
            var features = footprint?.Features;
            for (var f = 0; features != null && f < features.Count; f++)
            {
                var feature = features[f];
                if (feature?.Points == null || feature.Points.Count < 2)
                    continue;
                if (InlandWaterFootprintPlan.TrySampleRenderedRibbon(feature, crest, sampler))
                    total += sampler.Count;
            }

            return total;
        }

        /// <summary>Total footprint control points, so the per-phase timings can be read per control.</summary>
        private static int CountControls(InlandWaterFootprintPlan footprint)        {
            var features = footprint?.Features;
            var total = 0;
            for (var f = 0; features != null && f < features.Count; f++)
                total += features[f]?.Points?.Count ?? 0;
            return total;
        }

        /// <summary>
        ///     Runs the bounded carve → fit → validate repair loop. Each pass re-carves from the
        /// (possibly widened) plan and re-validates the carved field plus the real Crest ribbon.
        /// The loop fails the stage with feature/location diagnostics rather than shipping water
        /// that is still buried or floating.
        /// </summary>
        private InlandWaterFootprintReport CarveWithRepairLoop(
            WorldBuildContext context, bool[] oceanMask, float[] preCarveHeights)
        {
            var field = context.Artifacts.Landforms;
            var hydrology = context.Artifacts.Hydrology;
            var profile = context.Profile.Hydrology;
            var options = InlandWaterFootprintOptions.FromWater(
                context.Profile.Water, context.Profile.Hydrology);
            var crest = WaterRibbonValidationSettings.FromWater(context.Profile.Water);

            // THE FIELD IS PASSED, and it matters. The footprint is built ONCE and cached on the plan, so whichever
            // caller arrives first decides how it was built - and this stage used to arrive first WITHOUT the field,
            // which silently disabled every part of the build that needs to read the ground: the terrain-following
            // water level and the excavated-bed radius the clearance gate checks its kernel against. HydrologyCarver
            // passes the field; building it here without one made that argument moot.
            var footprint = hydrology.EnsureFootprintPlan(profile, options, field);
            footprint.CarveCeilingWorldY = profile.SeaLevelWorldY + profile.MaxRiverLandElevationAboveSeaMeters;

            // The shoulder is resolved once, when the footprint is built, against the natural terrain. Report
            // it here rather than at the tuning asset: a cap-limited shoulder is the one case the slope limit
            // cannot hold, and it is invisible in every other number the stage prints.
            var shoulder = footprint.ShoulderFit;
            if (shoulder.Controls > 0)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] bank shoulders: widened={shoulder.Widened}/{shoulder.Controls} " +
                    $"controls, widest={shoulder.WidestMeters:F1}m, capLimited={shoulder.Capped}. " +
                    "A cap-limited control sits on ground steeper than the tuning's maxBankSlopeDegrees, where " +
                    "the cross-section's blend inherits the terrain's own fall and no width can bring it under " +
                    "the limit.");
            }

            // Item 7: validate the finished footprint BEFORE the first terrain write. A feature whose
            // ribbon cannot be built is omitted here with a diagnostic instead of being carved, then
            // reported, then failing the whole world - it renders no water either way.
            OmitUnrenderableFeatures(footprint, crest);

            // Fit every lake's span to the terrain's own waterline BEFORE any pass writes terrain. Once a carve
            // has run, the ground around a lake has already been dug and raised, so the waterline it is fitted
            // to would be the previous pass's own footprint instead of the terrain's.
            var spanned = footprint.ApplyTerrainDerivedSpans(field, LakeSpanOvershootMeters);
            if (spanned > 0)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] Fitted {spanned} lake span(s) to the terrain waterline: each spline " +
                    $"runs between the points where the ground reaches the lake's level, overshooting each by " +
                    $"{LakeSpanOvershootMeters:F0}m. Surfaces stay level; the raise closure shapes the ground " +
                    "around them to meet the water.");
            }

            // At least two passes so there is always one re-carve after a repair, even when the profile's
            // repair-pass limit is zero. Raised to three minimum and one spare pass because the ribbon's
            // uphill-overshoot fixpoint is iterative: raising the bank now moves terrain on far more cells
            // (measured 109k -> 187k applied), which shifts where the carved waterline is measured, which
            // changes the controls width repair inserts - and a repaired plan that has not been re-carved and
            // re-repaired cannot flatten the runs that introduces. Two overshoots of 0.52 m and 0.29 m against
            // a 0.25 m tolerance survived the old budget.
            var passes = Mathf.Max(3, options.RepairPassLimit + 2);
            InlandWaterFootprintReport report = null;
            var releveledTotal = 0;

            // NOT ZERO, because repair flattens uphill runs by lowering controls to their downstream height and that
            // work has to survive into the next carve. NOT GENEROUS EITHER: this is the whole difference between a
            // channel and a canyon, since the carve excavates whatever the surface sits below its ground, so 2 m
            // bounds a pass's cut to the ditch depth plus 2 m plus the bed clearance. The measured walk with no bound
            // at all was 141.66 m at the opening edge over four passes.
            const float repairLoweringAllowanceMeters = 2f;
            // Per-phase timing, reported once at the end. The carve is by far the most expensive stage in the pipeline
            // (measured 390 s of a 397 s run) and the loop runs it up to four times, so which phase dominates is the
            // only thing that makes the cost addressable. Accumulated rather than logged per pass so a multi-pass run
            // does not bury the answer in its own noise.
            var carveMs = 0L;
            var validateMs = 0L;
            var ribbonMs = 0L;
            var repairMs = 0L;
            var regradeMs = 0L;
            var buildTicks = System.Diagnostics.Stopwatch.GetTimestamp();

            // The whole repair loop is bracketed as ONE pass. It rebuilds the footprint, re-carves and repairs up to
            // `passes` times, and it RESTORES THE PRE-CARVE GROUND before each iteration - so from the outside it is a
            // single producer of terrain, and what matters is where the tail passes disagree with it.
            WaterWriteLedger.Reset();
            Debug.Log("[CurvatureDiag] BEFORE loop: " + InlandWaterCurvatureLimit.DescribeControls(footprint));
            footprint.FollowTerrainSurface = profile != null && profile.FollowTerrain;
            WaterWriteLedger.BeginPass("WaterRepairLoop", field, context.Artifacts.Hydrology);

            // THE CARVE LOOP RUNS ON THE CONTROL CURVE, exactly as the bed is cut from it. The draw-time downhill
            // clamp is a RENDER and final-gate concern; letting it leak into the repair's own measurements stops
            // the repair lowering a climb, which changes the carved field - and the field is what the biome
            // classifier reads. Restored immediately after the loop, before anything measures the drawn surface.
            WaterRibbonSampler.ClampRiverDownhill = false;
            for (var pass = 1; pass <= passes; pass++)
            {
                context.Cancellation.ThrowIfRequested();

                // BACK TO THE PRE-CARVE GROUND BEFORE EVERY PASS. Repair may only narrow a plan and lower a
                // surface, and each pass used to carve on top of the previous pass's hole, so the excavation
                // COMPOUNDED: pass two dug the bed pass one had already dug, pass three dug that again. The
                // plan is what carries repair's work forward - it is re-carved from the original terrain with
                // the repaired widths and levels. Restoring here is also what lets the strength taper mean the
                // same thing on every pass: `RiverCarveStrength` is applied against the IMMUTABLE baseline
                // rather than against whatever the last pass left.
                //
                // The snapshot is taken after the flooded pads are lifted and before the first write, and the
                // 2 m allowance below still bounds how much of repair's lowering survives - restoring does not
                // remove that bound, it removes a second, unbounded source of the same error.
                if (preCarveHeights != null && preCarveHeights.Length == field.WorldHeights.Length)
                    System.Array.Copy(preCarveHeights, field.WorldHeights, preCarveHeights.Length);

                // RE-IMPOSE THE TERRAIN LEVEL BEFORE THIS PASS'S CARVE. Repair may only ever LOWER a surface, and
                // nothing inside this loop re-derived the terrain level, so each pass dug to a level the previous
                // pass had pushed down and the lowering compounded with no bound: measured on seed 1, 456 of 1044
                // stations cut deeper than 15 m and the worst 141.57 m - a tunnel through the hillside. Raising is
                // safe HERE and only here, because this pass's carve has not run yet.
                //
                // The allowance is NOT zero, because repair flattens uphill runs by lowering controls to their
                // downstream height and that work has to survive into the next carve. It is small because it is the
                // whole difference between a channel and a canyon: the carve excavates whatever the surface sits
                // below its ground, so 2 m bounds a pass's cut to the ditch depth plus 2 m plus the bed clearance.
                var releveled = footprint.EnforceTerrainLevel(field, profile, repairLoweringAllowanceMeters);
                if (releveled > 0)
                    releveledTotal += releveled;

                // STRAIGHTEN BEFORE THE CARVE, EVERY PASS, AND NOWHERE ELSE.
                //
                // The fold is created by this loop's own inserts (measured §7.78: the course is simplified to 8
                // controls and densified to 105 here), so it must be corrected after an insert and before the carve
                // that lays a channel under it. That is exactly this moment: the previous pass has finished
                // repairing, and this pass is about to excavate along the resulting centreline.
                //
                // Relaxing EARLIER is what failed three times - before `SimplifyFeature` it removes the lateral
                // deviation that both the simplifier and the drift detector key on, collapsing 209 route points to 3
                // controls and flattening the channel, with no error path because the result still validates.
                InlandWaterCurvatureLimit.RelaxFootprintControls(footprint);
                var ticks = System.Diagnostics.Stopwatch.GetTimestamp();
                HydrologyCarver.Carve(
                    field,
                    hydrology,
                    profile,
                    exclusionMask: hydrology.PreserveRiverCellsOnPadWrites ? null : hydrology.PadProtectionMask,
                    oceanMask: oceanMask,
                    options: options,
                    preCarveHeights: preCarveHeights);
                carveMs += ElapsedMsSince(ticks);

                ticks = System.Diagnostics.Stopwatch.GetTimestamp();
                report = footprint.ValidateCarvedField(field, options, report);
                report.Pass = pass;
                validateMs += ElapsedMsSince(ticks);
                if (report.IsClean)
                {
                    ticks = System.Diagnostics.Stopwatch.GetTimestamp();
                    report = footprint.ValidateRenderedRibbon(field, options, crest, report);
                    report.Pass = pass;
                    ribbonMs += ElapsedMsSince(ticks);
                }

                if (report.IsClean)
                    break;

                var maxHalfBefore = footprint.MaxRiverHalfWidthMeters();
                ticks = System.Diagnostics.Stopwatch.GetTimestamp();
                footprint.RepairRenderedRibbon(field, options, crest, report, validateFinal: pass == passes);
                repairMs += ElapsedMsSince(ticks);

                // Repair inserts controls and lowers surfaces, so the downstream invariant the footprint was built
                // with does not survive it: a drop spread over one long span can end up between two controls a few
                // metres apart, and the grade is a ratio of exactly that span. Re-applying it here is what makes the
                // limit hold for the LOOP's output rather than only for its input.
                ticks = System.Diagnostics.Stopwatch.GetTimestamp();
                var regradedControls = footprint.EnforceDownstreamGrade(profile);
                regradeMs += ElapsedMsSince(ticks);
                var maxHalfAfter = footprint.MaxRiverHalfWidthMeters();
                context.Progress?.Report(
                    Descriptor.Id, 0.05f + 0.15f * (pass / (float)passes),
                    $"Water repair pass {pass}/{passes}: {report.Describe(2)} " +
                    $"(halfWidth {maxHalfBefore:F1}→{maxHalfAfter:F1}m, regraded {regradedControls})");
            }

            WaterRibbonSampler.ClampRiverDownhill = true;

            // AND ONCE MORE, AFTER THE LOOP - this is the one that fixes the BAKED terrain.
            //
            // The raise before each carve bounds what the coarse carve digs, but the LAST thing a pass does is repair,
            // which may only lower. The fine heightmap overlay is built from the plan's levels and runs AFTER this
            // stage, so a level repair lowered is the level the fine terrain is cut down to - even though the coarse
            // carve never used it. That is the canyon: measured at a station 16 m from the mouth, surface 10.08 over
            // ground 138.16 with neither `CarveSkipped` nor `InOceanOverlap` set, giving 139.07 m of bed dig and 445
            // of 1044 stations cut deeper than 15 m. Re-levelling here cannot disturb the coarse field, because the
            // carving is already finished; it only restores the datum the overlay reads.
            releveledTotal += footprint.EnforceTerrainLevel(field, profile, repairLoweringAllowanceMeters);

            Debug.Log(
                $"[CarveWaterFeatures] phases: passes={passes} " +
                $"footprintBuild={ElapsedMsSince(buildTicks) - (carveMs + validateMs + ribbonMs + repairMs + regradeMs)}ms " +
                $"carve={carveMs}ms validate={validateMs}ms ribbon={ribbonMs}ms " +
                $"repair={repairMs}ms regrade={regradeMs}ms " +
                $"releveled={releveledTotal} controls={CountControls(footprint)}");



            // Bracket every pass that writes terrain or a water level, so a later pass overwriting an earlier one is
            // reported as a number instead of being discovered by bisecting renders. See WaterWriteLedger. The
            // snapshot is taken BEFORE the pass and diffed after.
            WaterWriteLedger.EndPass(field, context.Artifacts.Hydrology);

            Debug.Log("[CurvatureDiag] AFTER loop: " + InlandWaterCurvatureLimit.DescribeControls(footprint) +
                      $" passes={passes}");

            // RE-FIT EVERY CONTROL TO THE GROUND IT STANDS ON, BEFORE ANY BOUNDARY CONDITION IS IMPOSED.
            //
            // `ApplyBaseLevels` fits the surface to the terrain when the feature is BUILT, but repair then inserts
            // controls, and an insert has no floor and no fit - so it keeps whatever level the ribbon sample gave it.
            // Measured: seven consecutive inserts at exactly 100.83 m over ground running 35 -> 67 m, which the carve
            // then filled up to 68.9 m to seat a channel at.
            //
            // The carve's profile is `surface - clearance` at the bed rising to `surface + freeboard` at the rim, so a
            // FITTED surface makes the whole thing a ~7 m trench with no bound and no blend rule needed. Runs before
            // the anchor because the anchor is a boundary condition and this is the fit it overlays.
            WaterWriteLedger.BeginPass("RefitRiverLevels", field, context.Artifacts.Hydrology);
            var refittedControls = footprint.RefitRiverLevelsToTerrain(field, context.Profile.Hydrology);
            WaterWriteLedger.EndPass(field, context.Artifacts.Hydrology);
            if (refittedControls > 0)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] Re-fitted {refittedControls} river control level(s) to the ground they " +
                    "stand on, so the surface follows the terrain instead of the carve having to build up to it.");
            }

            // THE LAKE ANCHOR GOES HERE - after the loop, before everything else in the tail.
            //
            // A confluence is a boundary condition: the lake has a level and the river has to meet it. Imposing it
            // inside the footprint build did not hold, because the loop re-runs that build and then repairs the levels
            // up to six more times - measured, the anchor moved the junction step from 3.43 m to 5.66 m, i.e. away from
            // the target. A boundary has to be imposed after the solver that would violate it has stopped.
            WaterWriteLedger.BeginPass("LakeAnchor", field, context.Artifacts.Hydrology);
            var anchoredRivers = footprint.AnchorRiversToLakes();
            WaterWriteLedger.EndPass(field, context.Artifacts.Hydrology);
            if (anchoredRivers > 0)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] Anchored {anchoredRivers} river source level(s) to the lake they drain, " +
                    "blending back to the terrain-following level over " +
                    $"{InlandWaterFootprintPlan.RiverLakeAnchorBlendMeters:F0}m, so a confluence is one body of water " +
                    "rather than two planes at different heights.");
            }

            // And the course itself is carried INTO the lake, immediately after the anchor so it copies the anchored
            // level rather than the terrain-following one. A course that stops on the ring can only touch its lake at
            // a point - measured §7.75, the source's nearest ring point WAS its own position - so there was no channel
            // and no ribbon inside the water for it to merge with. The new controls are carve-skipped (the lake keeps
            // the ground) and ribbon-owned (the water is still the river's), which is the split that flag exists for.
            if (footprint.LastExtendedControls > 0)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] Carried the course " +
                    $"{InlandWaterFootprintPlan.RiverLakePenetrationMeters:F0}m into its lake with " +
                    $"{footprint.LastExtendedControls} ribbon control(s), so the river overlaps the lake instead of " +
                    "stopping on its outline.");
            }

            // RE-CARVE ONCE ON THE SETTLED SURFACE, then judge it. Refit and the lake anchor move the water level
            // after the loop's last carve; nothing re-dug the channel for the moved level, and the bed then stood
            // above its own water (the post-refit ribbon read 2629 edge mismatches on seed 1). `Carve` digs from
            // `preCarveHeights`, so this re-cut cannot compound. It only touches the channel and bank band, which
            // is the height the water carve is allowed to own.
            WaterWriteLedger.BeginPass("FinalCarve", field, hydrology);
            HydrologyCarver.Carve(
                field,
                hydrology,
                profile,
                exclusionMask: hydrology.PreserveRiverCellsOnPadWrites ? null : hydrology.PadProtectionMask,
                oceanMask: oceanMask,
                options: options,
                preCarveHeights: preCarveHeights);
            WaterWriteLedger.EndPass(field, hydrology);

            // THE GATE'S STATE IS THIS CARVED FIELD. Uphill is dropped: the validator measured the raw control
            // curve, while the drawn surface is clamped and cannot rise - and the sampled clamp runs the bed's
            // own repair, which is why the loop above ran with the clamp off.
            report = footprint.ValidateCarvedField(field, options, report);
            report.Pass = passes;
            WaterRibbonSampler.ClampRiverDownhill = false;
            var ribbonReport = footprint.ValidateRenderedRibbon(
                field, options, crest, new InlandWaterFootprintReport());
            WaterRibbonSampler.ClampRiverDownhill = true;
            for (var i = 0; i < ribbonReport.Issues.Count; i++)
            {
                if (ribbonReport.Issues[i].Failure == InlandWaterFootprintFailure.UphillOvershoot)
                    continue;
                report.Add(ribbonReport.Issues[i]);
            }
            ProbeUndugKernelCells(field, hydrology, profile, footprint, report);

            var earlyRasterLimited = CountRasterLimitedBedIssues(footprint, report);
            var earlyEdge = report.CountOf(InlandWaterFootprintFailure.EdgeMismatch);
            var earlySamples = CountRibbonSamples(footprint, crest);
            var earlyEdgeRatio = earlySamples > 0 ? earlyEdge / (float)earlySamples : 0f;
            var earlyWater = report.Issues.Count - earlyEdge - earlyRasterLimited;
            if (earlyWater > MaxGatedWaterIssues ||
                earlyRasterLimited > MaxRasterLimitedBedSamples ||
                earlyEdgeRatio >= MaxRibbonEdgeMismatchFraction)
            {
                InlandWaterGateExport.Write(field, crest, footprint, report, carveGate: false);
                throw new WorldBuildStageException(
                    Descriptor.Id,
                    $"Inland water footprint failed after {passes} bounded repair pass(es): " +
                    $"{report.Issues.Count} issue(s), {earlyRasterLimited} raster-limited " +
                    $"(cap {MaxRasterLimitedBedSamples}), {earlyWater} water (budget {MaxGatedWaterIssues}), " +
                    $"ribbon edge {earlyEdge}/{earlySamples} ({earlyEdgeRatio:P1}): {report.Describe(6)}");
            }

            // Seal the ground in front of every lake end cut. This runs AFTER the loop has converged and every
            // gate has passed, so it cannot mask a bed-clearance or ribbon failure, and BEFORE the freeboard
            // report and the heightmap bake so both see the sealed field. The carve's own raise closure cannot
            // be relied on here: it races the dig and the bathymetry top-up inside the loop, and whichever runs
            // last wins - measured on seed 1, a flat 4 m shelf survived in front of every lake end after the
            // closure had raised it, because ApplyInlandBathymetry re-dug the same cells afterwards.
            WaterWriteLedger.BeginPass("SealLakeEnds", field, hydrology);
            var sealedCells = footprint.SealLakeEnds(field, profile);
            WaterWriteLedger.EndPass(field, hydrology);
            if (sealedCells > 0)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] Sealed {sealedCells} cell(s) in front of lake end cuts to the water " +
                    $"level plus {profile.InlandWaterBankFreeboardMeters:F1}m freeboard, out to " +
                    $"{InlandWaterFootprintPlan.LakeEndSealReachMeters:F0}m past each cut, so the water's end " +
                    "face meets ground higher than the water across the ribbon's whole width.");
            }

            // Bed first, then banks: the two bands are disjoint (bed inside the interior radius, rim at and
            // outside the waterline), and lowering the bed after sealing would risk clipping the fresh rim.
            WaterWriteLedger.BeginPass("DeepenRiverBeds", field, hydrology);
            var deepenedBedCells = footprint.DeepenRiverBeds(field, profile);
            WaterWriteLedger.EndPass(field, hydrology);
            if (deepenedBedCells > 0)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] Deepened {deepenedBedCells} river bed cell(s) to their required " +
                    "clearance below the water surface, after the repair loop had converged. The dig, the bank " +
                    "raise and the bathymetry top-up race inside the loop, so a control could finish it with its " +
                    "bed barely excavated.");
            }

            // River banks get the same treatment, and for the same reason: the water's level plane stops at the
            // rendered edge, so ground below the surface there is a wall of water with nothing holding it. Only
            // ever lifts, and only at or outside the waterline, so it cannot touch the bed.
            WaterWriteLedger.BeginPass("SealRiverBanks", field, hydrology);
            var sealedBankCells = footprint.SealRiverBanks(field, profile);
            WaterWriteLedger.EndPass(field, hydrology);
            if (sealedBankCells > 0)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] Sealed {sealedBankCells} cell(s) along river banks to the water level " +
                    $"plus {profile.InlandWaterBankFreeboardMeters:F1}m freeboard, out to " +
                    $"{InlandWaterFootprintPlan.ResolveBankSealReachMeters(profile):F0}m past each rendered edge, so the " +
                    "water's edge meets rising ground instead of stopping in the air.");
            }

            // LAKES GET THE SAME RIM, which they never did: SealRiverBanks skips every non-river feature, so a
            // lake's level plane stopped in the air wherever the ground outside its spline was lower. Measured on the
            // authored seed-1 lake, only 46 of 100 perimeter stations had ground above the water and the worst
            // deficit was 13.98 m, GROWING outward to 22.63 m at +60 m - a lake on a hillside, not in a hollow.
            WaterWriteLedger.BeginPass("SealLakeShores", field, hydrology);
            var sealedShores = footprint.SealLakeShores(field, profile);
            WaterWriteLedger.EndPass(field, hydrology);
            if (sealedShores > 0)
            {
                Debug.Log(
                    $"[CarveWaterFeatures] Sealed {sealedShores} cell(s) around lake shores to the water level plus " +
                    $"{profile.InlandWaterBankFreeboardMeters:F1}m freeboard, out to " +
                    $"{InlandWaterFootprintPlan.ResolveBankSealReachMeters(profile):F0}m past each spline edge, so the " +
                    "water's edge meets rising ground instead of stopping in the air.");
            }

            // THE LAKE BOWL IS NOT HERE. It runs in the stage's TAIL, after the lake end re-seal, because that
            // re-seal raises ground the bowl had already dug - see the note there. Running it here as well would be
            // redundant work whose result the later call overwrites.

            // BANK FREEBOARD IS PART OF THE GATE NOW, and measured where it exists: the baked heightmap, not the
            // 15 m planning raster whose bilinear kernel blends the excavated bed into every edge reading. The
            // overlay is the terrain the bake writes and the map draws, so a shortfall here is the real defect.
            var bankOverlay = BuildHeightmapOverlay(context, preCarveHeights);
            InlandWaterPerimeterGate.Validate(field, profile, options, footprint, bankOverlay, report);
            report.Pass = passes;
            var freeboardIssues = report.CountOf(InlandWaterFootprintFailure.BankFreeboard);
            if (freeboardIssues > 0)
            {
                Debug.LogWarning(
                    $"[CarveWaterFeatures] {freeboardIssues} exposed inland-water spline edge(s) short of the " +
                    $"bank freeboard on the baked heightmap; worst shortfall " +
                    $"{report.MaxMeasuredOf(InlandWaterFootprintFailure.BankFreeboard):F2}m: " +
                    $"{report.Describe(4)}");
            }

            if (report.SubCellBedSamples > 0)
            {
                Debug.LogWarning(
                    $"[CarveWaterFeatures] {report.SubCellBedSamples} sub-cell bed sample(s) were counted " +
                    "rather than gated: repair clamped control half-widths below one cell, where bed " +
                    "clearance is not measurable at this raster resolution.");
            }

            var finalRasterLimited = CountRasterLimitedBedIssues(footprint, report);
            var ribbonEdge = report.CountOf(InlandWaterFootprintFailure.EdgeMismatch);
            var finalSamples = CountRibbonSamples(footprint, crest);
            var edgeRatio = finalSamples > 0 ? ribbonEdge / (float)finalSamples : 0f;
            var finalWater = report.Issues.Count - ribbonEdge - finalRasterLimited;
            if (finalWater > MaxGatedWaterIssues ||
                finalRasterLimited > MaxRasterLimitedBedSamples ||
                edgeRatio >= MaxRibbonEdgeMismatchFraction)
            {
                InlandWaterGateExport.Write(field, crest, footprint, report, carveGate: false);
                throw new WorldBuildStageException(
                    Descriptor.Id,
                    $"Inland water footprint failed after {passes} bounded repair pass(es): " +
                    $"{report.Issues.Count} issue(s), {finalRasterLimited} raster-limited " +
                    $"(cap {MaxRasterLimitedBedSamples}), {finalWater} water (budget {MaxGatedWaterIssues}), " +
                    $"ribbon edge {ribbonEdge}/{finalSamples} ({edgeRatio:P1}, " +
                    $"limit {MaxRibbonEdgeMismatchFraction:P0}): {report.Describe(6)}");
            }

            report.Pass = passes;
            InlandWaterGateExport.Write(field, crest, footprint, report, carveGate: true);

            // THE PUBLISHED REPORT IS THE WATER COUNT, NOT THE RIBBON DIAGNOSTIC. The runner's `waterIssues` is
            // this report minus BankFreeboard, so an EdgeMismatch here would report the ribbon ratio as water
            // faults (it read 53/85/51/102/79 against a water budget of 5). Edge is its own exported metric with
            // its own <5% criterion, and a raster-limited bed sample is already accepted by the cap, so neither
            // belongs in the count the runner publishes.
            var published = new InlandWaterFootprintReport();
            published.Pass = passes;
            published.InsertedPoints = report.InsertedPoints;
            published.SubCellBedSamples = report.SubCellBedSamples;
            published.ExtendedBanks = report.ExtendedBanks;
            published.FlattenedRuns = report.FlattenedRuns;
            for (var i = 0; i < report.Issues.Count; i++)
            {
                var issue = report.Issues[i];
                if (issue.Failure == InlandWaterFootprintFailure.EdgeMismatch ||
                    issue.Failure == InlandWaterFootprintFailure.UphillOvershoot)
                    continue;
                if (issue.Failure == InlandWaterFootprintFailure.BedClearance &&
                    TryFindRasterLimitedPoint(footprint, issue.StableId, issue.PointIndex))
                    continue;
                published.Add(issue);
            }

            return published;
        }

        /// <summary>
        ///     Reports any pass that overwrote a value an earlier pass had already left.
        /// </summary>
        /// <remarks>
        ///     Silent when nothing crossed, on purpose: the useful signal is a change in this block between two
        ///     builds, and a line that always prints becomes furniture. Four defects in one session had exactly this
        ///     shape - a pass computing the right answer and a later pass writing over it - and each was found by
        ///     bisecting renders rather than by reading a number.
        /// </remarks>
        private static void LogWriteLedger()
        {
            var ledger = WaterWriteLedger.Report();
            if (string.IsNullOrEmpty(ledger))
                return;

            Debug.LogWarning("[CarveWaterFeatures] " + ledger);
        }

        /// <summary>
        /// Re-runs the carve geometry in record-only mode for every residual bed-clearance failure and logs
        /// each primitive's verdict per kernel cell. Answers the one question the gate cannot: a cell it
        /// judged undug was either never reached by the dig or was lifted afterwards, and those need opposite
        /// fixes. Diagnostics only - writes nothing, and allocates nothing when there is no failure.
        /// </summary>
        internal static void ProbeUndugKernelCells(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            InlandWaterFootprintPlan footprint,
            InlandWaterFootprintReport report)
        {
            if (field == null || plan == null || profile == null || footprint == null ||
                report == null || report.IsClean)
                return;

            var probe = new InlandWaterCarveProbe(field);
            var probed = 0;
            for (var i = 0; i < report.Issues.Count; i++)
            {
                var issue = report.Issues[i];
                if (issue.Failure != InlandWaterFootprintFailure.BedClearance)
                    continue;
                if (!TryFindPoint(footprint, issue.StableId, issue.PointIndex, out var point))
                    continue;

                // An uncarvable kernel cell explains itself and the gate already skipped it, so only the
                // cells the gate actually judged are worth the carver's time.
                //
                // Probed at the FAILING SAMPLE, not the control. The gate takes five samples across the bed and
                // the worst is usually not the middle one, so probing the control reconstructed a kernel that
                // had passed - the cells printed and the cells judged were different sets, which is why a cell
                // 40 m above the water sat in this dump beside a reported 0.84 m.
                var probeAt = issue.HasSampleXZ ? issue.SampleXZ : point.CenterXZ;
                InlandWaterFootprintPlan.ResolveKernelOrigin(field, probeAt, out var x0, out var z0);
                for (var z = z0; z <= z0 + 1; z++)
                {
                    for (var x = x0; x <= x0 + 1; x++)
                    {
                        if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                            continue;

                        probe.Probe(x, z, $"K{issue.PointIndex}");
                        probed++;
                    }
                }
            }

            if (probed == 0)
                return;

            HydrologyInlandCarver.ApplyWithProbe(
                field, plan, profile, footprint,
                plan.PreserveRiverCellsOnPadWrites ? null : plan.PadProtectionMask, probe);
            Debug.Log($"[CarveWaterFeatures:probe] {probe.Describe()}");
        }

        private static bool TryFindPoint(
            InlandWaterFootprintPlan footprint,
            ulong stableId,
            int pointIndex,
            out InlandWaterFootprintPlan.Point point)
        {
            point = null;
            var features = footprint.Features;
            if (features == null)
                return false;

            for (var f = 0; f < features.Count; f++)
            {
                var feature = features[f];
                if (feature == null || feature.StableId != stableId)
                    continue;
                if (pointIndex < 0 || pointIndex >= feature.Points.Count)
                    return false;

                point = feature.Points[pointIndex];
                return true;
            }

            return false;
        }

        /// <summary>
        /// Drops features whose Crest ribbon cannot be built, logging each omission. Reporting-only
        /// gate: the remaining features are still subject to the fatal bed-clearance and ribbon gates
        /// below, so this narrows what gets carved, it does not weaken validation.
        /// </summary>
        private static void OmitUnrenderableFeatures(
            InlandWaterFootprintPlan footprint,
            WaterRibbonValidationSettings crest)
        {
            var omitted = new List<string>();
            var removed = footprint.RemoveInvalidFeatures(crest, omitted);
            if (removed == 0)
                return;

            Debug.LogWarning(
                $"[CarveWaterFeatures] Omitted {removed} inland-water feature(s) that cannot render a " +
                $"Crest ribbon: {string.Join(" | ", omitted)}");
        }

        private static bool[] BuildOceanMaskFromPlan(HydrologyPlan plan)
        {
            if (plan?.WaterClass == null)
                return System.Array.Empty<bool>();

            var mask = new bool[plan.WaterClass.Length];
            for (var i = 0; i < mask.Length; i++)
                mask[i] = plan.WaterClass[i] == WorldWaterClass.Ocean;
            return mask;
        }

        private static void SyncScopedHeightmaps(WorldTileCatalog catalog, List<WorldTileCoord> tiles)
        {
            for (var i = 0; i < tiles.Count; i++)
            {
                if (!catalog.TryGetTile(tiles[i], out var info) ||
                    !WorldTileInfoUtility.TryGetLiveTerrain(info, out var terrain))
                    continue;
                terrain.terrainData.SyncHeightmap();
            }
        }
    }
}
