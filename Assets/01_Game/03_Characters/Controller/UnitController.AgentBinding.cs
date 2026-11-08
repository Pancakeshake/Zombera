#region

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Core;
using Zombera.Debugging;
using Zombera.Systems;

#endregion

namespace Zombera.Characters
{
    public sealed partial class UnitController
    {
        /// <summary>
        ///     Called by PlayerSpawner immediately after spawn when the NavMesh is confirmed
        ///     baked and ready. Configures the agent and force-places it on the surface.
        /// </summary>
        public bool AgentIsOnNavMesh => _agent != null && _agent.enabled && _agent.isOnNavMesh;

        public void ForceEnableAgent()
        {
            TryEnableAgentOnNavMesh();
        }

        /// <summary>
        ///     Disables the agent before an inactive clone is activated, so an enabled prefab agent never tries to
        ///     create itself against a world with no NavMesh yet. The normal activation path releases the hold.
        /// </summary>
        public void HoldAgentBeforeActivation()
        {
            if (_agent == null) _agent = GetComponent<NavMeshAgent>();
            if (_agent == null) return;

            if (_agent.enabled) _agent.enabled = false;
            if (!RuntimeNavMeshReadiness.Ready) RegisterAgentHold();
        }

        /// <summary>
        ///     Re-runs the hold/release decision once every activation callback has finished. A pooled clone's
        ///     Awake/OnEnable only run on its first activation, after the spawner's pre-activation hold, and any
        ///     of them (or a world system reacting to the now-active object) can leave the prefab agent enabled
        ///     against a world with no NavMesh yet.
        /// </summary>
        public void ConfirmAgentHoldAfterActivation()
        {
            if (_agent == null) return;

            var localNavMeshReady = RuntimeNavMeshReadiness.Ready || UnitNavUtils.IsNavMeshReadyAt(transform.position);

            // A baked/local NavMesh already bound by OnEnable is left alone; only a defeated hold is re-applied.
            if (localNavMeshReady && _agent.enabled && _agent.isOnNavMesh) return;

            // A clone that already had a hold can also miss the ReadyChanged edge; clear the flag when the world
            // is ready so the decision below releases onto the local bake instead of keeping a dead hold.
            if (localNavMeshReady) DropRuntimeNavMeshAgentHold();

            HoldAgentUntilRuntimeNavMeshReady();
        }

        /// <summary>
        ///     Keeps a registered hold true against an agent that something else enabled. Runs early in Update
        ///     because the existing LateUpdate already owns foot grounding; a local/baked NavMesh still releases
        ///     the hold through the normal placement path instead of pinning the agent off.
        /// </summary>
        private void EnforceAgentHoldBeforeRuntimeNavMesh()
        {
            // Once the runtime NavMesh is ready only a still-registered hold needs work; keep the per-frame cost to two bool reads.
            if (RuntimeNavMeshReadiness.Ready && !_agentHeldForRuntimeNavMesh) return;

            if (_agent == null) return;
            // A live agent already on the surface has nothing to enforce; keep the pre-ready path to a property read.
            if (!_agentHeldForRuntimeNavMesh && (!_agent.enabled || _agent.isOnNavMesh)) return;

            if (RuntimeNavMeshReadiness.Ready || UnitNavUtils.IsNavMeshReadyAt(transform.position))
            {
                // An agent bound on a local/baked NavMesh is the healthy case; leave it running.
                if (!_agentHeldForRuntimeNavMesh) return;

                DropRuntimeNavMeshAgentHold();
                ReleaseAgentHoldOntoNavMesh();
                return;
            }

            // No runtime NavMesh and none nearby: an agent enabled here only fails to create. Registering the
            // hold also covers a unit whose hold was never applied or was lost during its first activation.
            if (_agent.enabled) _agent.enabled = false;

            RegisterAgentHold();
        }

