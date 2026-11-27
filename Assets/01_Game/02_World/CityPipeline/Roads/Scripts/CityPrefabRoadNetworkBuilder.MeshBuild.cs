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

            var profiles = GradePartialCityRoads(roadList, settings);
            PartialRoadHeightProfiles = profiles;
            var asphaltLift = Mathf.Max(0f, settings.roadSurfaceLiftMeters);
            var useAccumulator = settings.combineProceduralMeshesPerLayer;
            var accumulator = useAccumulator ? new ProceduralLayerMeshAccumulator() : null;
            var terrainSampler = new RoadBuildTerrainSampler();
            var terrainHeight = (System.Func<Vector2, float>)(xz =>
                terrainSampler.Sample(xz, ResolveGroundHeightWithoutHeightmap) + roadSurfaceLiftMeters);
            System.Func<Vector2, float> sampleHeight = profiles == null ? terrainHeight :
                xz => SamplePartialRoadHeight(xz, terrainHeight(xz), asphaltLift);
            // The ground clamp's reference, kept in step with the road stack.
            //
            // It is NOT raw terrain, and that is the whole point. roadGroundClearanceMeters is an ABSOLUTE
            // floor measured from this sampler, so with the stack dropped and this left at raw terrain the
            // floor simply cancelled the drop: measured, the carriageway stopped at 0.050 instead of 0.000
            // while the junctions - which have no floor - went all the way to 0.000, a 5 cm step at every
            // junction rim. Dropping this with the stack keeps the floor a clearance from the road's own
            // plane, so the two surfaces land together and the clearance still bites on ground that rises.
            var groundHeight = (System.Func<Vector2, float>)(xz =>
                terrainSampler.Sample(xz, ResolveGroundHeightWithoutHeightmap) + RoadNetworkDropMeters);

            var sliceSw = System.Diagnostics.Stopwatch.StartNew();

            // Junctions are solved BEFORE the sweep because the sweep is where the overlap is created:
            // each strip is emitted at ground + lift, so where two cross they land exactly coplanar.
            // Detecting them up front lets every arm be cut back to the junction polygon and the hole
            // filled, instead of laying a third surface over a fight that is still there.
            // Gated by settings: with the toggle off the plan stays null, which disables both the trim
            // and the fill and leaves the arms overlapping - the baseline for judging a junction change.
            var junctionPlan = settings.spawnJunctionFills ? RoadJunctionPlan.Build(roadList, settings) : null;
            _lastJunctionPlan = junctionPlan;

            var proc = ProceduralCityRoadBuilder.Build(
                transform,
                roadList,
                settings,
                    terrainHeight,
                new ProceduralCityRoadBuildOptions
                {
                    PlaceAsphalt = true,
                    Accumulator = accumulator,
                    GroundHeight = groundHeight,
                    JunctionPlan = junctionPlan,
                    CityHeightProfiles = profiles,
                    JunctionHeight = sampleHeight,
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
                    ? BuildNamedAreasForAllSites(InlandWaterFootprintPlan)
                    : BuildNamedAreasForSingleCity(InlandWaterFootprintPlan);
            }

            long sidewalkMs = 0;
            if (settings.spawnProceduralSidewalkMeshes && blocks != null && blocks.Count > 0)
            {
                sliceSw.Restart();
                stripCount += BuildSidewalkBands(
                    proc.NetworkRoot, blocks, settings, roadList, sampleHeight, accumulator, null,
                    junctionPlan);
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

        /// <summary>
        ///     The sidewalk bands: block rings plus the city perimeter, for one set of inputs.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         EXTRACTED SO IT CAN BE RUN TWICE, which is the whole shape of the driveway-crossing
        ///         feature. The bands are built here, in the roads step, because building placement
        ///         resolves which way a building faces by measuring its distance to the road meshes -
        ///         <c>CityRoadMeshQuery.CollectRoadMeshes</c> descends into the Sidewalks folder - so
        ///         moving this later would move every building. But a driveway's position is only known
        ///         after lots and buildings exist, so the crossings cannot be known here either.
        ///     </para>
        ///     <para>
        ///         The resolution is to build flat here, and REBUILD with the crossings later
        ///         (<see cref="GenerateSidewalkDrivewayCrossings"/>). That is safe because the crossing
        ///         dip only ever rewrites Y: the vertex count and every XZ coordinate come out identical,
        ///         so any road-mesh query made against the first build returns the same answer against the
        ///         second. <c>crossings</c> being null keeps the first build byte-for-byte what it was.
        ///     </para>
        ///     <para>
        ///         THE PARTITION IS INSIDE <see cref="CitySidewalkSitePartitioner"/>, not here, and that is
        ///         deliberate: this method is the ONLY place the bands are laid, so routing both the flat
        ///         build and the crossings rebuild through it is what keeps the two passes partitioned
        ///         identically. Combining the meshes here instead would re-merge what this method split.
        ///     </para>
        /// </remarks>
        private int BuildSidewalkBands(
            Transform networkRoot,
            IReadOnlyList<CityNamedArea> blocks,
            RoadNetworkSettings settings,
            IReadOnlyList<RoadPolyline> roadList,
            System.Func<Vector2, float> sampleHeight,
            ProceduralLayerMeshAccumulator accumulator,
            IReadOnlyList<SidewalkDrivewayCrossing> crossings,
            RoadJunctionPlan junctionPlan)
        {
            return CitySidewalkSitePartitioner.Build(
                networkRoot, blocks, roadList, settings, sampleHeight, accumulator, crossings,
                RoadStackSampleLiftMeters, junctionPlan);
        }
    }
}
