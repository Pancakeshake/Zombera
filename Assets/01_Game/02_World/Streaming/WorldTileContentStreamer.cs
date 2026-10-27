using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Debug = UnityEngine.Debug;

namespace Zombera.World
{
    /// <summary>
    ///     Streams world-tile content and terrain by distance to the player squad and the camera focus.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         One component for the whole world. It reads the grouping already done by
    ///         <see cref="WorldTileContentIndex" /> (never scans the scene for tile members), decides a
    ///         desired on/off state per tile with hysteresis, and drains the resulting SetActive calls
    ///         under a per-frame Stopwatch budget.
    ///     </para>
    ///     <para>
    ///         WIRING IS IDEMPOTENT: <c>WorldManager.EnsureWorldTileContentStreamer</c> adopts any streamer
    ///         already in the loaded scenes, provisions one on its own GameObject only when none exists, and
    ///         logs once when it adds it. A static owner guard disables a duplicate that slips past that wiring.
    ///         The <c>Zombera.TileStreamer.Disabled</c> PlayerPrefs switch is the A/B control for play tests.
    ///     </para>
    ///     <para>
    ///         Partial layout: focus gathering (Focus), desired state + op queue (Desired), the
    ///         time-budgeted apply pass with adoption/NavMesh hooks (Apply), and the PlayerPrefs-driven
    ///         virtual focus sweep with its per-frame op-time counters (TestSweep).
    ///     </para>
    /// </remarks>
    public sealed partial class WorldTileContentStreamer : MonoBehaviour
    {
        private const string DisabledPrefKey = "Zombera.TileStreamer.Disabled";
        private const string LogPrefix = "[TileStreamer] ";

        [Header("Content radius (metres)")]
        [Tooltip("Content switches on when a focus point is closer than this to the tile rect.")]
        [SerializeField] private float _contentActivateMeters = 1500f;

        [Tooltip("Content switches off once every focus point is further than this. Keep it above " +
                 "the activate radius - the gap is the hysteresis band that stops boundary flapping.")]
        [SerializeField] private float _contentDeactivateMeters = 2000f;

        [Header("Terrain radius (metres)")]
        [Tooltip("Terrain switches on when a focus point is closer than this to the tile rect.")]
        [SerializeField] private float _terrainActivateMeters = 2500f;

        [Tooltip("Terrain switches off once every focus point is further than this. Keep it above " +
                 "the activate radius - the gap is the hysteresis band.")]
        [SerializeField] private float _terrainDeactivateMeters = 3000f;

        [Header("Timing")]
        [Tooltip("Seconds between desired-state passes, on unscaled time. The op drain still runs every frame.")]
        [SerializeField] private float _tickIntervalSeconds = 0.5f;

        [Tooltip("Per-frame Stopwatch budget for SetActive ops. At least one op is always applied per frame.")]
        [SerializeField] private float _frameBudgetMs = 2f;

        [Tooltip("Budget used until the first 'ready' line, so the initial pass finishes in seconds; " +
                 "afterwards _frameBudgetMs applies.")]
        [SerializeField] private float _settleFrameBudgetMs = 20f;

        [Tooltip("Per-frame Stopwatch budget while the game is still in LoadingWorld, where the loading " +
                 "screen hides the cost of the first content pass.")]
        [SerializeField] private float _loadingFrameBudgetMs = 250f;

        [Tooltip("Seconds between attempts to find the content index, catalog and NavMesh service.")]
        [SerializeField] private float _referenceRetrySeconds = 2f;

        [Tooltip("A drain longer than this logs one burst telemetry line.")]
        [SerializeField] private float _burstLogMs = 50f;

        [Header("Focus")]
        [Tooltip("Maximum focus points gathered per tick: squad members, player fallback, camera ground point.")]
        [SerializeField] private int _maxFocusPoints = 32;

