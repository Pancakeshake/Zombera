// PoliceOfficerBrain: one spawned officer's tick. The service drives it on a staggered interval (no Update,
// no FindObjectsByType); every decision is made by the pure OfficerDecisionModel and every consequence goes
// through WantedStars.ApplyStopResult. Weapons are the stand-in runtime WeaponData tiers, not new art.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Data;
using Zombera.Wanted;

namespace Zombera.Wanted.Host
{
    [DisallowMultipleComponent]
    public sealed class PoliceOfficerBrain : MonoBehaviour
    {
        private const float FleeSpeedMetersPerSecond = 1.5f;
        private const float AwaitOutcomeSeconds = 20f;

        private readonly List<IDamageable> _attackBuffer = new(1);

        private PoliceDispatchService _service;
        private Unit _unit;
        private Unit _target;
        private UnitCombat _combat;
        private WeaponSystem _weapon;
        private WeaponSystem _targetWeapon;
        private NavMeshAgent _agent;
        private Unit _zombie;
        private string _stationHouseId = string.Empty;
        private Vector3 _lastTargetPosition;
        private float _lastTargetSampleAt;
        private float _targetSpeed;
        private float _awaitUntil;
        private int _searchIndex = 1;
        private long _targetKey;
        private int _stars;
        private OfficerWeaponTier _tier;
        private bool _awaitingOutcome;

        public float NextTickAt { get; set; }

        public long TargetKey => _targetKey;

        public Unit Target => _target;

        public void Bind(PoliceDispatchService service, Unit unit, Unit target, long targetKey, int stars,
            string stationHouseId, float now)
        {
            _service = service;
            _unit = unit;
            _target = target;
            _targetKey = targetKey;
            _stars = stars;
            _stationHouseId = stationHouseId ?? string.Empty;
            _combat = unit != null ? unit.Combat : null;
            _weapon = service != null ? service.EnsureWeaponSystem(unit) : null;
            _agent = unit != null ? unit.GetComponent<NavMeshAgent>() : null;
            _targetWeapon = target != null ? target.GetComponent<WeaponSystem>() : null;
            _tier = OfficerWeaponTier.None;
            _zombie = null;
            _searchIndex = 1;
            _awaitingOutcome = false;
            _awaitUntil = 0f;
            _lastTargetPosition = target != null ? target.transform.position : Vector3.zero;
            _lastTargetSampleAt = now;
            _targetSpeed = 0f;
            NextTickAt = now;
        }

        /// <summary>Called by <see cref="PoliceDispatchService" /> on this officer's staggered interval.</summary>
        public void Tick(float now)
        {
            if (_unit == null || !_unit.IsAlive || _target == null)
            {
                Retire();
                return;
            }
            if (_awaitingOutcome)
            {
                ObserveDeferredOutcome(now);
                return;
            }

            if (!WantedStars.TryGetStatus(_target, out WantedStatus status) || status.Stars <= 0)
            {
                Retire();
                return;
            }

            _stars = status.Stars;
            OfficerSituation situation = BuildSituation(now, in status);
            OfficerDecision decision = OfficerDecisionModel.Decide(in situation, _service.Tuning);
            EquipForDecision(decision.WeaponTier);
            Execute(decision, in status, now);
        }

        private OfficerSituation BuildSituation(float now, in WantedStatus status)
        {
            bool zombieNear = _service.TryGetNearestZombie(_unit.transform.position, out _zombie,
                out float zombieDistance);
            Vector3 position = _unit.transform.position;
            var situation = new OfficerSituation
            {
                Stars = status.Stars,
                DistanceToTarget = Vector3.Distance(position, _target.transform.position),
                HasLineOfSight = HasLineOfSightToTarget(),
                TargetArmed = _targetWeapon != null && _targetWeapon.EquippedWeapon != null,
                TargetFleeing = MeasureTargetSpeed(now) > FleeSpeedMetersPerSecond,
                TargetSurrendered = false,
                NearbyZombie = zombieNear,
                ZombieDistance = zombieDistance,
                OfficerHealth01 = Health01(),
                SearchAnchorX = status.SearchAnchorX,
                SearchAnchorZ = status.SearchAnchorZ,
                SearchRadius = status.SearchRadius,
                SearchPointIndex = _searchIndex
            };
            return situation;
        }

        private bool HasLineOfSightToTarget()
        {
            return _combat == null || _combat.HasLineOfSightToTransform(_target.transform);
        }

        private float MeasureTargetSpeed(float now)
        {
            float delta = now - _lastTargetSampleAt;
            if (delta < 0.001f) return _targetSpeed;
            Vector3 position = _target.transform.position;
            _targetSpeed = Vector3.Distance(position, _lastTargetPosition) / delta;
            _lastTargetPosition = position;
            _lastTargetSampleAt = now;
            return _targetSpeed;
        }

        private float Health01()
        {
            UnitHealth health = _unit.Health;
            if (health == null || health.MaxHealth <= 0f) return 1f;
            float value = health.CurrentHealth / health.MaxHealth;
            return value < 0f ? 0f : value > 1f ? 1f : value;
        }

