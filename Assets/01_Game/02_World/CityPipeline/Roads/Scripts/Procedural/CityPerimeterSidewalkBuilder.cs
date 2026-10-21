using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Outer-city sidewalk on true perimeter block edges only — same width, material, and
    ///     lift as <see cref="ProceduralCityBlockSidewalkBuilder"/>. Breaks only at highway
    ///     ring exits with a gap equal to the highway road width.
    /// </summary>
    /// <remarks>
    ///     THE BAND IS BUILT PER CITY. Each block carries the city it belongs to
    ///     (<see cref="ProceduralSiteKey" />), which is handed to the accumulator so combine mode emits one
    ///     perimeter mesh per city instead of one for the world.
    /// </remarks>
    internal static partial class CityPerimeterSidewalkBuilder
    {
        private const float MinBandSpanMeters = 0.25f;

        /// <summary>
        ///     Builds the perimeter bands for one site set, appending everything to the city-less layer.
        /// </summary>
        public static int Build(
            Transform networkRoot,
            IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            Func<Vector2, float> resolveHeight,
            ProceduralLayerMeshAccumulator accumulator = null,
            float sampleLiftMeters = 0f)
        {
            return BuildBySite(
                networkRoot, blocks, roads, settings, resolveHeight, null, accumulator, sampleLiftMeters);
        }

        /// <summary>
        ///     Builds the perimeter bands with each block routed to its own city.
        /// </summary>
        /// <param name="siteKeys">
        ///     Parallel to <paramref name="blocks" />: index i is the city of block i. Null, or a null
        ///     entry, appends that block to the city-less layer.
        /// </param>
        public static int BuildBySite(
            Transform networkRoot,
            IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            Func<Vector2, float> resolveHeight,
            IReadOnlyList<ProceduralSiteKey> siteKeys,
            ProceduralLayerMeshAccumulator accumulator = null,
            float sampleLiftMeters = 0f)
        {
            if (networkRoot == null || blocks == null || blocks.Count == 0 || settings == null ||
                resolveHeight == null)
                return 0;
            if (!settings.spawnProceduralSidewalkMeshes)
                return 0;

            var material = ResolveSidewalkMaterial(settings);
            if (material == null)
                return 0;

            var sidewalkRoot = EnsureChildFolder(networkRoot, ProceduralRoadNetworkNames.Sidewalks);
            var band = ResolveBandParams(networkRoot, sidewalks: sidewalkRoot, material, roads, blocks,
                settings, sampleLiftMeters);
            var placed = 0;
            var rampedRuns = 0;

            for (var i = 0; i < blocks.Count; i++)
                placed += BuildBlock(
                    blocks[i], ResolveSiteKey(siteKeys, i), blocks, roads, in band, resolveHeight,
                    accumulator, ref rampedRuns);

            // The cut test is the ONLY thing that ramps a band, and it is silent when it matches nothing -
            // which reads exactly like "no highway here". One line makes it answerable.
            Debug.Log("[PerimeterSidewalk] blocks=" + blocks.Count + " bands=" + placed +
                      " rampedRuns=" + rampedRuns + " spawnEndBevel=" + band.EndBevel.ToString("F2"));

            return placed;
        }

        /// <summary>
        ///     Resolves the settings-derived band geometry once for the whole build, and collects the
        ///     highway exit gaps the spans are cut at.
        /// </summary>
        private static PerimeterBandParams ResolveBandParams(
            Transform networkRoot,
            Transform sidewalks,
            Material material,
            IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<CityNamedArea> blocks,
            RoadNetworkSettings settings,
            float sampleLiftMeters)
        {
            var districtInset = CityMathBlockLayoutGenerator.ResolveDistrictBlockInsetMeters(settings);
            var roadHalf = ResolveRoadHalfWidth(settings);

            // Same extra width the block bands take, so the perimeter pavement does not step in or out
            // where it meets them. This band grows OUTWARD from the road edge, away from the carriageway.
            var bandWidth = Mathf.Max(MinBandSpanMeters,
                districtInset - roadHalf + Mathf.Max(0f, settings.proceduralSidewalkExtraWidthMeters));

            return new PerimeterBandParams
            {
                SidewalkRoot = sidewalks,
                Material = material,
                NetworkRoot = networkRoot,
                DistrictInset = districtInset,
                RoadHalf = roadHalf,
                BandWidth = bandWidth,
                Lift = Mathf.Max(0f, settings.proceduralSidewalkLiftMeters),
                SampleLiftMeters = sampleLiftMeters,
                BevelWidth = Mathf.Max(0.05f, settings.proceduralSidewalkBevelWidthMeters),
                OuterEdgeDrop = Mathf.Max(0f, settings.proceduralSidewalkOuterEdgeDropMeters),
                EndBevel = Mathf.Max(0f, settings.proceduralSidewalkEndBevelMeters),
                BaseDepth = settings.proceduralSidewalkBaseDepthMeters,
                UvTile = Mathf.Max(0.25f, settings.footpathUvWorldUnitsPerTile),
                HighwayExitGaps = CityPerimeterSidewalkJunctionGapUtility.CollectHighwayExitGaps(
                    roads, blocks, settings)
            };
        }

        /// <summary>One block's perimeter band: its cell outline, walked edge by edge.</summary>
        private static int BuildBlock(
            CityNamedArea block,
            ProceduralSiteKey siteKey,
            IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads,
            in PerimeterBandParams band,
            Func<Vector2, float> resolveHeight,
            ProceduralLayerMeshAccumulator accumulator,
            ref int rampedRuns)
        {
            var blockCityCenter = ResolveBlockCityCenter(block);
            var cellRect = ExpandRect(block.boundsXZ, band.DistrictInset);
            var cellOutline = BuildCellOutline(block, band.DistrictInset);
            if (cellOutline.Count < 3)
                return 0;
            if (!HasExteriorEdge(cellRect, cellOutline, blocks, block, band.DistrictInset))
                return 0;

            var spanRun = new List<Vector2>(32);
            var placed = AppendCellEdges(
                block, siteKey, blocks, roads, cellRect, cellOutline, blockCityCenter, spanRun, in band,
                resolveHeight, accumulator, ref rampedRuns);

            var tailEnds = ResolveRunRampEnds(
                spanRun, blockCityCenter, roads, band.RoadHalf, band.BandWidth);
            if (tailEnds != RoadMeshBuilder.BandRampEnds.None)
                rampedRuns++;

            placed += FlushRun(band.SidewalkRoot, block.id, placed, spanRun, blockCityCenter, roads, in band,
                resolveHeight, tailEnds, accumulator, siteKey);
            return placed;
        }

        /// <summary>
        ///     Walks the cell outline: collects the runs that ARE exterior pavement, and flushes the run
        ///     accumulated so far whenever an edge fails the test.
        /// </summary>
        /// <remarks>
        ///     NESTING IS DELIBERATE AND SHALLOW. One loop over the outline with one continue clause, with
        ///     the "no exterior edge at all" decision and the run flush each extracted, keeps this readable
        ///     and under the complexity budget.
        /// </remarks>
        private static int AppendCellEdges(
            CityNamedArea block,
            ProceduralSiteKey siteKey,
            IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads,
            Rect cellRect,
            IReadOnlyList<Vector2> cellOutline,
            Vector2 blockCityCenter,
            List<Vector2> spanRun,
            in PerimeterBandParams band,
            Func<Vector2, float> resolveHeight,
            ProceduralLayerMeshAccumulator accumulator,
            ref int rampedRuns)
        {
            var placed = 0;
            for (var e = 0; e < cellOutline.Count; e++)
            {
                var a = cellOutline[e];
                var b = cellOutline[(e + 1) % cellOutline.Count];
                if (IsExteriorCellEdge(cellRect, a, b, blocks, block, band.DistrictInset) &&
                    !CityPerimeterSidewalkHighwayCapUtility.IsOutboundHighwayEdge(
                        a, b, roads, blockCityCenter))
                {
                    AppendPoint(spanRun, a);
                    AppendPoint(spanRun, b);
                    continue;
                }

                var flushEnds = ResolveRunRampEnds(
                    spanRun, blockCityCenter, roads, band.RoadHalf, band.BandWidth);
                if (flushEnds != RoadMeshBuilder.BandRampEnds.None)
                    rampedRuns++;

                placed += FlushRun(
                    band.SidewalkRoot, block.id, placed, spanRun, blockCityCenter, roads, in band,
                    resolveHeight, flushEnds, accumulator, siteKey);
                spanRun.Clear();
            }

            return placed;
        }

        private static ProceduralSiteKey ResolveSiteKey(IReadOnlyList<ProceduralSiteKey> siteKeys, int index)
        {
            if (siteKeys == null || index < 0 || index >= siteKeys.Count)
                return default;
            return siteKeys[index];
        }

        private static Vector2 ResolveBlockCityCenter(CityNamedArea block) =>
            block.cityCenterXZ.sqrMagnitude > 0.01f ? block.cityCenterXZ : block.centerXZ;
    }
}
