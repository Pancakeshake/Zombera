using System.Collections;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder.LiveEdit;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Runtime session bootstrap: initial play-area pipeline after catalog configure.
    /// </summary>
    public sealed partial class WorldBuilderService
    {
        [SerializeField]
        [Tooltip("When true, InitializeSession runs the WorldBuilder stage DAG through FinalizeTerrainTiles for the initial play scope.")]
        private bool _runInitialPlayAreaPipeline = true;

        [SerializeField]
        [Tooltip("Use faster landform/surface/road options for play-mode initial generation.")]
        private bool _fastInitialPlayAreaPipeline = true;

        public IEnumerator InitializeSession(WorldMapSession session, WorldBuildScope initialScope)
        {
            EnsureServices();
            EnsureBuildSession(session, _profile);
            Session = session;

            var loadedWorldState = ApplyQueuedLoadOrLegacyModeReturningLoaded(session);
            _isGenerating = true;
            _progress01 = 0f;

            // EnsureBuildSession already Configure()'s the catalog for this session.

            if (!loadedWorldState && _runInitialPlayAreaPipeline && _profile != null && _tileCatalog != null)
            {
                var generate = RunInitialPlayAreaPipeline(session, initialScope);
                while (generate.MoveNext())
                    yield return generate.Current;
            }
            else
            {
                _ = initialScope;

                // THE WORLD IS ALREADY BUILT - TELL THE CATALOG SO. Skipping the pipeline leaves every tile at
                // WorldTileState.None, because every writer of a tile transition is a pipeline stage. The scene's
                // terrains then exist while the catalog denies them, and that single disagreement is what the
                // world-session loading gates read: Terrain never reports ready, and the NavMesh service has no
                // tiles to enqueue, so no NavMesh is built at all and the stages burn their full timeouts.
                //
                // Adopting the standing terrains and marking them ContentReady states the truth - this content was
                // produced by the editor pipeline and is present - which lets the bake queue fill and the gates
                // resolve. It only registers what is already there; it never builds, moves or destroys anything.
                if (_tileCatalog != null)
                    AdoptStandingTerrains(session);

                if (loadedWorldState)
                {
                    var restore = RestoreRegionalLayout(session);
                    while (restore.MoveNext())
                        yield return restore.Current;
                }

                _progress01 = 1f;
            }

            if (_tileCatalog != null)
                _tileCatalog.RefreshTileMetrics();

            Zombera.World.StreamedWorldMetrics.RecordInitialPlayAreaComplete();
            _isGenerating = false;
            _progress01 = 1f;
        }

        /// <summary>
        ///     Registers the terrains already standing in the scene into the tile catalog and marks them
        ///     terrain-ready, for a world that is loaded rather than generated.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY TerrainReady AND NOT ContentReady. Advancing to ContentReady raises
        ///     <c>TileAppliedForGameplay</c>, which every tile-consuming runtime subscribes to - so adopting 144
        ///     tiles announced 144 content arrivals that never happened. The procedural road system took that as a
        ///     cue to build roads for each tile at runtime and failed on every one:
        ///     <c>[ProceduralCityRoadBuilder] Built 0 strips from 80 polylines</c> x144, which in turn aborted the
        ///     world session with "World scene has no active Player unit".
        ///     </para>
        ///     <para>
        ///     TerrainReady is also the truthful state. This content was produced by the EDITOR world-build
        ///     pipeline and merely loaded; nothing was applied in this session, which is exactly what
        ///     ContentReady claims. TerrainReady is the state the NavMesh bake queue needs
        ///     (<c>CopyTilesAtOrAbove(ContentReady)</c> falls back to TerrainReady), so the bake still happens
        ///     while roads and buildings are left alone as the already-baked artefacts they are.
        ///     </para>
        /// </remarks>
        private void AdoptStandingTerrains(WorldMapSession session)
        {
            var adopted = TerrainAdoption.Adopt(
                _tileCatalog,
                session,
                WorldTileState.TerrainReady,
                out var adoptionError);

            _tileCatalog.RefreshTileMetrics();

            // A world that is LOADED rather than generated still carries the generation-time district-lot fill quads
            // baked into its scene, which render as a cyan wash over the ground. Retire them here, where the session
            // first takes ownership of standing content, and only their renderer - their mesh is the lot's rectangle
            // record. See CityDistrictFillVisibility.
            if (hideBakedDistrictLotFills)
            {
                var hiddenFills = CityDistrictFillVisibility.HideBakedLotFillRenderers();
                if (hiddenFills > 0)
                {
                    Debug.Log("[WorldBuilderService] Hid " + hiddenFills +
                              " baked district-lot fill renderer(s); their meshes remain as the lot rectangle records.",
                        this);
                }
            }

            Debug.Log(
                "[WorldBuilderService] Runtime pipeline skipped (runInitialPlayAreaPipeline=false); adopted " +
                adopted + " standing terrain tile(s) from the scene as TerrainReady." +
                (string.IsNullOrWhiteSpace(adoptionError) ? string.Empty : " Note: " + adoptionError),
                this);
        }

        private bool ApplyQueuedLoadOrLegacyModeReturningLoaded(WorldMapSession session)
        {
            if (_queuedLoadPackage != null)
            {
                ApplyQueuedLoadPackage(session, _queuedLoadPackage);
                _queuedLoadPackage = null;
                return true;
            }

            if (!_queuedLegacyNoWorldState)
                return false;

            _stateManager?.MarkLegacyNoWorldState(_queuedLegacyNoWorldStateReason);
            _queuedLegacyNoWorldState = false;
            _queuedLegacyNoWorldStateReason = string.Empty;
            return false;
        }

        private IEnumerator RunInitialPlayAreaPipeline(WorldMapSession session, WorldBuildScope scope)
        {
            var cityBuilder = ResolveCityBuilder();
            WorldBuilderStackBootstrap.Ensure(this, cityBuilder, _profile);

            var options = new WorldBuildRunOptions
            {
                RoadBuildQuality = RoadBuildQualityMode.FullFidelity,
                FastRoads = _fastInitialPlayAreaPipeline,
                // Shipped play-area look matches Hub acceptance soft paint, not Fast block tiles.
                SurfacePaintQuality = _fastInitialPlayAreaPipeline
                    ? SurfacePaintQualityMode.Balanced
                    : SurfacePaintQualityMode.Quality,
                FastLandforms = _fastInitialPlayAreaPipeline,
                FastBiomeClassify = _fastInitialPlayAreaPipeline,
                ReuseCachedRoads = cityBuilder != null && cityBuilder.ReuseCachedRoadsOnSameSeed,
                ResetMode = WorldResetMode.TerrainAndContent
            };

            var progress = new SessionWorldBuildProgress(this);
            var context = new WorldBuildContext(
                session,
                scope,
                _profile,
                this,
                cityBuilder,
                Artifacts,
                _stateManager,
                StateRecorder,
                options,
                progress,
                new WorldBuildCancellation());

            var run = _runner.RunRange(
                context,
                WorldBuildStageId.ValidateWorldProfile,
                WorldBuildStageId.FinalizeTerrainTiles,
                includeMissingPrerequisites: true);

            while (run.MoveNext())
                yield return run.Current;
        }

        private CityPrefabRoadNetworkBuilder ResolveCityBuilder()
        {
            if (_sessionCityBuilder != null)
                return _sessionCityBuilder;

            return GetComponent<CityPrefabRoadNetworkBuilder>()
                   ?? GetComponentInChildren<CityPrefabRoadNetworkBuilder>(true)
                   ?? FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(FindObjectsInactive.Include);
        }

        private sealed class SessionWorldBuildProgress : IWorldBuildProgress
        {
            private readonly WorldBuilderService _owner;

            public SessionWorldBuildProgress(WorldBuilderService owner) => _owner = owner;

            public void Report(WorldBuildStageId stageId, float progress01, string message)
            {
                _owner._progress01 = Mathf.Clamp01(progress01);
            }

            public void ReportWarning(WorldBuildStageId stageId, string message)
            {
            }
        }
    }
}