        /// <summary>
        /// Enables and warps the NavMeshAgent when local NavMesh is ready. Returns true when on-mesh.
        /// </summary>
        public bool TryEnableAgentOnNavMesh()
        {
            LogGroundingState("ForceEnableAgent.Start");
            // The Start fallback coroutine and any external ForceEnableAgent must not jump a live hold;
            // it is released once by HandleRuntimeNavMeshReady.
            if (_agentHeldForRuntimeNavMesh) return false;
            if (!CanEnableAgentInCurrentGameState()) return false;

            if (_agent == null)
            {
                Debug.LogWarning("[UnitController] ForceEnableAgent: no NavMeshAgent component.", this);
                return false;
            }

            using (PerfTrace.Measure("Unit: hold readiness resolve", this, log: false))
                if (!CanAttemptAgentEnableNow()) return false;

            using (PerfTrace.Measure("Unit: hold configure agent", this, log: false))
            {
                ConfigureAgentForRuntimeMovement();
                SnapAgentToGroundReference();
            }

            bool placed;
            using (PerfTrace.Measure("Unit: hold place agent", this, log: false))
                placed = UnitNavUtils.PlaceUnitOnNavMesh(gameObject, transform.position, 12f);

            if (!placed)
            {
                HandleAgentEnableFailure(
                    $"[UnitController] ForceEnableAgent: no nearby NavMesh for {name}. Falling back to transform movement.");
                LogGroundingState("ForceEnableAgent.NoNavMeshFound");
                return false;
            }

            _nextNonPlayerAgentEnableAttemptAt = 0f;
            _loggedNavMeshFallbackWarning = false;
            LogGroundingState("ForceEnableAgent.Success");
            return AgentIsOnNavMesh;
        }

        private static bool CanEnableAgentInCurrentGameState()
        {
            // World scene objects stay loaded while MainMenu / Booting run; NavMesh is not ready yet.
            // Skip agent placement until a real world session state (same gate as PlayerSpawner).
            var gm = GameManagerGateway.Instance;
            if (gm == null) return true;

            var state = gm.CurrentState;
            return state is GameState.LoadingWorld or GameState.Playing or GameState.Paused;
        }

        private void ConfigureAgentForRuntimeMovement()
        {
            // Links (doorways and wide tile seams) are crossed by UnitController.OffMeshLinkTraversal
            // so the walk/run animation and the turn rate survive the crossing.
            _agent.autoTraverseOffMeshLink = false;
            _agent.speed = moveSpeed;
            _agent.stoppingDistance = stoppingDistance;
            _agent.angularSpeed = rotationSpeed * 10f;
            _baselineAgentAcceleration = 20f;
            _agent.acceleration = _baselineAgentAcceleration;
            _agent.autoBraking = true;

            SyncNavMeshAgentDimensionsFromCapsule();
            _agent.updatePosition = true;
            _agent.updateRotation = true;
        }

        /// <summary>Pulls a floating unit down to the terrain-ground reference before its agent is bound.</summary>
        private void SnapAgentToGroundReference()
        {
            var profile = MovementGroundingSettings.Active;
            if (!profile.PreferTerrainHeightOverNavMeshAt(transform.position)) return;
            if (!UnitNavUtils.TryResolveGroundReferenceY(transform.position, out var groundY)) return;
            if (transform.position.y - groundY <= profile.SeamVerticalDeltaThreshold) return;

            var grounded = transform.position;
            grounded.y = groundY;
            transform.position = grounded;
        }

        private void SyncNavMeshAgentDimensionsFromCapsule()
        {
            if (_agentCapsuleCollider == null) _agentCapsuleCollider = GetComponent<CapsuleCollider>();

            var capsule = _agentCapsuleCollider;
            if (capsule == null)
            {
                _agent.radius = navMeshRadius;
                _agent.height = navMeshHeight;
                _agent.baseOffset = navMeshBaseOffset;
                return;
            }

            _agent.radius = navMeshRadius > 0f ? navMeshRadius : capsule.radius;
            _agent.height = navMeshHeight > 0f ? navMeshHeight : capsule.height;

            if (Mathf.Abs(navMeshBaseOffset) > 0.0001f)
            {
                _agent.baseOffset = navMeshBaseOffset;
                return;
            }

            // Align agent cylinder base with capsule bottom at the character pivot.
            _agent.baseOffset = capsule.center.y - capsule.height * 0.5f;
        }

        private void HandleAgentEnableFailure(string message)
        {
            if (_agent != null && _agent.enabled) _agent.enabled = false;

            if (_loggedNavMeshFallbackWarning) return;

            _loggedNavMeshFallbackWarning = true;
            LogNavMeshFallback(message);
        }

        private void LogNavMeshFallback(string message)
        {
            if (IsPlayerLikeRole())
            {
                Debug.LogWarning(message, this);
                return;
            }

            if (_nonPlayerNavMeshFallbackLogCount >= MaxNonPlayerNavMeshFallbackLogs) return;

            _nonPlayerNavMeshFallbackLogCount++;
            Debug.Log(message, this);
        }

        private bool CanAttemptAgentEnableNow()
        {
            if (!IsLocalNavMeshReadyForAgentBinding()) return false;

            if (IsPlayerLikeRole()) return true;

            var now = Time.unscaledTime;
            if (now < _nextNonPlayerAgentEnableAttemptAt) return false;

            _nextNonPlayerAgentEnableAttemptAt = now + Mathf.Max(0.1f, nonPlayerAgentEnableRetrySeconds);
            return true;
        }

