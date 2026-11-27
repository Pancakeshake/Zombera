using System;
using System.Collections.Generic;
using JBooth.MicroSplat;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Zombera.World.Roads
{
    public sealed partial class CityPrefabRoadNetworkBuilder
    {

        // Read by the city builder's own district/lot passes and by WorldTileContentGrouping (stage 49),
        // which indexes these areas so SpawnRegionTileActivation can deactivate whole tiles outside the
        // spawn region - one shared constant keeps it from hard-coding a second copy of the name that
        // could drift from the container the areas are actually spawned into.
        internal const string AreasContainerName = "CityNamedAreas";

        // ── Resolved district config from BuildConfig SO ──

        private bool ResolvedGenerateResidentialLots =>
            buildConfig?.generateResidentialLots ?? true;
        private bool ResolvedCreateEditorFloorVisuals =>
            buildConfig?.createEditorFloorVisuals ?? true;
        private float ResolvedFloorVisualHeight =>
            buildConfig?.floorVisualHeight ?? 0.06f;
        private LotSizeRange ResolvedResidentialLotSize =>
            buildConfig?.residentialLotSize ?? new LotSizeRange(16, 32);
        private LotSizeRange ResolvedCommercialLotSize =>
            buildConfig?.commercialLotSize ?? new LotSizeRange(28, 56);
        private LotSizeRange ResolvedIndustrialLotSize =>
            buildConfig?.industrialLotSize ?? new LotSizeRange(32, 64);
        private LotSizeRange ResolvedCityCoreLotSize =>
            buildConfig?.cityCoreLotSize ?? new LotSizeRange(48, 96);
        private float ResolvedGasStationChance =>
            buildConfig?.gasStationChance ?? 0.15f;

        // ── Public API ──

        public void GenerateNamedAreas() => GenerateNamedAreas(InlandWaterFootprintPlan);

        internal void GenerateNamedAreas(InlandWaterFootprintPlan water)
        {
            // Region mode builds every site in one pass so all cities get their
            // blocks simultaneously; single-city mode keeps the legacy template flow.
            var areas = RegionModeActive
                ? BuildNamedAreasForAllSites(water)
                : BuildNamedAreasForSingleCity(water);

            if (areas == null || areas.Count == 0)
                return;

            ClearNamedAreas();
            SpawnNamedAreas(areas, ResolveGroundHeight);

            var summary = BuildDistrictSummary(areas);
            Debug.Log("[CityPrefabRoadNetworkBuilder] " + summary, this);
        }

        private IReadOnlyList<CityNamedArea> BuildNamedAreasForSingleCity(InlandWaterFootprintPlan water)
        {
            var resolvedLayout = Layout;
            if (resolvedLayout == null || !resolvedLayout.generateStreetGrid)
            {
                Debug.LogWarning("[CityPrefabRoadNetworkBuilder] Street grid disabled — no blocks to fill.", this);
                return null;
            }

            var workingLayout = resolvedLayout;
            workingLayout.Normalize();
            if (workingLayout.generateStreetGrid && workingLayout.generateArterialRing)
                workingLayout.clipLocalStreetsToArterialRing = true;

            workingLayout.centerXZ = ResolveLayoutCenterXZ();
            var seed = workingLayout.layoutSeed != 0 ? workingLayout.layoutSeed : 12345;
            return CityMathBlockLayoutGenerator.Generate(
                workingLayout, ResolveDistrictRoadNetworkSettings(), seed, districtMix: null, water: water);
        }

        private IReadOnlyList<CityNamedArea> BuildNamedAreasForAllSites(InlandWaterFootprintPlan water)
        {
            var settings = ResolveDistrictRoadNetworkSettings();
            var combined = new List<CityNamedArea>();

            var region = ActiveRegionAsset;
            if (region == null)
                return combined;

            var regionSeed = _hasPipelineWorldBounds ? ResolveRegionSeed() : ResolveBuiltRegionSeed();
            for (var i = 0; i < region.SiteCount; i++)
            {
                var site = region.GetSite(i);
                var siteLayout = ApplySiteToLayout(Layout, site);
                if (siteLayout == null || !siteLayout.generateStreetGrid)
                {
                    var siteLabel = site != null && !string.IsNullOrEmpty(site.displayName)
                        ? site.displayName
                        : "site #" + i;
                    Debug.LogWarning(
                        "[CityPrefabRoadNetworkBuilder] Street grid disabled for " + siteLabel + " — skipped.", this);
                    continue;
                }

                siteLayout.Normalize();
                if (siteLayout.generateStreetGrid && siteLayout.generateArterialRing)
                    siteLayout.clipLocalStreetsToArterialRing = true;

                siteLayout.centerXZ = site.centerXZ;
                var seed = ResolveSiteSeed(site, regionSeed, i);

                // Zone each site by its weighted district mix.
                IReadOnlyList<CityDistrictWeight> districtMix =
                    site.districtMix is { Count: > 0 } ? site.districtMix : null;

                var areas = CityMathBlockLayoutGenerator.Generate(siteLayout, settings, seed, districtMix, water);
                if (areas != null)
                    combined.AddRange(areas);
            }

            return combined;
        }

        public void GenerateDistrictLots()
        {
#if UNITY_EDITOR
            if (!ResolvedGenerateResidentialLots)
            {
                Debug.Log("[CityPrefabRoadNetworkBuilder] District lots disabled — skipped.", this);
                return;
            }

            var container = transform.Find(AreasContainerName);
            if (container == null)
            {
                Debug.LogWarning("[CityPrefabRoadNetworkBuilder] No named areas container — run Generate Named Areas first.", this);
                return;
            }

            var roadObjectsRoot = ResolveRoadObjectsRoot();
            var settings = ResolveDistrictRoadNetworkSettings();

            // Region mode subdivides every site in one pass, each with its own
            // region-derived seed; single-city mode keeps the template-seeded flow.
            var lotWatch = System.Diagnostics.Stopwatch.StartNew();
            var lotsCreated = 0;
            var edgePlacement = new List<Rect>();
            if (RegionModeActive)
            {
                var jobs = CollectSiteLotsJobs(ActiveRegionAsset, ResolveBuiltRegionSeed(), container);
                for (var i = 0; i < jobs.Count; i++)
                    lotsCreated += BuildLots(container, roadObjectsRoot, settings, jobs[i].Seed, jobs[i].Areas,
                        jobs[i].SiteIndex, jobs[i].Center, edgePlacement);
            }
            else
            {
                var resolvedLayout = Layout;
                var seed = resolvedLayout != null && resolvedLayout.layoutSeed != 0 ? resolvedLayout.layoutSeed : 12345;
                var center = resolvedLayout != null ? resolvedLayout.centerXZ : ResolveLayoutCenterXZ();
                lotsCreated = BuildLots(container, roadObjectsRoot, settings, seed, areaFilter: null,
                    siteIndex: 0, center: center, edgePlacement: edgePlacement);
            }

            Debug.Log(
                "[CityPrefabRoadNetworkBuilder] District lots=" + lotsCreated +
                " in " + lotWatch.ElapsedMilliseconds + "ms.", this);
#endif
        }

        private readonly struct SiteLotsJob
        {
            public readonly int Seed;
            public readonly List<Transform> Areas;
            public readonly int SiteIndex;
            public readonly Vector2 Center;

            public SiteLotsJob(int seed, List<Transform> areas, int siteIndex, Vector2 center)
            {
                Seed = seed;
                Areas = areas;
                SiteIndex = siteIndex;
                Center = center;
            }
        }

        /// <summary>
        ///     Buckets named-area children by nearest site and resolves each site's
        ///     region-derived seed — mirrors <see cref="BuildNamedAreasForAllSites" />.
        /// </summary>
        private static List<SiteLotsJob> CollectSiteLotsJobs(
            CityRegionAsset region,
            int regionSeed,
            Transform container)
        {
            var buckets = BucketAreaChildrenBySite(region, container);
            var jobs = new List<SiteLotsJob>();
            for (var i = 0; i < region.SiteCount; i++)
            {
                var site = region.GetSite(i);
                if (site == null || buckets[i].Count == 0)
                    continue;

                jobs.Add(new SiteLotsJob(ResolveSiteSeed(site, regionSeed, i), buckets[i], i, site.centerXZ));
            }

            return jobs;
        }

        private static List<Transform>[] BucketAreaChildrenBySite(CityRegionAsset region, Transform container)
        {
            var buckets = new List<Transform>[region.SiteCount];
            for (var i = 0; i < buckets.Length; i++)
                buckets[i] = new List<Transform>();

            for (var c = 0; c < container.childCount; c++)
            {
                var child = container.GetChild(c);
                var marker = child.GetComponent<CityNamedAreaMarker>();
                if (marker == null)
                    continue;

                var center = marker.GetHubShiftedBoundsXZ().center;
                buckets[FindNearestSiteIndex(region, center)].Add(child);
            }

            return buckets;
        }

        private static int FindNearestSiteIndex(CityRegionAsset region, Vector2 worldCenterXZ)
        {
            var bestIndex = 0;
            var bestSqr = float.MaxValue;
            for (var i = 0; i < region.SiteCount; i++)
            {
                var site = region.GetSite(i);
                if (site == null)
                    continue;

                var dx = worldCenterXZ.x - site.centerXZ.x;
                var dy = worldCenterXZ.y - site.centerXZ.y;
                var sqr = dx * dx + dy * dy;
                if (sqr >= bestSqr)
                    continue;

                bestSqr = sqr;
                bestIndex = i;
            }

            return bestIndex;
        }

#if UNITY_EDITOR
        // Editor-only: this exists solely to build the Config for
        // CityPrefabResidentialLotBuilder.GenerateResidentialLots, which lives in an
        // editor-only region. Its only caller is the guarded body of GenerateDistrictLots.
        private int BuildLots(
            Transform container,
            Transform roadObjectsRoot,
            RoadNetworkSettings settings,
            int seed,
            IReadOnlyList<Transform> areaFilter,
            int siteIndex,
            Vector2 center,
            List<Rect> edgePlacement)
        {
            return CityPrefabResidentialLotBuilder.GenerateResidentialLots(
                container,
                new CityPrefabResidentialLotBuilder.Config
                {
                    FencePrefab = ResolveFencePrefab(),
                    GasStationChance = ResolvedGasStationChance,
                    ResidentialLotSize = ResolvedResidentialLotSize,
                    CommercialLotSize = ResolvedCommercialLotSize,
                    IndustrialLotSize = ResolvedIndustrialLotSize,
                    CityCoreLotSize = ResolvedCityCoreLotSize,
                    CreateEditorFloorVisuals = ResolvedCreateEditorFloorVisuals,
                    FloorVisualHeight = ResolvedFloorVisualHeight,
                    Seed = seed,
                    RoadObjectsRoot = roadObjectsRoot,
                    PlaceFences = false,
                    AreaFilter = areaFilter,
                    RoadSettings = settings,
                    Field = LotField,
                    Natural = LotNatural,
                    Water = LotWater,
                    WaterMask = LotWaterMask,
                    SeaLevel = LotSeaLevel,
                    Terrace = LotTerrace,
                    SiteIndex = siteIndex,
                    Roads = LotRoads,
                    Rail = LotRail,
                    Center = center,
                    EdgePlacement = edgePlacement
                });
        }
#endif

        public void GenerateDistrictFences()
        {
#if UNITY_EDITOR
            if (!ResolvedGenerateResidentialLots)
            {
                Debug.Log("[CityPrefabRoadNetworkBuilder] Fences disabled — skipped.", this);
                return;
            }

            var container = transform.Find(AreasContainerName);
            if (container == null)
            {
                Debug.LogWarning("[CityPrefabRoadNetworkBuilder] No named areas container — run Generate Named Areas first.", this);
                return;
            }

            var resolvedLayout = Layout;
            var seed = resolvedLayout != null && resolvedLayout.layoutSeed != 0 ? resolvedLayout.layoutSeed : 12345;
            var roadObjectsRoot = ResolveRoadObjectsRoot();
            var settings = ResolveDistrictRoadNetworkSettings();
            var allAreas = CityLotBoundsUtility.CollectFromAreasRoot(container);
            var config = new CityPrefabResidentialLotBuilder.Config
            {
                FencePrefab = ResolveFencePrefab(),
                // Per-district styles AND shades. Residential takes timber or Colorbond in
                // its own colour set, industrial takes chain-link; the fallback prefab above
                // still covers anything unmatched.
                StreetscapeConfig = streetscapeConfig,
                CreateEditorFloorVisuals = ResolvedCreateEditorFloorVisuals,
                FloorVisualHeight = ResolvedFloorVisualHeight,
                Seed = seed,
                RoadObjectsRoot = roadObjectsRoot,
                PlaceFences = false,
                IntersectsBusReservation = BusReservations == null ? null : BusReservations.Intersects,
                AllAreas = allAreas,
                RoadSettings = settings
            };

            // Same policy as PlaceBuildingsInAreas / PlaceTrees: a pipeline run records nothing, because the
            // per-area fence containers (and the clears of the previous pass's containers) serialized into one
            // undo group overflow Unity's undo stack - "Action caused undo stack overflow" at Generate Fences.
            CityGeneratedUndo.SuppressRecords = !RecordGeneratedContentUndo;
            int fencesPlaced;
            try
            {
                fencesPlaced = CityPrefabResidentialLotBuilder.PlaceFencesOnly(container, config,
                    EnsurePlacementGrid());
            }
            finally
            {
                CityGeneratedUndo.SuppressRecords = false;
            }

            Debug.Log("[CityPrefabRoadNetworkBuilder] Fences placed on " + fencesPlaced + " lots.", this);
#endif
        }

    }
}
