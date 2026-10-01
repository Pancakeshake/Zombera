using UnityEngine;
using UnityEngine.AI;
using Zombera.BaseBuilding;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Debugging;
using Zombera.Inventory.Crafting;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkerBrain
    {
        private void ExecuteBuildingTask(WorkTaskDescriptor task)
        {
            var job = BuildingWorkTaskProvider.ResolveJob(task);
            if (job == null)
            {
                WorkManager.Instance?.CompleteTask(_memberId, task.taskId, failed: true);
                _activeTask = default;
                return;
            }

            if (workerAI == null) workerAI = GetComponent<WorkerAI>();
            if (workerAI == null) workerAI = gameObject.AddComponent<WorkerAI>();

            _buildTarget = job;
            workerAI.AssignJob(job);
        }

        private void ExecuteLootTask(WorkTaskDescriptor task)
        {
            var container = LootWorkTaskProvider.ResolveContainer(task);
            if (container == null)
            {
                WorkManager.Instance?.CompleteTask(_memberId, task.taskId, failed: true);
                _activeTask = default;
                return;
            }

            _lootTarget = container;
            MoveTowards(container.transform.position);
        }

        private void ExecuteCraftingTask(WorkTaskDescriptor task)
        {
            var entry = CraftingWorkTaskProvider.ResolveEntry(task);
            if (entry == null)
            {
                WorkManager.Instance?.CompleteTask(_memberId, task.taskId, failed: true);
                _activeTask = default;
                return;
            }

            var unit = squadMember.Unit;
            if (unit != null && string.IsNullOrWhiteSpace(entry.crafterUnitId))
                entry.crafterUnitId = unit.UnitId;

            if (task.worldPosition != Vector3.zero)
                MoveTowards(task.worldPosition);
        }

        private void MonitorActiveTask()
        {
            if (!_activeTask.IsValid)
            {
                ReleaseActiveTask();
                return;
            }

            switch (_activeTask.jobType)
            {
                case WorkJobType.Building:
                    MonitorBuildingTask();
                    break;
                case WorkJobType.Looting:
                    MonitorLootTask();
                    break;
                case WorkJobType.Crafting:
                    MonitorCraftingTask();
                    break;
            }
        }

        private void MonitorBuildingTask()
        {
            using var scope = PerfTrace.Measure("Work: monitor building", this, log: false);

            if (_buildTarget == null) _buildTarget = BuildingWorkTaskProvider.ResolveJob(_activeTask);

            if (_buildTarget != null && !_buildTarget.IsCompleted) return;

            workerAI?.ClearJob();
            CompleteActiveTask();
        }

        private void MonitorLootTask()
        {
            using var scope = PerfTrace.Measure("Work: monitor loot", this, log: false);

            if (_lootTarget == null) _lootTarget = LootWorkTaskProvider.ResolveContainer(_activeTask);

            var container = _lootTarget;
            if (container == null || !container.HasLootRemaining())
            {
                StopNavigation();
                CompleteActiveTask();
                return;
            }

            var targetPosition = container.transform.position;
            if (!IsWithinRange(targetPosition))
            {
                MoveTowards(targetPosition);
                return;
            }

            StopNavigation();
            container.OpenContainer();

            var inventory = squadMember.Unit?.Inventory;
            if (inventory != null) container.TransferAllTo(inventory);

            if (!container.HasLootRemaining()) CompleteActiveTask();
        }

        private void MonitorCraftingTask()
        {
            using var scope = PerfTrace.Measure("Work: monitor crafting", this, log: false);

            var entry = CraftingWorkTaskProvider.ResolveEntry(_activeTask);
            if (entry == null
                || entry.status is CraftingStatus.Complete or CraftingStatus.Failed or CraftingStatus.Cancelled)
            {
                StopNavigation();
                CompleteActiveTask();
                return;
            }

            if (_activeTask.worldPosition != Vector3.zero && !IsWithinRange(_activeTask.worldPosition))
            {
                MoveTowards(_activeTask.worldPosition);
                return;
            }

            StopNavigation();
        }

        /// <summary>
        ///     Finishes the active task and drops everything cached against it, so the next task never inherits a
        ///     stale container or job reference.
        /// </summary>
        private void CompleteActiveTask()
        {
            WorkManager.Instance?.CompleteTask(_memberId, _activeTask.taskId);
            ClearResolvedTargets();
            _activeTask = default;
            _monitorTimer = 0f;
        }

        /// <summary>
        ///     Drops the cached task targets. Both are found by a scene-wide <c>FindObjectsByType</c>, so they are
        ///     resolved once per task and reused; re-resolving them every frame was this component's dominant cost.
        /// </summary>
        private void ClearResolvedTargets()
        {
            _lootTarget = null;
            _buildTarget = null;
        }

        private void MoveTowards(Vector3 destination)
        {
            // Prefer the unit's central movement path so workers don't bypass UnitController.
            var controller = squadMember != null && squadMember.Unit != null ? squadMember.Unit.Controller : null;
            if (controller != null)
            {
                controller.MoveTo(destination);
                return;
            }

            if (navAgent == null) navAgent = GetComponent<NavMeshAgent>();
            if (navAgent == null || !navAgent.isOnNavMesh) return;

            navAgent.isStopped = false;
            navAgent.SetDestination(destination);
        }

        private void StopNavigation()
        {
            var controller = squadMember != null && squadMember.Unit != null ? squadMember.Unit.Controller : null;
            if (controller != null)
            {
                controller.Stop();
                return;
            }

            if (navAgent != null && navAgent.isOnNavMesh) navAgent.isStopped = true;
        }

        private bool IsWithinRange(Vector3 targetPosition)
        {
            return Vector3.Distance(transform.position, targetPosition) <= interactionRange;
        }

        private void ReleaseActiveTask()
        {
            if (!_activeTask.IsValid) return;

            workerAI?.ClearJob();
            StopNavigation();
            CompleteActiveTask();
        }

        private static bool IsWorldSessionActive()
        {
            return WorldSessionGate.IsWorldSessionActive;
        }
    }
}
