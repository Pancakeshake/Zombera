// Scope: the pure option order and the click-time eligibility for the KO-body choice panel. No UI, no
// Unity calls beyond the Unit reads the shared rules already do, so the order and the re-check are
// testable offline. Kill is never first: tie/free leads, cancel is always offered.
using Zombera.Characters;

namespace Zombera.Interaction
{
    /// <summary>Builds and re-checks the hold-choice options for one downed body.</summary>
    public static class KoBodyChoiceModel
    {
        public const int MaxOptions = 3;

        /// <summary>
        ///     Fills <paramref name="options"/> in display order and returns the count. An unconscious
        ///     person offers Tie, Kill, Cancel; a tied one offers Free, Kill, Cancel. Kill is second.
        /// </summary>
        public static int FillOptions(Unit target, KoBodyAction[] options)
        {
            if (options == null || options.Length < MaxOptions) return 0;

            if (KoBodyRules.CanFree(target))
            {
                options[0] = KoBodyAction.Free;
                options[1] = KoBodyAction.Kill;
                options[2] = KoBodyAction.Cancel;
                return MaxOptions;
            }

            if (KoBodyRules.CanTie(target))
            {
                options[0] = KoBodyAction.Tie;
                options[1] = KoBodyAction.Kill;
                options[2] = KoBodyAction.Cancel;
                return MaxOptions;
            }

            options[0] = KoBodyAction.Cancel;
            return 1;
        }

        /// <summary>Re-checks the clicked action against the state now, not the state at open time.</summary>
        public static bool IsActionAllowed(KoBodyAction action, Unit target)
        {
            switch (action)
            {
                case KoBodyAction.Tie:
                    return KoBodyRules.CanTie(target);
                case KoBodyAction.Free:
                    return KoBodyRules.CanFree(target);
                case KoBodyAction.Kill:
                    return KoBodyRules.CanKill(target);
                case KoBodyAction.Cancel:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>True while the panel may stay open: actor and target still valid and in reach.</summary>
        public static bool IsStillOpen(Unit actor, Unit target, UnityEngine.Vector3 actorPosition, float reach)
        {
            if (!KoBodyRules.CanAct(actor) || !KoBodyRules.IsLootable(target)) return false;

            if (target == null) return false;

            var effectiveReach = reach > 0.1f ? reach : 0.1f;
            return (target.transform.position - actorPosition).sqrMagnitude <= effectiveReach * effectiveReach;
        }
    }
}
