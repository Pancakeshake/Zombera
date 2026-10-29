// Scope: direct-control combat — a defender-less swing (animation only) and the "this unit is driven by the
// player" query every automatic combat path asks before it acts on that unit.

#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Core;

#endregion

namespace Zombera.Combat
{
    public sealed partial class CombatEncounterManager
    {
        /// <summary>
        ///     A swing with no defender: the same per-unit clock, style resolution and windup announcement a real
        ///     swing uses, so the attacker's clip plays, but nothing is rolled, nothing is queued for contact and
        ///     no damage can be applied. No encounter is opened or touched.
        /// </summary>
        public bool TryRequestWhiff(Unit attacker)
        {
            if (attacker == null || !attacker.IsAlive) return false;

            var profile = ResolveSwingProfile(attacker);
            if (!_swingClock.TryBeginSwing(attacker.GetInstanceID(), Time.time, profile.SwingSeconds,
                    profile.HitAtSeconds, out _))
                return false;

            // A null defender is tolerated by both listeners: CombatSwingAnimator's distance gate returns true for
            // null, and PlayerAnimationController's IsWithinAttackAnimationDistance does the same.
            PublishWindup(0, attacker, null, 0f, profile);
            return true;
        }

        /// <summary>
        ///     The distance within which a melee hit actually lands at contact. A direct swing must be requested
        ///     inside this range or the resolve converts it to a miss; the encounter engage range is not this.
        /// </summary>
        public float RequiredMeleeHitRange => Mathf.Max(0.1f, requiredMeleeHitRange);

        /// <summary>True when the player drives this unit directly, so its swing comes from the mouse, not us.</summary>
        private static bool IsManualAttacker(Unit unit) => DirectControlRegistry.IsDirectlyControlled(unit);

        /// <summary>
        ///     Announces a landed melee hit the defender blocked. Called only after the damage is applied, so
        ///     the post-resistance multiplier reflects the block that was actually in force for this hit.
        /// </summary>
        private static void PublishBlockedHit(Unit attacker, Unit defender, float damage)
        {
            if (defender == null) return;

            var defense = defender.GetComponent<UnitDirectDefense>();
            if (defense == null || !defense.IsBlocking) return;

            var health = defender.Health;
            var multiplier = health != null ? health.GetDamageMultiplier(DamageType.Melee) : 1f;

            CoreEventBus.PublishGlobal(new UnitBlockedHitEvent
            {
                Defender = defender,
                Attacker = attacker,
                Position = defender.transform.position,
                DamageAfterBlock = Mathf.Max(0f, damage) * multiplier
            });
        }
    }
}
