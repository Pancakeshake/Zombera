// Scope: the one shared definition of "this living unit is down" for the three pre-existing IsOut
// readers (melee XP, firearm XP, Stealth's takedown gate). A tie always follows a KO, so the tie is
// read through UnitKnockout's own cached restraint lookup: one GetComponent per reader, and the three
// readers cannot disagree about whether a downed unit is down.
using Zombera.Characters;

namespace Zombera.Combat
{
    /// <summary>Read-only downed query shared by the XP and takedown gates. Never allocates.</summary>
    public static class UnitIncapacitation
    {
        /// <summary>True while the unit is unconscious (KO) or physically tied. Does not include death.</summary>
        public static bool IsDowned(Unit unit)
        {
            if (unit == null) return false;

            var knockout = unit.GetComponent<UnitKnockout>();
            return knockout != null && (knockout.IsOut || knockout.IsRestrained);
        }

        /// <summary>True when the unit cannot act: downed or dead.</summary>
        public static bool CannotAct(Unit unit)
        {
            return unit == null || !unit.IsAlive || IsDowned(unit);
        }

        /// <summary>True for a zombie-role or zombie-faction unit.</summary>
        public static bool IsZombie(Unit unit)
        {
            return unit != null && (unit.Role == UnitRole.Zombie || unit.Faction == UnitFaction.Zombie);
        }
    }
}
