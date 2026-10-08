using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Fills city block cells with sidewalk rings that follow the same rounded outlines as
    ///     named district areas.
    /// </summary>
    public static class ProceduralCityBlockSidewalkBuilder
    {
        private const float MinBandSpanMeters = 0.25f;

        public static int Build(
            Transform networkRoot,
            IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            Func<Vector2, float> resolveHeight,
            ProceduralLayerMeshAccumulator accumulator = null)
        {
            if (networkRoot == null || blocks == null || blocks.Count == 0 || settings == null || resolveHeight == null)
                return 0;
            if (!settings.spawnProceduralSidewalkMeshes)
                return 0;

            var material = ResolveSidewalkMaterial(settings);
            if (material == null)
            {
                Debug.LogWarning(
                    "[ProceduralCityBlockSidewalkBuilder] Sidewalk material missing — skipping block sidewalks.",
                    networkRoot);
                return 0;
            }

            var sidewalkRoot = EnsureChildFolder(networkRoot, ProceduralRoadNetworkNames.Sidewalks);
            var districtInset = CityMathBlockLayoutGenerator.ResolveDistrictBlockInsetMeters(settings);
            var roadHalf = ResolveRoadHalfWidth(settings);
            var bandWidth = Mathf.Max(MinBandSpanMeters, districtInset - roadHalf);
            var lift = Mathf.Max(0f, settings.proceduralSidewalkLiftMeters);
            var bevelWidth = Mathf.Max(0.05f, settings.proceduralSidewalkBevelWidthMeters);
            var outerEdgeDrop = Mathf.Max(0f, settings.proceduralSidewalkOuterEdgeDropMeters);
            var uvTile = Mathf.Max(0.25f, settings.footpathUvWorldUnitsPerTile);
            var placed = 0;

            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                if (block.boundsXZ.width < MinBandSpanMeters || block.boundsXZ.height < MinBandSpanMeters)
                    continue;

                placed += PlaceBlockRing(
                    sidewalkRoot,
                    block,
                    districtInset,
                    roadHalf,
                    bandWidth,
                    material,
                    resolveHeight,
                    lift,
                    bevelWidth,
                    outerEdgeDrop,
                    uvTile,
                    accumulator);
            }

            return placed;
        }

        private static int PlaceBlockRing(
            Transform parent,
            CityNamedArea block,
            float districtInset,
            float roadHalf,
            float bandWidth,
            Material material,
            Func<Vector2, float> resolveHeight,
            float lift,
            float bevelWidth,
            float outerEdgeDrop,
            float uvTile,
            ProceduralLayerMeshAccumulator accumulator)
        {
            var cellOutline = BuildCellOutline(block, districtInset);
            if (cellOutline.Count < 3)
                return 0;

            // Road-side ring, pulled IN by a small overlap so the band tucks under the road mesh.
            // roadHalf here comes from settings while the road mesh is built from its own polyline
            // width, and the two do not have to agree - when they disagree the kerb bevel stops
            // short and leaves a lateral slit. The slab base now sits at -0.02 m, so overlapping is
            // hidden beneath the road rather than visible on top of it.
            const float RoadOverlapMeters = 0.15f;
            var outerRing = CityNamedAreaOutlineBuilder.InsetOutlineUniform(
                cellOutline, Mathf.Max(0f, roadHalf - RoadOverlapMeters));
            var innerRing = CityNamedAreaOutlineBuilder.InsetOutlineUniform(cellOutline, roadHalf + bandWidth);
            if (outerRing.Count < 3 || innerRing.Count < 3)
                return 0;

            var outerRun = new List<Vector2>(outerRing.Count + 1);
            var innerRun = new List<Vector2>(innerRing.Count + 1);
            for (var i = 0; i < cellOutline.Count; i++)
            {
                var next = (i + 1) % cellOutline.Count;
                AppendRingPoint(outerRun, outerRing[i]);
                AppendRingPoint(outerRun, outerRing[next]);
                AppendRingPoint(innerRun, innerRing[i]);
                AppendRingPoint(innerRun, innerRing[next]);
            }

            // NOTE: a road-crossing cut was tried here and REVERTED - see RoadBandCrossingUtility for
            // the measurements. A block ring is a closed loop, so it does read as though it runs across
            // the mouth of any road entering the block, but the band sits at districtInset from the
            // centreline while the carriageway ends at roadHalf, so it is already clear of the road.
            return FlushRun(
                parent, block.id, outerRun, innerRun, material, resolveHeight, lift, bevelWidth, outerEdgeDrop,
                uvTile, accumulator);
        }

        private static int FlushRun(
            Transform parent,
            int blockId,
            List<Vector2> outerRun,
            List<Vector2> innerRun,
            Material material,
            Func<Vector2, float> resolveHeight,
            float lift,
            float bevelWidth,
            float outerEdgeDrop,
            float uvTile,
            ProceduralLayerMeshAccumulator accumulator,
            float innerBaseLift = -0.02f)
        {
            if (outerRun.Count < 2 || innerRun.Count < 2)
                return 0;

            DedupeConsecutive(outerRun);
            DedupeConsecutive(innerRun);
            if (outerRun.Count < 2 || innerRun.Count < 2)
                return 0;

            var mesh = RoadMeshBuilder.BuildBeveledBandMeshBetweenPolylines(
                outerRun, innerRun, resolveHeight, uvTile, bevelWidth, lift, outerEdgeDrop,
                innerBaseLift);
            if (mesh == null)
                return 0;

            return ProceduralMeshEmitUtility.Emit(
                parent,
                ProceduralRoadNetworkNames.Sidewalks,
                $"Sidewalk_Block_{blockId}",
                mesh,
                material,
                accumulator)
                ? 1
                : 0;
        }

        private static List<Vector2> BuildCellOutline(CityNamedArea block, float districtInset)
        {
            var cellRect = ExpandRect(block.boundsXZ, districtInset);
            if (block.HasRoundedOutline)
            {
                return CityNamedAreaOutlineBuilder.BuildMeshOutline(
                    cellRect,
                    block.roundedCorners,
                    block.arterialCornerRadiusMeters,
                    0f);
            }

            return CityNamedAreaOutlineBuilder.BuildMeshOutline(
                cellRect,
                CityBlockCornerMask.None,
                0f,
                0f);
        }

        private static void AppendRingPoint(List<Vector2> run, Vector2 point)
        {
            if (run.Count > 0 && (run[^1] - point).sqrMagnitude < 0.0001f)
                return;

            run.Add(point);
        }

        private static void DedupeConsecutive(List<Vector2> points)
        {
            for (var i = points.Count - 1; i > 0; i--)
            {
                if ((points[i] - points[i - 1]).sqrMagnitude < 0.0001f)
                    points.RemoveAt(i);
            }
        }

        private static float ResolveRoadHalfWidth(RoadNetworkSettings settings)
        {
            var width = settings != null ? settings.ResolveWidthMeters(RoadClass.Local) : 6f;
            return Mathf.Max(1.5f, width * 0.5f);
        }

        /// <summary>
        ///     Road half-width for one block, from the roads that actually border it.
        /// </summary>
        /// <remarks>
        ///     NOT currently called. Feeding this into the band width is self-defeating: the lot-side
        ///     ring is pinned at <c>districtInset</c> (a settings constant) while the road-side ring
        ///     moves with this value, so the band width becomes <c>districtInset - blockRoadHalf</c>
        ///     and collapses toward <see cref="MinBandSpanMeters"/> on any block bordering a road
        ///     wider than <see cref="RoadClass.Local"/>. That produced visibly half-sized sidewalks.
        ///     Doing this properly means making <c>districtInset</c> per-block as well - so blocks,
        ///     lots and sidewalks all key off the real road width together - not just the band.
        /// </remarks>
        private static float ResolveBlockRoadHalfWidth(
            CityNamedArea block,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings)
        {
            var fallback = ResolveRoadHalfWidth(settings);
            if (roads == null || roads.Count == 0)
                return fallback;

            // Wide enough that a road running alongside still contributes points, since polylines
            // are resampled and may not place a vertex exactly on the block boundary.
            var search = ExpandRect(block.boundsXZ, 12f);
            var narrowest = float.MaxValue;

            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.pointsXZ == null || road.pointsXZ.Count == 0)
                    continue;
                if (!PolylineEntersRect(road.pointsXZ, search))
                    continue;

                var half = Mathf.Max(0.5f, road.widthMeters * 0.5f);
                if (half < narrowest)
                    narrowest = half;
            }

            return narrowest < float.MaxValue ? narrowest : fallback;
        }

        private static bool PolylineEntersRect(IReadOnlyList<Vector2> points, Rect rect)
        {
            for (var i = 0; i < points.Count; i++)
                if (rect.Contains(points[i]))
                    return true;
            return false;
        }

        private static Rect ExpandRect(Rect rect, float padding) =>
            Rect.MinMaxRect(
                rect.xMin - padding,
                rect.yMin - padding,
                rect.xMax + padding,
                rect.yMax + padding);

        private static Material ResolveSidewalkMaterial(RoadNetworkSettings settings)
        {
            if (settings.sidewalkMaterial != null)
                return settings.sidewalkMaterial;
            if (settings.kerbMaterial != null)
                return settings.kerbMaterial;

#if UNITY_EDITOR
            var material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(
                RoadKitPrefabs.DefaultLotSidewalkConcreteMaterialPath);
            if (material != null)
                return material;
#endif
            return CityFootpathPlacer.ResolveFootpathMaterialForSettings(settings);
        }

        private static Transform EnsureChildFolder(Transform parent, string folderName)
        {
            var existing = parent.Find(folderName);
            if (existing != null)
                return existing;

            var folder = new GameObject(folderName);
            folder.transform.SetParent(parent, false);
            return folder.transform;
        }
    }
}
