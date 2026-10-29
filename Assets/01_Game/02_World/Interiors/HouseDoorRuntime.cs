// One live house's door runtime: a persistent NavMeshObstacle per GROUND-FLOOR door plus the binding of the
// chunk's own DoorController leaves, and the door's traversal link (HouseDoorRuntime.Links.cs). It owns no tick;
// HouseDoorRuntimeService creates and releases it by radius, and the registry's DoorChanged event drives the
// obstacle, the link and the leaf animation.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.BuildingSystem;
using Zombera.Interiors;

namespace Zombera.World.Interiors
{
    [DisallowMultipleComponent]
    public sealed partial class HouseDoorRuntime : MonoBehaviour
    {
        private const string BlockerNodeName = "DoorBlockerNode";

        private static readonly Dictionary<int, HouseDoorRuntime> ByHouseId = new(64);

        /// <summary>
        ///     One rented chunk's contribution: the DoorBlockers whose carve this runtime owns, plus any
        ///     DoorBlockerNode obstacle that had no wired DoorBlocker (the fallback for a missing reference).
        /// </summary>
        private sealed class BoundChunk
        {
            public GameObject Chunk;
            public readonly List<DoorBlocker> Blockers = new(8);
            public readonly List<ObstacleState> OrphanObstacles = new(4);
            public readonly List<int> DoorIndices = new(8);
            public int DisabledBlockers;
            public int BoundDoors;
        }

        private struct ObstacleState
        {
            public NavMeshObstacle Obstacle;
            public bool WasEnabled;
        }

        private readonly List<DoorController> _leafScan = new(16);
        private readonly List<DoorBlocker> _blockerScan = new(8);
        private readonly List<NavMeshObstacle> _obstacleScan = new(8);
        private readonly List<BoundChunk> _boundChunks = new(4);

        private HouseInstance _instance;
        private HouseDoorObstacle[] _obstacles;
        private DoorController[] _leaves;
        private int _houseId;
        private bool _subscribed;

        public int HouseId => _houseId;

        /// <summary>The registration this runtime was built for; a re-register can replace it under the same id.</summary>
        public HouseInstance Instance => _instance;

        /// <summary>True for the live runtime of a registered house.</summary>
        public static bool TryGet(int houseId, out HouseDoorRuntime runtime) =>
            ByHouseId.TryGetValue(houseId, out runtime) && runtime != null;

        /// <summary>
        ///     Binds a rented chunk to its house runtime. False when the house has no active runtime yet, so the
        ///     caller retries on its next tick instead of recording a chunk as bound that was never disabled.
        /// </summary>
        public static bool BindChunkFor(int houseId, GameObject chunk, out int disabled, out int bound)
        {
            disabled = 0;
            bound = 0;
            if (!TryGet(houseId, out var runtime)) return false;
            return runtime.BindChunk(chunk, out disabled, out bound);
        }

        /// <summary>True when this house's runtime already owns <paramref name="chunk"/>'s carve.</summary>
        public static bool IsChunkBound(int houseId, GameObject chunk) =>
            chunk != null && TryGet(houseId, out var runtime) && runtime.FindBoundChunk(chunk) != null;

        /// <summary>
        ///     Gives one returned chunk its own carving back and clears the runtime's record of it. Called by the
        ///     view on pool return: without this the runtime would still believe the chunk was bound and report a
        ///     successful no-op bind when that same pooled instance was rented again.
        /// </summary>
        public static void UnbindChunkFor(GameObject chunk)
        {
            if (chunk == null) return;

            foreach (var pair in ByHouseId)
            {
                var runtime = pair.Value;
                if (runtime != null) runtime.UnbindChunk(chunk);
            }
        }

        /// <summary>Idempotent: configures this instance from the registry's house instance.</summary>
        public bool Initialize(int houseId, HouseInstance instance, HouseDoorRuntimeService service)
        {
            if (service == null || instance == null || instance.Plan == null) return false;

            _houseId = houseId;
            _instance = instance;
            ByHouseId[houseId] = this;

            var doors = instance.Plan.doors;
            _obstacles = new HouseDoorObstacle[doors.Length];
            _leaves = new DoorController[doors.Length];
            InitializeDoorLinks(doors.Length, service.ResolveLinkAgentTypeId());
            for (var i = 0; i < doors.Length; i++) BindBlocker(i, doors[i], service);

            Subscribe();
            return true;
        }

