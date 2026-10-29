// Cost guard for persistent door blockers: a 0.5 s tick (never per frame) keeps a HouseDoorRuntime only for houses
// within _doorRadiusMeters of a PLAYER-CONTROLLED unit, and pools the obstacle leases when a house leaves. Houses
// outside the radius have no obstacles and no hover triggers; their door state still lives in the registry.

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.Systems;

namespace Zombera.World.Interiors
{
    [DisallowMultipleComponent]
    public sealed class HouseDoorRuntimeService : MonoBehaviour
    {
        private const float TickSeconds = 0.5f;
        private const int MaxPooledObstacles = 256;

        [SerializeField] [Min(1f)] private float _doorRadiusMeters = 60f;

        private readonly Dictionary<int, HouseDoorRuntime> _runtimes = new(64);
        private readonly HashSet<int> _seenThisTick = new(64);
        private readonly List<int> _releaseBuffer = new(16);
        private readonly Stack<HouseDoorObstacle> _obstaclePool = new(64);
        private readonly List<Unit> _playerUnits = new(32);
        private readonly List<Unit> _squadUnits = new(32);
        private HouseHandle[] _houseBuffer = new HouseHandle[128];

        private Transform _poolRoot;
        private float _tickTimer;
        private bool _loggedActivation;
        private int _linkAgentTypeId = int.MinValue;

        private void OnEnable()
        {
            HouseRegistry.HouseRegistered += OnHouseRegistered;
            HouseRegistry.HouseUnregistered += OnHouseUnregistered;
            HouseWindowSightPortals.Register();
        }

        private void OnDisable()
        {
            HouseRegistry.HouseRegistered -= OnHouseRegistered;
            HouseRegistry.HouseUnregistered -= OnHouseUnregistered;
            HouseWindowSightPortals.Unregister();
            ReleaseEverything();
        }

        private void OnDestroy()
        {
            ReleaseEverything();
        }

        private void Update()
        {
            if (!IsWorldLive()) return;

            _tickTimer += Time.unscaledDeltaTime;
            if (_tickTimer < TickSeconds) return;
            _tickTimer = 0f;
            TickRuntimes();
        }

        private void TickRuntimes()
        {
            ReleaseStaleRuntimes();

            if (HouseRegistry.HouseCount == 0)
            {
                ReleaseAll();
                return;
            }

            CollectPlayerUnits();
            if (_playerUnits.Count == 0 && _squadUnits.Count == 0)
            {
                ReleaseAll();
                return;
            }

            _seenThisTick.Clear();
            for (var i = 0; i < _playerUnits.Count; i++) ActivateHousesNear(_playerUnits[i].transform.position);
            for (var i = 0; i < _squadUnits.Count; i++) ActivateHousesNear(_squadUnits[i].transform.position);
            ReleaseUnseen();
            LogActivationOnce();
        }

        private void CollectPlayerUnits()
        {
            _playerUnits.Clear();
            _squadUnits.Clear();
            var manager = UnitManager.Instance;
            if (manager == null) return;

            manager.GetUnitsByRole(UnitRole.Player, _playerUnits);
            manager.GetUnitsByRole(UnitRole.SquadMember, _squadUnits);
        }

        private void ActivateHousesNear(Vector3 position)
        {
            EnsureBuffer(Mathf.Max(16, HouseRegistry.HouseCount));
            var count = HouseRegistry.FindHousesNear(position, _doorRadiusMeters, _houseBuffer);
            for (var i = 0; i < count; i++)
            {
                var instance = _houseBuffer[i].Instance;
                if (instance == null || !HasGroundDoor(instance)) continue;

                var houseId = _houseBuffer[i].Id;
                if (!_seenThisTick.Add(houseId)) continue;

                if (_runtimes.TryGetValue(houseId, out var existing) && existing != null)
                {
                    if (ReferenceEquals(existing.Instance, instance)) continue;
                    ReleaseRuntime(houseId);
                }

                CreateRuntime(houseId, instance);
            }
        }

        private static bool HasGroundDoor(HouseInstance instance)
        {
            var doors = instance.Plan != null ? instance.Plan.doors : null;
            if (doors == null) return false;

            for (var i = 0; i < doors.Length; i++)
                if (doors[i] != null && doors[i].storey == 0)
                    return true;
            return false;
        }

        private void CreateRuntime(int houseId, HouseInstance instance)
        {
            var host = new GameObject("HouseDoorRuntime#" + houseId);
            host.transform.SetParent(transform, false);
            var runtime = host.AddComponent<HouseDoorRuntime>();
            if (!runtime.Initialize(houseId, instance, this))
            {
                Destroy(host);
                return;
            }

            _runtimes[houseId] = runtime;
        }

        /// <summary>A (re)registration can revive a house inside the radius; tick now instead of waiting 0.5 s.</summary>
        private void OnHouseRegistered(int houseId) => _tickTimer = TickSeconds;

