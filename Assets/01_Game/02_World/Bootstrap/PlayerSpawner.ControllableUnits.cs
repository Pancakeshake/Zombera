// Scope: which units the spawner may hand control to or enlist as squad members, including the rule that
// a police officer is never controllable. Split out of PlayerSpawner.Utility.cs.

#region

using Zombera.Systems;

#endregion

namespace Zombera.Characters
{
    public sealed partial class PlayerSpawner
    {
        private static SquadMember EnsureSquadMemberForControllableUnit(Unit unit)
        {
            // The role/police decision is SquadEnlistmentPolicy; see UnitSquadEnlistment.
            return UnitSquadEnlistment.EnsureSquadMember(unit);
        }

        private bool IsControllableSquadUnit(Unit unit)
        {
            if (unit == null) return false;

            // Spawn-time safety: allow the freshly spawned player to become controllable
            // even if IsAlive has not flipped true yet this frame.
            if (unit == SpawnedPlayer) return true;
            if (!unit.IsAlive) return false;

            // An unrecruited Survivor is not controllable squad. Recruitment promotes it to SquadMember,
            // which is the only point it becomes eligible for input wiring and control swap.
            return UnitSquadEnlistment.ShouldEnlist(unit);
        }
    }
}
