#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    internal static partial class CityPrefabResidentialLotBuilder
    {
        /// <summary>
        ///     Plans a block's lots without a scene: the same marker, size and arguments the editor lot
        ///     pass builds, returned as review/ground-model lots. <paramref name="onLot" /> sees each
        ///     planned lot before it is wrapped, for fence-run export.
        /// </summary>
        public static List<CityGroundLot> PlanLots(
            CityNamedArea block, System.Random rng,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>, (Vector2 Start, Vector2 End)?> onLot = null)
        {
            if (block.streetFirst)
                return WithShopStrip(block, PlanStreetFirstLots(block, rng, onLot));
            var theta = ResolveBlockFrameAngle(block);
            if (theta <= 0f)
                return WithFrontageFallback(block, PlanLotsCore(block, rng, onLot), onLot);
            var rotated = RotateBlock(block, -theta);
            var lots = PlanLotsCore(rotated, rng, WrapOnLot(block, block.centerXZ, theta, onLot));
            foreach (var lot in lots)
                RotateLotBack(lot, block.centerXZ, theta);
            return WithFrontageFallback(block, lots, onLot);
        }

        // A curved block the grid cutter leaves empty gets lots along its streets instead of becoming one park parcel.
        private static List<CityGroundLot> WithFrontageFallback(CityNamedArea block, List<CityGroundLot> lots,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>, (Vector2 Start, Vector2 End)?> onLot)
        {
            if (lots.Count > 0 || block.outlineXZ == null || block.outlineXZ.Length <= 4) return lots;
            var scale = block.lotScaleExplicit ? Mathf.Clamp(block.LotSizeScale, 0.45f, 1.6f) : 1f;
            return PlanPolygonFrontageLots(block, FrontageLotWidthMeters * scale, onLot);
        }

        /// <summary>The lot body, on the block as given (axis-aligned or already turned).</summary>
        private static List<CityGroundLot> PlanLotsCore(
            CityNamedArea block, System.Random rng,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>, (Vector2 Start, Vector2 End)?> onLot)
        {
            if (block.streetFirst)
                return WithShopStrip(block, PlanStreetFirstLots(block, rng, onLot));
            var parcels = new List<CityGroundLot>();
            // Core and mixed blocks are cut like shop blocks; their lots keep the block's district for use and height.
            var planAs = block.districtType is CityDistrictType.CityCore or CityDistrictType.Mixed
                ? CityDistrictType.Commercial : block.districtType;
            if (!SupportsDistrictLots(planAs) ||
                block.boundsXZ.width < 20f || block.boundsXZ.height < 20f)
                return parcels;

            var marker = CityNamedAreaMarker.CreateDetached(block);
            var config = new Config
            {
                GasStationChance = 0.15f,
                MaxAspectRatio = block.districtType == CityDistrictType.Industrial ? 3f : 2.5f
            };
            var size = ResolveNeighborhoodLotSize(config, planAs, block.LotSizeScale);
            // New estates take the smaller 400-600 m² lot: pack the block denser instead of taking
            // more land from the river, the shore or the steep ground.
            size = new LotSizeRange(Mathf.Max(10f, size.min * 0.85f), Mathf.Max(12f, size.max * 0.85f));
            var args = BuildPlanArgs(block, rng, size);
            var isPolygon = marker.NeedsPolygonLotLayout;
            var isCommercial = planAs == CityDistrictType.Commercial;
            if (isCommercial && !isPolygon)
            {
                var plan = CityCommercialBlockLayoutPlanner.TryBuild(block.boundsXZ, block.cityCenterXZ, rng.Next());
                if (plan != null && plan.StoreLots.Count > 0)
                {
                    foreach (var spec in plan.StoreLots)
                        parcels.Add(new CityGroundLot
                        {
                            Bounds = RectBounds(spec.Rect), Face = spec.Face.ToString(),
                            DistrictType = block.districtType, CommercialKind = spec.Kind
                        });
                    for (var i = 0; i < parcels.Count; i++)
                        AssignMissingFrontage(parcels[i], block);
                    return parcels;
                }

                // The production fallback samples the commercial seed before subdividing. Its planner
                // has already been tried above, so use a non-commercial marker for the identical fallback.
                marker = CityNamedAreaMarker.CreateDetached(block, CityDistrictType.Residential);
            }

            var lots = BuildDistrictLots(marker, null, config, args);
            foreach (var lot in lots)
            {
                var bounds = lot.Bounds;
                var face = lot.FrontFace ??
                    CityBuildingRoadFacingUtility.ResolveLotStreetFaceFromRoadMeshes(
                        bounds, block.boundsXZ, block.boundsXZ.width >= block.boundsXZ.height, 0f, null,
                        block.outlineXZ);
                var kind = isCommercial
                    ? ResolveCommercialLotKind(bounds, block.boundsXZ, face, config, rng)
                    : CommercialLotKind.Auto;
                var outline = lot.ClippedOutline;
                var edge = lot.FrontageEdge;
                if (edge == null)
                    edge = ResolveMissingFrontage(bounds, outline, block);
                onLot?.Invoke(block, bounds, lot.FrontFace, outline, edge);
                parcels.Add(new CityGroundLot
                {
                    Bounds = RectBounds(bounds), Face = face.ToString(), Outline = ToJagged(outline),
                    Street = edge is { } span
                        ? new[] { new[] { span.Start.x, span.Start.y }, new[] { span.End.x, span.End.y } }
                        : null,
                    DistrictType = block.districtType, CommercialKind = kind
                });
            }
            return parcels;
        }

        /// <summary>
        ///     Straight blocks return bare rectangles, so their street edge was never recorded even
        ///     when the lot sits on the block's open frontage. Resolve it from the block outline.
        /// </summary>
        private static (Vector2 Start, Vector2 End)? ResolveMissingFrontage(Rect bounds,
            IReadOnlyList<Vector2> outline, CityNamedArea block)
        {
            var lotOutline = outline;
            if (lotOutline == null || lotOutline.Count < 3)
                lotOutline = new[]
                {
                    new Vector2(bounds.xMin, bounds.yMin), new Vector2(bounds.xMax, bounds.yMin),
                    new Vector2(bounds.xMax, bounds.yMax), new Vector2(bounds.xMin, bounds.yMax)
                };
            return TryResolveLotFrontage(lotOutline, block.outlineXZ, block.OpenFrontage,
                out _, out var frontage)
                ? frontage
                : null;
        }

        private static void AssignMissingFrontage(CityGroundLot lot, CityNamedArea block)
        {
            if (lot.Street != null && lot.Street.Length >= 2)
                return;
            var bounds = Rect.MinMaxRect(lot.Bounds[0], lot.Bounds[1], lot.Bounds[2], lot.Bounds[3]);
            IReadOnlyList<Vector2> outline = null;
            if (lot.Outline != null)
            {
                var points = new List<Vector2>(lot.Outline.Length);
                for (var i = 0; i < lot.Outline.Length; i++)
                    points.Add(new Vector2(lot.Outline[i][0], lot.Outline[i][1]));
                outline = points;
            }
            var edge = ResolveMissingFrontage(bounds, outline, block);
            if (edge is { } span)
                lot.Street = new[]
                {
                    new[] { span.Start.x, span.Start.y }, new[] { span.End.x, span.End.y }
                };
        }

        private static SubdivideArgs BuildPlanArgs(CityNamedArea block, System.Random rng, LotSizeRange size)
        {
            var args = new SubdivideArgs
            {
                Block = block.boundsXZ,
                StreetFrontX = block.boundsXZ.width >= block.boundsXZ.height,
                LotWidthMin = size.min,
                LotWidthMax = size.max,
                LotDepthMin = size.min,
                LotDepthMax = size.max,
                Rng = rng,
                Outline = block.outlineXZ,
                IsCurved = block.outlineXZ.Length > 4,
                Corners = block.roundedCorners
            };
            if (block.outlineXZ.Length > 4)
                args.FilletRadius = EstimateFilletRadiusFromOutline(block.outlineXZ, block.boundsXZ);
            return args;
        }

        private static float[][] ToJagged(IReadOnlyList<Vector2> points)
        {
            if (points == null || points.Count == 0)
                return null;
            var result = new float[points.Count][];
            for (var i = 0; i < points.Count; i++)
                result[i] = new[] { points[i].x, points[i].y };
            return result;
        }

        private static float[] RectBounds(Rect rect) => new[] { rect.xMin, rect.yMin, rect.xMax, rect.yMax };
    }
}
#endif
