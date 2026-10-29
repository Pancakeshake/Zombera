#region

using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;

#endregion

// ReSharper disable Unity.PerformanceCriticalCodeNullComparison

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Sits on the same GameObject as a door wall root.
    ///     Watches the door leaf open/closed state and toggles a NavMeshObstacle (carve mode)
    ///     on the child "DoorBlockerNode".
    ///     When the door is CLOSED the obstacle carves a hole in the NavMesh so agents
    ///     cannot path through. When OPEN the obstacle is disabled and the NavMesh fills
    ///     back in — agents walk through naturally with no warp.
    ///     The obstacle must be on a NON-rotating child, never on the door leaf itself.
    /// </summary>
    /// <remarks>
    ///     The state arrives by EVENT (<see cref="DoorController.OpenStateChanged" />), not by polling
    ///     <c>DoorController.IsOpen</c> every frame. A streamed city holds hundreds of doors; a per-door
    ///     Update in each of them is a cost that buys nothing, because a door only changes state when a
    ///     player or a zombie interacts with it. The one-shot sync in <see cref="OnEnable" /> covers the
    ///     case where the door was already open before this component was enabled.
    /// </remarks>
    public class DoorBlocker : MonoBehaviour
    {
        [Tooltip("NavMeshObstacle on the DoorBlockerNode child (assign in Inspector).")]
        [FormerlySerializedAs("_obstacle")]
        [SerializeField]
        private NavMeshObstacle obstacle;

        [Tooltip("Door leaf controller, normally on a child of the door wall. Optional — resolved on Awake.")]
        [SerializeField]
        private DoorController doorLeaf;

        private bool _subscribed;
        private bool _externallyManaged;

        /// <summary>
        ///     Hands the carve to the persistent per-house door blocker. While managed, this leaf's own
        ///     <c>DoorBlockerNode</c> obstacle stays disabled so two obstacles never carve the same doorway.
        /// </summary>
        public void SetManagedExternally(bool managed)
        {
            _externallyManaged = managed;
            if (managed)
            {
                Unsubscribe();
                if (obstacle != null) obstacle.enabled = false;
                return;
            }

            Subscribe();
            SyncObstacle();
        }

        private void Awake()
        {
            if (doorLeaf == null) doorLeaf = GetComponentInChildren<DoorController>(true);
        }

        private void OnEnable()
        {
            Subscribe();
            SyncObstacle();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void Subscribe()
        {
            if (_subscribed || doorLeaf == null) return;

            doorLeaf.OpenStateChanged += HandleOpenStateChanged;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_subscribed) return;

            if (doorLeaf != null) doorLeaf.OpenStateChanged -= HandleOpenStateChanged;
            _subscribed = false;
        }

        private void HandleOpenStateChanged(bool isOpen)
        {
            Apply(isOpen);
        }

        /// <summary>
        ///     Seeds the obstacle from the door's current state. With NO leaf resolved the door is treated as
        ///     closed — blocking is the safe default, because the alternative is a door that silently stops
        ///     keeping agents out.
        /// </summary>
        private void SyncObstacle()
        {
            if (_externallyManaged) return;
            Apply(doorLeaf != null && doorLeaf.IsOpen);
        }

        private void Apply(bool isOpen)
        {
            if (_externallyManaged || !obstacle) return;

            var shouldBlock = !isOpen;
            if (obstacle.enabled != shouldBlock)
                obstacle.enabled = shouldBlock;
        }
    }
}
