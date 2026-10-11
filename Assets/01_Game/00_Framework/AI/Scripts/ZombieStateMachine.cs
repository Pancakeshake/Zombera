#region

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Systems;

#endregion

// ReSharper disable Unity.PerformanceCriticalCodeInvocation
// ReSharper disable Unity.PerformanceCriticalCodeNullComparison
// ReSharper disable InvertIf
// ReSharper disable ConvertIfStatementToSwitchStatement
// ReSharper disable SwitchStatementMissingSomeEnumCasesNoDefault
// ReSharper disable SwitchStatementHandlesSomeKnownEnumValuesWithDefault
// ReSharper disable ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
// ReSharper disable RedundantEmptySwitchSection

namespace Zombera.AI
{
    /// <summary>
    ///     Handles zombie state transitions: Idle, Wander, Investigate, Chase, Attack, CallHorde.
    /// </summary>
    public sealed partial class ZombieStateMachine : MonoBehaviour
    {
        [SerializeField] private float attackRange = 1f;
        [SerializeField] private float abandonChaseRange = 25f;
        [SerializeField] [Min(1f)] private float attackExitRangeMultiplier = 1.1f;

        [Header("Duel Stance")]
        [Tooltip("Distance zombies without the attack token orbit around the target.")]
        [SerializeField]
        private float duelOrbitRadius = 1.6f;

        [Tooltip("How fast non-attacker zombies circle the target (degrees per second).")] [SerializeField]
        private float orbitSpeed = 45f;

        [Header("Investigate")] [SerializeField]
        private float investigateDuration = 4f;

        [Header("Call Horde")] [SerializeField] [Min(1f)]
        private float callHordeRadius = 12f;

        [Header("Chase Timeout")] [SerializeField] [Min(1f)]
        private float chaseTimeoutSeconds = 12f;

        [Header("Hit Stun")] [SerializeField] [Min(0f)]
        private float maxCombatStunSeconds = 1.2f;

        [Header("Door Breaking")]
        [Tooltip("Radius to scan for a DoorHealth when the Nav path is blocked.")]
        [SerializeField]
        private float doorDetectRadius = 5f;

        [Tooltip("Damage applied to the door each swing.")] [SerializeField] [Min(1f)]
        private float doorDamagePerSwing = 15f;

        [Tooltip("Seconds between door swings.")] [SerializeField] [Min(0.1f)]
        private float doorSwingInterval = 0.8f;

        [Header("Window Breaking")]
        [Tooltip("Radius to scan for a BreakableWindow when the Nav path is blocked. Wider than the door " +
                 "scan because a window is broken to make an entry point, not to clear the path in front of it.")]
        [SerializeField]
        private float windowDetectRadius = 6f;

        [Tooltip("Seconds between window swings. Slower than a door — a window is sturdier to break.")]
        [SerializeField] [Min(0.1f)]
        private float windowSwingInterval = 1.1f;

        [Header("Barrier Breaking")]
        [Tooltip("Allow a zombie that is heading for a NOISE to break doors/windows on the way, not only one " +
                 "chasing a visible target. A zombie that hears you inside a house will smash its way in.")]
        [SerializeField]
        private bool breakBarriersWhileInvestigating = true;

        [Tooltip("Seconds of no progress toward the goal before the zombie looks for a barrier to break. " +
                 "This is a cost gate as much as a behaviour one: the barrier search walks every door and " +
                 "window in the scene, so it must not run on every tick of every zombie.")]
        [SerializeField] [Min(0.1f)]
        private float barrierSearchIntervalSeconds = 0.5f;

        [Tooltip("Metres of goal distance that must be given up within the sample interval for the zombie " +
                 "to count as still making progress. A zombie at 1.2-2.0 m/s covers 0.6-1.0 m in 0.5 s, so " +
                 "this ignores ordinary slowdowns and still catches a genuine wall.")]
        [SerializeField] [Min(0.01f)]
        private float barrierProgressThresholdMeters = 0.35f;

        [Header("Wander")]
        [Tooltip("Abandon a wander target and return to Idle after this many seconds without reaching it (guards against stuck-on-rejected-destination loops).")]
        [SerializeField]
        [Min(1f)]
        private float wanderTargetTimeoutSeconds = 4f;

        [Header("Spawn")]
        [Tooltip("Duration to stay in Spawn state before transitioning to Idle.")]
        [SerializeField]
        [Min(0f)]
        private float spawnDurationSeconds = 1.2f;

        private readonly List<Unit> _allyBuffer = new(8);

        /// <summary>
        ///     Returns the nearest live, valid DoorHealth within <see cref="doorDetectRadius" />
        ///     that is in the general direction of the enemy.
        ///     Uses DoorHealth.All so no physics collider is required on the door object.
        /// </summary>
        private readonly List<DoorHealth> _nearbyDoorsBuffer = new();

