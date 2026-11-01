#region

using System;
using UnityEngine;
using Zombera.Characters;
using Zombera.Jobs;

#endregion

namespace Zombera.Systems
{
    public enum MemberStance
    {
        Neutral, // Default — follow orders.
        Aggressive, // Engages any nearby enemy without waiting for orders.
        Defensive, // Holds position and only fires when fired upon.
        Passive // Does not engage; avoids combat.
    }

    public enum MemberRolePreference
    {
        Any,
        Assault,
        Support,
        Scout,
        Medic
    }

    public enum SquadUnitState
    {
        Idle,
        Moving,
        Attacking,
        Following,
        Dead
    }

    /// <summary>
    ///     Represents a controllable squad member and references character sub-systems.
    /// </summary>
    public sealed class SquadMember : MonoBehaviour
    {
        [SerializeField] private string memberId;
        [SerializeField] private Unit unit;
        [SerializeField] private UnitController unitController;
        [SerializeField] private UnitStats unitStats;
        [SerializeField] private UnitHealth unitHealth;
        [SerializeField] private UnitCombat unitCombat;
        [SerializeField] private FollowController followController;

        [Header("Behaviour")] [SerializeField] private MemberStance stance = MemberStance.Neutral;

        [SerializeField] private MemberRolePreference rolePreference = MemberRolePreference.Any;

        [Header("Runtime State")] [SerializeField]
        private bool autoTrackRuntimeState = true;

        [SerializeField] [Min(0f)] private float attackStatePersistSeconds = 0.75f;
        [SerializeField] private SquadUnitState currentState = SquadUnitState.Idle;

        private SquadCommandType? _lastIssuedCommand;
        private float _attackStateExpiresAt;
        private CombatHoldLease _combatHold;
        private MoveOrderLatch _moveOrder;

        public string MemberId => memberId;
        public Unit Unit => unit;
        public UnitController UnitController => unitController;
        public UnitStats UnitStats => unitStats;
        public UnitHealth UnitHealth => unitHealth;
        public UnitCombat UnitCombat => unitCombat;
        public FollowController FollowController => followController;

        public MemberStance Stance
        {
            get => stance;
            set => stance = value;
        }

        public MemberRolePreference RolePreference
        {
            get => rolePreference;
            set => rolePreference = value;
        }

        public SquadUnitState CurrentState => currentState;

        public event Action<SquadMember, SquadUnitState> RuntimeStateChanged;


        private void Awake()
        {
            RefreshReferences();
            ApplySquadMemberRoleTo(unit);
        }

        /// <summary>
        ///     Demotes a unit that carries a SquadMember to <see cref="UnitRole.SquadMember" />, unless it is the
        ///     player.
        /// </summary>
        /// <remarks>
        ///     THE PLAYER'S ROLE IS NOT THIS COMPONENT'S TO CHANGE.
        ///     <para>
        ///         The demotion used to be unconditional, with the comment "player prefab clones must not keep
        ///         UnitRole.Player". That is true for a CLONE, but this component is also added to the player root
        ///         itself: <c>PlayerSpawner.InitializeSquadControlSwap</c> ->
        ///         <c>EnsureSquadMemberForControllableUnit</c> does <c>AddComponent&lt;SquadMember&gt;()</c> on the
        ///         player so the roster and control-swap have something to bind to. Awake then silently undid the
        ///         <c>SetRole(Player)</c> that spawned it.
        ///     </para>
        ///     <para>
        ///         Measured cost: <c>StartupReadinessValidator</c> counts units by role, found ZERO players, raised
        ///         "World scene has no active Player unit", and <c>GameManager</c> tore the loaded session down and
        ///         reloaded MainMenu - which reads in game as "the world loaded and then the camera went back to the
        ///         main menu".
        ///     </para>
        ///     <para>
        ///         Extracted from <c>Awake</c> rather than inlined because a rule that decides whether a session
        ///         survives has to be assertable. <c>Awake</c> is driven by Unity and does not run in Edit Mode, so a
        ///         test that adds the component and reads the role would observe nothing at all - it would pass
        ///         whatever the rule said.
        ///     </para>
        /// </remarks>
        public static void ApplySquadMemberRoleTo(Unit target)
        {
            if (target == null) return;
            if (target.Role == UnitRole.Player) return;

            target.SetRole(UnitRole.SquadMember);
        }

        private void OnEnable()
        {
            RefreshReferences();
            SquadManager.Instance?.RegisterMember(this);
        }