        /// <summary>Drops a runtime the instant its house leaves, so a stale id can never own an obstacle.</summary>
        private void OnHouseUnregistered(int houseId)
        {
            _seenThisTick.Remove(houseId);
            ReleaseRuntime(houseId);
        }

        /// <summary>
        ///     Belt-and-braces guard for a re-register that produced a new instance under an unchanged id: the
        ///     runtime's cached instance would otherwise keep pointing at the unregistered house.
        /// </summary>
        private void ReleaseStaleRuntimes()
        {
            _releaseBuffer.Clear();
            foreach (var pair in _runtimes)
            {
                var runtime = pair.Value;
                if (runtime == null
                    || runtime.HouseId != pair.Key
                    || !HouseRegistry.TryGetHouse(pair.Key, out var house)
                    || !ReferenceEquals(house.Instance, runtime.Instance))
                    _releaseBuffer.Add(pair.Key);
            }

            for (var i = 0; i < _releaseBuffer.Count; i++) ReleaseRuntime(_releaseBuffer[i]);
        }

        private void ReleaseUnseen()
        {
            _releaseBuffer.Clear();
            foreach (var pair in _runtimes)
            {
                if (!_seenThisTick.Contains(pair.Key)) _releaseBuffer.Add(pair.Key);
            }

            for (var i = 0; i < _releaseBuffer.Count; i++) ReleaseRuntime(_releaseBuffer[i]);
        }

        private void ReleaseRuntime(int houseId)
        {
            if (!_runtimes.TryGetValue(houseId, out var runtime)) return;
            _runtimes.Remove(houseId);
            if (runtime == null) return;

            runtime.Release(this);
            Destroy(runtime.gameObject);
        }

        private void ReleaseAll()
        {
            _releaseBuffer.Clear();
            foreach (var pair in _runtimes) _releaseBuffer.Add(pair.Key);
            for (var i = 0; i < _releaseBuffer.Count; i++) ReleaseRuntime(_releaseBuffer[i]);
        }

        /// <summary>Releases every runtime and pooled lease; safe to call twice (OnDisable then OnDestroy).</summary>
        private void ReleaseEverything()
        {
            ReleaseAll();

            while (_obstaclePool.Count > 0)
            {
                var pooled = _obstaclePool.Pop();
                if (pooled != null) Destroy(pooled.gameObject);
            }

            if (_poolRoot != null)
            {
                Destroy(_poolRoot.gameObject);
                _poolRoot = null;
            }

            _tickTimer = 0f;
            _loggedActivation = false;
        }

        /// <summary>
        ///     Agent type the streaming tile bake bakes for; every door link must match it or the agent will not
        ///     traverse the link. Resolved once per service — the player units exist by the time a runtime is made.
        /// </summary>
        internal int ResolveLinkAgentTypeId()
        {
            if (_linkAgentTypeId != int.MinValue) return _linkAgentTypeId;

            var navMeshService = StreamingNavMeshTileService.ResolveRuntimeAuthority();
            _linkAgentTypeId = navMeshService != null ? navMeshService.PrimaryAgentTypeId : 0;
            return _linkAgentTypeId;
        }

        public HouseDoorObstacle RentObstacle()        {
            if (_obstaclePool.Count > 0)
            {
                var pooled = _obstaclePool.Pop();
                pooled.gameObject.SetActive(true);
                return pooled;
            }

            var host = new GameObject("HouseDoorObstacle");
            host.transform.SetParent(PoolRoot(), false);
            return host.AddComponent<HouseDoorObstacle>();
        }

        public void ReturnObstacle(HouseDoorObstacle lease)
        {
            if (lease == null) return;

            lease.Disable();
            if (_obstaclePool.Count >= MaxPooledObstacles)
            {
                Destroy(lease.gameObject);
                return;
            }

            _obstaclePool.Push(lease);
        }

        private Transform PoolRoot()
        {
            if (_poolRoot != null) return _poolRoot;

            var root = new GameObject("HouseDoorObstaclePool");
            root.transform.SetParent(transform, false);
            _poolRoot = root.transform;
            return _poolRoot;
        }

        private void EnsureBuffer(int needed)
        {
            if (_houseBuffer.Length >= needed) return;
            _houseBuffer = new HouseHandle[needed];
        }

        private static bool IsWorldLive()
        {
            if (!GameManager.HasInstance) return false;
            var state = GameManager.Instance.CurrentState;
            return state == GameState.Playing || state == GameState.Paused;
        }

        private void LogActivationOnce()
        {
            if (_loggedActivation || _runtimes.Count == 0) return;
            _loggedActivation = true;
            Debug.Log("[HouseDoorRuntimeService] active houses=" + _runtimes.Count + " radius=" + _doorRadiusMeters, this);
        }
    }
}