        /// <summary>
        ///     Window counterpart to <see cref="_nearbyDoorsBuffer" />. A separate buffer, not a shared one,
        ///     because the two scans run on the same frame and a shared list would have the second scan
        ///     clear the first scan's results before they are read.
        /// </summary>
        private readonly List<BreakableWindow> _nearbyWindowsBuffer = new();

        private float _chaseStartTime;
        private Unit _chaseTarget;
        private float _combatStunExpiresAt;
        private CombatEncounterManager _encounterManager;
        private bool _hasAttackSlot;
        private bool _hasWanderTarget;
        private float _idleEndTime;
        private float _investigateEndTime;
        private Vector3 _investigatePoint;
        private float _nextDoorSwingTime;
        private float _orbitAngle;
        private Unit _selfUnit;

        private float _spawnEndTime;
        private float _wanderTargetSetTime;
        private float _nextWanderMoveReissue;

        // Door-breaking state
        private DoorHealth _targetDoor;

        // Window-breaking state — the windows counterpart to _targetDoor.
        private BreakableWindow _targetWindow;
        private float _nextWindowSwingTime;

        // ── Barrier approach bookkeeping ──────────────────────────────────────
        //
        // A break is a DETOUR, and when it finishes the zombie has to go back to living its life. For a
        // chase that means re-entering Chase; for a noise it means going back to Investigate. The two
        // need the same code path, so the destination is remembered rather than assumed to be a Unit.
        private Vector3 _barrierDestination;
        private bool _hasBarrierDestination;
        private bool _barrierWasInvestigating;

        // ── Stuck detection, which gates the barrier search ───────────────────
        //
        // The barrier search walks every door and every window in the scene, so it is O(barriers) per call.
        // Running it on every tick of every zombie — the obvious implementation — is what this gate exists
        // to avoid. Instead the zombie only looks for something to break once it has demonstrably stopped
        // covering ground, which is also a more accurate definition of "blocked" than "a door happens to be
        // nearby".
        private Vector3 _lastProgressSamplePosition;
        private float _nextProgressSampleTime;
        private bool _hasProgressSample;

        private UnitController _unitController;
        private Vector3 _wanderTarget;
        private ZombieAnimationController _zombieAnim;

        public ZombieState CurrentState { get; private set; } = ZombieState.Idle;

        private CombatEncounterManager EncounterManager
        {
            get
            {
                if (_encounterManager == null)
                    _encounterManager = CombatEncounterManager.Instance != null
                        ? CombatEncounterManager.Instance
                        : FindFirstObjectByType<CombatEncounterManager>();

                return _encounterManager;
            }
        }

        // ── Attack slot helpers ───────────────────────────────────────────────

        private static ZombieAttackSlotManager SlotManager
        {
            get
            {
                if (ZombieAttackSlotManager.Instance != null)
                    return ZombieAttackSlotManager.Instance;

                // Auto-create if missing — keeps setup friction low.
                var host = new GameObject("ZombieAttackSlotManager");
                return host.AddComponent<ZombieAttackSlotManager>();
            }
        }

        private void Awake()
        {
            _unitController = GetComponent<UnitController>();
            _selfUnit = GetComponent<Unit>();
            _zombieAnim = GetComponent<ZombieAnimationController>();
        }

        public void SetChaseTarget(Unit target)
        {
            _chaseTarget = target;
            ClearProgressSample();
        }

        public void SetInvestigateTarget(Vector3 worldPoint)
        {
            _investigatePoint = worldPoint;
            ClearProgressSample();
        }

        public void SetState(ZombieState newState)
        {
            ExitState(CurrentState);
            CurrentState = newState;
            EnterState(CurrentState);
        }

        public void TickStateMachine()
        {
            if (Time.time < _combatStunExpiresAt)
            {
                _unitController?.Stop();
                return;
            }

            switch (CurrentState)
            {
                case ZombieState.Idle:
                default:
                    TickIdle();
                    break;
                case ZombieState.Spawn:
                    TickSpawn();
                    break;
                case ZombieState.Wander:
                    TickWander();
                    break;
                case ZombieState.Investigate:
                    TickInvestigate();
                    break;
                case ZombieState.Chase:
                    TickChase();
                    break;
                case ZombieState.Attack:
                    TickAttack();
                    break;
                case ZombieState.CallHorde:
                    TickCallHorde();
                    break;
                case ZombieState.AttackDoor:
                    TickAttackDoor();
                    break;
                case ZombieState.AttackWindow:
                    TickAttackWindow();
                    break;
            }
        }