        private static INavMeshTileReadiness s_cachedNavMeshService;
        private static float s_nextNavMeshServiceLookupAt;

        // Domain reload is off in play mode, so statics outlive the session that set them.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetNavMeshServiceCache()
        {
            s_cachedNavMeshService = null;
            s_nextNavMeshServiceLookupAt = 0f;
        }

        private bool IsLocalNavMeshReadyForAgentBinding()
        {
            // Session-wide readiness already answers what the per-unit check below would re-derive by scanning
            // the scene and re-sampling the tile. On the activation path that scan was the dominant managed cost.
            if (RuntimeNavMeshReadiness.Ready) return true;

            var pos = transform.position;
            var navMeshService = ResolveNavMeshService();
            if (navMeshService is MonoBehaviour behaviour && behaviour.isActiveAndEnabled)
                return navMeshService.IsNavMeshReadyNear(pos);

            return UnitNavUtils.IsNavMeshReadyAt(pos);
        }

        private static INavMeshTileReadiness ResolveNavMeshService()
        {
            var now = Time.unscaledTime;

            // Throttle the scan on a MISS too. The cache used to require a non-null result, so when no service
            // existed every activation paid a full FindObjectsByType over the outbreak-sized scene.
            // A destroyed service is still a non-null interface reference; only a UnityEngine.Object compare sees it.
            if (now < s_nextNavMeshServiceLookupAt && !(s_cachedNavMeshService is Object cached && cached == null))
                return s_cachedNavMeshService;

            s_nextNavMeshServiceLookupAt = now + 2f;
            s_cachedNavMeshService = null;

            foreach (var behaviour in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (behaviour is not INavMeshTileReadiness readiness) continue;

                s_cachedNavMeshService = readiness;
                break;
            }

            return s_cachedNavMeshService;
        }

        private bool IsPlayerLikeRole()
        {
            return role is UnitRole.Player or UnitRole.SquadMember or UnitRole.Survivor;
        }

        private IEnumerator FallbackEnableAgent()
        {
            // Give the NavMesh a couple of frames to settle before the first attempt.
            yield return null;
            yield return null;

            var elapsed = 0f;
            const float retryInterval = 0.5f;
            const float timeout = 10f;

            while (elapsed < timeout && !_agentHeldForRuntimeNavMesh && _agent != null && !_agent.isOnNavMesh)
            {
                ForceEnableAgent();
                if (_agent != null && _agent.isOnNavMesh) yield break;
                yield return new WaitForSeconds(retryInterval);
                elapsed += retryInterval;
            }
        }

        private static readonly List<UnitController> s_heldAgentsForRuntimeNavMesh = new(64);
        private static bool s_subscribedToRuntimeNavMeshReady;
        private bool _agentHeldForRuntimeNavMesh;
        private CapsuleCollider _agentCapsuleCollider;

        /// <summary>
        ///     Keeps the agent disabled until the session's runtime NavMesh exists, then lets the existing
        ///     placement path bind it. Already-live worlds (test scenes, non-streamed scenes) bind immediately
        ///     through the same local-readiness check used by every other enable attempt.
        /// </summary>
        private void HoldAgentUntilRuntimeNavMeshReady()
        {
            if (_agent == null) return;

            // Inactive clones (a pooled survivor, a disabled prefab) bind on their activation OnEnable instead.
            if (!isActiveAndEnabled)
            {
                using (PerfTrace.Measure("Unit: hold disable agent", this, log: false))
                    if (_agent.enabled) _agent.enabled = false;
                return;
            }

            var navMeshReady = false;
            using (PerfTrace.Measure("Unit: hold readiness check", this, log: false))
                navMeshReady = RuntimeNavMeshReadiness.Ready;

            if (!navMeshReady)
            {
                using (PerfTrace.Measure("Unit: hold sample navmesh", this, log: false))
                    navMeshReady = UnitNavUtils.IsNavMeshReadyAt(transform.position);
            }

            if (navMeshReady)
            {
                if (_agentHeldForRuntimeNavMesh)
                {
                    ReleaseAgentHoldOntoNavMesh();
                    return;
                }

                // A reactivated agent Unity already re-bound is healthy. Re-running place would only churn the
                // native disable/enable/Warp cycle; this is the streaming RefreshSimulationLayers re-activation.
                if (_agent.enabled && _agent.isOnNavMesh)
                {
                    using (PerfTrace.Measure("Unit: hold already bound", this, log: false))
                    {
                        if (!CanEnableAgentInCurrentGameState()) return;

                        ConfigureAgentForRuntimeMovement();
                        SnapAgentToGroundReference();
                    }

                    return;
                }

                using (PerfTrace.Measure("Unit: hold enable agent", this, log: false))
                    TryEnableAgentOnNavMesh();
                return;
            }

            using (PerfTrace.Measure("Unit: hold disable agent", this, log: false))
                if (_agent.enabled) _agent.enabled = false;

            using (PerfTrace.Measure("Unit: hold register", this, log: false))
                RegisterAgentHold();
        }

