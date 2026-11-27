using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    /// <summary>
    ///     Static residential lot subdivision and fence placement for city blocks.
    ///     Extracted from <see cref="CityPrefabDistrictBuilder"/>.
    /// </summary>
    internal static partial class CityPrefabResidentialLotBuilder
    {

#if UNITY_EDITOR
        private static bool FenceOverlapsBusReservation(System.Func<Rect, bool> reserved, Vector2 from, Vector2 to)
        {
            if (reserved == null)
                return false;
            const float clearance = 0.45f;
            var low = Vector2.Min(from, to) - Vector2.one * clearance;
            var high = Vector2.Max(from, to) + Vector2.one * clearance;
            return reserved(Rect.MinMaxRect(low.x, low.y, high.x, high.y));
        }

        private static bool TryGetLotRectForFences(Transform lotTransform, out Rect lotRect)
        {
            lotRect = default;
            if (lotTransform == null) return false;

            // Primary: parent MeshFilter, with an explicit buildable rect for street-frontage parcels.
            var mf = lotTransform.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                lotRect = CityDistrictLotPlacement.ExtractLotRect(lotTransform);
                return lotRect.width > 0.1f && lotRect.height > 0.1f;
            }

            // Fallback: reconstruct from sub-zone children.
            var hasAny = false;
            for (var c = 0; c < lotTransform.childCount; c++)
            {
                var child = lotTransform.GetChild(c);
                var childMf = child.GetComponent<MeshFilter>();
                if (childMf == null || childMf.sharedMesh == null) continue;

                var childBounds = childMf.sharedMesh.bounds;
                var childPos = child.position;
                var cr = Rect.MinMaxRect(
                    childPos.x + childBounds.min.x, childPos.z + childBounds.min.z,
                    childPos.x + childBounds.max.x, childPos.z + childBounds.max.z);

                if (!hasAny) { lotRect = cr; hasAny = true; }
                else
                {
                    lotRect.xMin = Mathf.Min(lotRect.xMin, cr.xMin);
                    lotRect.xMax = Mathf.Max(lotRect.xMax, cr.xMax);
                    lotRect.yMin = Mathf.Min(lotRect.yMin, cr.yMin);
                    lotRect.yMax = Mathf.Max(lotRect.yMax, cr.yMax);
                }
            }

            return hasAny && lotRect.width > 0.1f && lotRect.height > 0.1f;
        }

        /// <summary>
        ///     Fence-only pass: clears and re-places fences on existing lot GameObjects.
        ///     Uses mesh bounds from lot fill visuals to reconstruct lot rects.
        /// </summary>
        public static int PlaceFencesOnly(Transform areasRoot, Config config,
            StreetPlacementGrid placementGrid = null)
        {
            if (areasRoot == null) return 0;

            // No single up-front resolve any more: the prefab, its shade and its end post all
            // depend on each area's district, so they are resolved inside PlaceFencesForArea.
            // A null FencePrefab is no longer fatal either, because every area may be served by
            // a style rule instead.
            if (config.FencePrefab == null && config.StreetscapeConfig == null)
                return 0;

            var placedEdges = new HashSet<string>();
            var fencesPlaced = 0;
            var piecesPlaced = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();

            BeginFenceProxyBake();

            for (var a = 0; a < areasRoot.childCount; a++)
                fencesPlaced += PlaceFencesForArea(
                    areasRoot.GetChild(a), config, placedEdges, ref piecesPlaced, placementGrid);

            EndFenceProxyBake();
            watch.Stop();
            Debug.Log(
                "[CityPrefabResidentialLotBuilder] Fences placed on " + fencesPlaced +
                " lots (" + piecesPlaced + " pieces) in " + watch.ElapsedMilliseconds + "ms.");
            return fencesPlaced;
        }

        /// <summary>
        ///     Resolves the fence for one area - prefab, shade and end post - then applies the
        ///     proxy lookup to the prefab.
        /// </summary>
        private static FenceChoice ResolveAreaFence(CityNamedAreaMarker marker, Config config)
        {
            var fallback = new FenceChoice(config.FencePrefab, null, null);

            var choice = config.StreetscapeConfig != null
                ? config.StreetscapeConfig.ResolveFence(marker.DistrictType, config.Seed, marker.name)
                : fallback;

            if (!choice.IsValid) choice = fallback;
            if (!choice.IsValid) return choice;

            var resolved = ResolveResidentialFencePrefab(choice.Prefab);
            return resolved != null && resolved != choice.Prefab
                ? new FenceChoice(resolved, choice.Shade, choice.EndPost, choice.StretchToFit,
                                  choice.EdgeOpenings, choice.OpeningWidth)
                : choice;
        }

        private static int PlaceFencesForArea(
            Transform areaTransform,
            Config config,
            HashSet<string> placedEdges,
            ref int piecesPlaced,
            StreetPlacementGrid placementGrid = null)
        {
            var marker = areaTransform.GetComponent<CityNamedAreaMarker>();
            if (marker == null) return 0;

            // Whole-block districts (Park, Hospital, Military) are never subdivided into lots, so
            // they cannot reach the lot walk below — they have no DistrictLots container to
            // iterate. They are fenced around their own block perimeter instead, which is why
            // this branch sits before the SupportsDistrictLots gate rather than inside it.
            // See CityPrefabResidentialLotBuilder.PerimeterFences.cs.
            if (IsPerimeterFencedDistrict(marker.DistrictType))
            {
                var fenced = PlaceDistrictPerimeterFence(
                    areaTransform, marker, config, placedEdges, ref piecesPlaced, placementGrid);
                // Baked per area, right after the pieces are placed: the generator is the only
                // place that knows the container is complete.
                BakeFenceProxy(areaTransform);
                return fenced;
            }

            if (!SupportsDistrictLots(marker.DistrictType))
                return 0;

            // CityCore and Commercial: lot fills only, no fences.
            if (marker.DistrictType is CityDistrictType.CityCore or CityDistrictType.Commercial)
                return 0;

            var choice = ResolveAreaFence(marker, config);
            if (!choice.IsValid) return 0;
            var resolvedFence = choice.Prefab;

            // Industrial encloses the whole district: all four lot edges fenced,
            // road-facing sides included.
            var fenceAllEdges = marker.DistrictType == CityDistrictType.Industrial;

            var lotsContainer = areaTransform.Find(DistrictLotsContainerName);
            if (lotsContainer == null)
                return 0;

            ClearOldFenceContainer(areaTransform);
            var fenceRoot = CreateFenceContainer(areaTransform);

            // Use the actual named area bounds for open-edge detection, not the shrunk
            // ComputeLotBoundsRect result — lots were placed at marker.BoundsXZ positions.
            // Region mode: lots live at world (hub-shifted) positions while BoundsXZ is
            // template-local — comparing against the unshifted rect makes every edge
            // look non-open and fences every side of every lot (full enclosures with
            // buildings sitting on the fence lines).
            var block = marker.GetHubShiftedBoundsXZ();
            // One sampler per area pass: its constructor scans every terrain.
            var fenceGround = new ActiveTerrainHeightSampler();
            var placed = 0;
            for (var l = 0; l < lotsContainer.childCount; l++)
            {
                var pieces = PlaceFenceForLotChild(
                    lotsContainer.GetChild(l), choice, fenceRoot, block, config,
                    placedEdges, fenceAllEdges, placementGrid, fenceGround);
                piecesPlaced += pieces;
                if (pieces > 0) placed++;
            }

            BakeFenceProxy(areaTransform);
            return placed;
        }

        private static void ClearOldFenceContainer(Transform areaTransform)
        {
            var oldFences = areaTransform.Find("Fences");
            // Through CityGeneratedUndo, not Undo.DestroyObjectImmediate: a raw destroy record serializes every
            // old fence piece, and a pipeline run (SuppressRecords) must push no record at all.
            if (oldFences != null) CityGeneratedUndo.DestroyGenerated(oldFences.gameObject);
        }

        private static Transform CreateFenceContainer(Transform areaTransform)
        {
            var fenceRoot = new GameObject("Fences");
            fenceRoot.transform.SetParent(areaTransform, false);
            // The container carries the undo record for every fence piece placed into it.
            CityGeneratedUndo.RegisterRoot(fenceRoot, "Create Fence Container");
            return fenceRoot.transform;
        }

        private static int PlaceFenceForLotChild(
            Transform lotGo,
            FenceChoice choice,
            Transform fenceRoot,
            Rect block,
            Config config,
            HashSet<string> placedEdges,
            bool fenceAllEdges,
            StreetPlacementGrid placementGrid = null,
            ActiveTerrainHeightSampler ground = null)
        {
            // Reconstruct lot rect: try parent mesh first, then fall back
            // to sub-zone children (set by the lot terrain sub-zone pipeline).
            if (!TryGetLotRectForFences(lotGo, out var lotRect))
                return 0;
            if (config.IntersectsBusReservation?.Invoke(lotRect) == true)
                return 0;

            var isCurved = lotRect.width < 0.5f || lotRect.height < 0.5f;
            var facing = lotGo.GetComponent<CityLotFacingMarker>();
            var lot = new LotPlacement
            {
                Bounds = lotRect,
                FrontFace = facing != null && facing.HasResolvedFrontage ? facing.streetFace : null,
                IsCornerLot = false,
                IsCurvedLot = isCurved,
                ClippedOutline = null
            };

            if (facing != null && facing.TryGetResidentialFrontage(out var edge))
            {
                lot.IsResidentialFrontage = true;
                lot.IsCurvedLot = true;
                lot.FrontageEdge = edge;
                lot.ClippedOutline = CityDistrictLotPlacement.ExtractLotPolygonWorld(lotGo);
            }

            return PlaceFencesForLot(lot, choice, fenceRoot, block,
                config.FloorVisualHeight, placedEdges, config.Outline, fenceAllEdges, placementGrid, ground);
        }
#endif
    }
}