        private void Execute(in OfficerDecision decision, in WantedStatus status, float now)
        {
            switch (decision.Action)
            {
                case OfficerAction.Approach:
                    MoveTo(_target.transform.position, _service.Tuning.OfficerStopRadiusMeters * 0.8f);
                    break;
                case OfficerAction.StopAndTalk:
                    StopMoving();
                    Face(_target.transform.position);
                    ResolveStop(false, now);
                    break;
                case OfficerAction.Arrest:
                    StopMoving();
                    Face(_target.transform.position);
                    ResolveStop(true, now);
                    break;
                case OfficerAction.Engage:
                    EngageTarget(_target, in status);
                    break;
                case OfficerAction.Search:
                    SearchPoint(in decision);
                    break;
                case OfficerAction.FightZombie:
                    EngageTarget(_zombie, in status);
                    break;
                case OfficerAction.Retreat:
                    RetreatFromThreat();
                    break;
                case OfficerAction.Despawn:
                    Retire();
                    break;
            }
        }

        private void EngageTarget(Unit target, in WantedStatus status)
        {
            if (target == null || !target.IsAlive)
            {
                MoveTo(_target.transform.position, _service.Tuning.OfficerStopRadiusMeters);
                return;
            }

            float range = status.Stars >= _service.Tuning.OfficerRifleStars ? 25f : 12f;
            float distance = Vector3.Distance(_unit.transform.position, target.transform.position);
            if (distance > range)
            {
                MoveTo(target.transform.position, range * 0.8f);
                return;
            }

            StopMoving();
            Face(target.transform.position);
            Attack(target);
        }

        private void SearchPoint(in OfficerDecision decision)
        {
            var point = new Vector3(decision.SearchPointX, _unit.transform.position.y, decision.SearchPointZ);
            float distance = Vector3.Distance(_unit.transform.position, point);
            if (distance <= 1.5f)
            {
                _searchIndex++;
                return;
            }
            MoveTo(point, 0.5f);
        }

        private void RetreatFromThreat()
        {
            Vector3 threat = _zombie != null && _zombie.IsAlive
                ? _zombie.transform.position
                : _target.transform.position;
            Vector3 away = _unit.transform.position - threat;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f) away = _unit.transform.forward;
            MoveTo(_unit.transform.position + away.normalized * _service.Tuning.OfficerRetreatDistanceMeters, 0.5f);
        }

        private void ResolveStop(bool arrest, float now)
        {
            if (!arrest && _service.PresentStop(_unit, _target, _stars))
            {
                _awaitingOutcome = true;
                _awaitUntil = now + AwaitOutcomeSeconds;
                return;
            }

            StopResult result = PoliceStopModel.Resolve(PoliceStopOption.Surrender, true, _stars, false, 0,
                _service.Tuning);
            _service.ApplyStop(_target, in result, _stationHouseId);
            Retire();
        }

        private void ObserveDeferredOutcome(float now)
        {
            if (_target == null || !WantedStars.TryGetStatus(_target, out WantedStatus status) || status.Stars <= 0)
            {
                Retire();
                return;
            }
            if (now < _awaitUntil) return;
            _awaitingOutcome = false;
        }

        private void Attack(Unit target)
        {
            if (_combat == null || target == null || target.Health == null) return;
            _attackBuffer.Clear();
            _attackBuffer.Add(target.Health);
            _combat.SetMarkedTarget(target.Health);
            _combat.Attack(_attackBuffer);
        }

        private void EquipForDecision(OfficerWeaponTier tier)
        {
            if (tier == _tier || _weapon == null) return;
            _tier = tier;
            _weapon.EquipWeapon(_service.ResolveWeapon(tier));
        }

        private void MoveTo(Vector3 position, float stopDistance)
        {
            if (_agent == null || !_agent.isOnNavMesh) return;
            _agent.isStopped = false;
            _agent.stoppingDistance = stopDistance < 0f ? 0f : stopDistance;
            _agent.SetDestination(position);
        }

        private void StopMoving()
        {
            if (_agent == null || !_agent.isOnNavMesh) return;
            _agent.isStopped = true;
            _agent.ResetPath();
        }

        private void Face(Vector3 position)
        {
            Vector3 direction = position - _unit.transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) return;
            _unit.transform.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
        }

        private void Retire()
        {
            if (_service != null) _service.Retire(this);
        }

        /// <summary>Pool return: drops every per-ticket binding so the next spawn starts clean.</summary>
        public void ResetBrain()
        {
            _service = null;
            _unit = null;
            _target = null;
            _zombie = null;
            _targetWeapon = null;
            _combat = null;
            _weapon = null;
            _agent = null;
            _targetKey = 0L;
            _stars = 0;
            _tier = OfficerWeaponTier.None;
            _awaitingOutcome = false;
            _awaitUntil = 0f;
            _searchIndex = 1;
            _stationHouseId = string.Empty;
            NextTickAt = 0f;
        }
    }
}
