// Gameplay adapter: one squad member's live facts for the jobs board. Values are read per call and never
// allocate; component references are cached once at roster-build time.
using System;
using Zombera.Characters;
using Zombera.Jobs;
using UnityEngine;
using Zombera.Characters.DirectControl;
using Zombera.Combat;
using Zombera.Core.Environment;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed class SquadWorkerFacts : IJobWorker
    {
        private readonly WorkManager _host;
        private readonly SquadMember _member;
        private readonly Unit _unit;
        private readonly UnitStats _stats;
        private readonly Transform _transform;
        private readonly long _workerId;
        private string _saveKey;

        private OrderKind? _order;
        private float _orderArrivedAtGameHour = -1f;
        private bool _orderArrived;

        public SquadWorkerFacts(WorkManager host, SquadMember member, long workerId, string saveKey)
        {
            _host = host;
            _member = member;
            _transform = member != null ? member.transform : null;
            member?.RefreshReferences();
            _unit = member != null ? member.Unit : null;
            _stats = member != null ? member.UnitStats : null;
            _workerId = workerId;
            _saveKey = saveKey;
        }

        public SquadMember Member => _member;

        public Unit Unit => _unit;

        public long WorkerId => _workerId;

        public string SaveKey => _saveKey;

        // A load restores Unit.UnitId after the roster facts may already exist. Follow the live id so
        // the profile book can adopt the restored row instead of keeping a default under a stale GUID.
        internal bool RebindSaveKey(string saveKey)
        {
            if (string.IsNullOrEmpty(saveKey) ||
                string.Equals(_saveKey, saveKey, StringComparison.Ordinal))
            {
                return false;
            }

            _saveKey = saveKey;
            return true;
        }

        public JobVec2 Position
        {
            get
            {
                if (_transform == null)
                {
                    return JobVec2.Zero;
                }

                var position = _transform.position;
                return new JobVec2(position.x, position.z);
            }
        }

        public bool IsPlayerLeader => _unit != null && _unit.Role == UnitRole.Player;

        public bool IsHeldForCombat => _member != null && _member.IsHeldForCombat;

        public bool IsOnOrders => _order.HasValue;

        public OrderKind CurrentOrder => _order ?? OrderKind.Move;

        public float OrderArrivedAtGameHour => _orderArrivedAtGameHour;

        public bool OrderHasArrived => _orderArrived;

        public bool EligibleNow
        {
            get
            {
                if (_member == null || !_member.IsAvailableForOrders())
                {
                    return false;
                }

                if (_unit != null && DirectControlRegistry.IsDirectlyControlled(_unit))
                {
                    return false;
                }

                if (IsOnOrders || IsSleeping)
                {
                    return false;
                }

                if (IsHeldForCombat)
                {
                    return false;
                }

                if (IsFighting())
                {
                    return false;
                }

                return _host == null || !_host.IsHeldExternally(_unit);
            }
        }

        public bool IsAtWorkPoint
        {
            get
            {
                if (_host == null || _transform == null || !_host.TryGetWorkerClaim(_workerId, out var claim))
                {
                    return false;
                }

                var position = _transform.position;
                var dx = position.x - claim.WorkPoint.X;
                var dz = position.z - claim.WorkPoint.Z;
                var radius = claim.Radius > 0f ? claim.Radius : 0f;
                var limit = radius + 0.75f;
                return (dx * dx) + (dz * dz) <= limit * limit;
            }
        }

        // No bed system in this tree yet, so rest always credits the ground rate. A Sleep slot rests as before; a
        // fatigue-stopped member also rests in any slot, which is what lets the default Any schedule recover
        // instead of standing at 1.0 forever.
        public bool IsSleeping
        {
            get
            {
                if (_member == null || !CanRestInState(_member.CurrentState))
                {
                    return false;
                }

                if (_host == null || !_host.TryGetMemberProfile(_workerId, out var profile))
                {
                    return false;
                }

                var slot = DaySchedule.SlotAt(profile.Schedule, JobPolicy.HourIndex(GameEnvironment.Hour));
                return FatigueRestRules.IsResting(
                    inSleepSlot: slot == ScheduleSlot.Sleep,
                    fatigueStopped: profile.FatigueStopped,
                    hasManualOrder: _order.HasValue,
                    isMoving: IsMoving(),
                    isFighting: IsFighting(),
                    isHeldForCombat: IsHeldForCombat,
                    isDirectlyControlled: _unit != null && DirectControlRegistry.IsDirectlyControlled(_unit));
            }
        }

        public bool IsInBed => false;

        // Farming's slot replaces this line with UnitStats.GetBodyWorkSpeedMultiplier().
        public float BodyWorkMultiplier => 1f;

        public int LevelOf(string skillKey)
        {
            if (_stats == null || !SkillStatKeyMap.TryGetKey(skillKey, out var key))
            {
                return 0;
            }

            return _stats.GetEffectiveLevel(key);
        }

        // Tool gates land with each column's owner; every column is usable for now.
        public bool CanUseColumn(string columnId) => true;

        internal void AwardExperience(string skillKey, float xp)
        {
            if (_stats == null || xp <= 0f || !SkillStatKeyMap.TryGetKey(skillKey, out var key))
            {
                return;
            }

            _stats.RecordStatExperience(key, xp);
        }

        internal void SetOrder(OrderKind kind)
        {
            _order = kind;
            _orderArrivedAtGameHour = -1f;
            _orderArrived = false;
        }

        internal void MarkOrderArrived(float absoluteGameHour)
        {
            if (!_order.HasValue || _orderArrived)
            {
                return;
            }

            _orderArrived = true;
            _orderArrivedAtGameHour = absoluteGameHour;
        }

        internal void ClearOrder()
        {
            _order = null;
            _orderArrivedAtGameHour = -1f;
            _orderArrived = false;
        }

        private bool IsMoving()
        {
            var controller = _member != null ? _member.UnitController : null;
            return controller != null && (controller.IsMoving || controller.HasMoveTarget);
        }

        // A standing recruit keeps Following after its leader stops, so Following must be restable; Moving,
        // Attacking and Dead must not. The rule itself still rejects fighting, holds and direct control.
        private static bool CanRestInState(SquadUnitState state) =>
            state == SquadUnitState.Idle || state == SquadUnitState.Following;

        private bool IsFighting()
        {
            var manager = CombatEncounterManager.Instance;
            if (manager == null || _unit == null)
            {
                return false;
            }

            return manager.IsUnitInEncounter(_unit) || manager.IsUnitSwinging(_unit);
        }
    }
}
