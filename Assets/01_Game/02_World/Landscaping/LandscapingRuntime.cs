// Scene host. Subscribes to the first-party world-tile events, caches a
// TerrainTileSurface per tile, gates every action on WorldSessionGate, and pumps
// the TerrainEditQueue once per Update. Idempotent; never added to a scene here.
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Zombera.Core;
using Zombera.Landscaping;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Landscaping
{
    [DisallowMultipleComponent]
    public sealed partial class LandscapingRuntime : MonoBehaviour
    {
        [SerializeField] private int worldSeed;
        [SerializeField] private WorldSurfacePalette surfacePalette;
        [SerializeField] private bool logSubscriptions = true;

        private TerrainSurfaceCache _surfaces;
        private TerrainEditQueue _queue;
        private LandscapeTileRegistry _registry;
        private LandscapeXpLedger _xpLedger;
        private LandscapeNavRegionPort _navPort;
        private LandscapeTileContentProvider _tileContentProvider;
        private StreamingNavMeshTileService _navService;
        private WorldTileStreamSource _stream;
        private readonly List<LandscapeJobState> _pendingJobs = new();
        private bool _subscribed;
        private bool _initialized;
        private bool _contentProviderRegistered;
        private static LandscapingRuntime _instance;
        private static bool _missingBridgeLogged;
        private static bool _contentProviderRegisteredLogged;

        /// <summary>
        ///     The one live runtime, set in Awake. The code bootstrap uses this to answer "does a host already
        ///     exist?" on a state transition without searching the scene.
        /// </summary>
        public static LandscapingRuntime Instance => _instance;

        public LandscapeTileRegistry Registry => _registry;

        public TerrainEditQueue Queue => _queue;

        public LandscapeXpLedger XpLedger => _xpLedger;

        /// <summary>
        ///     D6 read-only query: saved dig tiles kept in the save but not applied because the regenerated
        ///     terrain's fingerprint changed. The save UI reads LandscapeTerrainResetNotice.TileCount (Core).
        /// </summary>
        public int TerrainResetTileCount => _registry != null ? _registry.TerrainResetTileCount : 0;

        /// <summary>
        ///     Builds the handler context for a job board. The NavMesh port is owned here because this
        ///     component also owns the tile-content provider registration; the partner ports are
        ///     composed in LandscapingRuntime.Ports.cs, and every missing partner stays null.
        /// </summary>
        public LandscapeHandlerContext CreateHandlerContext()
        {
            EnsureInitialized();
            return ComposeHandlerContext();
        }

        public LandscapeWorkHandler ActiveJob { get; set; }

        public IReadOnlyList<LandscapeJobState> PendingJobs => _pendingJobs;

        private void Awake()
        {
            _instance = this;
            EnsureInitialized();
            PublishTerrainResetNotice();
            BindToWorldSession();
        }

        /// <summary>
        ///     Binds the host to the world scene's tile stream and NavMesh authority. Idempotent, and callable
        ///     after the world scene loads: the host is created from code when a session starts, which can be
        ///     one scene load before the stream exists. Never called per frame.
        /// </summary>
        public void BindToWorldSession()
        {
            EnsureInitialized();
            TrySubscribe();
            TryRegisterTileContentProvider();
            BindPorts();
        }

        /// <summary>
        ///     Editor/probe entry: performs exactly the initialization Awake/OnEnable perform (surfaces,
        ///     queue, registry, ports, stream lookup, NavMesh provider). Idempotent. Exists so a probe can
        ///     add this component to a throwaway, inactive-created GameObject and still go through the REAL
        ///     initialization instead of reaching into private state. The component is never added to a scene.
        /// </summary>
        public void InitializeForSessionProbe() => BindToWorldSession();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetInstanceForDomainReload() => _instance = null;

        private void OnEnable()
        {
            EnsureInitialized();
            TrySubscribe();
            TryRegisterTileContentProvider();
            BindPorts();
        }

        private void OnDisable()
        {
            Unsubscribe();
            UnregisterTileContentProvider();
            TeardownPorts();
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }

            Unsubscribe();
            UnregisterTileContentProvider();
            TeardownPorts();
        }

        private void Update()
        {
            EnsureInitialized();
            if (!WorldSessionGate.IsAllowed || !WritesAllowedForSession())
            {
                // Not pumping is what refuses every queued job commit for a non-zero-origin session.
                return;
            }

            _queue.Pump(Time.unscaledTime);

            // One pass, only when a signal asked for it (save restored, reset, or a tile adopted at
            // TerrainReady). Never a terrain scan per frame.
            if (_adoptedReapplyPending)
            {
                _adoptedReapplyPending = false;
                ReapplyAdoptedTiles();
            }
        }

        public void CaptureInto(LandscapeSaveData data)
        {
            if (data == null)
            {
                return;
            }

            EnsureInitialized();
            data.tiles.Clear();
            _registry.CopyRecords(data.tiles);
            data.jobs.Clear();
            if (ActiveJob != null)
            {
                data.jobs.Add(ActiveJob.Capture());
            }

            data.xpLedger = _xpLedger.Capture();
        }

        public void LoadFrom(LandscapeSaveData data)
        {
            if (data == null)
            {
                return;
            }

            EnsureInitialized();
            _adoptedPlan.ClearApplied();
            _xpLedger.Restore(data.xpLedger);
            _pendingJobs.Clear();
            RestoreTiles(data.tiles);

            if (data.jobs != null)
            {
                for (int i = 0; i < data.jobs.Count; i++)
                {
                    if (data.jobs[i] != null)
                    {
                        _pendingJobs.Add(data.jobs[i]);
                    }
                }
            }

            PublishTerrainResetNotice();

            if (ActiveJob != null && _pendingJobs.Count > 0)
            {
                ActiveJob.Restore(_pendingJobs[0]);
            }

            // The shipped session restores the save AFTER the world session's NavMesh preload, and adopted
            // tiles never raise TileAppliedForGameplay. This flag is the trigger that makes the records
            // arrive on the terrain at that point instead of waiting for an event that never fires.
            if (_registry.RecordCount > 0)
            {
                _adoptedReapplyPending = true;
            }
        }

        // A corrupt tile payload is skipped and logged once, so it cannot abort every later tile and pending job.
        private void RestoreTiles(List<LandscapeTileRecord> tiles)
        {
            if (tiles == null)
            {
                return;
            }

            int skipped = 0;
            string firstError = null;
            for (int i = 0; i < tiles.Count; i++)
            {
                LandscapeTileRecord record = tiles[i];
                if (record == null || _registry.TryLoadRecord(record, out string error))
                {
                    continue;
                }

                skipped++;
                firstError ??= $"tile ({record.tileX},{record.tileZ}): {error}";
            }

            if (skipped > 0)
            {
                Debug.LogWarning($"[LandscapingRuntime] Skipped {skipped} corrupt saved tile record(s); first was {firstError}", this);
            }
        }

        private void PublishTerrainResetNotice()
        {
            LandscapeTerrainResetNotice.Publish(TerrainResetTileCount);
        }

        private void EnsureInitialized()
        {
            if (_initialized)
            {
                return;
            }

            _surfaces = new TerrainSurfaceCache(surfacePalette);
            _queue = new TerrainEditQueue(_surfaces);
            _registry = new LandscapeTileRegistry(_surfaces, worldSeed);
            _xpLedger = new LandscapeXpLedger();
            _navPort = new LandscapeNavRegionPort();
            _tileContentProvider = new LandscapeTileContentProvider(_registry);
            _initialized = true;
        }

        private void TrySubscribe()
        {
            if (_subscribed)
            {
                return;
            }

            _stream = WorldTileStreamSourceUtility.FindBridge();
            if (_stream == null)
            {
                if (!_missingBridgeLogged)
                {
                    _missingBridgeLogged = true;
                    Debug.LogWarning("[LandscapingRuntime] No WorldTileStreamSource found; landscaping is idle.");
                }

                return;
            }

            WorldTileStreamSourceUtility.SubscribeTileApplied(_stream, HandleTileApplied);
            _stream.BeforeTileReset += HandleBeforeTileReset;
            _stream.TileStateChanged += HandleTileStateChanged;
            _subscribed = true;
            if (logSubscriptions)
            {
                Debug.Log("[LandscapingRuntime] Subscribed to world tile events.", this);
            }
        }

        private void Unsubscribe()
        {
            if (!_subscribed || _stream == null)
            {
                return;
            }

            WorldTileStreamSourceUtility.UnsubscribeTileApplied(_stream, HandleTileApplied);
            _stream.BeforeTileReset -= HandleBeforeTileReset;
            _stream.TileStateChanged -= HandleTileStateChanged;
            _subscribed = false;
        }

        /// <summary>
        ///     Registers the tile-content provider on the runtime NavMesh authority, once. Called from the
        ///     component lifecycle and retried from tile events because enable order decides whether the
        ///     service exists yet; there is no per-frame search.
        /// </summary>
        private void TryRegisterTileContentProvider()
        {
            EnsureInitialized();
            if (_contentProviderRegistered)
            {
                if (_navService != null && _navService.IsDrivingRuntimeNavMesh)
                {
                    return;
                }

                // The authority was disabled, destroyed or replaced: drop the stale registration
                // before claiming the new one.
                UnregisterTileContentProvider();
            }

            _navService = StreamingNavMeshTileService.ResolveRuntimeAuthority();
            if (_navService == null)
            {
                return;
            }

            _navService.RegisterTileContentProvider(_tileContentProvider);
            _contentProviderRegistered = true;
            if (!_contentProviderRegisteredLogged)
            {
                _contentProviderRegisteredLogged = true;
                Debug.Log("[LandscapingRuntime] Registered NavMesh tile content provider.", this);
            }
        }

        private void UnregisterTileContentProvider()
        {
            if (!_contentProviderRegistered)
            {
                return;
            }

            if (_navService != null)
            {
                _navService.UnregisterTileContentProvider(_tileContentProvider);
            }

            _navService = null;
            _contentProviderRegistered = false;
        }

        private void HandleTileApplied(WorldTileInfo info)
        {
            if (!WorldSessionGate.IsAllowed || !WritesAllowedForSession())
            {
                return;
            }

            if (!WorldTileInfoUtility.TryGetLiveTerrain(info, out Terrain terrain))
            {
                return;
            }

            EnsureInitialized();
            TryRegisterTileContentProvider();
            TerrainTileSurface surface = _surfaces.Register(info.Coord.X, info.Coord.Z, terrain);
            _registry.OnTileApplied(info.Coord.X, info.Coord.Z, BuildFingerprint(info, terrain), surface);
            PublishTerrainResetNotice();
            _adoptedPlan.MarkApplied(info.Coord.X, info.Coord.Z);
            _lastReapplyTrigger = "catalog";
            NotifyTileContentFinalIfReady(info);
            if (_pendingJobs.Count > 0 && ActiveJob != null)
            {
                ActiveJob.Restore(_pendingJobs[0]);
                _pendingJobs.RemoveAt(0);
            }
        }

        /// <summary>
        ///     Releases the service's per-tile deferral once the registry has reapplied the tile. A fingerprint
        ///     mismatch is released too: the registry keeps the record but writes nothing, so the NavMesh must
        ///     not wait on us for a tile we will never touch.
        /// </summary>
        private void NotifyTileContentFinalIfReady(WorldTileInfo info)
        {
            if (!_contentProviderRegistered || _navService == null)
            {
                return;
            }

            int tileX = info.Coord.X;
            int tileZ = info.Coord.Z;
            if (_registry.GetState(tileX, tileZ) != LandscapeTileContentState.Applied &&
                !_registry.IsFingerprintMismatch(tileX, tileZ))
            {
                return;
            }

            _navService.NotifyTileContentFinal(info.WorldRectXZ);
        }

        private void HandleBeforeTileReset(WorldTileInfo info)
        {
            EnsureInitialized();
            _registry.OnBeforeTileReset(info.Coord.X, info.Coord.Z);
            _adoptedPlan.Rearm(info.Coord.X, info.Coord.Z);
            _surfaces.Remove(info.Coord.X, info.Coord.Z);
            if (_registry.NeedsReapply(info.Coord.X, info.Coord.Z))
            {
                _adoptedReapplyPending = true;
            }
        }

        /// <summary>
        ///     Per-tile signal for an ADOPTED world: the catalog only ever crosses into TerrainReady, and
        ///     that is the moment the terrain exists again after a reset. It re-arms the one-shot pass; it
        ///     never writes by itself.
        /// </summary>
        private void HandleTileStateChanged(WorldTileTransition transition)
        {
            if (transition.Current < WorldTileState.TerrainReady)
            {
                return;
            }

            if (transition.Previous >= WorldTileState.TerrainReady)
            {
                return;
            }

            // Only a tile that actually still owes a write is worth a pass: this signal fires for every
            // streaming activation, and the pass scans the active terrains.
            if (!_registry.NeedsReapply(transition.Tile.Coord.X, transition.Tile.Coord.Z))
            {
                return;
            }

            _adoptedReapplyPending = true;
        }

        private string BuildFingerprint(WorldTileInfo info, Terrain terrain) =>
            BuildFingerprint(info.Coord.X, info.Coord.Z, terrain);

        private string BuildFingerprint(int tileX, int tileZ, Terrain terrain)
        {
            TerrainData data = terrain.terrainData;
            float vertical = data != null ? data.size.y : 0f;
            int resolution = data != null ? data.heightmapResolution : 0;
            return worldSeed.ToString(CultureInfo.InvariantCulture) + ":" +
                   tileX.ToString(CultureInfo.InvariantCulture) + ":" +
                   tileZ.ToString(CultureInfo.InvariantCulture) + ":" +
                   resolution.ToString(CultureInfo.InvariantCulture) + ":" +
                   vertical.ToString("F1", CultureInfo.InvariantCulture);
        }
    }
}