        private readonly Dictionary<WorldTileCoord, TileState> _tileStates = new(256);
        private readonly Dictionary<int, bool> _spanningStates = new(32);
        private readonly List<QueuedOp> _activationQueue = new(256);
        private readonly List<QueuedOp> _deactivationQueue = new(256);
        private readonly List<QueuedOp> _pendingActivations = new(128);
        private readonly List<QueuedOp> _pendingDeactivations = new(128);
        private readonly List<ActivationBlock> _pendingBlocks = new(64);
        private readonly List<Vector3> _focusPoints = new(33);
        private readonly List<GameObject> _terrainBuffer = new(4);
        private readonly List<GameObject> _contentBuffer = new(64);
        private readonly List<Unit> _unitBuffer = new(16);
        private readonly Stopwatch _drainWatch = new();
        private readonly Stopwatch _opWatch = new();
        private readonly Stopwatch _sessionWatch = Stopwatch.StartNew();

        private static readonly System.Comparison<ActivationBlock> CompareActivationBlocks =
            CompareActivationBlocksStatic;

        /// <summary>Single-owner guard: only this instance streams; duplicates disable themselves in Start.</summary>
        private static WorldTileContentStreamer s_owner;

        private WorldTileContentIndex _index;
        private WorldTileCatalog _catalog;
        private StreamingNavMeshTileService _navMeshService;

        private float _nextTickAt;
        private float _nextReferenceAttemptAt;
        private GameState _gateState;
        private bool _started;
        private bool _disabled;
        private bool _stateBuilt;
        private bool _tickRan;
        private bool _loggedMissingIndex;
        private bool _loggedMissingReferences;
        private bool _readyLogged;

        private int _activationHead;
        private int _deactivationHead;
        private int _opsDone;
        private int _activations;
        private int _deactivations;
        private int _staleOpsSkipped;
        private int _rebakesRequested;
        private int _activeContentTiles;
        private int _activeTerrainTiles;
        private int _activeSpanning;

        private float _maxOpMs;
        private float _frameOpMs;
        private float _contentActivateSqr;
        private float _contentDeactivateSqr;
        private float _terrainActivateSqr;
        private float _terrainDeactivateSqr;

        private struct TileState
        {
            public bool ContentActive;
            public bool TerrainActive;

            public TileState(bool contentActive, bool terrainActive)
            {
                ContentActive = contentActive;
                TerrainActive = terrainActive;
            }
        }

        private readonly struct QueuedOp
        {
            public readonly GameObject Target;
            public readonly bool Activate;
            public readonly bool IsTerrain;
            public readonly bool RebakeAfter;
            public readonly bool IsSpanning;
            public readonly int SpanningEntry;
            public readonly WorldTileCoord Coord;

            public QueuedOp(GameObject target, bool activate, bool isTerrain, WorldTileCoord coord,
                bool rebakeAfter, bool isSpanning = false, int spanningEntry = -1)
            {
                Target = target;
                Activate = activate;
                IsTerrain = isTerrain;
                Coord = coord;
                RebakeAfter = rebakeAfter;
                IsSpanning = isSpanning;
                SpanningEntry = spanningEntry;
            }

            public QueuedOp AsRebakeAfter() =>
                new(Target, Activate, IsTerrain, Coord, true, IsSpanning, SpanningEntry);
        }

        private struct ActivationBlock
        {
            public readonly int Start;
            public readonly int Count;
            public readonly float SqrDistance;

            public ActivationBlock(int start, int count, float sqrDistance)
            {
                Start = start;
                Count = count;
                SqrDistance = sqrDistance;
            }
        }

        private void Start()
        {
            if (s_owner != null && s_owner != this)
            {
                Debug.LogWarning(LogPrefix + "duplicate streamer on " + name +
                                 " - disabled; owner is " + s_owner.name);
                enabled = false;
                return;
            }

            s_owner = this;
            _sessionWatch.Restart();
            _started = true;
            _disabled = PlayerPrefs.GetInt(DisabledPrefKey, 0) == 1;
            if (_disabled)
                Debug.Log(LogPrefix + "disabled by PlayerPrefs '" + DisabledPrefKey + "'");

            ReadTestSweepSpec();
        }

