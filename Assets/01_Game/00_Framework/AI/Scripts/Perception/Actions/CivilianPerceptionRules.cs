// Pure civilian Perception resolution: the population's storage-free roll when the civilian has a person id,
// otherwise a deterministic seeded level. Kept Unity-free so the fallback is unit-tested offline.
using Zombera.Core.Population;
using Zombera.Perception;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>How a civilian's Perception level is obtained without storing anything per body.</summary>
    public static class CivilianPerceptionRules
    {
        public const int MinLevel = 1;
        public const int MaxLevel = 100;

        /// <summary>
        ///     The person's rolled Perception when a population id exists and produced a level; otherwise the
        ///     seeded fallback from (worldSeed, civilianId).
        /// </summary>
        public static int Resolve(int personId, int civilianId, int worldSeed)
        {
            if (personId >= 0)
            {
                var rolled = PersonSkills.Roll(personId, worldSeed)[PersonStatKeys.Perception];
                if (rolled > 0) return rolled;
            }

            return FallbackLevel(civilianId, worldSeed);
        }

        /// <summary>Deterministic 1..100 level for an anonymous crowd filler (same id + seed always agrees).</summary>
        public static int FallbackLevel(int civilianId, int worldSeed)
        {
            var rng = new XorShiftPerceptionRandom(ThieveryModel.PocketSeed(civilianId, worldSeed));
            return 1 + (int)(rng.NextFloat01() * 100f);
        }
    }
}
