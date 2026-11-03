// PersonBackground.cs
// Scope: the trade a person can be a specialist in (PLAN.md §9). Unity-free and dependency-free, so the
// population model, the offline labs and the EditMode tests can all link it unchanged.

namespace Zombera.Core.Population
{
    /// <summary>
    ///     The trade a person's specialist roll draws from. <see cref="None" /> is everyone without a
    ///     qualifying occupation; <see cref="Veteran" /> is the separate age-gated draw and is never
    ///     returned by <see cref="PersonBackgrounds.FromOccupation" />.
    /// </summary>
    public enum PersonBackground
    {
        None = 0,
        Veteran = 1,
        Police = 2,
        Medic = 3,
        Pharmacist = 4,
        Builder = 5,
        Mechanic = 6,
        Electrician = 7,
        Welder = 8,
        Machinist = 9,
        Butcher = 10,
        Driver = 11,
        Trader = 12
    }
}
