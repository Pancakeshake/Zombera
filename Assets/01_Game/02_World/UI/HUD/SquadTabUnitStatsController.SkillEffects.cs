// Squad-tab effects text for the perception skills (Stealth, Thieving, Takedown), computed from the same Core terms gameplay uses.
using Zombera.Characters;
using Zombera.Perception;

namespace Zombera.UI
{
    public sealed partial class SquadTabUnitStatsController
    {
        // Mirrors Driving's shared preview tuning: one plain C# object reused by every call rather than a new
        // PerceptionTuning per modal refresh.
        private static readonly PerceptionTuning PerceptionTuningDefaults = new();

        private static string GetStealthEffectsText(int level)
        {
            float visibility = StealthSkillModel.VisibilityMultiplier(level, PerceptionTuningDefaults);
            float noise = StealthSkillModel.NoiseMultiplier(level, PerceptionTuningDefaults);
            return $"Effects: {(1 - visibility) * 100:0.#}% harder to see, {(1 - noise) * 100:0.#}% quieter footsteps.";
        }

        private static string GetThievingEffectsText(int level)
        {
            float pickpocket = ThieveryModel.PickpocketSkillBonus(level, PerceptionTuningDefaults);
            float theft = ThieveryModel.TheftSkillBonus(level, PerceptionTuningDefaults);
            float witness = ThieveryModel.WitnessDetectMultiplier(level);
            return $"Effects: +{pickpocket * 100:0.#}% pickpocket chance, +{theft * 100:0.#}% container/burglary chance, {(1 - witness) * 100:0.#}% less likely to be noticed.";
        }

        private static string GetTakedownEffectsText(int level)
        {
            float bonus = TakedownRules.SkillBonus(level, PerceptionTuningDefaults);
            return $"Effects: +{bonus * 100:0.#}% takedown success. Needs an unaware target, from behind, with a blade (kill) or blunt/unarmed (knockout).";
        }
    }
}
