// Pure growth, stage, and yield rules for farming; the single place the crop tuning constants live.
using System;
using Zombera.Characters;

namespace Zombera.Farming
{
    public static class FarmRules
    {
        public const int HoursPerDay = 24;
        public const double WetGrowthPerHour = 1d;
        public const double DryGrowthPerHour = 0.5d;
        public const double WetHoursPerWatering = 24d;
        public const float RainWetThreshold01 = 0.3f;
        public const float MaxYieldBonus = 0.5f;

        private const double PlantedFraction = 0.1d;
        private const double SproutingFraction = 0.4d;

        public static double TotalHours(int day, float hour)
        {
            return day * (double)HoursPerDay + hour;
        }

        public static CropStage StageFor(double growthHours, CropDef def)
        {
            if (def == null || def.GrowthHoursTotal <= 0d)
            {
                return CropStage.Empty;
            }

            var fraction = growthHours / def.GrowthHoursTotal;
            if (fraction < PlantedFraction)
            {
                return CropStage.Planted;
            }

            if (fraction < SproutingFraction)
            {
                return CropStage.Sprouting;
            }

            return fraction < 1d ? CropStage.Growing : CropStage.Mature;
        }

        public static double GrowthFraction(double growthHours, CropDef def)
        {
            if (def == null || def.GrowthHoursTotal <= 0d)
            {
                return 0d;
            }

            var fraction = growthHours / def.GrowthHoursTotal;
            if (fraction < 0d)
            {
                return 0d;
            }

            return fraction > 1d ? 1d : fraction;
        }

        public static int YieldFor(CropDef def, int farmingLevel)
        {
            if (def == null)
            {
                return 0;
            }

            var multiplier = 1d + (MaxYieldBonus * SkillProgressionCurve.Eased(farmingLevel));
            return (int)Math.Round(def.BaseYield * multiplier, MidpointRounding.AwayFromZero);
        }
    }
}
