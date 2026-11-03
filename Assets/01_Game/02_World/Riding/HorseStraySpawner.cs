// Scope: saddled strays enter the world with ContentReady tiles; one spawn per frame, gated on GameState.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Riding;
using Zombera.Systems;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Owned by <see cref="RidingService" />. On each ContentReady tile it asks
    ///     <see cref="StraySpawnRules" /> for deterministic candidates, validates them against the terrain and
    ///     queues the survivors, then spawns at most one per frame so a streamed tile cannot hitch. Tile unload
    ///     removes its unowned, living, riderless strays. A saved id blocks a respawn, and a stray that arrived
    ///     before the save loaded is culled instead.
    /// </summary>
    public sealed partial class HorseStraySpawner : MonoBehaviour
    {
        /// <summary>Hard cap on live unowned strays; owned, dead and ridden horses do not count.</summary>
        public const int MaxLiveUnowned = 12;

        /// <summary>Resources prefab shared with <see cref="RidingService" />'s saved-horse restore.</summary>
        public const string PrefabResourcePath = RidingService.HorsePrefabResourcePath;

        private const string SpawnRootName = "RuntimeStrays";

        private readonly Queue<PendingSpawn> _queue = new(16);
        private readonly HashSet<long> _handledTiles = new();
        private readonly Dictionary<long, List<RideableHorse>> _spawnedByTile = new();
        private readonly List<WorldTileInfo> _tileBuffer = new(16);
        private readonly StrayCandidate[] _candidates = new StrayCandidate[StraySpawnRules.MaxPerTile];

        private WorldTileStreamSource _tileStream;
        private bool _subscribedToGameplayEvents;
        private Transform _spawnRoot;
        private Transform _fallbackRoot;
        private GameObject _prefab;
        private bool _prefabLookupDone;
        private bool _missingPrefabLogged;
        private bool _loggedLiveCount;
        private bool _regionLookupDone;
        private CityRegionAsset _region;
        private string _lastSpawnedId;
        private float _nextStreamAttemptAt;

        /// <summary>The active spawner; probes use it for the queued and live counts.</summary>
        public static HorseStraySpawner Instance { get; private set; }

        /// <summary>True when the Resources prefab loaded; false means no spawns and one warning.</summary>
        public bool PrefabLoaded
        {
            get
            {
                ResolvePrefab();
                return _prefab != null;
            }
        }

        /// <summary>Diagnostics: live unowned strays, counted through the registry.</summary>
        public int LiveUnownedCount => RideableHorseRegistry.CountUnownedLiving();

        /// <summary>Diagnostics: candidates waiting for their one-per-frame spawn attempt.</summary>
        public int QueuedCount => _queue.Count;

        /// <summary>Diagnostics: ContentReady tiles this spawner has handled.</summary>
        public int SpawnedTileCount => _handledTiles.Count;

        /// <summary>Diagnostics: the id of the last horse this spawner created.</summary>
        public string LastSpawnedId => _lastSpawnedId;

        /// <summary>The service passes its runtime root so a world teardown takes the strays with it.</summary>
        public void SetRoot(Transform root)
        {
            _spawnRoot = root;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[HorseStraySpawner] a second spawner was created; the first stays authoritative.",
                    this);
                enabled = false;
                return;
            }

            Instance = this;
        }

        private void OnEnable()
        {
            ResolvePrefab();
            ResolveStream();
            if (_tileStream == null) return;

            Subscribe();
            CatchUpAlreadyAppliedTiles();
        }

        private void OnDisable()
        {
            Unsubscribe();
            _queue.Clear();
            _handledTiles.Clear();
            DespawnAllTracked();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (_tileStream == null) TryLateSubscribe();
            if (_queue.Count == 0) return;
            if (!IsWorldAllowed()) return;

            var pending = _queue.Dequeue();
            if (!_handledTiles.Contains(Key(pending.Tile.Coord))) return;

            TrySpawn(in pending);
        }

        /// <summary>A service provisioned before the stream existed retries once a second, then catches up.</summary>
        private void TryLateSubscribe()
        {
            if (Time.unscaledTime < _nextStreamAttemptAt) return;

            _nextStreamAttemptAt = Time.unscaledTime + 1f;
            ResolveStream();
            if (_tileStream == null) return;

            Subscribe();
            CatchUpAlreadyAppliedTiles();
        }

        /// <summary>
        ///     Culls an unowned living stray whose id turns out to be in the save. Called after the provider
        ///     restores the known-id set, so a stray that spawned first cannot become a duplicate.
        /// </summary>
        public void CullKnownStrays()
        {
            for (var i = RideableHorseRegistry.Count - 1; i >= 0; i--)
            {
                if (!RideableHorseRegistry.TryGetAt(i, out var horse)) continue;
                if (!HorseKnownIds.ShouldCullStray(
                        HorseSaveProvider.IsKnownId(horse.PersistentId),
                        horse.Owned,
                        horse.IsDead,
                        horse.Rider != null)) continue;

                RideableHorseRegistry.Unregister(horse);
                Destroy(horse.gameObject);
            }
        }

        private void ResolveStream()
        {
            if (_tileStream != null) return;

            _tileStream = WorldTileStreamSourceUtility.FindBridge();
        }

        private void Subscribe()
        {
            var gameplayEvents = WorldTileStreamSourceUtility.AsGameplayEvents(_tileStream);
            _subscribedToGameplayEvents = gameplayEvents != null;

            if (_subscribedToGameplayEvents)
            {
                gameplayEvents.TileAppliedForGameplay += HandleTileApplied;
            }
            else
            {
                _tileStream.TileStateChanged += HandleTileStateChanged;
            }

            _tileStream.BeforeTileReset += HandleBeforeTileReset;
        }

        private void Unsubscribe()
        {
            if (_tileStream == null) return;

            if (_subscribedToGameplayEvents)
            {
                var gameplayEvents = WorldTileStreamSourceUtility.AsGameplayEvents(_tileStream);
                if (gameplayEvents != null) gameplayEvents.TileAppliedForGameplay -= HandleTileApplied;
            }
            else
            {
                _tileStream.TileStateChanged -= HandleTileStateChanged;
            }

            _tileStream.BeforeTileReset -= HandleBeforeTileReset;
            _subscribedToGameplayEvents = false;
        }

        private void HandleTileStateChanged(WorldTileTransition transition)
        {
            if (transition.Current < WorldTileState.ContentReady) return;
            if (transition.Previous >= WorldTileState.ContentReady) return;

            HandleTileApplied(transition.Tile);
        }

        private void HandleTileApplied(WorldTileInfo tile)
        {
            if (!IsWorldAllowed()) return;
            if (tile.State < WorldTileState.ContentReady) return;
            if (tile.WorldRectXZ.width <= 0f || tile.WorldRectXZ.height <= 0f) return;
            if (!_handledTiles.Add(Key(tile.Coord))) return;

            var seed = _tileStream.Session.Seed;
            var count = StraySpawnRules.GetCandidates(
                seed,
                tile.Coord.X,
                tile.Coord.Z,
                tile.WorldRectXZ.xMin,
                tile.WorldRectXZ.yMin,
                tile.WorldRectXZ.width,
                _candidates);

            for (var i = 0; i < count; i++)
            {
                _queue.Enqueue(new PendingSpawn
                {
                    Tile = tile,
                    Index = _candidates[i].Index,
                    X = _candidates[i].X,
                    Z = _candidates[i].Z
                });
            }
        }

        private void HandleBeforeTileReset(WorldTileInfo tile)
        {
            var key = Key(tile.Coord);
            _handledTiles.Remove(key);
            DespawnTile(key);
        }

        private void CatchUpAlreadyAppliedTiles()
        {
            if (!IsWorldAllowed()) return;

            _tileBuffer.Clear();
            _tileStream.CopyTilesAtOrAbove(WorldTileState.ContentReady, _tileBuffer);
            for (var i = 0; i < _tileBuffer.Count; i++) HandleTileApplied(_tileBuffer[i]);
            _tileBuffer.Clear();
        }

        private void TrySpawn(in PendingSpawn pending)
        {
            if (RideableHorseRegistry.CountUnownedLiving() >= MaxLiveUnowned) return;

            var id = StraySpawnRules.BuildId(pending.Tile.Coord.X, pending.Tile.Coord.Z, pending.Index);
            if (HorseSaveProvider.IsKnownId(id) || RideableHorseRegistry.ContainsId(id)) return;
            if (!TrySelectSpawnPoint(pending.Tile, pending.X, pending.Z, out var point, out var yaw)) return;
            if (!TryInstantiate(point, yaw, id, Key(pending.Tile.Coord))) return;

            _lastSpawnedId = id;
            LogLiveCountOnce();
        }

        private bool TryInstantiate(Vector3 point, float yaw, string id, long tileKey)
        {
            ResolvePrefab();
            if (_prefab == null) return false;

            var instance = Instantiate(
                _prefab,
                point,
                Quaternion.Euler(0f, yaw, 0f),
                SpawnRoot());

            var horse = instance.GetComponent<RideableHorse>();
            if (horse == null) horse = instance.GetComponentInChildren<RideableHorse>(true);
            if (horse == null)
            {
                _prefab = null;
                WarnMissingPrefabOnce();
                Destroy(instance);
                return false;
            }

            horse.SetPersistentId(id);
            Track(horse, tileKey);
            return true;
        }

        private Transform SpawnRoot()
        {
            if (_spawnRoot != null)
            {
                var existing = _spawnRoot.Find(SpawnRootName);
                if (existing != null) return existing;

                var child = new GameObject(SpawnRootName);
                child.transform.SetParent(_spawnRoot, false);
                return child.transform;
            }

            if (_fallbackRoot != null) return _fallbackRoot;

            var root = new GameObject(SpawnRootName);
            _fallbackRoot = root.transform;
            return _fallbackRoot;
        }

        private void Track(RideableHorse horse, long key)
        {
            if (!_spawnedByTile.TryGetValue(key, out var list))
            {
                list = new List<RideableHorse>(2);
                _spawnedByTile[key] = list;
            }

            list.Add(horse);
        }

        private void DespawnTile(long key)
        {
            if (!_spawnedByTile.TryGetValue(key, out var list)) return;

            for (var i = list.Count - 1; i >= 0; i--)
            {
                var horse = list[i];
                if (horse == null) continue;
                if (horse.Owned || horse.IsDead || horse.Rider != null) continue;

                RideableHorseRegistry.Unregister(horse);
                Destroy(horse.gameObject);
            }

            _spawnedByTile.Remove(key);
        }

        private void DespawnAllTracked()
        {
            foreach (var pair in _spawnedByTile)
            {
                var list = pair.Value;
                for (var i = list.Count - 1; i >= 0; i--)
                {
                    var horse = list[i];
                    if (horse == null || horse.Owned || horse.IsDead || horse.Rider != null) continue;

                    RideableHorseRegistry.Unregister(horse);
                    Destroy(horse.gameObject);
                }
            }

            _spawnedByTile.Clear();
        }

        private void LogLiveCountOnce()
        {
            if (_loggedLiveCount) return;

            _loggedLiveCount = true;
            Debug.Log("[HorseStraySpawner] live unowned strays=" + RideableHorseRegistry.CountUnownedLiving()
                      + " (cap " + MaxLiveUnowned + ").", this);
        }

        private static bool IsWorldAllowed()
        {
            if (!GameManager.HasInstance) return true;

            return GameManager.Instance.CurrentState != GameState.MainMenu;
        }

        private static long Key(WorldTileCoord coord)
        {
            return ((long)coord.X << 32) ^ (uint)coord.Z;
        }

        private struct PendingSpawn
        {
            public WorldTileInfo Tile;
            public int Index;
            public float X;
            public float Z;
        }
    }
}
