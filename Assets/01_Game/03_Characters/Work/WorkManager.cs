using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Debugging;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    /// <summary>
    ///     Global work orchestrator: priority profiles, reservations, and RimWorld-style task selection.
    /// </summary>
    public sealed class WorkManager : MonoBehaviour
    {
        [SerializeField] [Min(0.25f)] private float fallbackPollIntervalSeconds = 0.75f;

        /// <summary>
        ///     How long the shared world-work list stays valid. See <see cref="AcquireTaskBuffer" />.
        /// </summary>
        [SerializeField] [Min(0.05f)] private float taskBufferRefreshSeconds = 0.25f;

        [SerializeField] private bool manualPrioritiesEnabled = true;

        private static WorkManager _instance;

        private readonly Dictionary<string, WorkAssignmentProfile> _profiles = new();
        private readonly Dictionary<string, string> _reservations = new();
        private readonly Dictionary<string, WorkTaskDescriptor> _activeTasksByMember = new();
        private readonly List<IWorkTaskProvider> _providers = new();
        private readonly List<WorkTaskDescriptor> _taskBuffer = new();
        private readonly List<CandidateTask> _candidateBuffer = new();

        private float _taskBufferRefreshedAt = float.NegativeInfinity;

        private BuildingWorkTaskProvider _buildingProvider;
        private LootWorkTaskProvider _lootingProvider;
        private CraftingWorkTaskProvider _craftingProvider;

        public static WorkManager Instance => _instance;
        public bool ManualPrioritiesEnabled => manualPrioritiesEnabled;
        public float FallbackPollIntervalSeconds => fallbackPollIntervalSeconds;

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
        }

        private void OnEnable()
        {
            CoreEventBus.Instance?.Subscribe<SquadRosterChangedEvent>(OnSquadRosterChanged);
            CoreEventBus.Instance?.Subscribe<BuildingCompletedEvent>(OnBuildingCompleted);
            CoreEventBus.Instance?.Subscribe<LootGeneratedEvent>(OnLootGenerated);
        }

        private void OnDisable()
        {
            CoreEventBus.Instance?.Unsubscribe<SquadRosterChangedEvent>(OnSquadRosterChanged);
            CoreEventBus.Instance?.Unsubscribe<BuildingCompletedEvent>(OnBuildingCompleted);
            CoreEventBus.Instance?.Unsubscribe<LootGeneratedEvent>(OnLootGenerated);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        public void NotifyWorkSourcesChanged()
        {
            NotifyChanged();
        }

        private void OnSquadRosterChanged(SquadRosterChangedEvent evt)
        {
            if (!evt.WasAdded) return;
            RefreshRosterFromSquad();
        }

        private void OnBuildingCompleted(BuildingCompletedEvent evt)
        {
            _ = evt;
            NotifyWorkSourcesChanged();
        }

        private void OnLootGenerated(LootGeneratedEvent evt)
        {
            _ = evt;
            NotifyWorkSourcesChanged();
        }

        public void Configure(bool manualPriorities)
        {
            manualPrioritiesEnabled = manualPriorities;
        }

        public WorkAssignmentProfile GetOrCreateProfile(SquadMember member)
        {
            if (member == null) return null;

            member.RefreshReferences();
            var memberId = member.MemberId;
            if (string.IsNullOrWhiteSpace(memberId)) return null;

            if (_profiles.TryGetValue(memberId, out var profile)) return profile;

            profile = WorkAssignmentProfile.CreateDefault(memberId);
            _profiles[memberId] = profile;
            return profile;
        }

        public IReadOnlyDictionary<string, WorkAssignmentProfile> Profiles => _profiles;

        public void SetManualPrioritiesEnabled(bool enabled)
        {
            manualPrioritiesEnabled = enabled;
            NotifyChanged();
        }

        public void ApplyProfileToAll(WorkAssignmentProfile template)
        {
            if (template == null) return;

            foreach (var pair in _profiles)
            {
                var profile = pair.Value;
                if (profile == null) continue;

                CopyPriorities(template, profile);
            }

            NotifyChanged();
        }

        public void ResetProfileToDefaults(SquadMember member)
        {
            if (member == null) return;

            member.RefreshReferences();
            var memberId = member.MemberId;
            if (string.IsNullOrWhiteSpace(memberId)) return;

            _profiles[memberId] = WorkAssignmentProfile.CreateDefault(memberId);
            NotifyChanged();
        }

        public static bool CanMemberPerformJob(SquadMember member, WorkJobType jobType)
        {
            return CanPerformJob(member, jobType);
        }

        public bool TryAssignNextTask(SquadMember member, out WorkTaskDescriptor assignedTask)
        {
            assignedTask = default;
            if (!IsWorldSessionActive() || member == null || !member.IsAvailableForOrders()) return false;

            var profile = GetOrCreateProfile(member);
            if (profile == null) return false;

            if (_activeTasksByMember.TryGetValue(profile.memberId, out var existing) && existing.IsValid)
            {
                assignedTask = existing;
                return true;
            }

            CollectCandidates(member, profile);
            if (_candidateBuffer.Count == 0) return false;

            _candidateBuffer.Sort(CompareCandidates);

            for (var i = 0; i < _candidateBuffer.Count; i++)
            {
                var candidate = _candidateBuffer[i];
                if (!TryReserve(candidate.Task.taskId, profile.memberId)) continue;

                var reserved = candidate.Task;
                reserved.reservedMemberId = profile.memberId;
                reserved.state = WorkTaskState.Reserved;
                _activeTasksByMember[profile.memberId] = reserved;
                assignedTask = reserved;
                NotifyChanged();
                return true;
            }

            return false;
        }

        public void MarkTaskInProgress(string memberId)
        {
            if (string.IsNullOrWhiteSpace(memberId)) return;
            if (!_activeTasksByMember.TryGetValue(memberId, out var task)) return;

            task.state = WorkTaskState.InProgress;
            _activeTasksByMember[memberId] = task;
            NotifyChanged();
        }

        public void CompleteTask(string memberId, string taskId, bool failed = false)
        {
            if (string.IsNullOrWhiteSpace(memberId)) return;

            _activeTasksByMember.Remove(memberId);
            if (!string.IsNullOrWhiteSpace(taskId)) _reservations.Remove(taskId);

            NotifyChanged();
        }

        public bool TryGetActiveTask(string memberId, out WorkTaskDescriptor task)
        {
            return _activeTasksByMember.TryGetValue(memberId, out task);
        }

        public void RestoreProfiles(IReadOnlyList<WorkAssignmentProfile> profiles, bool manualEnabled)
        {
            _profiles.Clear();
            if (profiles != null)
            {
                for (var i = 0; i < profiles.Count; i++)
                {
                    var profile = profiles[i];
                    if (profile == null || string.IsNullOrWhiteSpace(profile.memberId)) continue;
                    _profiles[profile.memberId] = profile;
                }
            }

            manualPrioritiesEnabled = manualEnabled;
            _reservations.Clear();
            _activeTasksByMember.Clear();
            NotifyChanged();
        }

        public List<WorkAssignmentProfile> CaptureProfiles()
        {
            var output = new List<WorkAssignmentProfile>(_profiles.Count);
            foreach (var pair in _profiles) output.Add(pair.Value);
            return output;
        }

        public void RefreshRosterFromSquad()
        {
            if (!SquadManager.HasInstance) return;

            var members = SquadManager.Instance.SquadMembers;
            for (var i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member == null) continue;

                GetOrCreateProfile(member);
                EnsureWorkerBrain(member);
            }
        }

        private static void EnsureWorkerBrain(SquadMember member)
        {
            if (member == null) return;
            if (member.GetComponent<WorkerBrain>() != null) return;
            member.gameObject.AddComponent<WorkerBrain>();
        }

        private void EnsureProviders()
        {
            _buildingProvider ??= new BuildingWorkTaskProvider();
            _lootingProvider ??= new LootWorkTaskProvider();
            _craftingProvider ??= new CraftingWorkTaskProvider();

            _providers.Clear();
            _providers.Add(_buildingProvider);
            _providers.Add(_lootingProvider);
            _providers.Add(_craftingProvider);
        }

        private void CollectCandidates(SquadMember member, WorkAssignmentProfile profile)
        {
            _candidateBuffer.Clear();

            var tasks = AcquireTaskBuffer();
            var memberPosition = member.transform.position;

            // Whether a member can do a job is a property of the MEMBER, not of the candidate, so it is resolved
            // once per poll instead of once per candidate.
            var canBuild = CanPerformJob(member, WorkJobType.Building);
            var canLoot = CanPerformJob(member, WorkJobType.Looting);
            var canCraft = CanPerformJob(member, WorkJobType.Crafting);

            using var scoreScope = PerfTrace.Measure("Work: score candidates", this, log: false);

            for (var i = 0; i < tasks.Count; i++)
            {
                var task = tasks[i];
                if (!task.IsValid) continue;
                if (_reservations.ContainsKey(task.taskId)) continue;

                // Reject on the three member-constant facts first, so the scoring pass only ever sees work this
                // member could actually take.
                if (!IsJobAllowed(task.jobType, canBuild, canLoot, canCraft)) continue;

                var priority = profile.GetPriority(task.jobType);
                if (priority == WorkPriorityLevel.Off) continue;
                if (!MatchesRequiredUnit(member, task)) continue;

                var score = ComputeScore(memberPosition, task, priority);
                _candidateBuffer.Add(new CandidateTask(task, priority, score));
            }
        }

        /// <summary>
        ///     The world's available work, rebuilt at most once per <see cref="taskBufferRefreshSeconds" /> and
        ///     shared by every member that polls inside that window.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         WHY THIS IS SHARED, AND WHY IT IS THE WHOLE POINT. <c>CollectAvailableTasks</c> takes no member
        ///         argument - it walks every loot container and construction job in the world and emits a descriptor
        ///         for each one with work left. The answer is therefore identical for all twenty squad members, and
        ///         every one of them used to compute it independently, on every poll. Measured: 120 polls landed in
        ///         only 12 of 71 sampled frames, and those frames each paid roughly 133 ms for ten simultaneous
        ///         copies of the same walk. That is what put the p95 of a gameplay frame at 230 ms while the median
        ///         sat at 41 ms.
        ///     </para>
        ///     <para>
        ///         A refresh interval rather than per-frame because the answer changes only when a container is
        ///         emptied or a build job finishes, so a fraction of a second of staleness is invisible - the member
        ///         re-checks the target it was given before acting on it anyway.
        ///     </para>
        /// </remarks>
        private List<WorkTaskDescriptor> AcquireTaskBuffer()
        {
            if (Time.unscaledTime - _taskBufferRefreshedAt < taskBufferRefreshSeconds) return _taskBuffer;

            _taskBufferRefreshedAt = Time.unscaledTime;
            _taskBuffer.Clear();

            using (PerfTrace.Measure("Work: collect providers", this, log: false))
            {
                for (var i = 0; i < _providers.Count; i++)
                    _providers[i].CollectAvailableTasks(_taskBuffer);
            }

            return _taskBuffer;
        }

        private static bool IsJobAllowed(WorkJobType jobType, bool canBuild, bool canLoot, bool canCraft)
        {
            return jobType switch
            {
                WorkJobType.Building => canBuild,
                WorkJobType.Looting => canLoot,
                WorkJobType.Crafting => canCraft,
                _ => false
            };
        }

        private static bool CanPerformJob(SquadMember member, WorkJobType jobType)
        {
            if (member.GetComponent<UnityEngine.AI.NavMeshAgent>() == null) return false;

            return jobType switch
            {
                WorkJobType.Building => true,
                WorkJobType.Looting => member.Unit?.Inventory != null,
                WorkJobType.Crafting => member.Unit?.Inventory != null,
                _ => false
            };
        }

        private static bool MatchesRequiredUnit(SquadMember member, WorkTaskDescriptor task)
        {
            if (string.IsNullOrWhiteSpace(task.requiredUnitId)) return true;

            var unit = member.Unit;
            return unit != null && string.Equals(unit.UnitId, task.requiredUnitId, StringComparison.Ordinal);
        }

        private static float ComputeScore(Vector3 memberPosition, WorkTaskDescriptor task, WorkPriorityLevel priority)
        {
            var priorityWeight = (int)priority * 1000f;
            var distanceWeight = Vector3.Distance(memberPosition, task.worldPosition);
            var urgencyWeight = -task.urgency * 100f;
            return priorityWeight + distanceWeight + urgencyWeight;
        }

        private static int CompareCandidates(CandidateTask a, CandidateTask b)
        {
            var priorityCompare = ((int)a.Priority).CompareTo((int)b.Priority);
            if (priorityCompare != 0) return priorityCompare;

            return a.Score.CompareTo(b.Score);
        }

        private bool TryReserve(string taskId, string memberId)
        {
            if (string.IsNullOrWhiteSpace(taskId) || string.IsNullOrWhiteSpace(memberId)) return false;
            if (_reservations.TryGetValue(taskId, out var owner) && owner != memberId) return false;

            _reservations[taskId] = memberId;
            return true;
        }

        private static void CopyPriorities(WorkAssignmentProfile source, WorkAssignmentProfile destination)
        {
            for (var i = 0; i < 6; i++)
            {
                var jobType = (WorkJobType)i;
                destination.SetPriority(jobType, source.GetPriority(jobType));
            }
        }

        private static bool IsWorldSessionActive()
        {
            if (!GameManagerGateway.HasInstance) return false;
            var state = GameManagerGateway.Instance.CurrentState;
            return state is GameState.LoadingWorld or GameState.Playing or GameState.Paused;
        }

        private void NotifyChanged()
        {
            WorkStateChanged?.Invoke();
        }

        private readonly struct CandidateTask
        {
            public CandidateTask(WorkTaskDescriptor task, WorkPriorityLevel priority, float score)
            {
                Task = task;
                Priority = priority;
                Score = score;
            }

            public WorkTaskDescriptor Task { get; }
            public WorkPriorityLevel Priority { get; }
            public float Score { get; }
        }
    }
}
