// Melee weapon classes: persisted as ints, append-only so existing saves never renumber.
namespace Zombera.Combat.Melee
{
    /// <summary>PLAN.md §1: the persisted melee class (0-4). Append new values only.</summary>
    public enum MeleeClass
    {
        Blade = 0,
        Blunt = 1,
        Improvised = 2,
        Unarmed = 3,

        /// <summary>Appended for R7: a couched lance on horseback, a weak poke on foot.</summary>
        Lance = 4
    }
}