        private void EnterState(ZombieState state)
        {
            switch (state)
            {
                case ZombieState.Idle:
                    _idleEndTime = Time.time + Random.Range(1f, 3f);
                    _unitController?.Stop();
                    break;
                case ZombieState.Spawn:
                    _spawnEndTime = Time.time + spawnDurationSeconds;
                    _unitController?.Stop();
                    _zombieAnim?.TriggerSpawnAnim();
                    break;
                case ZombieState.Wander:
                    _hasWanderTarget = false;
                    break;
                case ZombieState.Investigate:
                    _investigateEndTime = Time.time + investigateDuration;
                    _unitController?.MoveTo(_investigatePoint);
                    // Fresh stall baseline for the new goal. Without this the first search would measure the
                    // new goal's distance against the old goal's, and could "detect" a stall that never was.
                    ClearProgressSample();
                    break;
                case ZombieState.Chase:
                    _hasWanderTarget = false;
                    _chaseStartTime = Time.time;
                    ClearProgressSample();
                    break;
                case ZombieState.Attack:
                case ZombieState.CallHorde:
                    _unitController?.Stop();
                    break;
                case ZombieState.AttackDoor:
                    _unitController?.Stop();
                    _nextDoorSwingTime = Time.time + 0.15f;
                    break;
                case ZombieState.AttackWindow:
                    _unitController?.Stop();
                    _nextWindowSwingTime = Time.time + 0.15f;
                    break;
                default:
                    break;
            }
        }

        private void ExitState(ZombieState state)
        {
            if (state == ZombieState.Attack) ReleaseAttackSlot();
            if (state == ZombieState.AttackDoor) _targetDoor = null;
            if (state == ZombieState.AttackWindow) _targetWindow = null;

            // Leaving either approach state ends the "resume into this" contract, so the destination goes
            // with it. Without this, a break interrupted later could resume into a destination the zombie
            // stopped caring about several states ago.
            //
            // Deliberately NOT done on entry: ResumeAfterBarrier sets the new goal BEFORE it changes state,
            // so an entry-time clear would wipe the very destination it is trying to resume into.
            if (state is ZombieState.Chase or ZombieState.Investigate)
                _hasBarrierDestination = false;
        }

        private void TickIdle()
        {
            if (Time.time >= _idleEndTime) SetState(ZombieState.Wander);
        }

        private void TickSpawn()
        {
            if (Time.time >= _spawnEndTime)
                SetState(ZombieState.Idle);
        }

        private void TickWander()
        {
            if (_unitController == null) return;

            if (_hasWanderTarget)
            {
                var toTarget = _wanderTarget - transform.position;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude < 1f)
                {
                    SetState(ZombieState.Idle);
                    return;
                }

                // Abandon the target if we've been stuck too long (agent off NavMesh or destination rejected).
                if (Time.time > _wanderTargetSetTime + wanderTargetTimeoutSeconds)
                {
                    _hasWanderTarget = false;
                    SetState(ZombieState.Idle);
                    return;
                }

                // Re-issue periodically rather than every tick so the transform fallback stays active
                // without generating a rejected-destination warning every frame.
                if (Time.time >= _nextWanderMoveReissue)
                {
                    _unitController.MoveTo(_wanderTarget);
                    _nextWanderMoveReissue = Time.time + 0.5f;
                }

                return;
            }

            // Pick a new random wander point 3–8 m away.
            var randomOffset = Random.insideUnitCircle.normalized * Random.Range(3f, 8f);
            var candidate = transform.position + new Vector3(randomOffset.x, 0f, randomOffset.y);

            if (NavMesh.SamplePosition(candidate, out var hit, 5f, NavMesh.AllAreas)) candidate = hit.position;

            _wanderTarget = candidate;
            _wanderTargetSetTime = Time.time;
            _nextWanderMoveReissue = 0f;
            _hasWanderTarget = true;
            _unitController.MoveTo(_wanderTarget);
        }

        private void TickInvestigate()
        {
            if (_unitController == null) return;

            _unitController.MoveTo(_investigatePoint);

            var distSqr = (_investigatePoint - transform.position).sqrMagnitude;
            if (distSqr <= 1f || Time.time >= _investigateEndTime)
            {
                SetState(ZombieState.Wander);
                return;
            }

            // Something is making that noise from behind a closed door or a shut window. A zombie that can
            // hear you inside a house should come in through it rather than pace the wall until the
            // investigate timer expires.
            if (breakBarriersWhileInvestigating)
                TryStartBarrierBreak(_investigatePoint, investigating: true);
        }
    }

    public enum ZombieState
    {
        Idle,
        Spawn,
        Wander,
        Investigate,
        Chase,
        Attack,
        CallHorde,
        AttackDoor,
        AttackWindow
    }
}