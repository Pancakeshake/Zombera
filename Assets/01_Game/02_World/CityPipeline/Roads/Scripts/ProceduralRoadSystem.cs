using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Roads
{
    [AddComponentMenu("Zombera/World/Procedural Road System")]
    public sealed partial class ProceduralRoadSystem : MonoBehaviour
    {
        internal const string DedicatedCityRoadStackName = "CityRoadStack";

        public event Action<WorldTileInfo> RoadsApplied;

        internal static bool IsDedicatedCityRoadStackTransform(Transform transform)
        {
            var current = transform;
            while (current != null)
            {
                if (current.name == DedicatedCityRoadStackName)
                    return true;

                current = current.parent;
            }

            return false;
        }

        private bool IsDedicatedCityRoadStack() => IsDedicatedCityRoadStackTransform(transform);

        [Header("References")]
        [SerializeField] private WorldTileStreamSource tileStreamBridge;
        [SerializeField] private RoadNetworkSettings settings;
        [SerializeField] private RoadGameplayService roadGameplayService;

        [Header("Runtime Wiring")]
        [SerializeField] private bool autoResolveReferences = true;

        [Header("Debug")]
        [SerializeField]
        [Tooltip("When enabled, roads are generated as soon as each terrain tile is applied. Disable for staged generation.")]
        private bool autoGenerateOnTileApply = true;

        [Header("Procedural Tile Meshes")]
        [SerializeField]
        [Tooltip("When enabled, tile roads use procedural strip meshes.")]
        private bool useProceduralTileMeshes = true;

        [Header("Editor Pinned-Tile Authoring")]
        [SerializeField]
        [Tooltip("Set by MapMagic Pinned Tile Road Authoring during editor preview. Does not affect play-mode tile streaming.")]
        private bool enableEditorPinnedTileAuthoringMode;

        [SerializeField] private string lastAuthoringPinnedTileLabel = string.Empty;
        [SerializeField] private int lastAuthoringPreviewRoadCount;
        [SerializeField] private float lastAuthoringRegenDurationSeconds;

        private RoadNetworkRuntime _globalNetwork;
        private readonly Dictionary<(int x, int z), GameObject> _proceduralTileRoots = new();
        private WorldTileStreamSource _activeBridge;
        private IWorldTileGameplayEvents _activeBridgeEvents;

        /// <summary>Legacy EasyRoads sidewalk flag. Always false after the EasyRoads purge.</summary>
        internal static bool NativeSidewalksConfigured => false;

        private int _processedTileCount;
        private bool _savedAutoGenerateOnTileApply = true;

        /// <summary>Minimum seconds between scene-wide probes for already-baked road geometry.</summary>
        private const float BakedRoadProbeMinIntervalSeconds = 1f;

        private bool _hasBakedRoadGeometry;
        private float _nextBakedRoadProbeAt = -1000f;

        public const string AuthoringPreviewRootPrefix = "Authoring Preview";
        public const int CityPrefabMaxSplitSegmentsWithJunctions = 100;

        /// <summary>
        ///     Hard segment budget: builds exceeding this are blocked with an actionable error
        ///     instead of running for 5+ minutes. Set to 0 to disable the hard block.
        /// </summary>
        public const int CityPrefabMaxSplitSegmentsHardBlock = 5000;

        public RoadNetworkRuntime GlobalNetwork => _globalNetwork;
        public int ProcessedTileCount => _processedTileCount;
        public bool IsEditorPinnedTileAuthoringActive => enableEditorPinnedTileAuthoringMode;
        public string LastAuthoringPinnedTileLabel => lastAuthoringPinnedTileLabel;
        public int LastAuthoringPreviewRoadCount => lastAuthoringPreviewRoadCount;
        public float LastAuthoringRegenDurationSeconds => lastAuthoringRegenDurationSeconds;

        public void SetGlobalNetwork(RoadNetworkRuntime network)
        {
            _globalNetwork = network;
            _cachedGlobalNetworkSeed = network != null ? network.Seed : int.MinValue;
        }

        public void Configure(WorldTileStreamSource streamBridge, RoadGameplayService gameplayService = null)
        {
            if (streamBridge != null) tileStreamBridge = streamBridge;
            if (gameplayService != null) roadGameplayService = gameplayService;

            ResolveReferences();
            RefreshTileStreamSubscription(tileStreamBridge);
            TryGenerateRoadsForDeployedTilesIfNeeded();
        }

        private void TryGenerateRoadsForDeployedTilesIfNeeded()
        {
            if (IsDedicatedCityRoadStack()) return;
            if (!Application.isPlaying || !isActiveAndEnabled || !autoGenerateOnTileApply) return;
            if (!IsWorldSessionActiveForRoadGeneration()) return;

            // ALREADY-BUILT ROADS IN THE SCENE ARE NOT THIS SESSION'S WORK. _proceduralTileRoots is a plain
            // dictionary, so every domain reload - and every editor-opened scene - wipes it while the generated
            // road meshes SURVIVE as scene objects. The guard below then sees "no tiles tracked" and rebuilds
            // roads that are already standing, which on the shipped world means the editor-pipeline road network
            // is torn into and rebuilt at runtime: measured as `[ProceduralCityRoadBuilder] Built 0 strips from
            // 75 polylines` repeated once per deployed tile, ending in "World scene has no active Player unit"
            // and an aborted session.
            //
            // So the count of tracked roots is not evidence of absence. When the scene already carries generated
            // road geometry and this session has tracked none of it, the roads are BAKED - there is nothing to
            // build, and rebuilding can only damage them.
            if (_proceduralTileRoots.Count == 0 && HasBakedRoadGeometryInScene())
                return;

            if (_proceduralTileRoots.Count > 0) return;

            var bridge = tileStreamBridge != null ? tileStreamBridge : WorldTileStreamSourceUtility.FindBridge();
            if (bridge == null)
            {
                if (StreamedWorldMetrics.MapMagicTileAppliedEvents > 0)
                    GenerateRoadsForFinishedTerrainInternal();
                return;
            }

            var tiles = new List<WorldTileInfo>(8);
            bridge.CopyTilesAtOrAbove(WorldTileState.TerrainReady, tiles);
            if (tiles.Count == 0 && StreamedWorldMetrics.MapMagicTileAppliedEvents <= 0)
                return;

            GenerateRoadsForFinishedTerrainInternal();
        }

        /// <summary>
        ///     True when the open scenes already contain generated road geometry, cached for a short interval.
        /// </summary>
        /// <remarks>
        ///     The spawn-ordering gate asks this once per poll, and the underlying probe is a scene-wide search, so
        ///     the answer is cached for <see cref="BakedRoadProbeMinIntervalSeconds" />. The answer only changes when
        ///     roads are built or torn down, which is not a per-frame event, and the interval is short enough that a
        ///     real change is picked up inside one poll of the spawn gate.
        /// </remarks>
        public bool HasBakedRoadGeometryInSceneCached()
        {
            if (Time.unscaledTime < _nextBakedRoadProbeAt) return _hasBakedRoadGeometry;

            _nextBakedRoadProbeAt = Time.unscaledTime + BakedRoadProbeMinIntervalSeconds;
            _hasBakedRoadGeometry = HasBakedRoadGeometryInScene();
            return _hasBakedRoadGeometry;
        }

        /// <summary>
        ///     True when the open scenes already contain generated road geometry.
        /// </summary>
        /// <remarks>
        ///     Answers "were roads built by an earlier run or by the editor pipeline, rather than by this session?"
        ///     - the question <c>_proceduralTileRoots.Count</c> cannot answer, because that dictionary does not
        ///     survive a domain reload while the meshes it describes do. Read-only: it never creates the network
        ///     root it looks for.
        /// </remarks>
        private static bool HasBakedRoadGeometryInScene()
        {
            var builders = FindObjectsByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);

            for (var i = 0; i < builders.Length; i++)
            {
                var builder = builders[i];
                if (builder == null) continue;

                var networkRoot = ProceduralCityRoadBuilder.FindNetworkRoot(builder.transform);
                if (networkRoot != null && networkRoot.childCount > 0)
                    return true;
            }

            return false;
        }

        private void ResolveReferences()
        {
            if (!autoResolveReferences) return;

            if (tileStreamBridge == null)
                tileStreamBridge = WorldTileStreamSourceUtility.FindBridge();

            if (roadGameplayService == null)
                roadGameplayService = FindFirstObjectByType<RoadGameplayService>();
        }

        public void GenerateRoadsForFinishedTerrain()
        {
            GenerateRoadsForFinishedTerrainInternal();
        }
    }
}
