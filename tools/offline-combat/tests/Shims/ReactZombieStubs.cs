#if REACT_VARIANT
// Test-only partial for the react copy of ZombieAnimationController.CombatEvents.cs. It provides exactly the
// fields and callbacks that partial reads from the real controller base/variants/utilities files (which are not
// offline-compilable), so the production TriggerHit / HandleDamaged code under test is compiled verbatim.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

namespace UnityEngine.AI
{
    /// <summary>Present only so the react file's `using UnityEngine.AI` resolves; nothing there uses it.</summary>
    public class NavMeshAgent : Behaviour
    {
    }
}

namespace Zombera.AI
{
    public sealed partial class ZombieAnimationController : MonoBehaviour
    {
        private bool _healthSubscribed;
        private bool _combatTickSubscribed;
        private UnitHealth unitHealth;
        private Unit unit;
        private Animator animator;
        private bool triggerAttackFromCombatTicks = true;
        private bool triggerDodgeFromCombatTicks = true;
        private bool triggerHitFromCombatTicks = true;
        private int _attackWindupsSkipped;
        private CombatSwingAnimator _combatSwingAnimator;
        private bool _loggedRuntimeSwingWiring;
        private bool stunOnPlayerMeleeHits;
        private float playerHitStunSeconds = 1f;
        private float criticalPlayerHitStunBonusSeconds;
        private ZombieStateMachine _zombieStateMachine;
        private int _lastDodgeTriggerFrame = -1;
        private int _lastHitTriggerFrame = -1;
        private bool _hasAttackTrigger = true;
        private int _attackTriggerHash = Animator.StringToHash("AttackTrigger");
        private bool _hasDodgeTrigger;
        private bool _hasHitTrigger = true;
        private int _dodgeTriggerHash = Animator.StringToHash("DodgeTrigger");
        private int _hitTriggerHash = Animator.StringToHash("HitTrigger");
        private AnimationClip baseDodgeClip;
        private AnimationClip baseLocomotionClip;
        private AnimationClip baseHitClip;
        private readonly List<AnimationClip> _dodgeVariants = new();
        private readonly List<AnimationClip> _locomotionVariants = new();
        private readonly List<AnimationClip> _hitVariants = new();
        private readonly List<AnimationClip> _filteredHitVariants = new();
        private readonly List<float> _filteredHitVariantWeights = new();
        private float damageForMaxHitWeight = 24f;
        private bool useWeightedHitReactions = true;
        private WeightedHitReactionRule[] weightedHitReactionRules = Array.Empty<WeightedHitReactionRule>();
        private float unmatchedHitReactionBaseWeight = 1f;
        private float _cachedIncomingHitDamage;
        private float _cachedIncomingHitStunChance01;
        private CombatReactionArea _cachedIncomingHitReactionArea;
        private float _cachedIncomingHitContextExpiresAt;
        private float cachedCombatHitContextTtlSeconds = 0.25f;
        private float maxAttackWindupAnimationDistance = 1.6f;

        /// <summary>Every clip the variant helpers were asked to apply, in order (the harness's observable).</summary>
        public static readonly List<AnimationClip> AppliedVariants = new();

        private void HandleDied()
        {
        }

        private void TryApplyRandomVariant(AnimationClip baseClip, List<AnimationClip> variants,
            bool ignoreVariantToggle = false)
        {
            if (variants == null || variants.Count == 0) return;
            AppliedVariants.Add(variants[0]);
        }

        private void TryApplySpecificVariant(AnimationClip baseClip, AnimationClip candidate,
            bool ignoreVariantToggle = false)
        {
            if (candidate != null) AppliedVariants.Add(candidate);
        }

        private static bool ContainsAny(string value, params string[] tokens)
        {
            if (string.IsNullOrEmpty(value) || tokens == null) return false;
            for (var i = 0; i < tokens.Length; i++)
                if (!string.IsNullOrEmpty(tokens[i]) && value.Contains(tokens[i].ToLowerInvariant())) return true;
            return false;
        }

        private sealed class WeightedHitReactionRule
        {
            public string[] clipNameKeywords;
            public float baseWeight = 0.5f;
            public float damageInfluence;
            public float stunChanceInfluence;
            public float minDamage01;
            public float minStunChance01;
        }

        private static class ClipNameTokenUtility
        {
            public static bool Matches(string value, params string[] tokens)
            {
                return ContainsAny(value, tokens);
            }
        }
    }

    public sealed class ZombieStateMachine : MonoBehaviour
    {
        public void ApplyCombatStun(float seconds)
        {
        }
    }
}
#endif
