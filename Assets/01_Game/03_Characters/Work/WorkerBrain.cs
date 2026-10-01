using UnityEngine;
using UnityEngine.AI;
using Zombera.BaseBuilding;
using Zombera.Inventory;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    /// <summary>
    ///     Per-squad-member autonomous worker that requests tasks from <see cref="WorkManager" />.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class WorkerBrain : MonoBehaviour
    {
        [SerializeField] private SquadMember squadMember;
        [SerializeField] private WorkerAI workerAI;
        [SerializeField] private NavMeshAgent navAgent;
        [SerializeField] [Min(0.25f)] private float pollIntervalSeconds = 0.75f;

        /// <summary>
        ///     How often an in-progress task is re-checked ("is the job still there, has the worker arrived").
        ///     It is a slow question, so it does not need the frame rate. See <see cref="SimulationLod" />: this is
        ///     the BASE interval and is stretched further for a worker far from the player.
        /// </summary>
        [SerializeField] [Min(0.05f)] private float monitorIntervalSeconds = 0.2f;

        [SerializeField] [Min(0.5f)] private float interactionRange = 2.2f;

        private WorkTaskDescriptor _activeTask;
        private float _pollTimer;
        private float _monitorTimer;
        private string _memberId = string.Empty;

        // Cached resolutions of the active task's target. Both providers find their target with a scene-wide
        // FindObjectsByType, and monitoring used to call that EVERY FRAME PER WORKER - measured as the dominant
        // cost of this component. The reference is stable for the life of a task, so it is resolved once and
        // re-resolved only when it goes null (destroyed) or the task changes.
        private LootContainer _lootTarget;
        private ConstructionJob _buildTarget;
    }
}
