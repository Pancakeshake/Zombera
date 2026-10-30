// Scope: which units the spawner may hand control to or enlist as squad members, including the rule that
// a police officer is never controllable. Split out of PlayerSpawner.Utility.cs.

#region

using Zombera.Systems;
using Zombera.Wanted.Host;

#endregion

namespace Zombera.Characters
{
    public sealed partial class PlayerSpawner
    {
        private static SquadMember EnsureSquadMemberForControllableUnit(Unit unit)
        {
            if (unit == null) return null;
            if (PoliceOfficerTag.IsOfficer(unit)) return null;

            if (unit.Role is not (UnitRole.Player or UnitRole.SquadMember or UnitRole.Survivor))
                return null;

            var squadMember = unit.GetComponent<SquadMember>();
            if (squadMember == null)
                squadMember = unit.gameObject.AddComponent<SquadMember>();

            squadMember.RefreshReferences();
            return squadMember;
        }

        private bool IsControllableSquadUnit(Unit unit)
        {
            if (unit == null) return false;

            // Spawn-time safety: allow the freshly spawned player to become controllable
            // even if IsAlive has not flipped true yet this frame.
            if (unit == SpawnedPlayer) return true;
            if (PoliceOfficerTag.IsOfficer(unit)) return false;

            if (!unit.IsAlive) return false;

            if (unit.GetComponent<SquadMember>() != null) return true;

            return unit.Role is UnitRole.Player or UnitRole.SquadMember or UnitRole.Survivor;
        }
    }
}
