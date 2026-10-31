using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Combat
{
    /// <summary>
    ///     Plays the swing combat announced. One component per unit: it listens for
    ///     <see cref="CombatAttackWindupEvent" />, ignores every event whose attacker is not its own
    ///     <see cref="Unit" />, and cross-fades to the catalog row's state for the announced
    ///     <see cref="CombatAttackStyle" />. It never rolls, never reads a weight and never registers a presentation
    ///     selection — the manager owns all three. A state missing from this unit's controller is logged once per
    ///     unit+state and nothing else is played.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CombatSwingAnimator : MonoBehaviour
    {
        [Header("References")] [SerializeField]
        private Unit unit;

        [SerializeField] private Animator animator;

        [Header("Playback")] [SerializeField] [Min(0f)]
        private float crossFadeSeconds = 0.04f;

        [Tooltip("Do not play a windup whose defender is farther than this (0 = no distance gate).")]
        [SerializeField] [Min(0f)]
        private float maxWindupDistance;

        [SerializeField] private bool subscribeToWindupEvents = true;

        /// <summary>Matches the serialized setup <c>ApplyF7Prefabs</c> writes for every target prefab.</summary>
        public const float DefaultCrossFadeSeconds = 0.04f;

        /// <summary>Matches the serialized setup <c>ApplyF7Prefabs</c> writes for every target prefab.</summary>
        public const float DefaultWindupDistance = 1.6f;

        /// <summary>The float a scaled attack state reads. Added to the controller by AddSwingSpeedParam.</summary>
        public const string SwingSpeedParameter = "SwingSpeed";

        /// <summary>How long Update keeps retrying for a bus that does not exist yet.</summary>
        private const float MissingBusRetrySeconds = 10f;

        private readonly HashSet<int> _loggedMissingStates = new();

        // SupportsSwingSpeed is cached per animator AND per controller: Animator.parameters allocates, and the
        // player's avatar recreates its Animator on a race change, so both can move under us.
        private Animator _speedParameterAnimator;
        private RuntimeAnimatorController _speedParameterController;
        private bool _supportsSwingSpeed;
        private bool _loggedMissingAnimator;
        private bool _loggedMissingBus;
        private bool _subscribed;
        private bool _subscribeRetryExhausted;
        private float _subscribeRetryDeadline;

        /// <summary>The unit this component presents; resolved from the same GameObject when unassigned.</summary>
        public Unit Unit => unit != null ? unit : unit = GetComponent<Unit>();

        /// <summary>
        ///     True when the current animator exposes the SwingSpeed float. Cached: the answer is re-read only
        ///     when the animator reference or its controller changes, because <c>Animator.parameters</c>
        ///     allocates.
        /// </summary>
        public bool SupportsSwingSpeed
        {
            get
            {
                var resolved = ResolveAnimator();
                return resolved != null && SupportsSwingSpeedOn(resolved);
            }
        }

        private void Awake()
        {
            _ = Unit;
            _ = ResolveAnimator();
        }

        private void OnEnable()
        {
            _subscribeRetryExhausted = false;
            _subscribeRetryDeadline = Time.unscaledTime + MissingBusRetrySeconds;
            TrySubscribe();
        }

        private void Update()
        {
            // Mirrors the existing listeners (PlayerAnimationController.Lifecycle.cs:59): OnEnable subscribes when
            // the bus already exists, Update retries when the unit was enabled first. Once subscribed this is one
            // bool read per frame.
            if (_subscribed || _subscribeRetryExhausted || !subscribeToWindupEvents) return;

            TrySubscribe();
            if (_subscribed || Time.unscaledTime < _subscribeRetryDeadline) return;

            _subscribeRetryExhausted = true;
            LogMissingBus();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        /// <summary>
        ///     Turns automatic windup playback on or off. Zombies turn it off and let their animation controller
        ///     forward the event after its own distance gate.
        /// </summary>
        public void SetWindupSubscription(bool value)
        {
            subscribeToWindupEvents = value;
            if (value)
            {
                _subscribeRetryExhausted = false;
                _subscribeRetryDeadline = Time.unscaledTime + MissingBusRetrySeconds;
                TrySubscribe();
            }
            else
            {
                Unsubscribe();
            }
        }

        /// <summary>
        ///     Hidden-runtime-wiring safety net (AGENTS.md §3): a prefab that missed the apply step let its
        ///     animation controller call playback on a null component and play nothing, silently. This adds the
        ///     component idempotently, configures it exactly like <c>ApplyF7Prefabs</c> does, and logs once per
        ///     controller. <paramref name="logged" /> is the caller's once flag; it is set only when a component
        ///     is actually added, so repeated calls neither add a second component nor log again.
        /// </summary>
        public static CombatSwingAnimator EnsureAttached(Component owner, bool autoSubscribe, ref bool logged,
            out bool created)
        {
            created = false;
            if (owner == null) return null;

            var existing = owner.GetComponentInChildren<CombatSwingAnimator>();
            if (existing != null) return existing;

            var component = owner.gameObject.AddComponent<CombatSwingAnimator>();
            component.ConfigurePlayback(DefaultCrossFadeSeconds, DefaultWindupDistance, autoSubscribe);
            created = true;

            if (logged) return component;

            logged = true;
            Debug.LogWarning(
                $"[CombatSwingAnimator] {owner.name}: no CombatSwingAnimator on this prefab; added one at runtime " +
                $"(fade={DefaultCrossFadeSeconds:0.##}s, windupDistance={DefaultWindupDistance:0.##}m, " +
                $"autoSubscribe={autoSubscribe}). Re-run ApplyF7Prefabs to serialize it.");
            return component;
        }

        /// <summary>Serialized setup used by the prefab apply script (step 13), never at runtime.</summary>
        public void ConfigurePlayback(float fadeSeconds, float windupDistance, bool autoSubscribe)
        {
            crossFadeSeconds = Mathf.Max(0f, fadeSeconds);
            maxWindupDistance = Mathf.Max(0f, windupDistance);
            SetWindupSubscription(autoSubscribe);
        }

        /// <summary>Play the row for the announced style at authored speed. Returns false when it cannot play.</summary>
        public bool PlaySwing(CombatAttackStyle style)
        {
            return PlaySwing(style, 1f);
        }

        private bool PlaySwing(CombatAttackStyle style, float swingSpeed)
        {
            var row = CombatSwingCatalog.FindRow(style);
            if (row == null || string.IsNullOrEmpty(row.StateName))
            {
                LogMissingState(Animator.StringToHash(style.ToString()), style);
                return false;
            }

            return PlayState(row.StateName, row.TriggerName, swingSpeed);
        }

        /// <summary>Forwarded by a controller that gates the windup itself (the zombie path).</summary>
        public bool PlayAnnouncedSwing(CombatAttackWindupEvent windup)
        {
            if (!IsOwnAttacker(windup) || !IsWithinDistance(windup.Defender)) return false;

            return PlaySwing(windup.AttackStyle, NormalizeSwingSpeed(windup.SwingSpeed));
        }

        /// <summary>True while the current state, or the next state of a transition, is a catalog attack state.</summary>
        public bool IsSwingStateActive()
        {
            var resolved = ResolveAnimator();
            if (resolved == null) return false;

            if (CombatSwingCatalog.IsSwingStateHash(resolved.GetCurrentAnimatorStateInfo(0).shortNameHash))
                return true;

            if (!resolved.IsInTransition(0)) return false;

            return CombatSwingCatalog.IsSwingStateHash(resolved.GetNextAnimatorStateInfo(0).shortNameHash);
        }

        private void HandleWindup(CombatAttackWindupEvent windup)
        {
            if (!IsOwnAttacker(windup) || !IsWithinDistance(windup.Defender)) return;

            _ = PlaySwing(windup.AttackStyle, NormalizeSwingSpeed(windup.SwingSpeed));
        }

        private bool IsOwnAttacker(CombatAttackWindupEvent windup)
        {
            var owner = Unit;
            return owner != null && windup.Attacker == owner;
        }

        private bool IsWithinDistance(Unit defender)
        {
            if (maxWindupDistance <= 0f || defender == null) return true;

            var delta = defender.transform.position - transform.position;
            delta.y = 0f;
            return delta.sqrMagnitude <= maxWindupDistance * maxWindupDistance;
        }

        private bool PlayState(string stateName, string triggerName, float swingSpeed)
        {
            var resolved = ResolveAnimator();
            if (resolved == null)
            {
                LogMissingAnimator();
                return false;
            }

            var stateHash = Animator.StringToHash(stateName);
            if (!resolved.HasState(0, stateHash))
            {
                LogMissingState(stateHash, stateName);
                return false;
            }

            // The cross-fade enters the state directly, so setting the row's trigger would never be consumed:
            // every attack AnyState transition has CanTransitionToSelf off, and the set trigger would replay the
            // swing when this state exits (animation-timing.md §1A). Reset it instead, which also clears a stale
            // trigger left by any other playback path.
            if (!string.IsNullOrEmpty(triggerName) && HasTrigger(resolved, triggerName))
                resolved.ResetTrigger(triggerName);

            // The float persists between states, so every swing writes it, including the unscaled 1. An animator
            // without the parameter is left alone: its states run at authored speed either way.
            ApplySwingSpeed(resolved, swingSpeed);

            resolved.CrossFadeInFixedTime(stateName, Mathf.Max(0f, crossFadeSeconds), 0);
            return true;
        }

        private void ApplySwingSpeed(Animator resolved, float swingSpeed)
        {
            if (!SupportsSwingSpeedOn(resolved)) return;

            resolved.SetFloat(SwingSpeedParameter, NormalizeSwingSpeed(swingSpeed));
        }

        private static float NormalizeSwingSpeed(float swingSpeed)
        {
            return swingSpeed > 0f ? swingSpeed : 1f;
        }

        private bool SupportsSwingSpeedOn(Animator resolved)
        {
            var controller = resolved.runtimeAnimatorController;
            if (resolved == _speedParameterAnimator && controller == _speedParameterController)
                return _supportsSwingSpeed;

            _speedParameterAnimator = resolved;
            _speedParameterController = controller;
            _supportsSwingSpeed = HasFloatParameter(resolved, SwingSpeedParameter);
            return _supportsSwingSpeed;
        }

        private Animator ResolveAnimator()
        {
            // The player's DynamicCharacterAvatar destroys and recreates the Animator on a race change, so a
            // cached reference can go null or disabled at any time.
            if (animator != null && animator.isActiveAndEnabled) return animator;

            animator = GetComponentInChildren<Animator>();
            if (animator != null) _loggedMissingAnimator = false;

            return animator;
        }

        private static bool HasTrigger(Animator resolved, string triggerName)
        {
            var parameters = resolved.parameters;
            if (parameters == null) return false;

            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter.type == AnimatorControllerParameterType.Trigger && parameter.name == triggerName)
                    return true;
            }

            return false;
        }

        private static bool HasFloatParameter(Animator resolved, string parameterName)
        {
            var parameters = resolved.parameters;
            if (parameters == null) return false;

            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter.type == AnimatorControllerParameterType.Float && parameter.name == parameterName)
                    return true;
            }

            return false;
        }

        private void TrySubscribe()
        {
            if (_subscribed || !subscribeToWindupEvents || !CoreEventBus.HasInstance) return;

            CoreEventBus.Instance.Subscribe<CombatAttackWindupEvent>(HandleWindup);
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_subscribed) return;

            CoreEventBus.Instance?.Unsubscribe<CombatAttackWindupEvent>(HandleWindup);
            _subscribed = false;
        }

        private void LogMissingAnimator()
        {
            if (_loggedMissingAnimator) return;

            _loggedMissingAnimator = true;
            Debug.LogWarning($"[CombatSwingAnimator] {name}: no Animator found; swings will not play.");
        }

        private void LogMissingBus()
        {
            if (_loggedMissingBus) return;

            _loggedMissingBus = true;
            Debug.LogWarning(
                $"[CombatSwingAnimator] {name}: CoreEventBus never appeared after {MissingBusRetrySeconds:0}s; " +
                "windup events will not be received.");
        }

        private void LogMissingState(int stateHash, string stateName)
        {
            if (!_loggedMissingStates.Add(stateHash)) return;

            Debug.LogWarning($"[CombatSwingAnimator] {name}: state '{stateName}' is missing; swing not played.");
        }

        private void LogMissingState(int stateHash, CombatAttackStyle style)
        {
            LogMissingState(stateHash, style.ToString());
        }
    }
}
