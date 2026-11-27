#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    internal static partial class CityDistrictLotDecorationScatter
    {
        public const string LotDecorationsContainerName = "LotDecorations";

        /// <summary>
        ///     Optional region-wide inputs shared across all areas of a hub build.
        /// </summary>
        public readonly struct RegionRoadsContext
        {
            public readonly IReadOnlyList<CityNamedArea> AllAreas;
            public readonly RoadNetworkSettings RoadSettings;

            public RegionRoadsContext(
                IReadOnlyList<CityNamedArea> allAreas,
                RoadNetworkSettings roadSettings)
            {
                AllAreas = allAreas;
                RoadSettings = roadSettings;
            }
        }

        /// <summary>
        ///     Per-area scatter request: bundles the marker, catalog, settings and
        ///     region context passed down from the road network builder.
        /// </summary>
        public readonly struct ScatterRequest
        {
            public readonly Transform AreaTransform;
            public readonly CityNamedAreaMarker Marker;
            public readonly CityLotDecorationCatalog Catalog;
            public readonly CityLotDecorationScatterSettings Settings;
            public readonly float FrontYardDepthMeters;
            public readonly System.Random Rng;
            public readonly RegionRoadsContext Region;
            public readonly DistrictLotTerrainLayout TerrainLayout;
            public readonly StreetPlacementGrid PlacementGrid;

            public ScatterRequest(
                Transform areaTransform,
                CityNamedAreaMarker marker,
                CityLotDecorationCatalog catalog,
                CityLotDecorationScatterSettings settings,
                float frontYardDepthMeters,
                System.Random rng,
                RegionRoadsContext region,
                DistrictLotTerrainLayout terrainLayout = null,
                StreetPlacementGrid placementGrid = null)
            {
                AreaTransform = areaTransform;
                Marker = marker;
                Catalog = catalog;
                Settings = settings;
                FrontYardDepthMeters = frontYardDepthMeters;
                Rng = rng;
                Region = region;
                TerrainLayout = terrainLayout;
                PlacementGrid = placementGrid;
            }
        }

        private readonly struct CategoryScatterContext
        {
            public readonly Transform Parent;
            public readonly Rect? BuildingBounds;
            public readonly CityLotDecorationScatterSettings Settings;
            public readonly float GroundY;
            public readonly System.Random Rng;
            public readonly StreetPlacementGrid PlacementGrid;

            public CategoryScatterContext(
                Transform parent,
                Rect? buildingBounds,
                CityLotDecorationScatterSettings settings,
                float groundY,
                System.Random rng,
                StreetPlacementGrid placementGrid = null)
            {
                Parent = parent;
                BuildingBounds = buildingBounds;
                Settings = settings;
                GroundY = groundY;
                Rng = rng;
                PlacementGrid = placementGrid;
            }
        }

        public static int ScatterArea(ScatterRequest request)
        {
            if (request.AreaTransform == null || request.Marker == null || !request.Catalog.HasAnyContent)
                return 0;

            var placedBuildings = request.AreaTransform.Find("PlacedBuildings");
            // Measured once per area: FindBestBuildingBounds used to re-read every building's renderer
            // bounds for every lot (Σ lots×buildings renderer reads), and the bounds do not change here.
            var buildingBoundsList = MeasurePlacedBuildings(placedBuildings);
            var lotsContainer = request.AreaTransform.Find(CityPrefabResidentialLotBuilder.DistrictLotsContainerName)
                ?? request.AreaTransform.Find("ResidentialLots");
            if (lotsContainer == null || lotsContainer.childCount == 0)
                return ScatterFullBlock(request, buildingBoundsList);

            var placed = 0;
            var regionsBuffer = new List<YardScatterRegion>(8);

            for (var i = 0; i < lotsContainer.childCount; i++)
            {
                var lotTransform = lotsContainer.GetChild(i);
                if (lotTransform.GetComponent<CityLotFacingMarker>() == null)
                    continue;

                ClearLotDecorations(lotTransform);
                var lotRect = CityDistrictLotPlacement.ExtractLotRect(lotTransform);
                var facing = lotTransform.GetComponent<CityLotFacingMarker>();
                var buildingBounds = CityLotDecorationPlanner.FindBestBuildingBounds(buildingBoundsList, lotRect);
                var lotRng = CityLotDecorationPlanner.BeginLot(
                    lotRect,
                    buildingBounds,
                    facing.streetFace,
                    request.FrontYardDepthMeters,
                    request.Settings,
                    request.Rng,
                    regionsBuffer);

                if (lotRng == null)
                    continue;

                var decorRoot = new GameObject(LotDecorationsContainerName);
                decorRoot.transform.SetParent(lotTransform, false);
                CityGeneratedUndo.RegisterRoot(decorRoot, "Place Lot Decorations");

                var ctx = new CategoryScatterContext(
                    decorRoot.transform,
                    buildingBounds,
                    request.Settings,
                    lotTransform.position.y,
                    lotRng);
                var placements = new List<Vector2>(32);
                var grassRegions = BuildGrassTreeRegions(request, lotRect, facing.streetFace, placedBuildings);
                placed += ScatterAllCategories(ctx, request.Catalog, request.Marker, regionsBuffer, grassRegions, placements);

                if (decorRoot.transform.childCount == 0)
                    CityGeneratedUndo.DestroyGenerated(decorRoot);
            }

            return placed;
        }

        private static int ScatterFullBlock(ScatterRequest request, IReadOnlyList<Rect> buildingBoundsList)
        {
            ClearLotDecorations(request.AreaTransform);

            var selfArea = CityLotBoundsUtility.FromMarker(request.Marker);
            var blockBounds = CityLotBoundsUtility.ComputeLotBoundsRect(
                request.Marker.BoundsXZ, request.Region.AllAreas, selfArea, request.Region.RoadSettings);
            if (blockBounds.width <= 0f || blockBounds.height <= 0f)
                blockBounds = request.Marker.BoundsXZ;

            var regionsBuffer = new List<YardScatterRegion>(1);
            var buildingBounds = CityLotDecorationPlanner.FindBestBuildingBounds(buildingBoundsList, blockBounds);
            var lotRng = CityLotDecorationPlanner.BeginLot(
                blockBounds,
                buildingBounds,
                CityBuildingRoadFacingUtility.ResolveLotStreetFace(blockBounds, blockBounds),
                request.FrontYardDepthMeters,
                request.Settings,
                request.Rng,
                regionsBuffer);

            if (lotRng == null)
                return 0;

            var decorRoot = new GameObject(LotDecorationsContainerName);
            decorRoot.transform.SetParent(request.AreaTransform, false);
            CityGeneratedUndo.RegisterRoot(decorRoot, "Place Lot Decorations");

            var ctx = new CategoryScatterContext(
                decorRoot.transform,
                buildingBounds,
                request.Settings,
                request.AreaTransform.position.y,
                lotRng);
            var placements = new List<Vector2>(32);
            var placed = ScatterAllCategories(ctx, request.Catalog, request.Marker, regionsBuffer, null, placements);

            if (decorRoot.transform.childCount == 0)
                Undo.DestroyObjectImmediate(decorRoot);

            return placed;
        }

        private static int ScatterAllCategories(
            in CategoryScatterContext ctx,
            CityLotDecorationCatalog catalog,
            CityNamedAreaMarker marker,
            List<YardScatterRegion> regions,
            List<YardScatterRegion> treeRegions,
            List<Vector2> placements)
        {
            var counts = ctx.Settings.ResolveCounts(marker.DistrictType);
            var effectiveTreeRegions = treeRegions ?? regions;
            var placed = 0;
            placed += ScatterCategory(ctx, catalog.Trees, counts.trees, LotDecorationCategory.Tree, effectiveTreeRegions, placements);
            placed += ScatterCategory(ctx, catalog.Foliage, counts.foliage, LotDecorationCategory.Foliage, regions, placements);
            placed += ScatterCategory(ctx, catalog.Props, counts.props, LotDecorationCategory.Prop, regions, placements);
            return placed;
        }

        public static int ClearUnderAreasRoot(Transform areasRoot)
        {
            if (areasRoot == null)
                return 0;

            var cleared = 0;
            for (var i = 0; i < areasRoot.childCount; i++)
            {
                var area = areasRoot.GetChild(i);
                cleared += ClearLotDecorations(area);

                var lotsContainer = area.Find(CityPrefabResidentialLotBuilder.DistrictLotsContainerName)
                    ?? area.Find("ResidentialLots");
                if (lotsContainer == null)
                    continue;

                for (var l = 0; l < lotsContainer.childCount; l++)
                    cleared += ClearLotDecorations(lotsContainer.GetChild(l));
            }

            return cleared;
        }

        private static int ClearLotDecorations(Transform lotTransform)
        {
            if (lotTransform == null)
                return 0;

            var existing = lotTransform.Find(LotDecorationsContainerName);
            if (existing == null)
                return 0;

            Undo.DestroyObjectImmediate(existing.gameObject);
            return 1;
        }

        private static int ScatterCategory(
            in CategoryScatterContext ctx,
            List<GameObject> prefabs,
            int targetCount,
            LotDecorationCategory category,
            List<YardScatterRegion> regions,
            List<Vector2> placements)
        {
            var local = ctx;
            var heightOffset = CityLotDecorationPlanner.ResolveHeightOffset(category, local.Settings);
            Func<Vector2, bool> allow = local.PlacementGrid != null
                ? point => GridAllows(in local, category, point)
                : null;

            return CityLotDecorationPlanner.Scatter(
                category, prefabs?.Count ?? 0, targetCount, regions, local.BuildingBounds,
                local.Settings, local.Rng, placements, allow, pick =>
                {
                    var prefab = prefabs[pick.PrefabIndex];
                    if (prefab == null)
                        return false;

                    var instance = PrefabUtility.InstantiatePrefab(prefab, local.Parent) as GameObject;
                    if (instance == null)
                        return false;

                    instance.transform.SetPositionAndRotation(
                        new Vector3(pick.Point.x, local.GroundY + heightOffset, pick.Point.y),
                        Quaternion.Euler(0f, pick.Yaw, 0f));
                    if (category == LotDecorationCategory.Tree)
                        instance.transform.localScale = Vector3.one * pick.Scale;
                    CityGeneratedUndo.RegisterChild(instance, "Place Lot Decoration");
                    return true;
                });
        }

        /// <summary>
        ///     Measures every placed building's world XZ bounds once per <see cref="ScatterArea" />. The
        ///     overlap selection then works on this list, so a lot no longer re-reads every renderer.
        /// </summary>
        private static List<Rect> MeasurePlacedBuildings(Transform placedBuildingsRoot)
        {
            var bounds = new List<Rect>();
            if (placedBuildingsRoot == null)
                return bounds;

            for (var i = 0; i < placedBuildingsRoot.childCount; i++)
            {
                var child = placedBuildingsRoot.GetChild(i);
                // The marker's rect was recorded at placement from the pin (or from live bounds for an
                // unpinned piece). Preferring it means a roofed house is cleared with the same rect that
                // placed it, even if the instance was renamed after placement; only a legacy/markerless
                // child falls through to the pin-aware measurement by its (Clone-stripped) name.
                var marker = child.GetComponent<CityBuildingStreetFacingMarker>();
                var localBounds = default(Rect);
                var hasBounds = marker != null &&
                                marker.footprintXZ.width > 0.5f && marker.footprintXZ.height > 0.5f;
                if (hasBounds)
                    localBounds = marker.footprintXZ;
                else if (!CityBuildingPrefabFootprintUtility.TryMeasurePlacedBoundsXZ(
                             child.gameObject, null, out localBounds))
                    continue;
                bounds.Add(localBounds);
            }

            return bounds;
        }
    }
}
#endif
