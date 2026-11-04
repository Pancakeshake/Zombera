using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Scene component for the City Prefab Creation Hub: generates math-based city roads with EasyRoads connectors.
    /// </summary>
    [AddComponentMenu("Zombera/World/City Prefab Road Network Builder")]
    [DisallowMultipleComponent]
    public sealed partial class CityPrefabRoadNetworkBuilder : MonoBehaviour
    {
        [SerializeField, HideInInspector] private CityMathRoadLayoutAsset layoutAsset;
        [SerializeField, HideInInspector] private CityMathRoadLayout layout = new();

        [SerializeField, HideInInspector] private RoadNetworkSettings roadNetworkSettings;
        [SerializeField] private ProceduralRoadSystem proceduralRoadSystem;

        [Tooltip("When set, raycasts down to sample Y. Otherwise uses flatGroundHeight.")]
        [SerializeField] private Transform groundReference;

        [SerializeField, HideInInspector] private float flatGroundHeight;
        [SerializeField, HideInInspector] private float groundRaycastHeight = 500f;
        [SerializeField, HideInInspector] private LayerMask groundLayers = Physics.DefaultRaycastLayers;

        [SerializeField, HideInInspector] private CityBuildConfig buildConfig;
        [SerializeField] private DistrictLotTerrainConfig districtLotTerrainConfig;
        [SerializeField] private DistrictLotTerrainLayout districtLotTerrainLayout;

        private bool CreateJunctionConnectors =>
            roadNetworkSettings == null || roadNetworkSettings.createJunctionConnectors;
        private bool TIntersectionsOnly =>
            roadNetworkSettings != null && roadNetworkSettings.tIntersectionsOnly;
        private bool FlattenTerrainOnGenerate =>
            roadNetworkSettings == null || roadNetworkSettings.flattenTerrain;

        // Terrain flatten snapshots the ENTIRE TerrainData of every overlapping terrain
        // into the editor undo stack; merging those records during the pipeline step's
        // undo-group collapse takes seconds. The World Builder window turns this off for
        // pipeline runs (its Reset step owns terrain restoration). Inspector/context-menu
        // generation keeps recording undo.
        [SerializeField, HideInInspector] private bool _recordTerrainUndo = true;

        /// <summary>
        ///     When true, editor destroys skip <see cref="UnityEditor.Undo"/> registration.
        ///     Set around hub Reset / Clear All so thousands of lot/prop deletes stay fast.
        /// </summary>
        internal static bool SuppressEditorDestroyUndo { get; set; }

        /// <summary>
        ///     When false, placing city content registers no editor undo at all - neither the containers it
        ///     creates nor the objects it removes first. A pipeline run sets this false, because the run's
        ///     Reset stage owns restoring the world and 47 stages each collapse their own undo group, so a
        ///     single Ctrl+Z could never restore a coherent world anyway.
        /// </summary>
        /// <remarks>
        ///     Inspector / context-menu runs leave it true and keep full undo. See
        ///     <see cref="CityGeneratedUndo" /> for why recording generated content is what overflows the
        ///     undo stack: measured on a 4,497-building city, even one record per container (4,482
        ///     per-building records skipped) still crossed Unity's cap, because a container's record is
        ///     serialized together with the children it owns. The setter also drives
        ///     <see cref="CityGeneratedUndo.SuppressRecords" /> and <see cref="SuppressEditorDestroyUndo" />, so
        ///     every content stage honours this one run-level policy.
        /// </remarks>
        private bool _recordGeneratedContentUndo = true;

        public bool RecordGeneratedContentUndo
        {
            get => _recordGeneratedContentUndo;
            set
            {
                _recordGeneratedContentUndo = value;
                CityGeneratedUndo.SuppressRecords = !value;
                SuppressEditorDestroyUndo = !value;
            }
        }

        public bool RecordTerrainUndo
        {
            get => _recordTerrainUndo;
            set => _recordTerrainUndo = value;
        }

        /// <summary>
        ///     When false, pad/highway heightmap writes are skipped but highway profiles are still registered.
        ///     WorldBuilder hub sets this via run options; inspector/solo generate leaves it true.
        /// </summary>
        public bool WriteRoadTerrainHeightmaps { get; set; } = true;

        /// <summary>Uses the highway-specific A* resolution during hub iteration builds.</summary>
        public bool UseFastRoadBuildQuality { get; set; }

        public long LastRefineMs { get; private set; }
        public long LastPadFlattenMs { get; private set; }
        public long LastHighwayProfileMs { get; private set; }
        public long LastFastHighwayRoadBedMs { get; private set; }
        public long LastFastHighwayRoadBedReadMs { get; private set; }
        public long LastFastHighwayRoadBedApplyMs { get; private set; }
        public long LastFastHighwayRoadBedWriteMs { get; private set; }
        public int LastFastHighwayRoadBedCount { get; private set; }
        public int LastFastHighwayRoadBedTerrainCount { get; private set; }
        public int LastFastHighwayRoadBedSamplesChanged { get; private set; }
        public float LastFastHighwayRoadBedMaxDelta { get; private set; }
        public long LastTunnelPlaceMs { get; set; }
        public long LastBridgePlaceMs { get; set; }
        public bool LastSkippedRoadTerrainWrites { get; private set; }
        private float TerrainFlattenPaddingMeters =>
            roadNetworkSettings != null ? roadNetworkSettings.terrainPaddingMeters : 0.35f;
        private float TerrainFlattenBlendMeters =>
            roadNetworkSettings != null ? roadNetworkSettings.terrainBlendMeters : 32f;

        private float TerrainFlattenOuterMarginMeters
        {
            get
            {
                if (roadNetworkSettings == null)
                    return 48f;

                return Mathf.Max(
                    roadNetworkSettings.terrainFlattenOuterMarginMeters,
                    roadNetworkSettings.terrainBlendMeters);
            }
        }
        private float ResolvedFlatGroundHeight =>
            roadNetworkSettings != null ? roadNetworkSettings.flatGroundHeight : flatGroundHeight;
        private float ResolvedGroundRaycastHeight =>
            roadNetworkSettings != null ? roadNetworkSettings.groundRaycastHeight : groundRaycastHeight;
        private LayerMask ResolvedGroundLayers =>
            roadNetworkSettings != null ? roadNetworkSettings.groundLayers : groundLayers;

        private bool ResolvedUseTIntersectionTestLayout =>
            buildConfig?.useTIntersectionTestLayout ?? false;
        private float ResolvedTTestArmLengthMeters =>
            buildConfig?.tTestArmLengthMeters ?? 45f;
        private bool ResolvedAlignLayoutCenterToTransform =>
            buildConfig?.alignLayoutCenterToTransform ?? true;
        private bool ResolvedAutoEnsureMinimalRoadStack =>
            buildConfig?.autoEnsureMinimalRoadStack ?? true;
        private bool ResolvedAutoGenerateNamedAreas =>
            buildConfig?.autoGenerateNamedAreas ?? false;

        // Cache of the most recent road generation — consumed by downstream steps.
        // RoadNetworkRuntime isn't [Serializable], so we persist the RoadPolyline list.
        [System.NonSerialized] private RoadNetworkRuntime _lastGeneratedRoadNetwork;
        [SerializeField, HideInInspector] private List<RoadPolyline> _cachedRoadPolylines = new();
        [SerializeField, HideInInspector] private List<JunctionRecord> _lastJunctionRegistry = new();

        /// <summary>
        ///     The junction plan the roads step solved. The sidewalk rebuild re-uses it so the flat build
        ///     and the driveway-crossing build clip the same band vertices at the same join mouths; a
        ///     re-solve is equivalent but would be a second expensive pass over the same roads.
        /// </summary>
        [System.NonSerialized] private RoadJunctionPlan _lastJunctionPlan;

        /// <summary>
        ///     Lift applied to the sampled terrain height for the ROAD and SIDEWALK surfaces, so they sit
        ///     on the flattened ground instead of z-fighting with it.
        /// </summary>
        /// <remarks>
        ///     One owner on purpose. The sidewalk bands are built twice — flat in the roads step, then
        ///     again with driveway crossings once lots and buildings exist — and the two builds must
        ///     sample at exactly the same height or the rebuilt bands would sit a centimetre off the
        ///     ones they replace.
        /// </remarks>
        internal const float RoadSurfaceLiftMeters = 0.05f;

        /// <summary>
        ///     How far to drop the ENTIRE road stack below where it is authored: asphalt, junctions,
        ///     kerbs and sidewalk bands move together, so this slides the whole network up or down
        ///     without altering the kerb height or the slab profile by even a millimetre.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         −0.13 puts the carriageway exactly ON the terrain. Measured before the change: asphalt
        ///         0.130, sidewalk band base 0.010 and band top 0.250 over flat ground at 0.000 — so the
        ///         kerb was 0.120 and the carriageway stood 0.130 proud of the ground it sits on.
        ///         After: asphalt 0.000, band base −0.120, band top 0.120, kerb unchanged at 0.120.
        ///     </para>
        ///     <para>
        ///         WATCH THE COPLANAR CASE. At exactly 0.000 the asphalt lies in the same plane as the
        ///         flattened terrain beneath it, which is what <see cref="RoadSurfaceLiftMeters"/> exists
        ///         to prevent. If the carriageway z-fights, raise roadSurfaceLiftMeters on the settings
        ///         asset by a centimetre or two — that moves the asphalt alone and leaves the bands here.
        ///     </para>
        /// </remarks>
        internal const float RoadNetworkDropMeters = -0.13f;

        /// <summary>
        ///     The lift the height sampler is built with: what every road surface is measured from.
        ///     Also what lets a sidewalk band recover raw terrain from a sampled height, which is how a
        ///     cut end and a driveway dip taper to the terrain rather than to a height above it.
        /// </summary>
        internal const float RoadStackSampleLiftMeters = RoadSurfaceLiftMeters + RoadNetworkDropMeters;

        public IReadOnlyList<RoadPolyline> CachedPolylines => _cachedRoadPolylines;
        public IReadOnlyList<JunctionRecord> LastJunctionRegistry => _lastJunctionRegistry;
        [SerializeField, HideInInspector] private Rect _lastGeneratedBounds;

        // Vehicle crossings implied by the driveways the lot terrain step paints. The sidewalk band is
        // built long before this (step 1, so building placement can measure against it), so these are
        // collected here and consumed by GenerateSidewalkDrivewayCrossings, which rebuilds the bands.
        [System.NonSerialized] private List<SidewalkDrivewayCrossing> _drivewayCrossings = new();

        /// <summary>
        ///     Driveway crossings collected during <see cref="GenerateDistrictLotTerrain"/>. Empty until
        ///     that step has run, and cleared by it, so a second run cannot double up.
        /// </summary>
        public IReadOnlyList<SidewalkDrivewayCrossing> DrivewayCrossings => _drivewayCrossings;



        public CityMathRoadLayout Layout => layoutAsset?.Data ?? layout;
        public CityMathRoadLayoutAsset LayoutAsset
        {
            get => layoutAsset;
            set => layoutAsset = value;
        }
        public RoadNetworkSettings HubRoadNetworkSettings => roadNetworkSettings;
        public CityBuildConfig BuildConfig
        {
            get => buildConfig;
            set => buildConfig = value;
        }
        public DistrictLotTerrainConfig DistrictLotTerrainConfig
        {
            get => districtLotTerrainConfig;
            set => districtLotTerrainConfig = value;
        }
        public DistrictLotTerrainLayout DistrictLotTerrainLayout
        {
            get => districtLotTerrainLayout;
            set => districtLotTerrainLayout = value;
        }
        public bool AutoEnsureMinimalRoadStack => ResolvedAutoEnsureMinimalRoadStack;
        public bool TIntersectionsOnlyDebug => TIntersectionsOnly;

        /// <summary>
        ///     True when the last road generation completed and published its network.
        ///     Cleared by <see cref="ClearGeneratedRoads"/>; used by the pipeline window
        ///     to detect aborted generations so stale EasyRoads containers get purged.
        /// </summary>
        public bool HasGeneratedRoadNetwork => _lastGeneratedRoadNetwork != null;

        private void Reset()
        {
            layout ??= new CityMathRoadLayout();
            CityAreaRuntimeConfig.ApplyAuthoringLayoutDefaults(layout);
            // Junction connector defaults are now in RoadNetworkSettings SO
            transform.position = new Vector3(CityAreaRuntimeConfig.AuthoringCenterX, transform.position.y, CityAreaRuntimeConfig.AuthoringCenterZ);
            groundReference = transform;
        }

        private void OnValidate()
        {
            layout ??= new CityMathRoadLayout();
            layout.Normalize();
            if (ResolvedAlignLayoutCenterToTransform)
                layout.centerXZ = new Vector2(transform.position.x, transform.position.z);
        }



        [ContextMenu("Generate T Intersection Test")]
        public void GenerateTIntersectionTest()
        {
            // T test forces junction connectors — handled by RoadNetworkSettings
            GenerateCityRoadNetwork(useTestLayout: true);
        }

        [ContextMenu("Generate City Road Network")]
        public void GenerateCityRoadNetwork()
        {
            GenerateCityRoadNetwork(useTestLayout: false);
        }

        public void GenerateCityRoadNetwork(bool useTestLayout)
        {
            // Drive the resumable build to completion — same work as the pipeline
            // runner's '1. Roads' step, but without per-frame editor repaints.
            var routine = GenerateCityRoadNetworkRoutine(useTestLayout);
            while (routine.MoveNext())
            {
                // Pump to completion — no editor repaint pacing needed for the
                // context-menu entry point.
            }
        }

        /// <summary>
        ///     Resumable road build — yields between phases and while road pieces /
        ///     junction cells are being created, so the Scene view repaints live.
        ///     Also drives <see cref="GenerateCityRoadNetwork(bool)"/>.
        /// </summary>
        public System.Collections.IEnumerator GenerateCityRoadNetworkRoutine(bool useTestLayout = false)
        {
            // The layout seed is pinned for the WHOLE routine here, not inside one branch of it.
            // Consuming the flag inside TryBuildFullCityNetworkContext made it a one-shot: the first
            // build took the pin and every later build rolled a fresh clock seed again, so consecutive
            // bench builds still produced different cities (measured: 23 then 22 polylines, 3166 then
            // 3484 asphalt vertices). It also leaked - QueueTIntersection and the cache-reuse
            // short-circuit return before that method, leaving the flag set for the NEXT unrelated build.
            var pinnedSeed = PinnedLayoutSeed;
            PinnedLayoutSeed = 0;

            if (pinnedSeed != 0)
            {
                Layout.layoutSeed = pinnedSeed;
                Debug.Log("[CityPrefabRoadNetworkBuilder] Layout seed pinned to " + pinnedSeed +
                          " for this build.", this);
            }

            try
            {
                // Reuse the roads already in the scene when the build settings are
                // unchanged (region seed matches the previous build). Full rebuild when
                // the seed changed or reuse is disabled. Single-city keeps the legacy
                // "roads already generated" behavior.
                if (CanReuseCachedRoadsForCurrentBuild() &&
                    _cachedRoadPolylines.Count > 0 &&
                    HasReusableRoadMeshes())
                {
                    EnsureRoadCache();
                    EnsureHighwayHeightProfilesForCachedRoads();
                    Debug.Log(
                        "[CityPrefabRoadNetworkBuilder] Roads reused from cache (" +
                        (RegionModeActive ? "region seed " + lastBuiltRegionSeed + " unchanged" : "single city") + ").",
                        this);
                    yield break;
                }

                // Nested routine pumped manually: foreach cannot iterate IEnumerator, and this keeps the
                // pin's try/finally around the whole build.
                var inner = RunCityRoadNetworkBuild(useTestLayout);
                while (inner.MoveNext())
                    yield return inner.Current;
            }
            finally
            {
                // Never leave the pin armed for a build that did not ask for it.
                PinnedLayoutSeed = 0;
            }
        }

        private System.Collections.IEnumerator RunCityRoadNetworkBuild(bool useTestLayout)
        {
            ClearGeneratedRoads();

            // A build that reaches here is not reusing cached roads, so roll the region
            // seed once now. ResolveRegionSeed() pins it for the whole build, keeping the
            // region layout, pad flattening and terrain gizmos on the same seed.
            RollRegionSeedForNewBuild();

            LastTunnelPlaceMs = 0;
            LastBridgePlaceMs = 0;
            var totalSw = System.Diagnostics.Stopwatch.StartNew();
            var phaseSw = System.Diagnostics.Stopwatch.StartNew();
            var clearMs = phaseSw.ElapsedMilliseconds;
            yield return null;

            if (!TryPrepareRoadGeneration(out var settings))
            {
                ProceduralCityRoadBuilder.DestroyEmptyNetworkRoot(transform);
                yield break;
            }

            phaseSw.Restart();
            var workingLayout = PrepareWorkingLayout(!useTestLayout);
            if (!TryBuildRoadNetworkContext(workingLayout, settings, useTestLayout, out var buildContext))
            {
                ProceduralCityRoadBuilder.DestroyEmptyNetworkRoot(transform);
                yield break;
            }
            var contextMs = phaseSw.ElapsedMilliseconds;
            CityBuildUndoChunker.CollapseAfter("build context");
            yield return null;

            phaseSw.Restart();
            RefineHighwaysAgainstTerrain(buildContext.Network, settings);
            LastRefineMs = phaseSw.ElapsedMilliseconds;
            yield return null;

            phaseSw.Restart();
            var terrainFlattenSummary = TryFlattenHubTerrain(buildContext);
            var flattenWindowMs = phaseSw.ElapsedMilliseconds;
            CityBuildUndoChunker.CollapseAfter("terrain flatten");
            yield return null;

            // Lift road meshes slightly above flattened terrain so they sit on top
            // instead of z-fighting at the exact same Y.
            phaseSw.Restart();
            BuildRoadMeshes(buildContext, settings, RoadStackSampleLiftMeters, phaseSw);
            yield return null;
            var roadCount = _roadMeshBuildMetrics.RoadCount;
            var buildComputeMs = _roadMeshBuildMetrics.BuildComputeMs;
            var terrainSamples = _roadMeshBuildMetrics.TerrainSamples;
            var terrainFallbacks = _roadMeshBuildMetrics.TerrainFallbacks;

            var buildWallMs = phaseSw.ElapsedMilliseconds;

            phaseSw.Restart();
            PublishGeneratedRoadNetwork(buildContext, terrainFlattenSummary, roadCount);
            var publishMs = phaseSw.ElapsedMilliseconds;

            Debug.Log(
                "[CityPrefabRoadNetworkBuilder] Roads step phases: clear=" + clearMs +
                "ms context=" + contextMs +
                "ms refine=" + LastRefineMs +
                "ms padFlatten=" + LastPadFlattenMs +
                "ms highwayProfile=" + LastHighwayProfileMs +
                "ms fastHighwayBed=" + LastFastHighwayRoadBedMs +
                "ms (highways=" + LastFastHighwayRoadBedCount +
                ", terrains=" + LastFastHighwayRoadBedTerrainCount +
                ", samples=" + LastFastHighwayRoadBedSamplesChanged +
                ", maxDelta=" + LastFastHighwayRoadBedMaxDelta.ToString("F3") + "m" +
                ", read=" + LastFastHighwayRoadBedReadMs +
                "ms apply=" + LastFastHighwayRoadBedApplyMs +
                "ms write=" + LastFastHighwayRoadBedWriteMs + "ms)" +
                " flattenWindow=" + flattenWindowMs +
                " writeHeights=" + WriteRoadTerrainHeightmaps +
                " skippedWrites=" + LastSkippedRoadTerrainWrites +
                " buildWall=" + buildWallMs + "ms (compute=" + buildComputeMs +
                "ms asphalt=" + _roadMeshBuildMetrics.AsphaltMs +
                " sidewalk=" + _roadMeshBuildMetrics.SidewalkMs +
                " footpath=" + _roadMeshBuildMetrics.FootpathMs +
                " finalize=" + _roadMeshBuildMetrics.FinalizeMs +
                " sampleMs=" + _roadMeshBuildMetrics.TerrainSampleMs +
                " verts=" + _roadMeshBuildMetrics.FinalVertexCount +
                " yieldGaps=" + (buildWallMs - buildComputeMs) + "ms)" +
                " terrainSamples=" + terrainSamples +
                " terrainFallbacks=" + terrainFallbacks +
                " tunnelPlace=" + LastTunnelPlaceMs +
                "ms bridgePlace=" + LastBridgePlaceMs +
                "ms publish=" + publishMs + "ms, wall=" + totalSw.ElapsedMilliseconds + "ms",
                this);
        }

        internal Transform ResolveRoadContentRoot() =>
            ProceduralCityRoadBuilder.FindNetworkRoot(transform)
            ?? ProceduralCityRoadBuilder.EnsureNetworkRoot(transform);

        private bool HasReusableRoadMeshes()
        {
            var root = ProceduralCityRoadBuilder.FindNetworkRoot(transform);
            if (root == null)
                return false;

            var meshFilters = root.GetComponentsInChildren<MeshFilter>(true);
            for (var i = 0; i < meshFilters.Length; i++)
            {
                var meshFilter = meshFilters[i];
                if (meshFilter != null && meshFilter.sharedMesh != null)
                    return true;
            }

            return false;
        }

        private struct CityRoadNetworkBuildContext
        {
            public RoadNetworkRuntime Network;
            public Rect Bounds;
            public Rect InnerFlattenRect;
            public Rect OuterFlattenRect;
            public bool HasInnerFlattenRect;
        }
    }
}
