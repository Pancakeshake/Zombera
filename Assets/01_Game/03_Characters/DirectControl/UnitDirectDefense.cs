// Scope: per-unit block/dodge state, melee resistance contribution and animator wiring for direct control.

#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;

#endregion

namespace Zombera.Characters.DirectControl
{
    /// <summary>
    ///     Runs the unit's block/dodge state machine, mirrors it into a melee damage-resistance
    ///     contribution on <see cref="UnitHealth" /> and pushes the animator parameters when they exist.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UnitDirectDefense : MonoBehaviour
    {
        private static readonly int BlockingHash = Animator.StringToHash("IsBlocking");
        private static readonly int DodgeLeftTriggerHash = Animator.StringToHash("DodgeLeftTrigger");
        private static readonly int DodgeRightTriggerHash = Animator.StringToHash("DodgeRightTrigger");
        private static readonly int DodgeBackTriggerHash = Animator.StringToHash("DodgeBackTrigger");

        [SerializeField] private DirectDefenseTuning _tuning = DirectDefenseTuning.Default;

        private DirectDefenseState _state;
        private Unit _unit;
        private UnitHealth _health;
        private Animator _animator;
        private Animator _parameterAnimator;
        private bool _hasBlockingParameter;
        private bool _hasDodgeLeftParameter;
        private bool _hasDodgeRightParameter;
        private bool _hasDodgeBackParameter;
        private float _appliedResistance;

        public bool IsBlocking => State.IsBlocking;
        public bool IsDodging => State.IsDodging;
        public bool IsInvulnerable => State.IsInvulnerable;
        public bool CanAttack => State.CanAttack;
        public float MoveSpeedMultiplier => State.MoveSpeedMultiplier;
        public Vector3 DodgeVelocity => State.DodgeVelocity;
        public float CooldownRemaining => State.CooldownRemaining(Time.time);

        private DirectDefenseState State
        {
            get
            {
                if (_state == null) _state = new DirectDefenseState(_tuning);

                return _state;
            }
        }

        private Unit Self
        {
            get
            {
                if (_unit == null) _unit = GetComponent<Unit>();

                return _unit;
            }
        }

        /// <summary>Idempotent GetComponent-or-AddComponent; logs once, when it actually adds the component.</summary>
        public static UnitDirectDefense Ensure(Unit unit)
        {
            if (unit == null) return null;

            var existing = unit.GetComponent<UnitDirectDefense>();
            if (existing != null) return existing;

            var created = unit.gameObject.AddComponent<UnitDirectDefense>();

            Debug.Log($"[DirectControl] added UnitDirectDefense to {unit.name}");

            return created;
        }

        public void Configure(DirectDefenseTuning tuning)
        {
            _tuning = tuning;
            _state = new DirectDefenseState(tuning);
        }

        public void SetBlockHeld(bool held)
        {
            State.SetBlockHeld(held, Time.time);
        }

        public bool TryDodge(Vector3 worldDir)
        {
            if (!State.TryStartDodge(worldDir, Time.time)) return false;

            FireDodgeTrigger(worldDir);
            PublishDodged(worldDir);

            return true;
        }

        private void PublishDodged(Vector3 worldDir)
        {
            CoreEventBus.PublishGlobal(new UnitDodgedEvent
            {
                Unit = Self,
                Position = transform.position,
                Direction = new Vector3(worldDir.x, 0f, worldDir.z).normalized
            });
        }

        private void Update()
        {
            var state = State;
            state.Tick(Time.time);

            ReconcileResistance(state);
            PushBlockingParameter(state);
        }

        private void OnDisable()
        {
            RemoveResistanceContribution();
        }

        private void OnDestroy()
        {
            RemoveResistanceContribution();
        }

        private void ReconcileResistance(DirectDefenseState state)
        {
            if (_health == null) _health = GetComponent<UnitHealth>();
            if (_health == null) return;

            var target = state.IsInvulnerable
                ? 1f
                : state.IsBlocking
                    ? Mathf.Clamp01(_tuning.blockDamageReduction)
                    : 0f;

            var delta = target - _appliedResistance;
            if (Mathf.Abs(delta) > 0.0001f)
            {
                if (delta > 0f) _health.AddDamageResistance(DamageType.Melee, delta);
                else _health.RemoveDamageResistance(DamageType.Melee, -delta);
            }

            _appliedResistance = target;
        }

        private void RemoveResistanceContribution()
        {
            if (_health != null && Mathf.Abs(_appliedResistance) > 0.0001f)
                _health.RemoveDamageResistance(DamageType.Melee, _appliedResistance);

            _appliedResistance = 0f;
        }

        private void PushBlockingParameter(DirectDefenseState state)
        {
            if (!TryEnsureAnimator()) return;
            if (!_hasBlockingParameter) return;

            _animator.SetBool(BlockingHash, state.IsBlocking);
        }

        private void FireDodgeTrigger(Vector3 worldDir)
        {
            if (!TryEnsureAnimator()) return;

            switch (DirectMoveMath.ClassifyDodge(worldDir, transform.forward))
            {
                case DodgeDirection.Left:
                    SetTriggerIfPresent(_hasDodgeLeftParameter, DodgeLeftTriggerHash);
                    break;

                case DodgeDirection.Back:
                    if (_hasDodgeBackParameter)
                    {
                        SetTriggerIfPresent(true, DodgeBackTriggerHash);
                        break;
                    }

                    // No back-step state authored: reuse the left dodge rather than staying in locomotion.
                    SetTriggerIfPresent(_hasDodgeLeftParameter, DodgeLeftTriggerHash);
                    break;

                default:
                    // Right and Forward both use the right dodge animation.
                    SetTriggerIfPresent(_hasDodgeRightParameter, DodgeRightTriggerHash);
                    break;
            }
        }

        private void SetTriggerIfPresent(bool parameterExists, int parameterHash)
        {
            if (!parameterExists) return;

            _animator.SetTrigger(parameterHash);
        }

        private bool TryEnsureAnimator()
        {
            // UMA builds the Animator asynchronously, so a null result is retried on later frames.
            if (_animator == null) _animator = GetComponentInChildren<Animator>();
            if (_animator == null) return false;

            RefreshParameterCache();

            return true;
        }

        private void RefreshParameterCache()
        {
            if (ReferenceEquals(_parameterAnimator, _animator)) return;

            _parameterAnimator = _animator;
            _hasBlockingParameter = false;
            _hasDodgeLeftParameter = false;
            _hasDodgeRightParameter = false;
            _hasDodgeBackParameter = false;

            var parameters = _animator.parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                var hash = parameters[i].nameHash;

                if (hash == BlockingHash) _hasBlockingParameter = true;
                else if (hash == DodgeLeftTriggerHash) _hasDodgeLeftParameter = true;
                else if (hash == DodgeRightTriggerHash) _hasDodgeRightParameter = true;
                else if (hash == DodgeBackTriggerHash) _hasDodgeBackParameter = true;
            }
        }
    }
}
