// Scope: applies a recruit profile's §9 person roll to its live UnitStats.
using Zombera.Characters;
using Zombera.Core.Population;

namespace Zombera.Social
{
    public static class RecruitStats
    {
        /// <summary>
        ///     Rolls the profile's background specialist row and writes it onto <paramref name="stats" />.
        ///     Returns false and changes nothing when there is no stats block, no profile, or no person id.
        /// </summary>
        public static bool ApplyRoll(UnitStats stats, NpcProfile profile, int worldSeed)
        {
            if (stats == null || profile == null || profile.PersonId < 0) return false;

            var background = PersonBackgrounds.FromOccupation(profile.Occupation);
            stats.ApplyPersonBlock(PersonSkills.Roll(
                profile.PersonId, worldSeed, background, profile.Age));
            return true;
        }
    }
}
