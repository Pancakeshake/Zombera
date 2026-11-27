// PopulationIds.cs
// Scope: the global person identity that leaves the population layer. A record is still addressed by its local
// index inside one city store; only ids that cross the seam (crowd spawns, zombie events, save keys read by other
// systems) carry the city ordinal in the high bits. Unity-free on purpose: popsim2d and the EditMode tests link
// this file unchanged.

using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Packs a city ordinal and a record index into one positive person id:
    ///     <c>(cityOrdinal &lt;&lt; 20) | localIndex</c>. The ordinal is the city's index after an ordinal sort of
    ///     the settlement ids, so the same world regenerates the same id without storing one per person.
    ///     <see cref="NoPerson" /> (-1) stays "not from the population layer".
    /// </summary>
    public static class PopulationIds
    {
        /// <summary>Bits reserved for the record index inside one city store.</summary>
        public const int LocalIndexBits = 20;

        /// <summary>Bits reserved for the city ordinal.</summary>
        public const int CityOrdinalBits = 10;

        public const int LocalIndexLimit = 1 << LocalIndexBits;
        public const int CityOrdinalLimit = 1 << CityOrdinalBits;

        /// <summary>Id used by every seam for "this body is not a population record".</summary>
        public const int NoPerson = -1;

        private const int LocalIndexMask = LocalIndexLimit - 1;
        private const int CityOrdinalMask = CityOrdinalLimit - 1;

        public static bool IsCityOrdinal(int cityOrdinal)
        {
            return cityOrdinal >= 0 && cityOrdinal < CityOrdinalLimit;
        }

        public static bool IsLocalIndex(int localIndex)
        {
            return localIndex >= 0 && localIndex < LocalIndexLimit;
        }

        public static bool CanCompose(int cityOrdinal, int localIndex)
        {
            return IsCityOrdinal(cityOrdinal) && IsLocalIndex(localIndex);
        }

        /// <summary>Composes a global id; throws rather than silently wrapping one half into the other.</summary>
        public static int Compose(int cityOrdinal, int localIndex)
        {
            if (!CanCompose(cityOrdinal, localIndex))
                throw new ArgumentOutOfRangeException(nameof(localIndex), "person id needs cityOrdinal < " +
                    CityOrdinalLimit + " and localIndex < " + LocalIndexLimit + " (got " + cityOrdinal + ", " +
                    localIndex + ").");
            return (cityOrdinal << LocalIndexBits) | localIndex;
        }

        public static bool TryCompose(int cityOrdinal, int localIndex, out int personId)
        {
            if (!CanCompose(cityOrdinal, localIndex))
            {
                personId = NoPerson;
                return false;
            }

            personId = (cityOrdinal << LocalIndexBits) | localIndex;
            return true;
        }

        /// <summary>City ordinal of a global id, or <see cref="NoPerson" /> for a negative id.</summary>
        public static int CityOrdinalOf(int personId)
        {
            return personId < 0 ? NoPerson : (personId >> LocalIndexBits) & CityOrdinalMask;
        }

        /// <summary>Record index inside its city store, or <see cref="NoPerson" /> for a negative id.</summary>
        public static int LocalIndexOf(int personId)
        {
            return personId < 0 ? NoPerson : personId & LocalIndexMask;
        }

        /// <summary>
        ///     Ordinal of every city id in <paramref name="cityIds" />, parallel to the input: the index the id
        ///     has after an ordinal (byte-wise) string sort. Stable across sessions and saves because it depends
        ///     only on the set of ids, never on scan or dictionary order.
        /// </summary>
        public static int[] AssignCityOrdinals(IReadOnlyList<string> cityIds)
        {
            if (cityIds == null) throw new ArgumentNullException(nameof(cityIds));
            var ordinals = new int[cityIds.Count];
            if (cityIds.Count == 0) return ordinals;

            var order = new int[cityIds.Count];
            for (var i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                var byId = string.CompareOrdinal(cityIds[a], cityIds[b]);
                return byId != 0 ? byId : a.CompareTo(b);
            });
            for (var ordinal = 0; ordinal < order.Length; ordinal++) ordinals[order[ordinal]] = ordinal;
            return ordinals;
        }

        /// <summary>
        ///     Stable 64-bit sub-seed for one person, so a dialogue/body/detail system never invents its own hash.
        ///     Same world seed and person id always produce the same value; different pairs do not collide in
        ///     practice (mix of the generator's constants, like <c>PopulationGenerator.MixSeed</c>).
        /// </summary>
        /// <remarks>
        ///     FORWARDING MEMBER ONLY. The hash lives in <c>Zombera.Core.Population.PersonSeed</c> (Unity-free,
        ///     assembly-free, shared with skills, dialogue and stealth perception); this member is kept so every
        ///     existing caller and the population model keep compiling unchanged. Parameter order stays
        ///     (world seed, person id) here even though <c>PersonSkills.Roll</c> takes (person id, world seed).
        /// </remarks>
        public static ulong PersonSeed(int worldSeed, int personId)
        {
            return Zombera.Core.Population.PersonSeed.Of(worldSeed, personId);
        }
    }
}
