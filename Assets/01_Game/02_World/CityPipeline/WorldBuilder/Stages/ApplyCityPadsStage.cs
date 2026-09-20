using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Debug = UnityEngine.Debug;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Reasserts city-footprint+margin flat cores after highways without mutating hydrology, then bakes terrains.
    ///     Blend aprons come from ReserveCityPads + erosion; this stage only re-flats cores.
    /// </summary>
    public sealed class ApplyCityPadsStage : WorldBuildStageBase
    {
        private readonly List<WorldTileCoord> _tiles = new(64);
        private readonly List<CityFlattenPad> _pads = new(16);
        private readonly List<Rect> _padOuterBounds = new(16);

        public ApplyCityPadsStage() : base(WorldBuildStageId.ApplyCityPads)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context?.Artifacts?.Sites == null)
                throw new WorldBuildStageException(Descriptor.Id, "WorldSitePlan is required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.05f, "Reasserting city pad cores");

            context.CityBuilder?.ResnapWorldTerrainGridToSession(context.Session);

            ResolvePads(context, _pads);

            var landforms = context.Artifacts.Landforms;

            // Reconcile BEFORE anything reads the pads: the highway-approach carve uses them as anchors
            // (CarveHighwayApproaches → PadAnchors). Pads were reserved in the Planning Field, before the
            // region relocated any site (ConstrainSitesToScatterZone / EnsureSpacedSites) and before
            // Select City Sites stopped rerolling them, so a pad can still be sitting at a pre-relocation
            // centre that is not under its city any more.
            ReconcilePadsWithSites(context, landforms);

            var wallSw = Stopwatch.StartNew();
            long padApplyMs = 0, highwayCarveMs = 0, bakeMs = 0;
            var padSync = default(CityPadSiteSync.Result);

            if (landforms?.WorldHeights != null && _pads.Count > 0)
            {
                RunPadCorePhases(context, landforms, out padApplyMs, out highwayCarveMs, out padSync);
                yield return null;
            }

            // Hydrology is authoritative. Pad terrain writes already skip water cells;
            // this stage must never clear a selected river or lake to make a pad fit.

            PatchBuildabilityUnderPads(
                context.Artifacts.Biomes,
                context.Artifacts.Landforms,
                context.Artifacts.Hydrology,
                _pads);

            var catalog = context.WorldBuilder?.TileCatalog;
            if (catalog != null && landforms != null && context.Profile?.TerrainGrid != null)
            {
                bakeMs = BakePadTiles(context, catalog, landforms);
                yield return null;
            }

            if (catalog != null)
            {
                WorldTerrainNeighborUtility.StitchAndLink(catalog);
                SyncScopedHeightmaps(catalog, _tiles);
            }

            ResyncOceanIfNeeded(context);

            context.WorldBuilder?.BindArtifactFields(
                context.Artifacts.Landforms,
                context.Artifacts.Biomes,
                context.Artifacts.Hydrology);

            wallSw.Stop();
            Debug.Log(
                $"[ApplyCityPads] pads={_pads.Count} wall={wallSw.ElapsedMilliseconds}ms " +
                $"coreReassert={padApplyMs}ms highwayCarve={highwayCarveMs}ms bake={bakeMs}ms " +
                $"paired={padSync.Paired} citiesWithoutPad={padSync.MissingPads} orphanPads={padSync.OrphanPads}");

            if (!padSync.IsClean)
            {
                var sites = context.Artifacts?.Sites;
                ThrowOnUnpaddedCities(
                    Descriptor.Id,
                    sites != null ? sites.CitySites.Count : 0,
                    _pads.Count,
                    padSync);
            }

            context.Progress?.Report(Descriptor.Id, 1f, $"Reasserted {_pads.Count} city pad cores");
        }

        /// <summary>
        ///     A city without a pad is built on unflattened terrain and is a silent, expensive-to-diagnose
        ///     defect downstream (lots, footpaths, paint and roads all grade to a pad that is not there).
        ///     Fail the stage instead of producing a broken world.
        /// </summary>
        private static void ThrowOnUnpaddedCities(
            WorldBuildStageId stageId,
            int cityCount,
            int padCount,
            in CityPadSiteSync.Result padSync)
        {
            throw new WorldBuildStageException(
                stageId,
                $"City pad pairing is incomplete: {cityCount} city site(s), {padCount} pad(s), " +
                $"{padSync.Paired} paired, {padSync.MissingPads} without a pad, {padSync.OrphanPads} orphaned. " +
                "Every city must own exactly one pad; a missing pad means its footprint could not be resolved.");
        }

        /// <summary>
        ///     How far a city site may sit from the centre of its own reserved pad before the build is
        ///     failed. The residual is only the arterial-ring asymmetry from reservation time (measured
        ///     0-44 m); a stage that relocates a city produces hundreds of metres.
        /// </summary>
        private const float MaxSitePadDriftMeters = 64f;

        private void RunPadCorePhases(
            WorldBuildContext context,
            LandformField landforms,
            out long padApplyMs,
            out long highwayCarveMs,
            out CityPadSiteSync.Result padSync)
        {
            var seaLevel = context.Profile?.Hydrology != null
                ? context.Profile.Hydrology.SeaLevelWorldY
                : 0f;
            var clearance = context.Profile?.Hydrology != null
                ? context.Profile.Hydrology.CityPadWaterClearanceMeters
                : 0f;
            var maxReclaimDepth = CityPadReclaimPolicy.MaxReclaimDepthMeters(context.Profile?.Landforms);

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.4f, "Re-carving highway approaches");
            highwayCarveMs = CarveHighwayApproaches(context, landforms, maxReclaimDepth);

            context.Progress?.Report(Descriptor.Id, 0.55f, "Reasserting flat cores");
            var phaseSw = Stopwatch.StartNew();
            // Repair only. This stage re-flattens pads that the carve, the highway carve and the waterfront
            // raise have already been shaped around, so it must NOT redefine their apron: going through the
            // full blend here re-noised the escarpment and re-ran talus relaxation on pads whose shape was
            // decided at ReserveCityPads, which compounds rather than converges (measured: a second full
            // stamp moved 151 341 cells by up to 32.1 m on an unchanged field).
            CityPadCoreUtility.StampCoresWithBlendRepaired(
                landforms,
                _pads,
                context.Profile?.Landforms,
                context.Artifacts.Hydrology,
                seaLevel,
                clearance);
            padSync = CityPadSiteSync.SyncSitePadHeights(context.Artifacts.Sites, _pads);
            context.Artifacts.SetCityPads(new List<CityFlattenPad>(_pads));
            padApplyMs = phaseSw.ElapsedMilliseconds;
            LogPadDiagnostics(
                _pads,
                context.Artifacts?.Sites,
                builderPath: context.CityBuilder != null && context.CityBuilder.RegionModeActive
                    ? "region"
                    : "worldbuilder");
        }

        /// <summary>
        ///     Rebuilds the pad list from the sites while <b>keeping each reserved pad's already-carved
        ///     plateau verbatim</b>, so the city is built on the ground erosion and hydrology froze for it.
        /// </summary>
        /// <remarks>
        ///     The carve is the authority: `ReserveCityPads` stamps the core, `ErodeLandforms` freezes it and
        ///     `SolveHydrology` prunes water against it, so the flat on disk is where the city must go.
        ///     Re-deriving the arterial rect from the current site centre instead lets the pad slide off its
        ///     own carved flat whenever the centre moved after reservation (region `EnsureSpacedSites` /
        ///     `ConstrainSitesToScatterZone`, or the site rerolls in `Select City Sites`). Sites therefore get
        ///     re-pinned to the carved centre here — that is what makes the placement drift-free.
        /// </remarks>
        private void ReconcilePadsWithSites(WorldBuildContext context, LandformField landforms)
        {
            var sites = context.Artifacts?.Sites;
            if (sites?.CitySites == null || sites.CitySites.Count == 0 || _pads.Count == 0)
                return;

            var reserved = new List<CityFlattenPad>(_pads);
            var pruneMargin = context.Profile?.Landforms != null
                ? context.Profile.Landforms.CityPadHydrologyPruneMarginMeters
                : 16f;

            // Diagnostic only: the residual offset is the arterial-ring asymmetry from reservation time.
            // Nothing re-pins it any more, so it is reported, not repaired.
            var residual = 0f;
            var residualSite = -1;
            CityPadCoreUtility.MeasureReservedPadDrift(
                sites.CitySites,
                reserved,
                out _,
                out _,
                out residual,
                out residualSite);

            var rebuilt = new List<CityFlattenPad>(sites.CitySites.Count);
            CityPadCoreUtility.BuildCityCorePads(
                sites,
                context.CityBuilder,
                landforms,
                context.Profile?.Landforms,
                pruneMargin,
                context.Artifacts?.Hydrology,
                context.Profile?.Hydrology?.CityWaterSetbackMeters ?? 64f,
                rebuilt,
                reserved,
                out var droppedSites);

            if (rebuilt.Count == 0)
            {
                Debug.LogWarning(
                    "[ApplyCityPads] pad reconciliation produced no pads from " +
                    sites.CitySites.Count + " city site(s); keeping the reserved pads.");
                return;
            }

            _pads.Clear();
            _pads.AddRange(rebuilt);

            // A city must never be off its own carved pad. Nothing should move a reserved site any more
            // (ImproveHighwayConnectivity refuses to reroll one), so this is a gate rather than a repair:
            // if a future stage starts relocating sites again, fail here instead of compensating silently.
            CityPadCoreUtility.MeasureReservedPadDrift(
                sites.CitySites,
                _pads,
                out var matched,
                out var unmatched,
                out var worstDrift,
                out var worstDriftSite);
            if (worstDrift > MaxSitePadDriftMeters || unmatched > 0)
            {
                throw new WorldBuildStageException(
                    Descriptor.Id,
                    $"City sites have moved off their carved pads: {matched} matched, {unmatched} unmatched, " +
                    $"worst drift {worstDrift:F0} m" +
                    (worstDriftSite >= 0 ? $" (site {worstDriftSite})" : string.Empty) +
                    ". A pad is carved terrain (erosion froze it, hydrology solved over it), so whatever " +
                    "moved the site must be stopped rather than corrected here. Check the stages between " +
                    "ReserveCityPads and ApplyCityPads.");
            }

            if (droppedSites > 0)
            {
                Debug.LogWarning(
                    $"[ApplyCityPads] {droppedSites} city site(s) have no resolvable pad footprint " +
                    $"(no reserved core and the arterial bounds are unavailable). Those cities get no flattened core.");
            }

            Debug.Log(
                $"[ApplyCityPads] pads carried forward from the carve: {rebuilt.Count}/{sites.CitySites.Count} " +
                $"pad(s); site residual off its carved centre = {residual:F1}m" +
                (residualSite >= 0 ? $" (site {residualSite})" : string.Empty));
        }

        private long CarveHighwayApproaches(
            WorldBuildContext context,
            LandformField landforms,
            float maxReclaimDepth)
        {
            if (context.Artifacts.Roads?.Roads == null ||
                context.Profile?.RoadNetworkSettings == null)
                return 0;

            // Tunnel-enabled builds carve once in ResolveMountainTunnels (post-chord rewrite).
            if (context.Profile.RoadNetworkSettings.enableMountainTunnels)
                return 0;

            var phaseSw = Stopwatch.StartNew();
            HighwayCorridorCarver.Carve(
                landforms,
                context.Artifacts.Roads.Roads,
                context.Profile.RoadNetworkSettings,
                new HighwayCorridorCarver.HighwayCarveOptions
                {
                    Hydrology = context.Artifacts.Hydrology,
                    PadAnchors = _pads,
                    MaxReclaimDepthMeters = maxReclaimDepth,
                    Tunnels = context.Artifacts.Tunnels
                });
            return phaseSw.ElapsedMilliseconds;
        }

        private long BakePadTiles(
            WorldBuildContext context,
            WorldTileCatalog catalog,
            LandformField landforms)
        {
            if (_pads.Count > 0)
            {
                CollectPadOuterBounds(_pads, _padOuterBounds, relaxReachMeters: 0f);
                WorldBuildScopeUtility.CollectTilesOverlappingRects(
                    _padOuterBounds, context.Session, _tiles);
            }
            else
                WorldBuildScopeUtility.CollectTiles(context.Scope, context.Session, _tiles);

            context.Progress?.Report(Descriptor.Id, 0.7f, $"Baking {_tiles.Count} pad tiles");
            var bakeSw = Stopwatch.StartNew();
            LandformHeightmapBaker.BakeScopedTiles(
                landforms,
                context.Profile.TerrainGrid,
                context.Profile.Hydrology,
                catalog,
                _tiles,
                context.Session.Seed ^ unchecked((int)0xCAD50001),
                applyDetailNoise: false,
                // Unconditional full-tile rebake, so without the overlay it silently restores the coarse river
                // trench on every build - the pad stamp is not supposed to touch the water at all.
                inlandWaterOverlay: context.Artifacts.InlandWaterOverlay);
            return bakeSw.ElapsedMilliseconds;
        }

        private static void ResyncOceanIfNeeded(WorldBuildContext context)
        {
            var oceanRenderer = context.WorldBuilder?.OceanWaterRenderer;
            if (oceanRenderer == null || context.Profile?.Hydrology == null)
                return;

            oceanRenderer.ResyncOceanToBounds(
                context.Session.WorldBoundsXZ,
                context.Profile.Hydrology.SeaLevelWorldY);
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

            Physics.SyncTransforms();
        }

        private static void ResolvePads(WorldBuildContext context, List<CityFlattenPad> pads)
        {
            pads.Clear();
            var existing = context.Artifacts?.CityPads;
            if (existing != null && existing.Count > 0)
            {
                for (var i = 0; i < existing.Count; i++)
                {
                    if (existing[i] != null)
                        pads.Add(existing[i]);
                }

                if (pads.Count > 0)
                    return;
            }

            var pruneMargin = context.Profile?.Landforms?.CityPadHydrologyPruneMarginMeters ?? 16f;
            CityPadCoreUtility.BuildCityCorePads(
                context.Artifacts?.Sites,
                context.CityBuilder,
                context.Artifacts?.Landforms,
                context.Profile?.Landforms,
                pruneMargin,
                context.Artifacts?.Hydrology,
                context.Profile?.Hydrology?.CityWaterSetbackMeters ?? 64f,
                pads);
        }

        private static void LogPadDiagnostics(
            IReadOnlyList<CityFlattenPad> pads,
            WorldSitePlan sites,
            string builderPath)
        {
            if (pads == null || pads.Count == 0)
                return;

            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null) continue;

                // siteOffset must be 0: the site is pinned to its carved pad centre in
                // ReconcilePadsWithSites, so any non-zero value means the city is being built off its own
                // flat. plateauOffset catches a pad whose stored centre no longer matches its rectangle.
                var siteIndex = CityPadLookup.ResolveSiteIndex(sites?.CitySites, pad);
                var site = siteIndex >= 0 ? sites.CitySites[siteIndex] : null;
                var siteOffset = site != null
                    ? Vector2.Distance(site.CenterXZ, pad.CenterXZ)
                    : -1f;
                var plateauOffset = Vector2.Distance(pad.CenterXZ, pad.PlateauBoundsXZ.center);
                var cityOverhang = site != null
                    ? Mathf.Max(
                        Mathf.Abs(site.CenterXZ.x - pad.CenterXZ.x) + site.HalfWidthMeters -
                        pad.PlateauBoundsXZ.width * 0.5f,
                        Mathf.Abs(site.CenterXZ.y - pad.CenterXZ.y) + site.HalfDepthMeters -
                        pad.PlateauBoundsXZ.height * 0.5f)
                    : -1f;

                Debug.Log(
                    $"[ApplyCityPads:diag] path={builderPath} pad={i} site={siteIndex} " +
                    $"coastal={pad.IsCoastal} siteOffset={siteOffset:F2} plateauOffset={plateauOffset:F2} " +
                    $"cityOverhang={cityOverhang:F0} " +
                    $"maxDelta={pad.DiagnosticsInlandMaxDelta:F1} falloff={pad.FalloffMeters:F0} " +
                    $"quayFalloff={pad.FalloffMetersSeaward:F0} cone={pad.ConeSlopeRatio:F3} " +
                    $"capExceeded={pad.DiagnosticsExceedsContinuityCap} " +
                    $"padY={pad.TargetHeightWorldY:F1} plateau={pad.PlateauBoundsXZ}");
            }
        }

        private static void PatchBuildabilityUnderPads(
            BiomeField biomes,
            LandformField landforms,
            HydrologyPlan hydrology,
            IReadOnlyList<CityFlattenPad> pads)
        {
            if (biomes == null || landforms == null || pads == null || pads.Count == 0)
                return;
            if (biomes.Width != landforms.Width || biomes.Height != landforms.Height)
                return;

            for (var p = 0; p < pads.Count; p++)
            {
                if (pads[p] == null)
                    continue;
                PatchSinglePadBuildability(biomes, landforms, hydrology, pads[p]);
            }
        }

        private static void PatchSinglePadBuildability(
            BiomeField biomes,
            LandformField landforms,
            HydrologyPlan hydrology,
            CityFlattenPad pad)
        {
            if (!TryResolvePadCellRange(landforms, pad.PlateauBoundsXZ, out var x0, out var x1, out var z0, out var z1))
                return;

            var plateau = pad.PlateauBoundsXZ;
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    if (!IsCellInsidePlateau(landforms, plateau, x, z))
                        continue;
                    if (IsHydrologyBlocked(hydrology, x, z))
                        continue;

                    var i = landforms.Index(x, z);
                    biomes.NoBuild[i] = false;
                    biomes.Buildability[i] = Mathf.Max(
                        biomes.Buildability[i],
                        CityPadReclaimPolicy.ReclaimedBuildabilityFloor);
                }
            }
        }

        private static bool TryResolvePadCellRange(
            LandformField landforms,
            Rect plateau,
            out int x0,
            out int x1,
            out int z0,
            out int z1)
        {
            x0 = Mathf.Max(0, Mathf.FloorToInt((plateau.xMin - landforms.OriginXZ.x) / landforms.CellSize));
            x1 = Mathf.Min(landforms.Width - 1, Mathf.CeilToInt((plateau.xMax - landforms.OriginXZ.x) / landforms.CellSize));
            z0 = Mathf.Max(0, Mathf.FloorToInt((plateau.yMin - landforms.OriginXZ.y) / landforms.CellSize));
            z1 = Mathf.Min(landforms.Height - 1, Mathf.CeilToInt((plateau.yMax - landforms.OriginXZ.y) / landforms.CellSize));
            return x0 <= x1 && z0 <= z1;
        }

        private static bool IsCellInsidePlateau(LandformField landforms, Rect plateau, int x, int z)
        {
            var center = landforms.CellCenterXZ(x, z);
            return center.x >= plateau.xMin && center.x <= plateau.xMax &&
                   center.y >= plateau.yMin && center.y <= plateau.yMax;
        }

        private static bool IsHydrologyBlocked(HydrologyPlan hydrology, int x, int z)
        {
            if (hydrology == null || x >= hydrology.Width || z >= hydrology.Height)
                return false;
            return hydrology.WaterClass[hydrology.Index(x, z)] != WorldWaterClass.None;
        }

        private static void CollectPadOuterBounds(
            List<CityFlattenPad> pads,
            List<Rect> bounds,
            float relaxReachMeters)
        {
            bounds.Clear();
            for (var p = 0; p < pads.Count; p++)
            {
                var pad = pads[p];
                if (pad == null) continue;
                var outer = pad.OuterBoundsXZ;
                if (relaxReachMeters > 0f)
                {
                    outer = Rect.MinMaxRect(
                        outer.xMin - relaxReachMeters,
                        outer.yMin - relaxReachMeters,
                        outer.xMax + relaxReachMeters,
                        outer.yMax + relaxReachMeters);
                }

                bounds.Add(outer);
            }
        }
    }
}
