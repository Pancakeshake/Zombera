// Scope: the single decision "may this unit be enlisted into the squad?".
//
// Unity-free on purpose: the offline NUnit project links this file directly, so the rule the spawner and
// the click-selection path use is the same rule those tests assert. Callers map UnitRole through
// UnitSquadEnlistment (Zombera.World) before asking.
namespace Zombera.Systems
{
    public enum SquadEnlistmentRole
    {
        Player,
        SquadMember,
        Survivor,
        Other
    }

    public static class SquadEnlistmentPolicy
    {
        /// <summary>
        ///     Only the player and a unit that recruitment already promoted to
        ///     <see cref="SquadEnlistmentRole.SquadMember" /> may be enlisted. An unrecruited Survivor is never
        ///     a squad candidate, and a police officer never is.
        /// </summary>
        public static bool ShouldEnlist(SquadEnlistmentRole role, bool isPoliceOfficer)
        {
            if (isPoliceOfficer) return false;

            return role is SquadEnlistmentRole.Player
                or SquadEnlistmentRole.SquadMember;
        }

        /// <summary>
        ///     Only a unit recruitment already promoted to <see cref="SquadEnlistmentRole.SquadMember" /> is
        ///     written as a saved squad row. An unrecruited Survivor is never a row, and a police officer never
        ///     is. The player is captured by its own save case, so it is deliberately not admitted here.
        /// </summary>
        public static bool ShouldCaptureOnSave(SquadEnlistmentRole role, bool isPoliceOfficer)
        {
            if (isPoliceOfficer) return false;

            return role is SquadEnlistmentRole.SquadMember;
        }
    }
}
