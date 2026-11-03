// Scope: the Unity-facing bridge between a Unit and SquadEnlistmentPolicy. Lives in Zombera.World because
// that assembly owns the spawn, click-selection and save-restore call sites; the predicate it calls is the
// Unity-free SquadEnlistmentPolicy in Zombera.Gameplay so the offline tests can link it.
using Zombera.Characters;
using Zombera.Wanted.Host;

namespace Zombera.Systems
{
    public static class UnitSquadEnlistment
    {
        public static bool ShouldEnlist(Unit unit)
        {
            if (unit == null) return false;

            return SquadEnlistmentPolicy.ShouldEnlist(
                ToEnlistmentRole(unit.Role),
                PoliceOfficerTag.IsOfficer(unit));
        }

        /// <summary>Enlists only a player or an already-recruited squad member; null for anything else.</summary>
        public static SquadMember EnsureSquadMember(Unit unit)
        {
            if (!ShouldEnlist(unit)) return null;

            return AttachSquadMember(unit);
        }

        /// <summary>
        ///     Enlists the unit that received a saved squad id. Restore is allowed to adopt a population survivor
        ///     as a fallback, which is why this overload does not apply the peacetime role gate; officers are
        ///     still refused.
        /// </summary>
        public static SquadMember EnsureSquadMemberForRestore(Unit unit)
        {
            if (unit == null || PoliceOfficerTag.IsOfficer(unit)) return null;

            return AttachSquadMember(unit);
        }

        public static SquadEnlistmentRole ToEnlistmentRole(UnitRole role)
        {
            return role switch
            {
                UnitRole.Player => SquadEnlistmentRole.Player,
                UnitRole.SquadMember => SquadEnlistmentRole.SquadMember,
                UnitRole.Survivor => SquadEnlistmentRole.Survivor,
                _ => SquadEnlistmentRole.Other
            };
        }

        private static SquadMember AttachSquadMember(Unit unit)
        {
            var squadMember = unit.GetComponent<SquadMember>();
            if (squadMember == null)
                squadMember = unit.gameObject.AddComponent<SquadMember>();

            squadMember.RefreshReferences();
            SquadManager.Instance?.RegisterMember(squadMember);
            return squadMember;
        }
    }
}
