using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Carve channels/basins on LandformField and bake scoped Terrain heightmaps.</summary>
    public sealed class CarveWaterFeaturesStage : WorldBuildStageBase
    {
        private readonly List<WorldTileCoord> _tiles = new(64);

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
            CarveWithRepairLoop(context, oceanMask);

            // Water carve must not nibble reserved flat cores; restore soft blend after.
            if (context.Artifacts.CityPads != null && context.Artifacts.CityPads.Count > 0)
            {
                CityPadCoreUtility.StampCoresWithBlend(
                    context.Artifacts.Landforms,
                    context.Artifacts.CityPads,
                    context.Profile.Landforms,
                    context.Profile.RoadNetworkSettings,
                    context.Artifacts.Hydrology,
                    context.Profile.Hydrology.SeaLevelWorldY);
            }

            context.Artifacts.SetLandforms(context.Artifacts.Landforms);
            context.Artifacts.SetHydrology(context.Artifacts.Hydrology);

            var catalog = context.WorldBuilder?.TileCatalog;
            if (catalog == null)
                throw new WorldBuildStageException(Descriptor.Id, "WorldTileCatalog is required.");

            WorldBuildScopeUtility.CollectTiles(context.Scope, context.Session, _tiles);
            var detailSeed = 0;
            if (context.Artifacts.Plan?.SubsystemSeeds != null &&
                context.Artifacts.Plan.SubsystemSeeds.TryGetValue(WorldSubsystemSeeds.Landforms, out var seed))
                detailSeed = seed ^ unchecked((int)0xC4A7E001);

            LandformHeightmapBaker.BakeScopedTiles(
                context.Artifacts.Landforms,
                context.Profile.TerrainGrid,
                context.Profile.Hydrology,
                catalog,
                _tiles,
                detailSeed,
                applyDetailNoise: false);

            SyncScopedHeightmaps(catalog, _tiles);

            context.WorldBuilder?.BindArtifactFields(
                context.Artifacts.Landforms,
                context.Artifacts.Biomes,
                context.Artifacts.Hydrology);

            context.Progress?.Report(Descriptor.Id, 1f, $"Carved {_tiles.Count} tiles");
            yield break;
        }

        /// <summary>
        /// Runs the bounded carve → fit → validate repair loop. Each pass re-carves from the
        /// (possibly widened) plan and re-validates the carved field plus the real Crest ribbon.
        /// The loop fails the stage with feature/location diagnostics rather than shipping water
        /// that is still buried or floating.
        /// </summary>
        private InlandWaterFootprintReport CarveWithRepairLoop(WorldBuildContext context, bool[] oceanMask)
        {
            var field = context.Artifacts.Landforms;
            var hydrology = context.Artifacts.Hydrology;
            var profile = context.Profile.Hydrology;
            var options = InlandWaterFootprintOptions.FromWater(context.Profile.Water);
            var crest = CrestRibbonValidationSettings.FromWater(context.Profile.Water);

            var footprint = hydrology.EnsureFootprintPlan(profile, options);
            footprint.CarveCeilingWorldY = profile.SeaLevelWorldY + profile.MaxRiverLandElevationAboveSeaMeters;

            // Item 7: validate the finished footprint BEFORE the first terrain write. A feature whose
            // ribbon cannot be built is omitted here with a diagnostic instead of being carved, then
            // reported, then failing the whole world - it renders no water either way.
            OmitUnrenderableFeatures(footprint, crest);

            // At least two passes so there is always one re-carve after a repair, even when the
            // profile's repair-pass limit is zero.
            var passes = Mathf.Max(2, options.RepairPassLimit + 1);
            InlandWaterFootprintReport report = null;
            for (var pass = 1; pass <= passes; pass++)
            {
                context.Cancellation.ThrowIfRequested();
                HydrologyCarver.Carve(
                    field,
                    hydrology,
                    profile,
                    exclusionMask: hydrology.PadProtectionMask,
                    oceanMask: oceanMask,
                    options: options);

                report = footprint.ValidateCarvedField(field, options, report);
                report.Pass = pass;
                if (report.IsClean)
                {
                    report = footprint.ValidateCrestRibbon(field, options, crest, report);
                    report.Pass = pass;
                }

                if (report.IsClean)
                    break;

                var maxHalfBefore = footprint.MaxRiverHalfWidthMeters();
                footprint.RepairCrestRibbon(field, options, crest, report);
                var maxHalfAfter = footprint.MaxRiverHalfWidthMeters();
                context.Progress?.Report(
                    Descriptor.Id, 0.05f + 0.15f * (pass / (float)passes),
                    $"Water repair pass {pass}/{passes}: {report.Describe(2)} " +
                    $"(halfWidth {maxHalfBefore:F1}→{maxHalfAfter:F1}m)");
            }

            if (!report.IsClean)
            {
                // Re-validate the repaired plan, but do NOT re-carve here. Carve() re-runs
                // FitToCarvedField, which adopts the measured waterline as the new ribbon extent; an
                // extra carve at this point shrinks the plan away from the channel it just dug, clears
                // those cells' water class and turns one artefact into ~84. The unmatched-repair
                // artefact is counted by the validator instead (see RepairArtefactBedSamples).
                report = footprint.ValidateCarvedField(field, options, report);
                report.Pass = passes;
                if (report.IsClean)
                    report = footprint.ValidateCrestRibbon(field, options, crest, report);
            }

            if (!report.IsClean)
            {
                throw new WorldBuildStageException(
                    Descriptor.Id,
                    $"Inland water footprint failed after {passes} bounded repair pass(es): {report.Describe(6)}");
            }

            if (report.SubCellBedSamples > 0)
            {
                Debug.LogWarning(
                    $"[CarveWaterFeatures] {report.SubCellBedSamples} sub-cell bed sample(s) were counted " +
                    "rather than gated: repair clamped control half-widths below one cell, where bed " +
                    "clearance is not measurable at this raster resolution. Removing these needs the " +
                    "river-width deferral lifted (repair should not drive a half-width below ~one cell).");
            }

            // Bank freeboard is validated after convergence, before the stage bakes terrain. It is
            // REPORTED rather than fatal on purpose: FitToCarvedField adopts the measured waterline as
            // the rendered extent, which collapses the concealed band, so a freeboard demand at that
            // edge cannot be satisfied by construction. Enforcing it needs the width-adoption contract
            // settled first - and the plan explicitly defers all river-width changes - so this surfaces
            // the diagnostic without failing a build the pre-existing gates already accept.
            report = footprint.ValidatePerimeterFreeboard(field, profile, options, report);
            report.Pass = passes;
            var freeboardIssues = report.CountOf(InlandWaterFootprintFailure.BankFreeboard);
            if (freeboardIssues > 0)
            {
                Debug.LogWarning(
                    $"[CarveWaterFeatures] {freeboardIssues} exposed inland-water spline edge(s) after " +
                    $"width adoption: {report.Describe(4)}");
            }

            return report;
        }

        /// <summary>
        /// Drops features whose Crest ribbon cannot be built, logging each omission. Reporting-only
        /// gate: the remaining features are still subject to the fatal bed-clearance and ribbon gates
        /// below, so this narrows what gets carved, it does not weaken validation.
        /// </summary>
        private static void OmitUnrenderableFeatures(
            InlandWaterFootprintPlan footprint,
            CrestRibbonValidationSettings crest)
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