        private void BindBlocker(int doorIndex, HouseDoorRecord door, HouseDoorRuntimeService service)
        {
            if (door == null || door.storey != 0) return;
            if (!_instance.TryGetDoorWorld(doorIndex, out var center, out _)) return;

            var open = HouseRegistry.IsDoorOpen(_houseId, doorIndex);
            ApplyDoorLink(doorIndex, open);

            var lease = service.RentObstacle();
            if (lease == null) return;

            lease.Configure(_houseId, doorIndex, center, _instance.Rotation, DoorSize(door), open);
            _obstacles[doorIndex] = lease;
        }

        private Vector3 DoorSize(HouseDoorRecord door)
        {
            var along = Mathf.Max(0.4f, _instance.Plan.cellSize * 0.85f);
            return door.vertical ? new Vector3(0.28f, 2.15f, along) : new Vector3(along, 2.15f, 0.28f);
        }

        /// <summary>
        ///     Binds every ground-floor leaf this chunk contains and disables the chunk's own carving blockers.
        ///     Every chunk is tracked separately: a two-storey house binds more than one chunk and binding the
        ///     second one must not restore the first one's carve.
        /// </summary>
        public bool BindChunk(GameObject chunk, out int disabled, out int bound)
        {
            disabled = 0;
            bound = 0;
            if (chunk == null || _instance == null || _instance.Plan == null) return false;

            var existing = FindBoundChunk(chunk);
            if (existing != null)
            {
                disabled = existing.DisabledBlockers;
                bound = existing.BoundDoors;
                return true;
            }

            var lease = new BoundChunk { Chunk = chunk };
            _boundChunks.Add(lease);
            lease.DisabledBlockers = DisableChunkBlockers(chunk, lease);
            lease.BoundDoors = BindLeaves(chunk, lease);

            disabled = lease.DisabledBlockers;
            bound = lease.BoundDoors;
            return true;
        }

        private BoundChunk FindBoundChunk(GameObject chunk)
        {
            for (var i = 0; i < _boundChunks.Count; i++)
                if (_boundChunks[i].Chunk == chunk) return _boundChunks[i];
            return null;
        }

        private int BindLeaves(GameObject chunk, BoundChunk lease)
        {
            _leafScan.Clear();
            chunk.GetComponentsInChildren(true, _leafScan);

            var plan = _instance.Plan;
            for (var i = 0; i < plan.doors.Length; i++)
            {
                var door = plan.doors[i];
                if (door == null || door.storey != 0) continue;

                var leaf = ResolveLeaf(plan, door, i, chunk.transform);
                if (leaf == null) continue;

                _leaves[i] = leaf;
                lease.DoorIndices.Add(i);
                leaf.SetOpenImmediate(HouseRegistry.IsDoorOpen(_houseId, i));
                HouseRegistry.SetDoorLocked(_houseId, i, leaf.IsLocked);
                AttachHoverRenderer(i, leaf);
            }

            return lease.DoorIndices.Count;
        }

        public void UnbindChunk(GameObject chunk)
        {
            var index = IndexOfBoundChunk(chunk);
            if (index < 0) return;

            Restore(_boundChunks[index]);
            _boundChunks.RemoveAt(index);
        }

        /// <summary>Restores every rented chunk and forgets all leaf bindings.</summary>
        public void UnbindChunk()
        {
            for (var i = 0; i < _boundChunks.Count; i++) Restore(_boundChunks[i]);
            _boundChunks.Clear();

            if (_leaves == null) return;
            for (var i = 0; i < _leaves.Length; i++) _leaves[i] = null;
        }

        private int IndexOfBoundChunk(GameObject chunk)
        {
            for (var i = 0; i < _boundChunks.Count; i++)
                if (_boundChunks[i].Chunk == chunk) return i;
            return -1;
        }

        private void Restore(BoundChunk lease)
        {
            for (var i = 0; i < lease.Blockers.Count; i++)
                if (lease.Blockers[i] != null) lease.Blockers[i].SetManagedExternally(false);

            for (var i = 0; i < lease.OrphanObstacles.Count; i++)
            {
                var state = lease.OrphanObstacles[i];
                if (state.Obstacle != null) state.Obstacle.enabled = state.WasEnabled;
            }

            if (_leaves == null) return;
            for (var i = 0; i < lease.DoorIndices.Count; i++)
            {
                var index = lease.DoorIndices[i];
                if (index >= 0 && index < _leaves.Length) _leaves[index] = null;
            }
        }

