// StructureTileStreamHost.cs
// Scope: player-built structures follow their world tile (PLAN 8.5/8.6). On TileAppliedForGameplay the tile's
// saved records are spawned from PlayerStructureSaveCache; on BeforeTileReset they are written back and
// despawned. The host is also the INavMeshTileContentProvider for socketed pieces, so the streaming NavMesh
// waits for a tile's saved pieces before it bakes and rebakes their footprints once it registers.
//
// WHY SPAWNING LIVES HERE AND NOT IN THE SAVE PROVIDER. The provider parses a save before any tile is live;
// instantiation is decided by streaming (PLAN 8.5). A record can therefore sit in the cache for minutes and
// must be safe to read twice: TryGetRecords is a read, and a re-streamed tile re-spawns from it.
//
// NO .meta FILES, NO PREFAB WIRING FOR B2: the resolver port is empty until B3 supplies prefabs, and a
// missing prefab is logged once and then treated as final so it cannot stall the tile's NavMesh.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.NavMeshRegions;
using Zombera.Systems;
using Zombera.World.Building.Navigation;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Building.Streaming
{
    [AddComponentMenu("Zombera/World/Building/Structure Tile Stream Host")]
    [DisallowMultipleComponent]
    public sealed partial class StructureTileStreamHost : MonoBehaviour, INavMeshTileContentProvider
    {
        [Header("Stream")]
        [Tooltip("The tile stream whose gameplay events drive spawning. Resolved from the scene when empty.")]
        [SerializeField]
        private WorldTileStreamSource _tileStream;

        [Tooltip("Optional parent for the per-tile structure roots. Defaults to this transform.")]
        [SerializeField]
        private Transform _spawnRoot;

        [Header("Prefabs")]
        [Tooltip("defId + tier -> prefab. B3 fills this; a missing prefab is logged once per defId.")]
        [SerializeField]
        private PlayerStructurePrefabListResolver _prefabResolver = new();

        [Header("NavMesh content provider")]
        [Tooltip("Defer a tile's NavMesh bake until its saved player structures are spawned.")]
        [SerializeField]
        private bool _registerAsNavMeshContentProvider = true;

        [Tooltip("Seconds between attempts to find the runtime StreamingNavMeshTileService.")]
        [SerializeField]
        [Min(0.25f)]
        private float _providerRegisterRetrySeconds = 1f;

        [Header("Diagnostics")]
        [SerializeField] private bool _logSpawns;
        [SerializeField] private bool _logMissingPrefabs = true;

        private sealed class SpawnedPiece
        {
            public long StructureId;
            public StructureRecord Record;
            public GameObject Root;
            public PlayerStructure Marker;
            public IStructureGateState Gate;
            public bool HpRestored;
            public StructureFootprint Footprint;
            public bool HasFootprint;
            public bool Killed;
            public StructureHealth Health;
            public Action DestroyedHandler;
        }

        private sealed class TileContent
        {
            public WorldTileCoord Coord;
            public Rect Rect;
            public Transform Root;
            public readonly List<SpawnedPiece> Pieces = new(4);
        }

        private readonly Dictionary<WorldTileCoord, TileContent> _tiles = new();
        private readonly Dictionary<long, SpawnedPiece> _piecesById = new();
        private readonly HashSet<WorldTileCoord> _contentFinalTiles = new();
        private readonly HashSet<string> _missingPrefabDefIds = new(StringComparer.Ordinal);
        private readonly List<StructureRecord> _recordBuffer = new(16);
        private readonly List<StructureRecord> _providerRecordBuffer = new(16);
        private readonly List<StructureTileRecord> _cacheTileBuffer = new(8);
        private readonly List<WorldTileCoord> _tileBuffer = new(8);
        private readonly List<WorldTileInfo> _tileInfoBuffer = new(16);

        private const float CacheRetryWindowSeconds = 120f;

        private static StructureTileStreamHost _instance;

        private IPlayerStructurePrefabResolver _prefabResolverOverride;
        private StreamingNavMeshTileService _registeredService;
        private bool _providerRegistered;
        private bool _subscribedToGameplayEvents;
        private bool _subscribedToStateChanges;
        private float _nextProviderAttemptAt;
        private float _nextStreamResolveAt;
        private float _nextCacheSpawnAt;
        private float _cacheRetryUntil;

        /// <summary>The session's live host; null when no stream host exists (the placement commit then skips adoption).</summary>
        public static StructureTileStreamHost Instance => _instance;

        /// <summary>Pieces currently spawned (diagnostics).</summary>
        public int SpawnedPieceCount => _piecesById.Count;

        /// <summary>Tiles whose saved content has been spawned and reported final (diagnostics).</summary>
        public int SpawnedTileCount => _tiles.Count;

        private void OnEnable()
        {
            _instance = this;
            ResolveStream();
            if (_tileStream == null)
            {
                Debug.LogWarning(
                    "[StructureStream] no WorldTileStreamSource found; saved player structures are not spawned.",
                    this);
                return;
            }

            SubscribeTileStream();
            TryRegisterContentProvider();

            // The save cache is filled by the save system AFTER the tiles announce TerrainReady, so the
            // catch-up below is retried for a bounded window rather than read once. Without this, a loaded
            // save's pieces would wait for the next tile unload to appear.
            _cacheRetryUntil = Time.unscaledTime + CacheRetryWindowSeconds;
            _nextCacheSpawnAt = 0f;

            // A host enabled after the stream already applied tiles would otherwise wait for the next
            // ContentReady transition, which may never come for a tile that is already live.
            SpawnAlreadyAppliedTiles();
        }

        private void OnDisable()
        {
            if (_instance == this) _instance = null;
            UnsubscribeTileStream();
            UnregisterContentProvider();
            DespawnAllTiles();
        }

        private void Update()
        {
            ResolveStreamWhenConfigured();
            RetryCachedTiles();

            if (!_registerAsNavMeshContentProvider) return;
            if (_providerRegistered && _registeredService != null) return;
            if (_tileStream == null) return;

            // Never search for the service in the menu: the search is a scene query and MainMenu must stay
            // free of world work (AGENTS.md §3).
            if (!StructureWorldGate.IsAllowed) return;
            if (Time.unscaledTime < _nextProviderAttemptAt) return;

            _nextProviderAttemptAt = Time.unscaledTime + Mathf.Max(0.25f, _providerRegisterRetrySeconds);
            TryRegisterContentProvider();
        }

        /// <summary>B3 seam: replace the serialized-list resolver with a catalogue/addressables one.</summary>
        public void SetPrefabResolver(IPlayerStructurePrefabResolver resolver)
        {
            _prefabResolverOverride = resolver;
        }

        // ------------------------------------------------------------------ subscriptions

        private void ResolveStream()
        {
            if (_tileStream != null) return;
            _tileStream = StructureStreamResolver.FindPreferredSource(null);
        }

        /// <summary>
        ///     A host enabled before WorldBuilderService.Configure ran would otherwise subscribe to a catalog
        ///     with no session. Throttled to once a second and only while the current source is unconfigured.
        /// </summary>
        private void ResolveStreamWhenConfigured()
        {
            if (StructureStreamResolver.HasConfiguredSession(_tileStream)) return;
            if (!StructureWorldGate.IsAllowed) return;
            if (Time.unscaledTime < _nextStreamResolveAt) return;

            _nextStreamResolveAt = Time.unscaledTime + 1f;
            var candidate = StructureStreamResolver.FindPreferredSource(_tileStream);
            if (candidate == null || candidate == _tileStream) return;

            UnsubscribeTileStream();
            _tileStream = candidate;
            SubscribeTileStream();
            SpawnAlreadyAppliedTiles();
        }

        private void SubscribeTileStream()
        {
            if (_tileStream == null) return;

            // BOTH paths are kept. TileAppliedForGameplay is the gameplay event (ContentReady); the state
            // transitions also carry TerrainReady, which is where a LOADED world stops by design. Spawning
            // is deduped by _tiles, so a tile crossing both ContentReady and a later stage spawns once.
            var gameplayEvents = WorldTileStreamSourceUtility.AsGameplayEvents(_tileStream);
            _subscribedToGameplayEvents = gameplayEvents != null;

            if (_subscribedToGameplayEvents)
            {
                gameplayEvents.TileAppliedForGameplay += HandleTileAppliedForGameplay;
            }

            _tileStream.TileStateChanged += HandleTileStateChanged;
            _subscribedToStateChanges = true;

            _tileStream.BeforeTileReset += HandleBeforeTileReset;
        }

        private void UnsubscribeTileStream()
        {
            if (_tileStream == null) return;

            if (_subscribedToGameplayEvents)
            {
                var gameplayEvents = WorldTileStreamSourceUtility.AsGameplayEvents(_tileStream);
                if (gameplayEvents != null) gameplayEvents.TileAppliedForGameplay -= HandleTileAppliedForGameplay;
            }

            if (_subscribedToStateChanges)
            {
                _tileStream.TileStateChanged -= HandleTileStateChanged;
            }

            _tileStream.BeforeTileReset -= HandleBeforeTileReset;
            _subscribedToGameplayEvents = false;
            _subscribedToStateChanges = false;
        }

        /// <summary>
        ///     A tile reaching TerrainReady (the loaded-world stage) or any later stage spawns its saved
        ///     pieces. It never advances a tile's state to get here.
        /// </summary>
        private void HandleTileStateChanged(WorldTileTransition transition)
        {
            if (!StructureTileStateRule.IsReadyForStructures((int)transition.Current)) return;
            HandleTileAppliedForGameplay(transition.Tile);
        }

        private void HandleTileAppliedForGameplay(WorldTileInfo tile)
        {
            if (!StructureWorldGate.IsAllowed) return;
            if (!StructureTileStateRule.IsReadyForStructures((int)tile.State)) return;
            if (tile.WorldRectXZ.width <= 0f || tile.WorldRectXZ.height <= 0f) return;

            TryRegisterContentProvider();

            StructureNavMeshHost.Instance?.RetryPendingForTile(tile.WorldRectXZ);

            if (_tiles.ContainsKey(tile.Coord)) return;
            SpawnTile(tile);
        }

        private void HandleBeforeTileReset(WorldTileInfo tile)
        {
            DespawnTile(tile.Coord);
        }

        /// <summary>
        ///     Catches up tiles this host missed. The threshold is TerrainReady, not ContentReady: a loaded
        ///     world is adopted at TerrainReady (WorldBuilderService.RuntimeSession), so the gameplay event
        ///     never fires for it.
        /// </summary>
        private void SpawnAlreadyAppliedTiles()
        {
            if (_tileStream == null || !StructureWorldGate.IsAllowed) return;

            _tileInfoBuffer.Clear();
            _tileStream.CopyTilesAtOrAbove(WorldTileState.TerrainReady, _tileInfoBuffer);

            for (var i = 0; i < _tileInfoBuffer.Count; i++)
            {
                var tile = _tileInfoBuffer[i];
                if (!StructureTileStateRule.IsReadyForStructures((int)tile.State)) continue;
                if (tile.WorldRectXZ.width <= 0f) continue;
                if (_tiles.ContainsKey(tile.Coord)) continue;
                SpawnTile(tile);
            }

            _tileInfoBuffer.Clear();
        }

        /// <summary>
        ///     Spawns cached records whose tile announced readiness BEFORE the save system filled the cache.
        ///     Bounded to <see cref="CacheRetryWindowSeconds"/> after enable so a new game (empty cache) does
        ///     no recurring work.
        /// </summary>
        private void RetryCachedTiles()
        {
            if (_tileStream == null || !StructureWorldGate.IsAllowed) return;
            if (!PlayerStructureSaveCache.HasTiles) return;
            if (Time.unscaledTime > _cacheRetryUntil) return;
            if (Time.unscaledTime < _nextCacheSpawnAt) return;

            _nextCacheSpawnAt = Time.unscaledTime + 1f;
            _cacheTileBuffer.Clear();
            PlayerStructureSaveCache.CopyTiles(_cacheTileBuffer);

            for (var i = 0; i < _cacheTileBuffer.Count; i++)
            {
                var tileRecord = _cacheTileBuffer[i];
                if (tileRecord == null || tileRecord.Structures.Count == 0) continue;

                var coord = new WorldTileCoord(tileRecord.TileX, tileRecord.TileZ);
                if (_tiles.ContainsKey(coord)) continue;
                if (!_tileStream.TryGetTile(coord, out var info)) continue;
                if (!StructureTileStateRule.IsReadyForStructures((int)info.State)) continue;
                if (info.WorldRectXZ.width <= 0f) continue;

                SpawnTile(info);
            }

            _cacheTileBuffer.Clear();
        }

        // ------------------------------------------------------------------ INavMeshTileContentProvider

        /// <summary>
        ///     False only while this tile still has saved pieces that have not been spawned. A tile with
        ///     nothing saved answers true immediately, which is the common case and keeps it free.
        /// </summary>
        public bool IsTileContentFinal(Rect tileWorldRectXZ)
        {
            if (!_registerAsNavMeshContentProvider) return true;
            if (!TryCoordForRect(tileWorldRectXZ, out var coord)) return true;
            if (_contentFinalTiles.Contains(coord)) return true;

            _providerRecordBuffer.Clear();
            var hasRecords = PlayerStructureSaveCache.TryGetRecords(
                coord.X, coord.Z, _providerRecordBuffer);
            var hasStructures = hasRecords && _providerRecordBuffer.Count > 0;
            _providerRecordBuffer.Clear();

            return !hasStructures;
        }

        /// <summary>
        ///     The pieces whose rebake has not been requested yet. Pieces with a request in flight are
        ///     excluded so a cache reload cannot queue a second bake for the same region; carve-only and gate
        ///     pieces are excluded because they never bake at all.
        /// </summary>
        public void CopyDirtyRegions(Rect tileWorldRectXZ, List<Bounds> into)
        {
            if (into == null) return;
            if (!TryCoordForRect(tileWorldRectXZ, out var coord)) return;

            var navHost = StructureNavMeshHost.Instance;
            if (navHost == null) return;

            // Request our own tracked ids FIRST: a dirty region the service submits itself is not reported
            // back with an id, so a piece submitted only by the service would never learn its bake finished
            // and would keep its carve forever. Our request either succeeds (the piece is then excluded
            // below) or is refused, in which case the service's own submission is the retry that keeps the
            // tile covered while the sweep asks again.
            navHost.RetryPendingForTile(tileWorldRectXZ);

            if (!_tiles.TryGetValue(coord, out var content)) return;

            for (var i = 0; i < content.Pieces.Count; i++)
            {
                var piece = content.Pieces[i];
                if (!piece.HasFootprint || piece.Root == null) continue;
                if (!navHost.WantsDirtyRegion(piece.StructureId)) continue;
                if (navHost.TryGetBounds(piece.StructureId, out var bounds)) into.Add(bounds);
            }
        }

        // ------------------------------------------------------------------ provider registration

        private void TryRegisterContentProvider()
        {
            if (!_registerAsNavMeshContentProvider || _tileStream == null) return;

            var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
            if (service == null) return;

            if (_registeredService == service)
            {
                _providerRegistered = true;
                return;
            }

            UnregisterContentProvider();
            service.RegisterTileContentProvider(this);
            _registeredService = service;
            _providerRegistered = true;
        }

        private void UnregisterContentProvider()
        {
            if (_registeredService != null)
                _registeredService.UnregisterTileContentProvider(this);

            _registeredService = null;
            _providerRegistered = false;
        }

        private void NotifyTileContentFinal(Rect tileWorldRectXZ)
        {
            TryRegisterContentProvider();
            if (_registeredService != null) _registeredService.NotifyTileContentFinal(tileWorldRectXZ);
        }

        // ------------------------------------------------------------------ tile <-> coord

        private bool TryCoordForRect(Rect rect, out WorldTileCoord coord)
        {
            coord = default;
            if (rect.width <= 0f || rect.height <= 0f) return false;

            var session = _tileStream != null ? _tileStream.Session : default;
            var tileSize = session.TileSizeMeters > 0f ? session.TileSizeMeters : 1000f;
            var origin = session.WorldOriginXZ;

            coord = new WorldTileCoord(
                Mathf.FloorToInt((rect.center.x - origin.x) / tileSize),
                Mathf.FloorToInt((rect.center.y - origin.y) / tileSize));
            return true;
        }

        private static Vector3 TileLocalToWorld(Rect tileRect, Vec3 localPos) =>
            new(tileRect.xMin + localPos.X, localPos.Y, tileRect.yMin + localPos.Z);

        private void LogMissingPrefab(string defId, int tier)
        {
            if (!_logMissingPrefabs) return;
            if (string.IsNullOrEmpty(defId)) defId = "<empty>";
            if (!_missingPrefabDefIds.Add(defId)) return;

            Debug.LogWarning(
                "[StructureStream] no prefab for defId '" + defId + "' tier " + tier +
                "; its saved pieces are skipped until B3 fills the resolver. Logged once per defId.", this);
        }
    }
}
