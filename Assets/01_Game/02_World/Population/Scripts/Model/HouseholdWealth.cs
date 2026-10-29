// HouseholdWealth.cs
// Scope: the derived wealth tier of one household (approved D5). Nothing is stored and nothing is saved: the
// tier is recomputed from the home record and a seed derived from the world seed plus the household's stable
// identity, so every member of a household always reads the same tier and a delta save stays byte-identical.
// Unity-free on purpose: popsim2d and the EditMode tests link this file unchanged.

using Zombera.Core.Population;

namespace Zombera.World.Population
{
    /// <summary>Wealth tier of a household. Append-only; the byte values are used by reports and tests.</summary>
    public enum HouseholdWealth : byte
    {
        Poor = 0,
        Modest = 1,
        Comfortable = 2,
        Wealthy = 3
    }

    /// <summary>
    ///     One household's wealth tier, a pure function of its home and a per-household seed.
    /// </summary>
    /// <remarks>
    ///     The score is <c>size + storeyBonus + jitter</c>:
    ///     <list type="bullet">
    ///         <item><c>size</c> is the home's floor area PER RESIDENT BEDROOM, normalised over 100..330 m²
    ///         (a 1-bedroom 4x4 lot is ~144 m², a 1-bedroom 6x6 lot ~324 m²).</item>
    ///         <item><c>storeyBonus</c> adds 0.08 per storey above the first, capped at three extra storeys, so
    ///         an upper flat of the same footprint reads wealthier than the ground floor.</item>
    ///         <item><c>jitter</c> is a seeded value in [-0.09, +0.09]: the household's own history of
    ///         inheritance, debt and luck, not a re-roll of its house.</item>
    ///     </list>
    ///     Thresholds are calibrated so seed 1's residents land near <b>30% Poor / 40% Modest / 22% Comfortable
    ///     / 8% Wealthy</b> — a loose target, asserted by a band in the tests, not a law. Households with no home
    ///     are <see cref="HouseholdWealth.Poor" /> by the read API, never by this method.
    /// </remarks>
    public static class HouseholdWealthPolicy
    {
        /// <summary>Floor area per bedroom at or below this is the poorest possible home.</summary>
        public const float MinimumFloorAreaPerBedroom = 100f;

        /// <summary>Floor area per bedroom at or above this spans the richest possible home.</summary>
        public const float FloorAreaPerBedroomSpan = 230f;

        /// <summary>Score added per storey above the first, capped at <see cref="MaximumStoreyBonusStoreys" />.</summary>
        public const float StoreyBonus = 0.08f;

        public const int MaximumStoreyBonusStoreys = 3;

        /// <summary>Maximum absolute household jitter; small enough that it never decides a whole size class alone.</summary>
        public const float JitterAmplitude = 0.09f;

        /// <summary>Score below which a household is <see cref="HouseholdWealth.Poor" />.</summary>
        public const float PoorBelow = 0.19f;

        /// <summary>Score at which a household becomes <see cref="HouseholdWealth.Comfortable" />.</summary>
        public const float ComfortableAt = 0.53f;

        /// <summary>Score at which a household becomes <see cref="HouseholdWealth.Wealthy" />.</summary>
        public const float WealthyAt = 0.83f;

        /// <summary>
        ///     Stable per-household seed (not stored): mixes the world seed with the household's stable identity,
        ///     which is its home's <see cref="HouseRecord.StableKey" /> plus its ordinal within that home. Uses
        ///     <see cref="PersonSeed" /> so a wealth jitter and a person detail cannot drift onto different hashes.
        /// </summary>
        public static int HouseholdSeed(int worldSeed, in HouseRecord home, int ordinalInHouse)
        {
            var hash = 2166136261u;
            var key = HouseStableKeys.Of(home);
            for (var i = 0; i < key.Length; i++)
            {
                hash ^= key[i];
                hash *= 16777619u;
            }

            hash ^= (uint)ordinalInHouse * 0x9E3779B9u;
            var seed = PersonSeed.Of(worldSeed, (int)(hash & 0x7FFFFFFFu));
            return (int)(seed & 0x7FFFFFFFu);
        }

        /// <summary>The tier of one household. Same <paramref name="home" /> and seed always give the same tier.</summary>
        public static HouseholdWealth Resolve(in HouseRecord home, int householdSeed)
        {
            var bedrooms = home.Bedrooms > 0 ? home.Bedrooms : 1;
            var floorAreaPerBedroom = home.FloorArea / bedrooms;
            var size = (floorAreaPerBedroom - MinimumFloorAreaPerBedroom) / FloorAreaPerBedroomSpan;
            if (size < 0f) size = 0f;
            else if (size > 1f) size = 1f;

            var storeys = home.Storeys > 0 ? home.Storeys - 1 : 0;
            if (storeys > MaximumStoreyBonusStoreys) storeys = MaximumStoreyBonusStoreys;
            var score = size + storeys * StoreyBonus + Jitter(householdSeed);
            if (score < PoorBelow) return HouseholdWealth.Poor;
            if (score < ComfortableAt) return HouseholdWealth.Modest;
            return score < WealthyAt ? HouseholdWealth.Comfortable : HouseholdWealth.Wealthy;
        }

        /// <summary>Uniform jitter in [-<see cref="JitterAmplitude" />, +<see cref="JitterAmplitude" />]; allocation-free.</summary>
        private static float Jitter(int seed)
        {
            var value = (uint)seed;
            value ^= value >> 16;
            value *= 0x7FEB352Du;
            value ^= value >> 15;
            value *= 0x846CA68Bu;
            value ^= value >> 16;
            var unit = (value % 20001u) * 0.0001f;
            return (unit - 1f) * JitterAmplitude;
        }
    }
}
