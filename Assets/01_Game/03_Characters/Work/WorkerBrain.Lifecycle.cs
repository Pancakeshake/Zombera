using UnityEngine;
using UnityEngine.AI;
using Zombera.BaseBuilding;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Core.Simulation;
using Zombera.Debugging;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkerBrain
    {
        private void Awake()
        {
            if (squadMember == null) squadMember = GetComponent<SquadMember>();
            if (workerAI == null) workerAI = GetComponent<WorkerAI>();
            if (navAgent == null) navAgent = GetComponent<NavMeshAgent>();
        }

        private void OnEnable()
        {
            if (squadMember != null)
            {
                squadMember.RefreshReferences();
                _memberId = squadMember.MemberId;
            }

            CoreEventBus.Instance?.Subscribe<SquadCommandIssuedEvent>(OnSquadCommandIssued);

            if (WorkManager.Instance != null)
                WorkManager.Instance.WorkStateChanged += OnWorkStateChanged;
        }

        private void OnDisable()
        {
            CoreEventBus.Instance?.Unsubscribe<SquadCommandIssuedEvent>(OnSquadCommandIssued);

            if (WorkManager.Instance != null)
                WorkManager.Instance.WorkStateChanged -= OnWorkStateChanged;

            ReleaseActiveTask();
        }

        private void OnWorkStateChanged()
        {
            if (!_activeTask.IsValid) _pollTimer = 0f;
            _monitorTimer = 0f;
        }

        private void Update()
        {
            if (!PassesActivationGate()) return;

            if (_activeTask.IsValid)
            {
                _monitorTimer -= Time.deltaTime;
                if (_monitorTimer > 0f) return;
                _monitorTimer = ResolveMonitorInterval();
                MonitorActiveTask();
                return;
            }

            _pollTimer -= Time.deltaTime;
            if (_pollTimer > 0f) return;
            _pollTimer = ResolvePollInterval();

            TryAcquireTask();
        }

        /// <summary>
        ///     The per-frame guard. Split out of <see cref="Update" /> so it can be profiled on its own: it runs
        ///     for every worker on every frame, so a cost hiding among the null checks is paid once per worker per
        ///     frame and would otherwise be indistinguishable from the task work next to it.
        /// </summary>
        private bool PassesActivationGate()
        {
            using var scope = PerfTrace.Measure("Work: activation gate", this, log: false);

            if (!IsWorldSessionActive() || squadMember == null || !squadMember.IsAvailableForOrders()) return false;

            return ShouldRunAutonomousWork();
        }

        private float ResolvePollInterval()
        {
            return WorkManager.Instance != null
                ? WorkManager.Instance.FallbackPollIntervalSeconds
                : pollIntervalSeconds;
        }

        /// <summary>
        ///     Base monitor interval, stretched by distance from the player. A worker in view is checked at the
        ///     full rate; one across the map is checked <see cref="SimulationLod.FarScale" /> times less often and
        ///     still finishes the same task, just with a coarser reaction time nobody can see.
        /// </summary>
        private float ResolveMonitorInterval()
        {
            return monitorIntervalSeconds * SimulationLod.CadenceScale(transform.position);
        }

        private bool ShouldRunAutonomousWork()
        {
            if (squadMember.CurrentState is SquadUnitState.Attacking or SquadUnitState.Moving or SquadUnitState.Following)
                return false;

            return squadMember.CurrentState == SquadUnitState.Idle;
        }

        private void OnSquadCommandIssued(SquadCommandIssuedEvent evt)
        {
            if (evt.CommandType == SquadCommandType.Move
                || evt.CommandType == SquadCommandType.Attack
                || evt.CommandType == SquadCommandType.HoldPosition
                || evt.CommandType == SquadCommandType.Defend)
            {
                ReleaseActiveTask();
            }
        }

        private void TryAcquireTask()
        {
            using var scope = PerfTrace.Measure("Work: acquire task", this, log: false);

            var manager = WorkManager.Instance;
            if (manager == null) return;

            if (!manager.TryAssignNextTask(squadMember, out var task) || !task.IsValid) return;

            _activeTask = task;
            ClearResolvedTargets();
            _monitorTimer = 0f;
            manager.MarkTaskInProgress(_memberId);

            switch (task.jobType)
            {
                case WorkJobType.Building:
                    ExecuteBuildingTask(task);
                    break;
                case WorkJobType.Looting:
                    ExecuteLootTask(task);
                    break;
                case WorkJobType.Crafting:
                    ExecuteCraftingTask(task);
                    break;
                default:
                    manager.CompleteTask(_memberId, task.taskId, failed: true);
                    _activeTask = default;
                    break;
            }
        }
    }
}
