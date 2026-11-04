// Scope: pure gates for the KO-body interaction. The provider owns the calls; these rules keep the
// eligibility readable and testable without a scene. Theft is not decided here: the inventory transfer
// route reports it when owned items actually move, so opening the loot window is not a crime.
using Zombera.Characters;
using Zombera.Combat;

namespace Zombera.Interaction
{
    /// <summary>Which action a hold gesture selected; <see cref="None"/> means no choice was opened.</summary>
    public enum KoBodyAction
    {
        None = 0,
        Loot = 1,
        Tie = 2,
        Kill = 3,
        Free = 4,
        Choice = 5,
        Cancel = 6
    }

    /// <summary>Approved eligibility: tap loots a downed living person, hold offers tie/free/kill.</summary>
    public static class KoBodyRules
    {
        /// <summary>Hold threshold; a press shorter than this is a tap.</summary>
        public const float HoldSeconds = 0.35f;

        /// <summary>The actor must be alive, not KO'd and not tied.</summary>
        public static bool CanAct(Unit actor)
        {
            return actor != null && actor.IsAlive && !UnitIncapacitation.IsDowned(actor);
        }

        /// <summary>A living, non-zombie unit that is KO'd or tied can be looted.</summary>
        public static bool IsLootable(Unit target)
        {
            return target != null && target.IsAlive && !UnitIncapacitation.IsZombie(target) &&
                   UnitIncapacitation.IsDowned(target);
        }

        /// <summary>Tie is offered only while the target is unconscious and not already tied.</summary>
        public static bool CanTie(Unit target)
        {
            if (!IsLootable(target)) return false;

            var knockout = target.GetComponent<UnitKnockout>();
            return knockout != null && knockout.CanTie;
        }

        /// <summary>Kill is offered on a living, non-zombie KO'd or tied person.</summary>
        public static bool CanKill(Unit target)
        {
            return IsLootable(target);
        }

        /// <summary>Free is offered only on a tied living person.</summary>
        public static bool CanFree(Unit target)
        {
            if (target == null || !target.IsAlive || UnitIncapacitation.IsZombie(target)) return false;

            var restraint = target.GetComponent<UnitRestraint>();
            return restraint != null && restraint.IsTied;
        }

        /// <summary>Tap below <see cref="HoldSeconds"/>; anything at or above it opens the choice.</summary>
        public static KoBodyAction ClassifyPress(float heldSeconds)
        {
            return heldSeconds < HoldSeconds ? KoBodyAction.Loot : KoBodyAction.Choice;
        }
    }
}
