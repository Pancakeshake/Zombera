// Scope: Melee P2 takedown resolution. Stealth owns the rules and the success roll; this entry
// TAKES the outcome, applies it through the manager's one damage path and never rolls success.
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat.Melee;
using Zombera.Core;

namespace Zombera.Combat
{
    public sealed partial class CombatEncounterManager
    {
        /// <summary>
        ///     Applies a takedown outcome produced by Stealth's <c>TakedownRules.Resolve</c>. There is
        ///     no RNG parameter and no roll here: <paramref name="success"/> is the outcome.
        /// </summary>
        /// <param name="attacker">The unit performing the takedown.</param>
        /// <param name="target">The unit receiving it.</param>
        /// <param name="mode">Assassinate or Knockout; must match the weapon class (PLAN §5.1).</param>
        /// <param name="weaponClass">Blade / Blunt / Unarmed; Improvised has no takedown.</param>
        /// <param name="success">Stealth's resolved success flag.</param>
        /// <returns>True when the attempt was a valid takedown and was applied.</returns>
        public bool TryResolveMeleeTakedown(Unit attacker, Unit target, TakedownKind mode,
            MeleeClass weaponClass, bool success)
        {
            if (attacker == null || target == null || attacker == target) return false;
            if (!attacker.IsAlive || !target.IsAlive || target.Health == null) return false;
            if (!IsTakedownModeValid(mode, weaponClass)) return false;

            var targetType = IsZombie(target) ? TakedownTargetType.Zombie : TakedownTargetType.Human;
            var strengthLevel = ResolveStrengthLevel(attacker);
            var result = MeleeTakedownModel.Resolve(success, weaponClass, targetType, strengthLevel);
            if (result.Kind == TakedownKind.None) return false;

            var profile = MeleeClassProfiles.For(weaponClass);
            var normalDamage = MeleeDamageModel.SwingDamage(profile, false, strengthLevel, MeleeOutcome.Hit);

            if (result.KnockedOut)
            {
                ApplyKnockout(target, result.KnockoutSeconds);
                ResolveStats(attacker)?.RecordMeleeTakedown(false);
                return true;
            }

            if (result.Lethal)
            {
                ApplyLethalTakedown(attacker, target, normalDamage);
                ResolveStats(attacker)?.RecordMeleeTakedown(true);
                return true;
            }

            // Failure (x2 + guaranteed heavy stagger) or a zombie KO degraded to a guaranteed stagger.
            var damage = result.DegradedToStagger
                ? normalDamage
                : MeleeDamageModel.TakedownFailureDamage(normalDamage);

            var eligible = IsXpTargetEligible(attacker, target);
            var dead = target.Health != null && target.Health.IsDead;
            if (!dead)
            {
                DamageSystem.ApplyDamage(target.Health, damage, DamageType.Melee, attacker.gameObject);
                PublishBlockedHit(attacker, target, damage);
                if (eligible) AwardMeleeXp(attacker, target, MeleeOutcome.Hit, eligible, Time.time);
            }

            PublishTakedownResolved(attacker, target, damage, result.Lethal);
            return true;
        }

        private static bool IsTakedownModeValid(TakedownKind mode, MeleeClass weaponClass)
        {
            if (weaponClass == MeleeClass.Improvised) return false;

            switch (mode)
            {
                case TakedownKind.Assassinate:
                    return weaponClass == MeleeClass.Blade;
                case TakedownKind.Knockout:
                    return weaponClass is MeleeClass.Blunt or MeleeClass.Unarmed;
                default:
                    return false;
            }
        }

        private static bool IsZombie(Unit unit)
        {
            return unit.Faction == UnitFaction.Zombie || unit.Role == UnitRole.Zombie;
        }

        private static UnitKnockout GetOrAddKnockout(Unit target)
        {
            var knockout = target.GetComponent<UnitKnockout>();
            if (knockout != null) return knockout;

            return target.gameObject.AddComponent<UnitKnockout>();
        }

        private static void ApplyKnockout(Unit target, float seconds)
        {
            if (seconds <= 0f) return;

            // A KO is a distinct state: no damage, no death, no faction change and no UnitCollapsedEvent.
            GetOrAddKnockout(target).Apply(seconds);
        }

        /// <summary>
        ///     Assassination is lethal and ignores damage reduction: it applies the target's current
        ///     health as one damage application through <see cref="UnitHealth.TakeDamage"/>, the same
        ///     method <see cref="DamageSystem"/> calls, without the resistance multiplier.
        /// </summary>
        private static void ApplyLethalTakedown(Unit attacker, Unit target, float normalDamage)
        {
            if (target.Health == null || target.Health.IsDead) return;

            // Lethal through the normal damage application (so UnitDeathEvent fires), with the
            // resistance multiplier divided out so the blow cannot be reduced below current health.
            var multiplier = Mathf.Max(0.01f, target.Health.GetDamageMultiplier(DamageType.Melee));
            var lethalDamage = Mathf.Max(normalDamage, target.Health.CurrentHealth / multiplier);
            DamageSystem.ApplyDamage(target.Health, lethalDamage, DamageType.Melee,
                attacker != null ? attacker.gameObject : null);
            PublishBlockedHit(attacker, target, lethalDamage);
        }

        /// <summary>
        ///     One resolved tick for the melee SFX path. Only a FAILED or degraded takedown reaches
        ///     this; success publishes none and no separate takedown audio event exists.
        /// </summary>
        private void PublishTakedownResolved(Unit attacker, Unit target, float damage, bool lethal)
        {
            CoreEventBus.PublishGlobal(new CombatTickResolvedEvent
            {
                EncounterId = 0,
                Attacker = attacker,
                Defender = target,
                AttackStyle = CombatAttackStyle.Unknown,
                PreferredReactionArea = CombatReactionArea.Chest,
                DidHit = true,
                IsGraze = false,
                IsCritical = lethal,
                IsTakedown = true,
                Damage = damage,
                HitChance01 = 1f,
                AttackerStunChance01 = 1f
            });
        }
    }
}
