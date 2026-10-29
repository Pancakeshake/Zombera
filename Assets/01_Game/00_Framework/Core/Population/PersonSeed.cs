// PersonSeed.cs
// Scope: the ONE per-person sub-seed every derived random detail of a person starts from (skills today;
// appearance, dialogue lines and perception noise next). It lives in Zombera.Core on purpose: Core references no
// other assembly, so the population model (Zombera.World, which already references Core), the offline labs and the
// EditMode tests can all link this file unchanged. Unity-free, no allocation, no storage.

namespace Zombera.Core.Population
{
    /// <summary>
    ///     Stable 64-bit sub-seed for one person, keyed on the world seed and the global person id
    ///     (<c>PopulationIds.Compose</c>). The same pair always produces the same value; different pairs do not
    ///     collide in practice (a splitmix-style mix of the generator's constants, like
    ///     <c>PopulationGenerator.MixSeed</c>). A zero result is remapped to 1 so a zero state can never be read as
    ///     "unseeded" downstream.
    /// </summary>
    /// <remarks>
    ///     Negative ids are mixed like any other int; callers that mean "not a population record"
    ///     (<c>PopulationIds.NoPerson</c>, -1) must check that themselves — <see cref="PersonSkills.Roll" /> returns
    ///     an empty block for them.
    /// </remarks>
    public static class PersonSeed
    {
        /// <summary>Sub-seed of one person in one world. Parameter order is (world seed, person id).</summary>
        public static ulong Of(int worldSeed, int personId)
        {
            var value = (ulong)(uint)worldSeed * 0xD6E8FEB86659FD93UL;
            value ^= (ulong)(uint)personId * 0xA24BAED4963EE407UL;
            value ^= value >> 33;
            value *= 0xFF51AFD7ED558CCDUL;
            value ^= value >> 33;
            return value == 0UL ? 1UL : value;
        }
    }
}