        private void OnDisable()
        {
            _combatHold.Clear();
            SquadManager.Instance?.UnregisterMember(this);
        }

        private void Update()
        {
            if (!autoTrackRuntimeState) return;

            RefreshRuntimeState();
        }

        public bool IsAvailableForOrders()
        {
            return unitHealth != null && !unitHealth.IsDead;
        }

        /// <summary>Renews the combat-hold lease; it is a lease, so it must be renewed to stay held.</summary>
        public void HoldForCombat() => _combatHold.Renew(Time.time);

        /// <summary>Releases the combat-hold lease at once.</summary>
        public void ReleaseCombatHold() => _combatHold.Clear();

        /// <summary>True while the renewed combat-hold lease is live and orders are still available.</summary>
        public bool IsHeldForCombat => IsAvailableForOrders() && _combatHold.IsHeldAt(Time.time);

        /// <summary>
        ///     True while a player MOVE order is still in flight. Auto-engage stands aside for this member
        ///     until the order ends; a dead member never owns movement.
        /// </summary>
        public bool IsMoveOrderInFlight => _moveOrder.IsActive && (unitHealth == null || !unitHealth.IsDead);

        /// <summary>Advances the movement-order latch; called by auto-engage on its scan tick.</summary>
        public void TickMoveOrderInFlight(float now, bool isMoving) => _moveOrder.Tick(now, isMoving);

        public void SetCommandState(SquadCommandType commandType)
        {
            _lastIssuedCommand = commandType;
            if (commandType == SquadCommandType.Move)
                _moveOrder.Begin(Time.time);
            else
                _moveOrder.Cancel();

            if (commandType == SquadCommandType.Attack)
                _attackStateExpiresAt = Time.time + Mathf.Max(0f, attackStatePersistSeconds);

            RefreshRuntimeState();
        }

        public void ClearCommandState()
        {
            _lastIssuedCommand = null;
            _attackStateExpiresAt = 0f;
            _moveOrder.Cancel();
            RefreshRuntimeState();
        }

        public void RefreshReferences()
        {
            AutoWire();
            EnsureMemberId();
        }

        public void AssignMemberIdForRestore(string restoredMemberId)
        {
            if (string.IsNullOrWhiteSpace(restoredMemberId)) return;
            if (string.Equals(memberId, restoredMemberId, StringComparison.Ordinal)) return;

            memberId = restoredMemberId;
        }

        private void AutoWire()
        {
            if (unit == null) unit = GetComponent<Unit>();

            if (unitController == null) unitController = GetComponent<UnitController>();

            if (unitStats == null) unitStats = GetComponent<UnitStats>();

            if (unitHealth == null) unitHealth = GetComponent<UnitHealth>();

            if (unitCombat == null) unitCombat = GetComponent<UnitCombat>();

            if (followController == null) followController = GetComponent<FollowController>();
        }

        private void EnsureMemberId()
        {
            if (!string.IsNullOrWhiteSpace(memberId)) return;

            if (unit != null && !string.IsNullOrWhiteSpace(unit.UnitId))
            {
                memberId = unit.UnitId;
                return;
            }

            memberId = Guid.NewGuid().ToString("N");
        }

        private void RefreshRuntimeState()
        {
            if (unitHealth != null && unitHealth.IsDead)
            {
                // A dead member cannot still be executing a move order.
                _moveOrder.Cancel();
                SetRuntimeState(SquadUnitState.Dead);
                return;
            }

            if (unitController != null && (unitController.IsMoving || unitController.HasMoveTarget))
            {
                if (_lastIssuedCommand == SquadCommandType.Follow)
                    SetRuntimeState(SquadUnitState.Following);
                else
                    SetRuntimeState(SquadUnitState.Moving);

                return;
            }

            if (_lastIssuedCommand == SquadCommandType.Follow)
            {
                SetRuntimeState(SquadUnitState.Following);
                return;
            }

            if (ShouldRemainInAttackingState())
            {
                SetRuntimeState(SquadUnitState.Attacking);
                return;
            }

            SetRuntimeState(SquadUnitState.Idle);
        }

        private bool ShouldRemainInAttackingState()
        {
            if (_lastIssuedCommand != SquadCommandType.Attack) return false;

            if (Time.time < _attackStateExpiresAt) return true;

            return unitCombat is { MarkedTarget: { IsDead: false } };
        }

        private void SetRuntimeState(SquadUnitState state)
        {
            if (currentState == state) return;

            currentState = state;
            RuntimeStateChanged?.Invoke(this, state);
        }
    }
}