        private void RegisterAgentHold()
        {
            if (_agentHeldForRuntimeNavMesh) return;

            _agentHeldForRuntimeNavMesh = true;
            s_heldAgentsForRuntimeNavMesh.Add(this);
            SubscribeToRuntimeNavMeshReady();
        }

        private static void SubscribeToRuntimeNavMeshReady()
        {
            if (s_subscribedToRuntimeNavMeshReady) return;

            s_subscribedToRuntimeNavMeshReady = true;
            RuntimeNavMeshReadiness.ReadyChanged += HandleRuntimeNavMeshReady;

            // Guard the edge: a unit can subscribe after the burst already flipped the flag.
            if (RuntimeNavMeshReadiness.Ready) HandleRuntimeNavMeshReady();
        }

        private static void HandleRuntimeNavMeshReady()
        {
            using (PerfTrace.Measure("Unit: hold release burst", null, log: false))
            {
                for (var i = s_heldAgentsForRuntimeNavMesh.Count - 1; i >= 0; i--)
                {
                    var controller = s_heldAgentsForRuntimeNavMesh[i];
                    s_heldAgentsForRuntimeNavMesh.RemoveAt(i);
                    if (controller == null) continue;

                    controller._agentHeldForRuntimeNavMesh = false;
                    controller.ReleaseAgentHoldOntoNavMesh();
                }
            }
        }

        private void ReleaseAgentHoldOntoNavMesh()
        {
            if (_agent == null) return;
            if (!isActiveAndEnabled) return;
            if (!CanEnableAgentInCurrentGameState()) return;

            using (PerfTrace.Measure("Unit: hold release onto navmesh", this, log: false))
            {
                ConfigureAgentForRuntimeMovement();
                if (UnitNavUtils.PlaceUnitOnNavMesh(gameObject, transform.position, 12f))
                {
                    _nextNonPlayerAgentEnableAttemptAt = 0f;
                    _nextAgentRebindAttemptAt = 0f;
                    _loggedNavMeshFallbackWarning = false;
                    return;
                }

                // Placement stays deferred; the existing per-frame recovery retries once local NavMesh exists.
                _nextAgentRebindAttemptAt = 0f;
            }
        }

        private void DropRuntimeNavMeshAgentHold()
        {
            if (!_agentHeldForRuntimeNavMesh) return;

            _agentHeldForRuntimeNavMesh = false;
            s_heldAgentsForRuntimeNavMesh.Remove(this);
        }

        /// <summary>Clears held agents when a NavMesh session ends; called by the streaming service.</summary>
        public static void ResetRuntimeNavMeshAgentHolds()
        {
            for (var i = 0; i < s_heldAgentsForRuntimeNavMesh.Count; i++)
            {
                var controller = s_heldAgentsForRuntimeNavMesh[i];
                if (controller != null) controller._agentHeldForRuntimeNavMesh = false;
            }

            s_heldAgentsForRuntimeNavMesh.Clear();
            if (!s_subscribedToRuntimeNavMeshReady) return;

            RuntimeNavMeshReadiness.ReadyChanged -= HandleRuntimeNavMeshReady;
            s_subscribedToRuntimeNavMeshReady = false;
        }

        private bool CanUseAgentForMove()
        {
            if (_agent != null && (!_agent.enabled || !_agent.isOnNavMesh))
            {
                if (IsLocalNavMeshReadyForAgentBinding())
                    TryRecoverAgentBinding(false);
            }

            return _agent != null && _agent.enabled && _agent.isOnNavMesh && _agent.gameObject.activeInHierarchy;
        }

        private void TryRecoverAgentBinding(bool forceImmediate = false)
        {
            if (_agent == null || (_agent.enabled && _agent.isOnNavMesh)) return;
            if (!CanEnableAgentInCurrentGameState()) return;
            if (!IsLocalNavMeshReadyForAgentBinding()) return;

            var now = Time.unscaledTime;
            if (!forceImmediate && now < _nextAgentRebindAttemptAt) return;

            _nextAgentRebindAttemptAt = now + Mathf.Max(0.1f, agentRebindRetrySeconds);
            TryEnableAgentOnNavMesh();
        }
    }
}