        private void OnDestroy()
        {
            if (s_owner == this) s_owner = null;
        }

        private void Update()
        {
            if (!_started) return;

            if (!TryGetWorldSessionState(out var state))
            {
                _tickRan = false;
                return;
            }

            _gateState = state;

            if (_disabled)
            {
                TryLogDisabledReady(state);
                return;
            }

            EnsureReferences();
            if (_index == null) return;

            TickSweep();
            DrainOps();

            if (Time.unscaledTime < _nextTickAt) return;
            _nextTickAt = Time.unscaledTime + Mathf.Max(0.05f, _tickIntervalSeconds);
            _tickRan = true;
            TickDesired();
        }

        private static bool TryGetWorldSessionState(out GameState state)
        {
            state = GameState.Booting;
            if (!GameManager.HasInstance) return false;
            state = GameManager.Instance.CurrentState;
            return state == GameState.LoadingWorld || state == GameState.Playing;
        }

        private static bool IsPlayingInWorldSession()
        {
            return GameManager.HasInstance && GameManager.Instance.CurrentState == GameState.Playing;
        }

        /// <summary>
        ///     A/B control: with the switch on, the ready marker still appears once the world-session gate
        ///     opens so both arms produce the same line the harness waits for.
        /// </summary>
        private void TryLogDisabledReady(GameState state)
        {
            if (_readyLogged) return;
            _readyLogged = true;
            Debug.Log(LogPrefix + "ready state=" + state + " disabled=true");
        }

        private void EnsureReferences()
        {
            if (_index != null && _catalog != null && _navMeshService != null) return;
            if (Time.unscaledTime < _nextReferenceAttemptAt) return;

            _nextReferenceAttemptAt = Time.unscaledTime + Mathf.Max(0.25f, _referenceRetrySeconds);

            if (_index == null)
                _index = FindFirstObjectByType<WorldTileContentIndex>(FindObjectsInactive.Include);
            if (_index == null)
            {
                LogMissingIndexOnce();
                return;
            }

            if (_catalog == null)
                _catalog = FindFirstObjectByType<WorldTileCatalog>(FindObjectsInactive.Include);
            if (_navMeshService == null)
                _navMeshService = StreamingNavMeshTileService.ResolveRuntimeAuthority();

            LogMissingReferencesOnce();
        }

        private void LogMissingIndexOnce()
        {
            if (_loggedMissingIndex) return;
            _loggedMissingIndex = true;
            Debug.LogWarning(LogPrefix + "no WorldTileContentIndex in the scene yet - idling until one appears");
        }

        private void LogMissingReferencesOnce()
        {
            if (_loggedMissingReferences || (_catalog != null && _navMeshService != null)) return;
            _loggedMissingReferences = true;
            Debug.LogWarning(LogPrefix + "missing reference(s):" +
                             (_catalog == null ? " WorldTileCatalog" : string.Empty) +
                             (_navMeshService == null ? " StreamingNavMeshTileService" : string.Empty) +
                             " - continuing without them");
        }

        /// <summary>
        ///     One-line telemetry snapshot for probes and play-test logs.
        /// </summary>
        public string Describe()
        {
            var builder = new StringBuilder(256);
            builder.Append("disabled=").Append(_disabled)
                .Append(" playing=").Append(IsPlayingInWorldSession())
                .Append(" index=").Append(_index != null ? _index.name : "none")
                .Append(" opsDone=").Append(_opsDone)
                .Append(" activations=").Append(_activations)
                .Append(" deactivations=").Append(_deactivations)
                .Append(" staleSkipped=").Append(_staleOpsSkipped)
                .Append(" maxOpMs=").Append(_maxOpMs.ToString("F3"))
                .Append(" rebakesRequested=").Append(_rebakesRequested)
                .Append(" activeContentTiles=").Append(_activeContentTiles)
                .Append(" activeTerrainTiles=").Append(_activeTerrainTiles)
                .Append(" activeSpanning=").Append(_activeSpanning);
            return builder.ToString();
        }
    }
}
