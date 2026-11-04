// Scope: Melee P2 knockout state. Pure-ish: holds IsOut/Until, ticks on Update, publishes
// KnockoutEnded once at wake. It never kills, never changes faction and raises no UnitCollapsedEvent.
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Core;

namespace Zombera.Combat
{
    /// <summary>
    ///     Distinct unconscious state for a takedown KO (PLAN §5.3). A KO'd unit is still alive and
    ///     keeps its faction; callers gate loot/tie/kill interaction on <see cref="CanLoot" />,
    ///     <see cref="CanTie" /> and <see cref="CanKill" />.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UnitKnockout : MonoBehaviour
    {
        private Unit _unit;
        private UnitController _controller;
        private UnitCombat _combat;
        private UnitDirectDefense _defense;
        private PlayerAnimationController _animation;
        private Animator _animator;
        private bool _animationResolved;
        private RuntimeAnimatorController _parameterController;
        private bool _knockedOutParameterChecked;
        private bool _hasKnockedOutParameter;
        private bool _missingKnockedOutParameterLogged;
        private static readonly int KnockedOutHash = Animator.StringToHash("KnockedOut");
        private UnitRestraint _restraint;
        private UnitHealth _health;
        private bool _healthHooked;
        private bool _getUpActive;
        private float _getUpUntil;
        private bool _disabled;

        /// <summary>Seconds the existing get-up clip takes; acting stays held for the whole clip.</summary>
        public const float GetUpSeconds = 1.8333334f;

        /// <summary>True while the unit is unconscious.</summary>
        public bool IsOut { get; private set; }

        /// <summary>True while the wake get-up still holds acting (the clip is playing).</summary>
        public bool IsGettingUp => _getUpActive;

        /// <summary>Owner, resolved lazily so a runtime AddComponent (no Awake in tests) still works.</summary>
        public Unit Target => _unit != null ? _unit : (_unit = GetComponent<Unit>());

        /// <summary>Scaled-clock time the knockout ends; 0 when not out.</summary>
        public float Until { get; private set; }

        /// <summary>Approved rules: a KO'd or tied living person can be looted.</summary>
        public bool CanLoot => IsOut || IsRestrained;

        /// <summary>Approved rules: tie is offered on an unconscious person, never on an awake one.</summary>
        public bool CanTie => IsOut && !IsRestrained;

        /// <summary>Approved rules: an unconscious or tied person can be killed (ordinary murder).</summary>
        public bool CanKill => IsOut || IsRestrained;

        /// <summary>True when a separate <see cref="UnitRestraint" /> currently holds this unit.</summary>
        public bool IsRestrained => ResolveRestraint() != null && _restraint.IsTied;

        private void Awake()
        {
            _unit = GetComponent<Unit>();
        }

        private void OnEnable()
        {
            _disabled = false;
        }

        /// <summary>
        ///     Puts the unit out for <paramref name="seconds"/>. Idempotent: a second call extends the
        ///     wake time to the later of the two instead of restarting a shorter timer.
        /// </summary>
        public void Apply(float seconds)
        {
            if (seconds <= 0f) return;

            var until = Time.time + seconds;
            Until = IsOut && Until > until ? Until : until;
            IsOut = true;
            CancelGetUp();
            HookHealth();
            RefreshSuspension();
        }

        /// <summary>Wakes the unit immediately and publishes <see cref="KnockoutEnded"/> once when alive.</summary>
        public void Wake()
        {
            if (!IsOut) return;

            IsOut = false;
            Until = 0f;

            // A corpse never wakes: a kill during the timer must not publish a late KnockoutEnded, which
            // would drive PerceptionService's wake reaction for a dead unit.
            if (Target != null && Target.IsAlive)
            {
                CoreEventBus.PublishGlobal(new KnockoutEnded
                {
                    Target = Target,
                    Position = transform.position
                });
            }

            // A tie outlives the timer: the unit is conscious but must not move or attack.
            RefreshSuspension();
        }

        /// <summary>Clears the KO without publishing: the kill path and pooling use this.</summary>
        public void ClearSilently()
        {
            if (!IsOut && !_getUpActive) return;

            IsOut = false;
            Until = 0f;
            CancelGetUp();

            // Death/pooling never play a get-up: stay held only if a tie still applies.
            if (IsRestrained)
            {
                SuspendActing();
                PushAnimation(true);
            }
            else
            {
                ResumeActing();
            }
        }

        /// <summary>
        ///     Called by <see cref="UnitRestraint" /> on tie/free/death. Suspend while either state holds;
        ///     once both have ended, hold acting through the get-up clip before resuming.
        /// </summary>
        public void NotifyIncapacitationChanged()
        {
            RefreshSuspension();
        }

        private void RefreshSuspension()
        {
            if (_disabled)
            {
                CancelGetUp();
                SetActingSuspended(false);
                PushAnimation(false);
                return;
            }

            if (IsOut || IsRestrained)
            {
                CancelGetUp();
                SuspendActing();
                PushAnimation(true);
                return;
            }

            if (IsDead())
            {
                CancelGetUp();
                ResumeActing();
                return;
            }

            BeginGetUpHold();
        }

        private void BeginGetUpHold()
        {
            if (_getUpActive) return;

            // Acting stays suspended for the clip, but the animator bool is already false so the
            // controller leaves the fall state and plays its one-shot get-up.
            _getUpActive = true;
            _getUpUntil = Time.time + GetUpSeconds;
            SetActingSuspended(true);
            PushAnimation(false);
        }

        private void CancelGetUp()
        {
            _getUpActive = false;
            _getUpUntil = 0f;
        }

        // One resolution per KO, not per frame. UnitKnockout is added lazily at KO time, so the owner may not
        // have wired these yet when Awake runs; resolve on first use and keep the result.
        private void SuspendActing()
        {
            SetActingSuspended(true);
        }

        private void ResumeActing()
        {
            SetActingSuspended(false);
            PushAnimation(false);
        }

        private void SetActingSuspended(bool suspended)
        {
            ResolveActors();

            _controller?.SetKnockedOut(suspended);
            _combat?.SetKnockedOut(suspended);
            _defense?.SetKnockedOut(suspended);
        }

        /// <summary>
        ///     Pushes the KO bool to the body that actually plays it. Only the player carries a
        ///     <see cref="PlayerAnimationController" /> (added by PlayerInputController.Initialization); every
        ///     other human — Survivor.prefab and the UMA civilians — runs the same
        ///     Player_Default.controller through a bare Animator, so without this fallback their KO never left
        ///     the idle state and the get-up clip never played.
        /// </summary>
        private void PushAnimation(bool knockedOut)
        {
            ResolveAnimationTarget();
            if (_animation != null) { _animation.SetKnockedOut(knockedOut); return; }
            if (_animator == null) return;

            var controller = _animator.runtimeAnimatorController;
            if (controller == null) return;

            // The runtime controller can be swapped: re-read the parameter list for each new controller,
            // and log a missing KnockedOut bool once per controller instead of warning on every push.
            if (!_knockedOutParameterChecked || _parameterController != controller)
            {
                _parameterController = controller;
                _knockedOutParameterChecked = true;
                _hasKnockedOutParameter = HasKnockedOutParameter(_animator);
                _missingKnockedOutParameterLogged = false;
            }

            if (!_hasKnockedOutParameter)
            {
                LogMissingKnockedOutParameterOnce();
                return;
            }

            _animator.SetBool(KnockedOutHash, knockedOut);
        }

        /// <summary>
        ///     Resolve once, but only after finding a body. A UMA avatar is built over later frames, so
        ///     caching a null result would leave the KO bool permanently unwritten for that body.
        /// </summary>
        private void ResolveAnimationTarget()
        {
            if (_animationResolved && _animation == null && _animator == null) _animationResolved = false;
            if (_animationResolved) return;

            _animation = Target != null ? Target.GetComponent<PlayerAnimationController>() : null;
            if (_animation == null && Target != null) _animator = Target.GetComponentInChildren<Animator>();
            _animationResolved = _animation != null || _animator != null;
        }

        private static bool HasKnockedOutParameter(Animator animator)
        {
            var parameters = animator.parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].nameHash == KnockedOutHash &&
                    parameters[i].type == AnimatorControllerParameterType.Bool) return true;
            }

            return false;
        }

        private void LogMissingKnockedOutParameterOnce()
        {
            if (_missingKnockedOutParameterLogged) return;

            _missingKnockedOutParameterLogged = true;
            Debug.LogWarning("[UnitKnockout] Animator controller has no bool parameter 'KnockedOut'; " +
                             "the KO pose is skipped for '" + name + "'.");
        }

        private void ResolveActors()
        {
            if (_controller == null) _controller = Target != null ? Target.Controller : null;
            if (_combat == null) _combat = Target != null ? Target.Combat : null;
            if (_defense == null) _defense = Target != null ? Target.GetComponent<UnitDirectDefense>() : null;
        }

        private UnitRestraint ResolveRestraint()
        {
            if (_restraint == null) _restraint = GetComponent<UnitRestraint>();
            return _restraint;
        }

        private bool IsDead()
        {
            var health = Target != null ? Target.Health : null;
            return health != null && health.IsDead;
        }

        private void HookHealth()
        {
            if (_healthHooked) return;

            _health = GetComponent<UnitHealth>();
            if (_health == null) return;

            _health.Died += OnDied;
            _healthHooked = true;
        }

        private void OnDied()
        {
            // Death ends the KO now, silently: the wake timer must not publish for a corpse.
            ClearSilently();
        }

        /// <summary>
        ///     A pooled body is deactivated while its object is reused. Clear the state and the suspension
        ///     silently: the next activation is a different person, and a stale wake would raise the old
        ///     attacker's awareness (PerceptionService.OnKnockoutEnded).
        /// </summary>
        private void OnDisable()
        {
            var wasSuspended = IsOut || _getUpActive;
            _disabled = true;
            CancelGetUp();
            if (!wasSuspended) return;

            IsOut = false;
            Until = 0f;
            ResumeActing();
        }

        private void Update()
        {
            if (_getUpActive)
            {
                if (Time.time < _getUpUntil) return;

                _getUpActive = false;
                ResumeActing();
                return;
            }

            if (!IsOut) return;
            if (Time.time < Until) return;

            Wake();
        }
    }
}
