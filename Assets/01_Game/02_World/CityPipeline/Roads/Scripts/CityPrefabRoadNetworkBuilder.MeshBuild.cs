using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>Hub procedural mesh build + sub-phase timing.</summary>
    public sealed partial class CityPrefabRoadNetworkBuilder
    {
        [System.NonSerialized] private RoadMeshBuildMetrics _roadMeshBuildMetrics;

        private struct RoadMeshBuildMetrics
        {
            public int RoadCount;
            public float BuildComputeMs;
            public int TerrainSamples;
            public int TerrainFallbacks;
            public long TerrainSampleMs;
            public long AsphaltMs;
            public long SidewalkMs;
            public long FootpathMs;
            public long FinalizeMs;
            public int FinalVertexCount;
            public int CombinedObjectCount;
            public bool UsedAccumulator;
        }

        private void BuildRoadMeshes(
            CityRoadNetworkBuildContext buildContext,
            RoadNetworkSettings settings,
            float roadSurfaceLiftMeters,
            System.Diagnostics.Stopwatch phaseSw)
        {
            _roadMeshBuildMetrics = default;

            var roads = buildContext.Network?.Roads;
            if (settings == null)
            {
                Debug.LogError("[CityPrefabRoadNetworkBuilder] Mesh build skipped — RoadNetworkSettings is null.", this);
                return;
            }

            if (roads == null || roads.Count == 0)
            {
                Debug.LogError(
                    "[CityPrefabRoadNetworkBuilder] Mesh build skipped — layout has no road polylines.",
                    this);
                return;
            }

            if (!settings.spawnRoadMeshes)
            {
                Debug.LogWarning(
                    "[CityPrefabRoadNetworkBuilder] spawnRoadMeshes is disabled on RoadNetworkSettings; " +
                    "procedural city meshes will still be built.",
                    this);
            }

            var roadList = new List<RoadPolyline>(roads.Count);
            for (var i = 0; i < roads.Count; i++)
                roadList.Add(roads[i]);

            var useAccumulator = settings.combineProceduralMeshesPerLayer;
            var accumulator = useAccumulator ? new ProceduralLayerMeshAccumulator() : null;
            var terrainSampler = new RoadBuildTerrainSampler();
            var sampleHeight = (System.Func<Vector2, float>)(xz =>
                terrainSampler.Sample(xz, ResolveGroundHeightWithoutHeightmap) + roadSurfaceLiftMeters);
            // Raw ground with no lift: the ground clamp compares the built surface against the terrain itself, so
            // folding roadSurfaceLiftMeters in here would make every vertex read as already clear.
            var groundHeight = (System.Func<Vector2, float>)(xz =>
                terrainSampler.Sample(xz, ResolveGroundHeightWithoutHeightmap));

            var sliceSw = System.Diagnostics.Stopwatch.StartNew();

            // Junctions are solved BEFORE the sweep because the sweep is where the overlap is created:
            // each strip is emitted at ground + lift, so where two cross they land exactly coplanar.
            // Detecting them up front lets every arm be cut back to the junction polygon and the hole
            // filled, instead of laying a third surface over a fight that is still there.
            // Gated by settings: with the toggle off the plan stays null, which disables both the trim
            // and the fill and leaves the arms overlapping - the baseline for judging a junction change.
            var junctionPlan = settings.spawnJunctionFills ? RoadJunctionPlan.Build(roadList, settings) : null;

            var proc = ProceduralCityRoadBuilder.Build(
                transform,
                roadList,
                settings,
                sampleHeight,
                new ProceduralCityRoadBuildOptions
                {
                    PlaceAsphalt = true,
                    Accumulator = accumulator,
                    GroundHeight = groundHeight,
                    JunctionPlan = junctionPlan,
                    // Drives the PER-CORNER clamp: the centreline profile cannot see ground that rises under a
                    // corner, so the corner's own XZ has to be sampled at emit time.
                    GroundClearanceMeters = settings.roadGroundClearanceMeters
                });
            var asphaltMs = sliceSw.ElapsedMilliseconds;
            var stripCount = proc.StripCount;

            IReadOnlyList<CityNamedArea> blocks = null;
            if (settings.spawnProceduralSidewalkMeshes || settings.spawnFootpathMeshes)
            {
                blocks = RegionModeActive
                    ? BuildNamedAreasForAllSites()
                    : BuildNamedAreasForSingleCity();
            }

            long sidewalkMs = 0;
            if (settings.spawnProceduralSidewalkMeshes && blocks != null && blocks.Count > 0)
            {
                sliceSw.Restart();
                stripCount += ProceduralCityBlockSidewalkBuilder.Build(
                    proc.NetworkRoot,
                    blocks,
                    roadList,
                    settings,
                    sampleHeight,
                    accumulator);
                stripCount += CityPerimeterSidewalkBuilder.Build(
                    proc.NetworkRoot,
                    blocks,
                    roadList,
                    settings,
                    sampleHeight,
                    accumulator);
                sidewalkMs = sliceSw.ElapsedMilliseconds;
            }

            // Footpath meshes were removed from the pipeline entirely: sidewalks already occupy that
            // band, so the strips were redundant geometry. The corridor they used to sit in is still
            // reserved for lot bounds by CityMathBlockLayoutGenerator.ResolveFootpathCorridorInsetMeters,
            // which is deliberately independent of any mesh flag. This metric therefore stays 0.
            const long footpathMs = 0;

            sliceSw.Restart();
            var combinedCount = 0;
            if (useAccumulator)
                combinedCount = ProceduralCityRoadBuilder.FinalizeAccumulator(proc.NetworkRoot, settings, accumulator);
            else
                ProceduralCityRoadBuilder.CombineLayerMeshes(proc.NetworkRoot, settings);
            var finalizeMs = sliceSw.ElapsedMilliseconds;

            _roadMeshBuildMetrics = new RoadMeshBuildMetrics
            {
                RoadCount = stripCount,
                BuildComputeMs = phaseSw.ElapsedMilliseconds,
                TerrainSamples = terrainSampler.SampleCount,
                TerrainFallbacks = terrainSampler.FallbackCount,
                TerrainSampleMs = terrainSampler.SampleElapsedMs,
                AsphaltMs = asphaltMs,
                SidewalkMs = sidewalkMs,
                FootpathMs = footpathMs,
                FinalizeMs = finalizeMs,
                FinalVertexCount = accumulator != null ? accumulator.TotalVertexCount : 0,
                CombinedObjectCount = combinedCount,
                UsedAccumulator = useAccumulator
            };

            Debug.Log(
                "[CityPrefabRoadNetworkBuilder] Procedural mesh build: strips=" + stripCount +
                " polylines=" + roadList.Count +
                " asphaltMs=" + asphaltMs +
                " sidewalkMs=" + sidewalkMs +
                " footpathMs=" + footpathMs +
                " finalizeMs=" + finalizeMs +
                " terrainSampleMs=" + terrainSampler.SampleElapsedMs +
                " terrainSamples=" + terrainSampler.SampleCount +
                " terrainFallbacks=" + terrainSampler.FallbackCount +
                " verts=" + _roadMeshBuildMetrics.FinalVertexCount +
                " combined=" + combinedCount +
                " accumulator=" + useAccumulator + ".",
                this);
        }
    }
}
