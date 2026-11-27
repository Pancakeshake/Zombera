using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    /// <summary>
    ///     Derives city blocks from the same street layout as <see cref="CityMathRoadLayoutGenerator"/>,
    ///     then assigns seed-stable districts (CityCore center, R/I neighborhoods, scattered commercial
    ///     storefront blocks, military outposts anywhere in the city, hospitals).
    /// </summary>
    public static partial class CityMathBlockLayoutGenerator
    {
        private const float MinBlockSpanMeters = 12f;

        public static IReadOnlyList<CityNamedArea> Generate(
            CityMathRoadLayout layout,
            RoadNetworkSettings settings,
            int seed = 0,
            IReadOnlyList<CityDistrictWeight> districtMix = null) =>
            Generate(layout, settings, seed, districtMix, null);

        public static IReadOnlyList<CityNamedArea> Generate(
            CityMathRoadLayout layout, RoadNetworkSettings settings, int seed,
            IReadOnlyList<CityDistrictWeight> districtMix, InlandWaterFootprintPlan water)
        {
            if (layout == null || !layout.generateStreetGrid)
                return Array.Empty<CityNamedArea>();

            layout.Normalize();
            var resolved = layout.Resolve(seed);
            var effectiveSeed = resolved.Seed;
            var center = layout.centerXZ;
            var streetLayout = CityMathRoadLayoutGenerator.BuildOrganicStreetLayout(layout, resolved, settings, water,
                repairNetwork: false);
            if (streetLayout != null)
                CityMathRoadLayoutGenerator.SplitOrganicBlocksForBuild(streetLayout, settings);
            var blocks = streetLayout != null
                ? BuildOrganicBlocks(streetLayout, ResolveDistrictBlockInsetMeters(settings), center, effectiveSeed)
                : BuildBlockRects(layout, resolved, settings);
            if (blocks.Count == 0)
                return Array.Empty<CityNamedArea>();

            AssignDistricts(blocks, center, effectiveSeed, districtMix, streetLayout?.DetailStreets);

            // Published for diagnostics only. The sidewalk band's corner geometry depends entirely on these
            // outlines, so being able to read back what the layout produced - rather than re-deriving it -
            // is what makes "this corner is masked wrong" distinguishable from "the band is built wrong".
            LastGeneratedBlocks = blocks;
            return blocks;
        }

        /// <summary>The block list from the most recent <see cref="Generate"/> call, for inspection.</summary>
        public static IReadOnlyList<CityNamedArea> LastGeneratedBlocks { get; private set; }

        private static void AssignDistricts(List<CityNamedArea> blocks, Vector2 center, int seed,
            IReadOnlyList<CityDistrictWeight> mix, IReadOnlyList<RoadPolyline> streets)
        {
            if (!blocks.Exists(block => block.clusterName == CityNamedArea.HarborClusterName))
            {
                CityDistrictClusterPlanner.AssignClusters(blocks, center, seed, mix, streets);
                return;
            }

            CityDistrictClusterPlanner.AssignClusters(
                blocks.FindAll(block => block.clusterName != CityNamedArea.HarborClusterName), center, seed, mix, streets);
        }

        private static List<CityNamedArea> BuildOrganicBlocks(
            CityMathRoadLayoutGenerator.OrganicStreetLayout streetLayout, float inset, Vector2 center, int seed)
        {
            var blocks = new List<CityNamedArea>(streetLayout.Blocks.Count);
            foreach (var streetBlock in streetLayout.Blocks)
            {
                var finishedOutline = streetBlock.IsResidentialFrontage || streetBlock.IsHarborFrontage;
                var outline = finishedOutline
                    ? streetBlock.Outline
                    : CityNamedAreaPolygonUtility.InsetConvexClockwise(streetBlock.Outline, inset);
                var bounds = CityNamedAreaPolygonUtility.ComputeBounds(outline);
                if (outline.Count < 3 || bounds.width < MinBlockSpanMeters || bounds.height < MinBlockSpanMeters)
                    continue;

                var block = CreateBlockArea(5000 + blocks.Count, streetBlock.GridX, streetBlock.GridZ,
                    bounds, CityBlockCornerMask.None, 0f, outline);
                block.ExteriorStreetEdges = streetBlock.ExteriorEdges;
                block.OpenFrontage = OffsetOpenEdges(streetBlock.OpenEdges, finishedOutline ? 0f : inset);
                block.IsResidentialFrontage = streetBlock.IsResidentialFrontage;
                block.LotSizeScale = streetBlock.IsResidentialFrontage ? 0.72f :
                    ResolveNeighborhoodLotScale(block.centerXZ - center, seed);
                if (streetBlock.IsHarborFrontage)
                {
                    block.displayName = "Docks";
                    block.clusterName = CityNamedArea.HarborClusterName;
                    block.districtType = CityDistrictType.Industrial;
                    block.LotSizeScale = 0.72f;
                    block.cityCenterXZ = center;
                }
                blocks.Add(block);
            }

            return blocks;
        }

        private static float ResolveNeighborhoodLotScale(Vector2 offset, int seed)
        {
            const float neighborhoodSpanMeters = 260f;
            var x = Mathf.FloorToInt(offset.x / neighborhoodSpanMeters + 0.5f);
            var z = Mathf.FloorToInt(offset.y / neighborhoodSpanMeters + 0.5f);
            var mixed = unchecked((uint)(seed * 73856093 ^ x * 19349663 ^ z * 83492791));
            return ((mixed ^ (mixed >> 16)) % 3u) switch
            {
                0 => 0.72f,
                1 => 1f,
                _ => 1.42f
            };
        }

        private static Vector2[] OffsetOpenEdges(IReadOnlyList<(Vector2 Start, Vector2 End)> edges, float inset)
        {
            var frontage = new Vector2[edges.Count * 2];
            for (var i = 0; i < edges.Count; i++)
            {
                var edge = edges[i];
                var direction = (edge.End - edge.Start).normalized;
                var offset = new Vector2(direction.y, -direction.x) * inset;
                frontage[2 * i] = edge.Start + offset;
                frontage[2 * i + 1] = edge.End + offset;
            }
            return frontage;
        }

        private static List<CityNamedArea> BuildBlockRects(
            CityMathRoadLayout layout,
            CityMathRoadLayoutResolved resolved,
            RoadNetworkSettings settings)
        {
            var districtInset = ResolveDistrictBlockInsetMeters(settings);
            var center = layout.centerXZ;
            var xMin = center.x - resolved.HalfWidthMeters;
            var xMax = center.x + resolved.HalfWidthMeters;
            var zMin = center.y - resolved.HalfDepthMeters;
            var zMax = center.y + resolved.HalfDepthMeters;

            var hasRingCorners = layout.generateArterialRing && layout.clipLocalStreetsToArterialRing;
            var ring = ResolveRingBounds(layout, resolved, center, hasRingCorners);

            var colLines = CityMathRoadLayoutGenerator.BuildAxisStreetLinesPublic(
                xMin, xMax, layout, resolved.Seed, 303);
            var rowLines = CityMathRoadLayoutGenerator.BuildAxisStreetLinesPublic(
                zMin, zMax, layout, resolved.Seed, 101);

            // Base xKnots: the uniform column positions (no offset adjustments).
            var baseXKnots = hasRingCorners
                ? BuildKnotChain(ring.X0, ring.X1, FilterOpenInterval(colLines, ring.X0, ring.X1))
                : BuildKnotChain(xMin, xMax, colLines);
            var zKnots = hasRingCorners
                ? BuildKnotChain(ring.Z0, ring.Z1, FilterOpenInterval(rowLines, ring.Z0, ring.Z1))
                : BuildKnotChain(zMin, zMax, rowLines);

            // No vertical merging — each z-band IS a block row bounded by horizontal roads.
            return BuildBlockAreas(baseXKnots, zKnots, districtInset, hasRingCorners, ring.CornerRadius);
        }

        private struct CityRingBounds
        {
            public float X0;
            public float X1;
            public float Z0;
            public float Z1;
            public float CornerRadius;
        }

        private static CityRingBounds ResolveRingBounds(
            CityMathRoadLayout layout,
            CityMathRoadLayoutResolved resolved,
            Vector2 center,
            bool hasRingCorners)
        {
            var ring = new CityRingBounds();
            if (!hasRingCorners)
                return ring;

            CityMathRoadLayoutGenerator.ResolveEffectiveSquareArterialRingBounds(
                layout, resolved, center,
                out ring.X0, out ring.X1, out ring.Z0, out ring.Z1);
            ring.CornerRadius = CityMathRoadLayoutGenerator.ResolveArterialCornerRadius(
                layout, resolved, ring.X0, ring.X1, ring.Z0, ring.Z1);
            return ring;
        }

        private static List<CityNamedArea> BuildBlockAreas(
            List<float> baseXKnots,
            List<float> zKnots,
            float districtInset,
            bool hasRingCorners,
            float arterialCornerRadius)
        {
            var zBandCount = zKnots.Count - 1;
            var nextId = 5000;
            var lastXi = baseXKnots.Count - 2;
            var rawBlocks = new List<CityNamedArea>();

            for (var zi = 0; zi < zBandCount; zi++)
            {
                for (var xi = 0; xi < baseXKnots.Count - 1; xi++)
                {
                    var rect = Rect.MinMaxRect(
                        baseXKnots[xi] + districtInset,
                        zKnots[zi] + districtInset,
                        baseXKnots[xi + 1] - districtInset,
                        zKnots[zi + 1] - districtInset);

                    if (rect.width < MinBlockSpanMeters || rect.height < MinBlockSpanMeters)
                        continue;

                    var roundedCorners = ResolveBlockCornerMask(
                        hasRingCorners, arterialCornerRadius, xi, zi, lastXi, zBandCount);

                    // The outline is filleted against a rect grown on the sides OPPOSITE the ring corner.
                    // That is what stops ResolveFilletRadius clamping the fillet to half the block's smaller
                    // span, which would slide the corner arc centre off the road's — and the sidewalk band is
                    // an outward offset of this outline, so a displaced corner arc makes the band fold.
                    var filletRect = CityNamedAreaOutlineBuilder.ExpandRectForRoundedCorners(
                        rect, roundedCorners, Mathf.Max(0.25f, arterialCornerRadius - districtInset));

                    var outline = CityNamedAreaOutlineBuilder.BuildRingCornerOutline(
                        filletRect, roundedCorners, arterialCornerRadius, districtInset,
                        CityNamedAreaOutlineBuilder.ArcSegments);

                    rawBlocks.Add(CreateBlockArea(
                        nextId++, xi, zi, rect, roundedCorners, arterialCornerRadius, outline));
                }
            }

            return rawBlocks;
        }

        private static CityBlockCornerMask ResolveBlockCornerMask(
            bool hasRingCorners, float arterialCornerRadius, int xi, int zi, int lastXi, int zBandCount)
        {
            if (!hasRingCorners || arterialCornerRadius < 2f)
                return CityBlockCornerMask.None;

            var mask = CityBlockCornerMask.None;
            if (xi == 0 && zi == 0)
                mask |= CityBlockCornerMask.BottomLeft;
            if (xi == lastXi && zi == 0)
                mask |= CityBlockCornerMask.BottomRight;
            if (xi == lastXi && zi == zBandCount - 1)
                mask |= CityBlockCornerMask.TopRight;
            if (xi == 0 && zi == zBandCount - 1)
                mask |= CityBlockCornerMask.TopLeft;
            return mask;
        }

        private static CityNamedArea CreateBlockArea(
            int id, int xi, int zi, Rect rect, CityBlockCornerMask roundedCorners,
            float arterialCornerRadius, List<Vector2> outline)
        {
            return new CityNamedArea
            {
                id = id,
                gridX = xi,
                gridZ = zi,
                boundsXZ = rect,
                centerXZ = CityPolygonMath.ComputePolygonCentroid(outline),
                areaSquareMeters = CityPolygonMath.ComputePolygonArea(outline),
                roundedCorners = roundedCorners,
                arterialCornerRadiusMeters = arterialCornerRadius,
                outlineXZ = outline.ToArray(),
                districtType = CityDistrictType.Mixed,
                displayName = "Mixed",
                clusterName = string.Empty
            };
        }

        /// <summary>
        ///     Footpath corridor width beyond the sidewalk edge (curb extra + footpath width).
        /// </summary>
        /// <remarks>
        ///     Deliberately NOT keyed on <c>spawnFootpathMeshes</c>. The corridor is a LAYOUT
        ///     reservation, not a mesh: lots derive their buildable bounds from it, so it has to stay
        ///     stable whether or not footpath geometry is generated. Tying it to the mesh flag meant
        ///     that switching footpaths off silently grew every street-facing lot by this width.
        /// </remarks>
        public static float ResolveFootpathCorridorInsetMeters(RoadNetworkSettings settings)
        {
            if (settings == null)
                return 0f;
            return Mathf.Max(0f, settings.footpathCurbExtraMeters)
                 + Mathf.Max(0.5f, settings.footpathWidthMeters);
        }

        /// <summary>
        ///     World-space inset from each street centerline to the district block outline edge.
        ///     Half road width plus sidewalk/curb margin — excludes the footpath corridor band
        ///     (footpaths sit on the outer district outline; lots reserve corridor separately).
        /// </summary>
        public static float ResolveDistrictBlockInsetMeters(RoadNetworkSettings settings)
        {
            return ResolveRoadHalfWidth(settings)
                 + ResolveSidewalkOrCurbMarginMeters(settings);
        }

        private static float ResolveSidewalkOrCurbMarginMeters(RoadNetworkSettings settings)
        {
            if (settings != null && settings.spawnProceduralSidewalkMeshes)
            {
                return Mathf.Max(0.25f, settings.kerbWidthMeters)
                     + Mathf.Max(0.25f, settings.proceduralSidewalkWidthMeters);
            }

            if (settings != null && settings.spawnSidewalkMeshes)
                return settings.ResolveSidewalkWidthMeters();

            return 1f;
        }

        private static float ResolveRoadHalfWidth(RoadNetworkSettings settings)
        {
            return settings != null ? settings.ResolveCarriagewayHalfWidthMeters() : 3f;
        }

        /// <summary>
        ///     Width the crowd graph passes to its half-width offset: twice the centroid of the
        ///     procedural band. The band grows toward the road by extraWidth, so its centre is
        ///     (margin - extraWidth) / 2 from the road edge, and the equivalent width is
        ///     margin - extraWidth, not the full band width.
        /// </summary>
        public static float ResolveCrowdSidewalkWidthMeters(RoadNetworkSettings settings)
        {
            if (settings == null || !settings.spawnProceduralSidewalkMeshes)
                return settings != null ? settings.ResolveSidewalkWidthMeters() : 5f;

            var margin = ResolveSidewalkOrCurbMarginMeters(settings);
            return Mathf.Max(0.5f, margin - Mathf.Max(0f, settings.proceduralSidewalkExtraWidthMeters));
        }

        private static List<float> BuildKnotChain(float edgeMin, float edgeMax, List<float> interior)
        {
            var knots = new List<float>(interior.Count + 2) { edgeMin };
            knots.AddRange(interior);
            knots.Add(edgeMax);
            return knots;
        }

        private static List<float> FilterOpenInterval(List<float> values, float min, float max)
        {
            var result = new List<float>(values.Count);
            for (var i = 0; i < values.Count; i++)
            {
                var value = values[i];
                if (value > min + 0.01f && value < max - 0.01f)
                    result.Add(value);
            }

            return result;
        }

    }
}
