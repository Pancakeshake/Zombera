// Stand-ins for two project types the linked faction files need but that cannot be linked cheaply:
// UnitRole lives in the 438-line UnitController.cs (heavy Unity surface) and Unit itself is the entity root.
// Only the members FactionManager / FactionMember touch are modelled. The logic under test (UnitFaction,
// FactionManager) stays real; these are not substitutes for it.
using UnityEngine;

namespace Zombera.Characters
{
    public enum UnitRole
    {
        Player,
        SquadMember,
        Survivor,
        Enemy,
        Zombie,
        Bandit
    }

    public sealed class Unit : MonoBehaviour
    {
        public UnitRole Role { get; set; } = UnitRole.Player;

        public Factions.FactionMember FactionMembership => GetComponent<Factions.FactionMember>();

        public string FactionId
        {
            get
            {
                var member = FactionMembership;
                if (member != null && !string.IsNullOrWhiteSpace(member.FactionId)) return member.FactionId;
                return UnitFactionUtility.DefaultFactionIdFromRole(Role);
            }
        }

        public UnitFaction Faction => UnitFactionUtility.CoarseFactionFromFactionId(FactionId);
    }
}
