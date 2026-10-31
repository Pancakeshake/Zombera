// House spawn half of PlayerSpawner: asks the pure HouseSpawnPicker for a ground-floor room cell in a nearby house,
// validates the cell against the NavMesh and the house footprint, and caches ONLY a successful pose so the
// provisional and the final player agree. A failed attempt is never cached - the NavMesh tile may not have
// streamed in yet, so SpawnPlayer retries it.

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.World;

namespace Zombera.Characters
{
    public sealed partial class PlayerSpawner : MonoBehaviour
    {
        private const float HousePoseMaxXZOffset = 0.75f;
        private const float HousePoseContainmentMargin = -0.2f;
        private const float HouseSpawnReseatToleranceXZ = 0.5f;

        [Header("House spawn")]
        [Tooltip("Spawns a new-game player inside a house room instead of on the street.")]
        [SerializeField]
        private bool _spawnInHouse = true;

        [Tooltip("Radius (m) around the resolved spawn centre searched for houses.")]
        [SerializeField]
        [Min(0f)]
        private float _houseSearchRadius = 120f;

        [Tooltip("How many nearby houses the picker may consider.")]
        [SerializeField]
        [Min(1)]
        private int _houseMaxCandidates = 8;

        [Tooltip("NavMesh sample radius (m) used to validate a room cell centre.")]
        [SerializeField]
        [Min(0.1f)]
        private float _houseNavMeshSnapRadius = 1f;

        [Tooltip("How long (real seconds) the final spawn waits for the runtime NavMesh before it gives up.")]
        [SerializeField]
        [Min(0f)]
        private float _houseSpawnReadyWaitSeconds = 30f;

        private enum HouseSpawnFailure
        {
            None,
            NoHouses,
            NoPlan,
            NoNavMesh,
            RuntimeNavMeshNotReady,
        }

        private readonly List<HouseInstance> _houseInstances = new(32);
        private readonly List<HouseSpawnPose> _housePoses = new(8);
        private HouseHandle[] _houseSearchBuffer = Array.Empty<HouseHandle>();
        private HouseSpawnFailure _houseSpawnFailure;
        private int _houseRegistryCountAtFailure;
        private bool _hasHouseSpawnPose;
        private bool _loggedHouseSpawnFallback;
        private bool _loggedHouseSpawnReseat;
        private bool _houseSpawnRetryPending;
        private bool _houseSpawnRetryStarted;
        private bool _playerHomeClaimed;
        private Vector3 _houseSpawnPosition;
        private Vector3 _houseSpawnRetryCentre;
        private Quaternion _houseSpawnRotation;

        /// <summary>
        ///     The player-spawn position: a validated house room near ResolveMainSpawnPosition when one exists,
        ///     otherwise that centre unchanged. A NaN "waiting" centre passes straight through. A provisional
        ///     attempt (<paramref name="isFinalSpawn" /> false) requires <see cref="RuntimeNavMeshReadiness.Ready" />
        ///     and never consults the tile stream: that catalog is not serialized in World.unity and appears only
        ///     late, so its absence cannot be read as "no stream to wait for". The final attempt may instead ask for
        ///     a bounded retry once the runtime NavMesh is ready.
        /// </summary>
        private Vector3 ResolveHouseAwareSpawnPosition(bool isFinalSpawn = false)
        {
            var basePosition = ResolveMainSpawnPosition();
            if (!IsResolvableSpawnPosition(basePosition)) return basePosition;
            return TryResolveHouseSpawnPose(basePosition, isFinalSpawn, out var housePosition, out _)
                ? housePosition
                : basePosition;
        }

