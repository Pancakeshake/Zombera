// Melee weapon classes: persisted as ints, append-only so existing saves never renumber.
namespace Zombera.Combat.Melee
{
    /// <summary>PLAN.md §1: the persisted melee class (0-3). Append new values only.</summary>
    public enum MeleeClass
    {
        Blade = 0,
        Blunt = 1,
        Improvised = 2,
        Unarmed = 3
    }
}
