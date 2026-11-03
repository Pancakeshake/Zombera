// Jobs host: owns ONE JobBoard, one NavMesh travel cost, the profile book and the cached roster.
// Decision-making lives in the core board; this component only feeds it facts and executes claims.
// Split across .Roster, .Board, .Tick, .Providers and .LegacyApi partials.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    /// <summary>
    ///     Global work host: one <see cref="JobBoard" />, one <see cref="NavMeshJobTravelCost" /> and the cached
    ///     roster of <see cref="SquadWorkerFacts" />. The old scoring/reservation/0.25 s buffer path no longer
    ///     makes decisions; the crafting provider still posts through <see cref="LegacyProviderPoster" />.
    /// </summary>
    public sealed partial class WorkManager : MonoBehaviour
    {
        [SerializeField] [Min(0.25f)] private float fallbackPollIntervalSeconds = 0.75f;

        /// <summary>Legacy provider poll interval; kept because the Jobs tab/prefab may reference it.</summary>
        [SerializeField] [Min(0.05f)] private float taskBufferRefreshSeconds = 0.25f;

        [SerializeField] private bool manualPrioritiesEnabled = true;

        [SerializeField] [Min(0.1f)] private float _schedulerTickSeconds = 0.5f;

        [SerializeField] private bool _quietHoursEnabled;

        // Labour XP per game hour; 160 is the Skills §10 400-hour pace.
        [SerializeField] [Min(0f)] private float _labourXpPerGameHour = XpLedger.DefaultXpPerGameHour;

        // Falloff is per worker, owner and game day; 12 h is a full DayShift.
        [SerializeField] [Min(0f)] private float _labourXpHalfAfterHours = XpLedger.DefaultDiminishAfterHours;
        [SerializeField] [Min(0f)] private float _labourXpQuarterAfterHours = XpLedger.DefaultDiminishHardAfterHours;

        private static WorkManager _instance;

        // Legacy 1-9 rows for the current Jobs tab, keyed by member id.
        private readonly Dictionary<string, WorkAssignmentProfile> _profiles = new();

        private readonly List<IWorkTaskProvider> _providers = new();
        private readonly List<IJobWorker> _rosterWorkers = new();
        private readonly Dictionary<SquadMember, SquadWorkerFacts> _factsByMember = new();
        private readonly Dictionary<long, SquadWorkerFacts> _factsByWorker = new();
        private readonly Dictionary<long, WorkerBrain> _brainsByWorker = new();
        private readonly List<Func<Unit, bool>> _holdSources = new();

        private JobBoard _board;
        private NavMeshJobTravelCost _travelCost;
        private JobClockBridge _clockBridge;
        private LegacyProviderPoster _poster;
        private CraftingWorkTaskProvider _craftingProvider;

        private JobPolicyContext _policyContext;
        private Unit _leaderUnit;
        private float _schedulerTimer;
        private long _nextWorkerId = 1L;
        private int _posterPassAtRestore;
        private bool _cancelUnclaimedOwnersPending;
        private bool _ownSleepJumpPending;
        private bool _suppressNotify;

        public static WorkManager Instance => _instance;

        public bool ManualPrioritiesEnabled => manualPrioritiesEnabled;

        public float FallbackPollIntervalSeconds => fallbackPollIntervalSeconds;

        public JobProfileBook ProfileBook => _board?.Profiles;

        public bool QuietHoursEnabled => _quietHoursEnabled;

        public bool OwnSleepJumpPending => _ownSleepJumpPending;

        public event Action WorkStateChanged;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(this);
                return;
            }

            _instance = this;
            EnsureProviders();
            EnsureBoard();
        }

        private void OnEnable()
        {
            CoreEventBus.Instance?.Subscribe<SquadRosterChangedEvent>(OnSquadRosterChanged);
            CoreEventBus.Instance?.Subscribe<BuildingCompletedEvent>(OnWorkSourceChanged);
            CoreEventBus.Instance?.Subscribe<LootGeneratedEvent>(OnWorkSourceChanged);
            CoreEventBus.Instance?.Subscribe<SquadCommandIssuedEvent>(OnSquadCommandIssued);

            _clockBridge = new JobClockBridge(this);
            _clockBridge.Attach();

            RebuildRosterFromSquad();

            // Re-subscribes the registry event after a disable; RegisterHandlers already did the first attach.
            _scavengeHost?.Attach();
            _guardWatchHost?.Attach();
        }

        private void OnDisable()
        {
            CoreEventBus.Instance?.Unsubscribe<SquadRosterChangedEvent>(OnSquadRosterChanged);
            CoreEventBus.Instance?.Unsubscribe<BuildingCompletedEvent>(OnWorkSourceChanged);
            CoreEventBus.Instance?.Unsubscribe<LootGeneratedEvent>(OnWorkSourceChanged);
            CoreEventBus.Instance?.Unsubscribe<SquadCommandIssuedEvent>(OnSquadCommandIssued);

            _scavengeHost?.Detach();
            _guardWatchHost?.Detach();
            _clockBridge?.Detach();
        }

        private void OnDestroy()
        {
            _scavengeHost?.Detach();
            _guardWatchHost?.Teardown();
            _clockBridge?.Detach();
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void Update()
        {
            // One coalesced UI notification per frame, before the world-session gate so a closed world
            // still delivers the last board/profile change.
            FlushUiChanged();

            if (!IsWorldSessionActive() || _board == null)
            {
                // Menu / no-world: no observer stays registered and no watch policy runs.
                _guardWatchHost?.Detach();
                return;
            }

            _poster?.PosterTick();

            _schedulerTimer -= Time.unscaledDeltaTime;
            if (_schedulerTimer > 0f)
            {
                return;
            }

            _schedulerTimer = _schedulerTickSeconds;
            RunSchedulerTick();
        }

        public static bool IsWorldSessionActive() => WorldSessionGate.IsWorldSessionActive;

        public void NotifyWorkSourcesChanged()
        {
            _board?.MarkAllDirty();
            NotifyChanged();
        }

        public void Configure(bool manualPriorities)
        {
            manualPrioritiesEnabled = manualPriorities;
            NotifyChanged();
        }

        public void SetManualPrioritiesEnabled(bool enabled)
        {
            manualPrioritiesEnabled = enabled;
            NotifyChanged();
        }

        public void BeginOwnSleepJump() => _ownSleepJumpPending = true;

        public void EndOwnSleepJump() => _ownSleepJumpPending = false;

        private void OnWorkSourceChanged<T>(T evt) where T : struct
        {
            NotifyWorkSourcesChanged();
        }

        private void OnSquadRosterChanged(SquadRosterChangedEvent evt)
        {
            _ = evt;
            RebuildRosterFromSquad();
        }

        private void NotifyChanged()
        {
            if (_suppressNotify)
            {
                return;
            }

            // Coalesced: the UI-facing Changed/WorkStateChanged pair is raised once per frame from
            // FlushUiChanged, so a burst of board events cannot rebuild the grid repeatedly.
            _uiChangedPending = true;
        }
    }
}
