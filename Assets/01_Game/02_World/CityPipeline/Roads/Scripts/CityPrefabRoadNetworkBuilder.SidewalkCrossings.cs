using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Rebuilds the sidewalk bands so the pavement ramps down across every driveway — the dropped
    ///     kerb a vehicle needs to get from the carriageway to the lot without climbing a step.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS IS A SECOND PASS RATHER THAN PART OF THE ROADS STEP. The bands are built in the
    ///         roads step because building placement resolves which way a building faces by measuring its
    ///         distance to the road meshes, and <c>CityRoadMeshQuery.CollectRoadMeshes</c> counts the
    ///         Sidewalks folder among them. A driveway's position, though, is only known once lots and
    ///         buildings exist. So the bands are built flat first, exactly as before, and rebuilt here.
    ///     </para>
    ///     <para>
    ///         THAT REBUILD IS SAFE BECAUSE IT ONLY REWRITES Y. Same inputs, same vertex count, same XZ
    ///         for every vertex — a crossing scales the profile's height about its buried base and never
    ///         moves a point sideways or adds one. So any road-mesh distance query made against the first
    ///         build returns the same answer against the second, and nothing downstream shifts.
    ///     </para>
    /// </remarks>
    public sealed partial class CityPrefabRoadNetworkBuilder
    {
        /// <summary>
        ///     Step 5b: re-lay the sidewalk bands with a ramped crossing at each driveway. Requires the
        ///     lot terrain step (which paints the driveways and records the crossings) and the roads step
        ///     (whose network is rebuilt from).
        /// </summary>
        [ContextMenu("Generate Sidewalk Driveway Crossings")]
        public void GenerateSidewalkDrivewayCrossings()
        {
            var settings = ResolveDistrictRoadNetworkSettings();
            if (settings == null)
            {
                Debug.LogWarning("[SidewalkCrossings] No RoadNetworkSettings — skipped.", this);
                return;
            }

            if (!settings.spawnProceduralSidewalkMeshes || !settings.proceduralSidewalkDrivewayCrossingsEnabled)
            {
                Debug.Log("[SidewalkCrossings] Sidewalk meshes or driveway crossings disabled — skipped.", this);
                return;
            }

            // Named loudly: 0 here means the lot terrain step painted no driveways, which renders
            // identically to "the ramp was built and is too shallow to see".
            if (_drivewayCrossings.Count == 0)
            {
                Debug.LogWarning(
                    "[SidewalkCrossings] No driveway crossings captured by lot terrain — " +
                    "the bands are left flat. Run Generate District Lot Terrain first.", this);
                return;
            }

            var network = _lastGeneratedRoadNetwork;
            var networkRoot = ResolveRoadContentRoot();
            if (networkRoot == null || network?.Roads == null || network.Roads.Count == 0)
            {
                Debug.LogWarning("[SidewalkCrossings] No generated road network — skipped.", this);
                return;
            }

            var blocks = RegionModeActive
                ? BuildNamedAreasForAllSites(InlandWaterFootprintPlan)
                : BuildNamedAreasForSingleCity(InlandWaterFootprintPlan);
            if (blocks == null || blocks.Count == 0)
            {
                Debug.LogWarning("[SidewalkCrossings] No city blocks — skipped.", this);
                return;
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var removed = ClearSidewalkBands(networkRoot);

            var useAccumulator = settings.combineProceduralMeshesPerLayer;
            var accumulator = useAccumulator ? new ProceduralLayerMeshAccumulator() : null;
            var roadList = new List<RoadPolyline>(network.Roads);

            // The SAME expression the roads step used. A different delegate would shift every band
            // vertically against the mesh it is replacing, and the seam would read as a texture fault.
            var terrainSampler = new RoadBuildTerrainSampler();
            var sampleHeight = (System.Func<Vector2, float>)(xz =>
                terrainSampler.Sample(xz, ResolveGroundHeightWithoutHeightmap) + RoadStackSampleLiftMeters);

            var junctionPlan = _lastJunctionPlan;
            if (junctionPlan == null && settings.spawnJunctionFills)
                junctionPlan = RoadJunctionPlan.Build(roadList, settings);

            var strips = BuildSidewalkBands(
                networkRoot, blocks, settings, roadList, sampleHeight, accumulator, _drivewayCrossings,
                junctionPlan);

            if (useAccumulator)
                ProceduralCityRoadBuilder.FinalizeAccumulator(networkRoot, settings, accumulator);
            else
                ProceduralCityRoadBuilder.CombineLayerMeshes(networkRoot, settings);

            Debug.Log(
                "[SidewalkCrossings] crossings=" + _drivewayCrossings.Count +
                " inRange=" + ProceduralCityBlockSidewalkBuilder.LastCrossingsInRange +
                " dippedStations=" + RoadMeshBuilder.LastCrossingStationsDipped +
                " strips=" + strips +
                " replaced=" + removed +
                " verts=" + (accumulator != null ? accumulator.TotalVertexCount : 0) +
                " terrainSamples=" + terrainSampler.SampleCount +
                " ms=" + watch.ElapsedMilliseconds,
                this);
        }

        /// <summary>
        ///     Empties the Sidewalks folder before the bands are re-laid, so the rebuild REPLACES the flat
        ///     pavement rather than stacking a second copy on top of it.
        /// </summary>
        /// <remarks>
        ///     The sweep is over DIRECT CHILDREN and that already covers both layouts. In combine mode the
        ///     children are the per-city folders (<c>Sidewalks/&lt;city&gt;/Combined_&lt;mat&gt;</c>), and
        ///     destroying a city folder takes its mesh with it; in per-strip mode the children are the
        ///     strips themselves. Either way the folder comes back empty, which is the contract this method
        ///     owes its caller.
        /// </remarks>
        private static int ClearSidewalkBands(Transform networkRoot)
        {
            var folder = networkRoot != null ? networkRoot.Find(ProceduralRoadNetworkNames.Sidewalks) : null;
            if (folder == null)
                return 0;

            var removed = 0;
            for (var i = folder.childCount - 1; i >= 0; i--)
            {
                DestroyBandObject(folder.GetChild(i).gameObject);
                removed++;
            }

            return removed;
        }

        private static void DestroyBandObject(GameObject target)
        {
            if (target == null)
                return;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                DestroyImmediate(target);
                return;
            }
#endif
            Destroy(target);
        }
    }
}