        /// <summary>
        ///     The cached house pose when one was resolved this session, otherwise a fresh pick around
        ///     <paramref name="centre" />. Never caches a failure.
        /// </summary>
        private bool TryResolveHouseSpawnPose(
            Vector3 centre,
            bool isFinalSpawn,
            out Vector3 position,
            out Quaternion rotation)
        {
            if (_hasHouseSpawnPose)
            {
                position = _houseSpawnPosition;
                rotation = _houseSpawnRotation;
                return true;
            }

            position = default;
            rotation = default;
            _houseSpawnFailure = HouseSpawnFailure.None;

            // Ready first: the stream lookup runs FindObjectsByType and is only consulted when the gate uses it.
            var runtimeNavMeshReady = RuntimeNavMeshReadiness.Ready;
            var needsStreamLookup =
                _spawnInHouse && !isLoadingSaveSession && isFinalSpawn && !runtimeNavMeshReady;
            var decision = HouseSpawnNavMeshGate.Decide(
                _spawnInHouse,
                isLoadingSaveSession,
                isFinalSpawn,
                needsStreamLookup && IsStreamedWorldForHouseSpawn(),
                runtimeNavMeshReady);

            if (decision == HouseSpawnPickDecision.Skip) return false;

            if (decision != HouseSpawnPickDecision.Pick)
            {
                _houseSpawnFailure = HouseSpawnFailure.RuntimeNavMeshNotReady;
                if (decision == HouseSpawnPickDecision.RetryWhenReady)
                {
                    _houseSpawnRetryPending = true;
                    _houseSpawnRetryCentre = centre;
                }

                return false;
            }

            var houses = GatherHousesNear(centre);
            if (houses.Count == 0)
            {
                _houseSpawnFailure = HouseSpawnFailure.NoHouses;
                _houseRegistryCountAtFailure = HouseRegistry.HouseCount;
                return false;
            }

            var request = new HouseSpawnRequest
            {
                centre = centre,
                searchRadius = Mathf.Max(0f, _houseSearchRadius),
                worldSeed = unchecked((uint)ProceduralWorldSession.WorldSeed),
                maxCandidates = Mathf.Max(1, _houseMaxCandidates),
            };

            if (HouseSpawnPicker.Pick(houses, request, _housePoses) == 0)
            {
                _houseSpawnFailure = HouseSpawnFailure.NoPlan;
                return false;
            }

            for (var i = 0; i < _housePoses.Count; i++)
            {
                var pose = _housePoses[i];
                if (!TryAcceptHousePose(pose, out position)) continue;

                _houseSpawnRotation = YawToRotation(pose.yawDegrees);
                _houseSpawnPosition = position;
                _hasHouseSpawnPose = true;
                _houseSpawnFailure = HouseSpawnFailure.None;
                rotation = _houseSpawnRotation;
                LogHouseSpawnChosen(pose, position);
                return true;
            }

            _houseSpawnFailure = HouseSpawnFailure.NoNavMesh;
            return false;
        }

        /// <summary>
        ///     A streamed world is one whose manager says so, or one that already carries a tile stream. No manager
        ///     and no stream in the scene is the only "no stream ever" case.
        /// </summary>
        private bool IsStreamedWorldForHouseSpawn()
        {
            var worldManager = ResolveWorldManagerForSpawnOrder();
            if (worldManager != null && worldManager.UseProceduralStreamingWorld) return true;
            return SpawnPointSelector.HasTileStreamInScene(gameObject.scene);
        }

        private List<HouseInstance> GatherHousesNear(Vector3 centre)
        {
            _houseInstances.Clear();
            if (HouseRegistry.HouseCount == 0) return _houseInstances;

            var needed = Mathf.Max(16, HouseRegistry.HouseCount);
            if (_houseSearchBuffer.Length < needed) _houseSearchBuffer = new HouseHandle[needed];

            var count = HouseRegistry.FindHousesNear(centre, Mathf.Max(0f, _houseSearchRadius), _houseSearchBuffer);
            for (var i = 0; i < count; i++)
            {
                var instance = _houseSearchBuffer[i].Instance;
                if (instance != null) _houseInstances.Add(instance);
            }

            return _houseInstances;
        }

        private bool TryAcceptHousePose(in HouseSpawnPose pose, out Vector3 position)
        {
            position = default;
            if (!NavMesh.SamplePosition(pose.position, out var hit, _houseNavMeshSnapRadius, NavMesh.AllAreas))
                return false;

            var dx = hit.position.x - pose.position.x;
            var dz = hit.position.z - pose.position.z;
            if (dx * dx + dz * dz > HousePoseMaxXZOffset * HousePoseMaxXZOffset) return false;

            var house = FindHouse(pose.houseId);
            if (house == null) return false;
            if (!house.ContainsWorld(hit.position, HousePoseContainmentMargin, out _)) return false;

            position = hit.position;
            ClaimPlayerHome(pose.houseId);
            return true;
        }

