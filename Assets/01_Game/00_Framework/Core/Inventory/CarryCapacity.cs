using Zombera.Characters;

namespace Zombera.Inventory
{
    public static class CarryCapacity
    {
        public const float BaseKgAtStrength1 = 20f;
        public const float BaseKgAtStrength100 = 45f;
        public const float BandEdge = 1.25f;

        public static float BaseKg(int strength)
        {
            var eased = SkillProgressionCurve.Eased(strength);
            return BaseKgAtStrength1 + ((BaseKgAtStrength100 - BaseKgAtStrength1) * eased);
        }

        public static float LimitKg(in CarryContext unit)
        {
            var limit = BaseKg(unit.Strength) + unit.BackpackBonusKg;
            return limit < 0f ? 0f : limit;
        }

        public static float FreeKg(in CarryContext unit)
        {
            var free = LimitKg(in unit) - unit.UsedKg;
            return free < 0f ? 0f : free;
        }

        public static CarryBand Band(float usedKg, float limitKg)
        {
            if (limitKg <= 0f)
            {
                return usedKg > 0f ? CarryBand.Overloaded : CarryBand.Normal;
            }

            var ratio = usedKg / limitKg;
            if (ratio <= 1f)
            {
                return CarryBand.Normal;
            }

            return ratio <= BandEdge ? CarryBand.Encumbered : CarryBand.Overloaded;
        }

        public static float SpeedMultiplier(CarryBand band)
        {
            switch (band)
            {
                case CarryBand.Normal:
                    return 1f;
                case CarryBand.Encumbered:
                    return 0.75f;
                default:
                    return 0f;
            }
        }

        public static bool AllowsSprint(CarryBand band)
        {
            return band == CarryBand.Normal;
        }

        public static bool AllowsPickup(CarryBand band)
        {
            return band != CarryBand.Overloaded;
        }
    }
}
