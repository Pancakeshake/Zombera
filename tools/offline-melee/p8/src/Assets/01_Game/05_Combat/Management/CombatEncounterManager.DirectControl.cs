// Scope: direct-control combat — a defender-less swing (animation only) and the "this unit is driven by the
// player" query every automatic combat path asks before it acts on that unit.

#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;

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
            ReleaseMoveLeaver(attacker);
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
    }
}