        /// <summary>
        ///     Marks the accepted house as the player's home once per session. A loaded save keeps the home it
        ///     restored through <see cref="HouseRegistry.SetPendingPlayerHome" /> and is never reassigned.
        /// </summary>
        private void ClaimPlayerHome(int houseId)
        {
            if (_playerHomeClaimed || isLoadingSaveSession) return;

            _playerHomeClaimed = true;
            if (HouseRegistry.TryGetPlayerHome(out _)) return;

            HouseRegistry.SetOwner(houseId, HouseOwner.Player);
            LogPlayerHomeChosen(houseId);
        }

        private void LogPlayerHomeChosen(int houseId)
        {
            var house = FindHouse(houseId);
            var houseName = house != null && !string.IsNullOrEmpty(house.ArchetypeKey)
                ? house.ArchetypeKey
                : "house";
            Debug.Log(
                "[PlayerSpawner] player home = " + houseName + " id=" + houseId +
                " key=" + HouseRegistry.GetHouseSaveKey(houseId), this);
        }

        private HouseInstance FindHouse(int houseId)
        {
            for (var i = 0; i < _houseInstances.Count; i++)
            {
                var house = _houseInstances[i];
                if (house != null && house.Id == houseId) return house;
            }

            return null;
        }

        private static Quaternion YawToRotation(float yawDegrees)
        {
            var half = yawDegrees * Mathf.Deg2Rad * 0.5f;
            return new Quaternion(0f, Mathf.Sin(half), 0f, Mathf.Cos(half));
        }

        private bool IsHouseSpawnPosition(Vector3 position)
        {
            if (!_hasHouseSpawnPose) return false;
            var dx = position.x - _houseSpawnPosition.x;
            var dz = position.z - _houseSpawnPosition.z;
            return dx * dx + dz * dz <= 1e-4f;
        }

        private Quaternion ResolveSpawnRotation(Vector3 position) =>
            IsHouseSpawnPosition(position)
                ? _houseSpawnRotation
                : spawnPoint != null
                    ? spawnPoint.rotation
                    : Quaternion.identity;

        private void LogHouseSpawnChosen(in HouseSpawnPose pose, Vector3 position)
        {
            var house = FindHouse(pose.houseId);
            var archetype = house != null && !string.IsNullOrEmpty(house.ArchetypeKey)
                ? house.ArchetypeKey
                : "house";
            var rooms = house?.Plan?.rooms;
            var roomName = rooms != null && pose.room >= 0 && pose.room < rooms.Length
                ? rooms[pose.room]?.name
                : null;

            Debug.Log(
                "[PlayerSpawner] house spawn: " + archetype + " room=" + (roomName ?? pose.room.ToString()) +
                " pos=" + position.ToString("F2") + " yaw=" + pose.yawDegrees.ToString("0.#"), this);
        }

        /// <summary>Final-path only: one fallback line per session, never from the provisional resolution.</summary>
        private void LogHouseSpawnFallbackOnce()
        {
            if (_loggedHouseSpawnFallback || _hasHouseSpawnPose || _houseSpawnRetryPending) return;
            if (_houseSpawnFailure == HouseSpawnFailure.None) return;

            _loggedHouseSpawnFallback = true;
            Debug.Log(
                "[PlayerSpawner] house spawn unavailable (" + DescribeHouseSpawnFailure() +
                ") - using the existing spawn logic.", this);
        }

        /// <summary>
        ///     Starts the one retry that waits for the runtime NavMesh when the final pick could not run yet.
        ///     Started after the player has been seated, so the fallback is visible while the retry waits.
        /// </summary>
        private void StartHouseSpawnRetryIfPending(GameObject player)
        {
            if (!_houseSpawnRetryPending || _houseSpawnRetryStarted || player == null) return;
            if (isLoadingSaveSession) return;

            _houseSpawnRetryStarted = true;
            StartCoroutine(RetryHouseSpawnWhenReady(player));
        }