        private DoorController ResolveLeaf(HousePlanData plan, HouseDoorRecord door, int index, Transform chunk)
        {
            if (!string.IsNullOrEmpty(door.controllerPath))
            {
                var direct = chunk.Find(door.controllerPath);
                if (direct != null && direct.TryGetComponent(out DoorController exact)) return exact;
            }

            _instance.TryGetDoorWorld(index, out var center, out _);
            center.y = 0f;
            DoorController best = null;
            var bestDistance = plan.cellSize * plan.cellSize;
            for (var i = 0; i < _leafScan.Count; i++)
            {
                var candidate = _leafScan[i];
                if (candidate == null) continue;

                var delta = candidate.transform.position - center;
                delta.y = 0f;
                var distance = delta.sqrMagnitude;
                if (distance > bestDistance) continue;

                bestDistance = distance;
                best = candidate;
            }

            return best;
        }

        /// <summary>
        ///     Disables every blocker this chunk owns. The DoorBlocker pass is the normal path; the second pass is
        ///     the fallback for a DoorBlockerNode whose DoorBlocker reference (or whose obstacle field) is missing,
        ///     which otherwise leaves the doorway carved while the chunk is rented.
        /// </summary>
        private int DisableChunkBlockers(GameObject chunk, BoundChunk lease)
        {
            var disabled = 0;
            _blockerScan.Clear();
            chunk.GetComponentsInChildren(true, _blockerScan);
            for (var i = 0; i < _blockerScan.Count; i++)
            {
                var blocker = _blockerScan[i];
                if (blocker == null) continue;

                blocker.SetManagedExternally(true);
                lease.Blockers.Add(blocker);
                disabled++;
            }

            _obstacleScan.Clear();
            chunk.GetComponentsInChildren(true, _obstacleScan);
            for (var i = 0; i < _obstacleScan.Count; i++)
            {
                var obstacle = _obstacleScan[i];
                if (obstacle == null || !obstacle.enabled) continue;
                if (obstacle.gameObject.name != BlockerNodeName) continue;

                lease.OrphanObstacles.Add(new ObstacleState { Obstacle = obstacle, WasEnabled = obstacle.enabled });
                obstacle.enabled = false;
                disabled++;
            }

            return disabled;
        }

        private void AttachHoverRenderer(int doorIndex, DoorController leaf)
        {
            if (_obstacles == null || doorIndex >= _obstacles.Length) return;

            var lease = _obstacles[doorIndex];
            if (lease == null) return;

            var renderer = leaf.GetComponentInChildren<Renderer>(true);
            lease.SetLeafRenderer(renderer);
        }

        private void Subscribe()
        {
            if (_subscribed) return;
            HouseRegistry.DoorChanged += OnDoorChanged;
            _subscribed = true;
        }

        private void OnDoorChanged(int houseId, int doorIndex, bool open)
        {
            if (houseId != _houseId) return;

            if (_obstacles != null && doorIndex >= 0 && doorIndex < _obstacles.Length)
                _obstacles[doorIndex]?.SetOpen(open);

            ApplyDoorLink(doorIndex, open);

            if (_leaves == null || doorIndex < 0 || doorIndex >= _leaves.Length) return;
            var leaf = _leaves[doorIndex];
            if (leaf == null || leaf.IsOpen == open) return;

            if (open) leaf.Open();
            else leaf.Close();
        }

        /// <summary>Returns every rented obstacle and unsubscribes; the service destroys the GameObject.</summary>
        public void Release(HouseDoorRuntimeService service)
        {
            if (_subscribed)
            {
                HouseRegistry.DoorChanged -= OnDoorChanged;
                _subscribed = false;
            }

            ByHouseId.Remove(_houseId);
            RemoveAllDoorLinks();
            if (_obstacles != null)
            {
                for (var i = 0; i < _obstacles.Length; i++)
                {
                    if (_obstacles[i] != null) service.ReturnObstacle(_obstacles[i]);
                    _obstacles[i] = null;
                }
            }

            UnbindChunk();
            _instance = null;
            _houseId = 0;
        }
    }
}