        private IEnumerator RetryHouseSpawnWhenReady(GameObject player)
        {
            var startedAt = Time.realtimeSinceStartup;
            while (HouseSpawnNavMeshGate.ShouldKeepWaiting(
                       Time.realtimeSinceStartup - startedAt,
                       _houseSpawnReadyWaitSeconds,
                       RuntimeNavMeshReadiness.Ready,
                       player != null))
            {
                yield return new WaitForSecondsRealtime(0.25f);
            }

            _houseSpawnRetryPending = false;
            if (_hasHouseSpawnPose || player == null || isLoadingSaveSession) yield break;

            if (!RuntimeNavMeshReadiness.Ready)
            {
                LogHouseSpawnRetryGaveUp("timeout");
                yield break;
            }

            if (!TryResolveHouseSpawnPose(_houseSpawnRetryCentre, isFinalSpawn: true, out _, out _))
            {
                LogHouseSpawnRetryGaveUp(DescribeHouseSpawnFailure());
                yield break;
            }

            SeatPlayerOnHouseSpawn(player);
        }

        private void LogHouseSpawnRetryGaveUp(string reason)
        {
            _loggedHouseSpawnFallback = true;
            Debug.Log(
                "[PlayerSpawner] house spawn retry gave up (" + reason + ") - player stays at the existing spawn.",
                this);
        }

        /// <summary>
        ///     Re-seats the player on the cached house pose. The reuse path writes only <c>transform.position</c>,
        ///     so the still-bound agent keeps its old internal position and the force-enable re-seat drags the
        ///     unit back to it. Warping the agent moves both, which keeps the player in the house room.
        /// </summary>
        private void SeatPlayerOnHouseSpawn(GameObject player)
        {
            if (!_hasHouseSpawnPose || player == null) return;

            var root = player.transform;
            var unit = player.GetComponent<Unit>();
            var unitTransform = unit != null ? unit.transform : root;
            if (!IsOffHouseSpawn(root.position) && !IsOffHouseSpawn(unitTransform.position)) return;

            var before = root.position;
            var agent = player.GetComponentInChildren<NavMeshAgent>(true);
            var agentWarp = agent != null && agent.enabled && agent.isOnNavMesh;

            if (agentWarp) agent.Warp(_houseSpawnPosition);
            else root.position = _houseSpawnPosition;

            root.rotation = _houseSpawnRotation;
            if (unitTransform != root) unitTransform.rotation = _houseSpawnRotation;

            LogHouseSpawnReseatOnce(before, root.position, agentWarp);
        }

        private bool IsOffHouseSpawn(Vector3 position)
        {
            var dx = position.x - _houseSpawnPosition.x;
            var dz = position.z - _houseSpawnPosition.z;
            return dx * dx + dz * dz > HouseSpawnReseatToleranceXZ * HouseSpawnReseatToleranceXZ;
        }

        private void LogHouseSpawnReseatOnce(Vector3 before, Vector3 after, bool agentWarp)
        {
            if (_loggedHouseSpawnReseat) return;

            _loggedHouseSpawnReseat = true;
            Debug.Log(
                "[PlayerSpawner] house spawn re-seated player from " + before.ToString("F2") + " to " +
                after.ToString("F2") + " (agentWarp=" + (agentWarp ? "true" : "false") + ")", this);
        }

        private string DescribeHouseSpawnFailure() =>
            _houseSpawnFailure switch
            {
                HouseSpawnFailure.NoHouses =>
                    "no houses within " + _houseSearchRadius.ToString("0") + " m; registered=" + _houseRegistryCountAtFailure,
                HouseSpawnFailure.NoPlan => "no plan",
                HouseSpawnFailure.NoNavMesh => "no NavMesh hit",
                HouseSpawnFailure.RuntimeNavMeshNotReady => "runtime NavMesh not ready",
                _ => "unavailable",
            };
    }
}
