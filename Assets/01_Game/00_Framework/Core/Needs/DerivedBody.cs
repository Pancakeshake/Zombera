// Body values derived from dialogue hunger, recruits and UMA DNA; no stored state for civilians.
namespace Zombera.Needs
{
    public static class DerivedBody
    {
        /// <summary>DNA value used for an entry the race does not carry; the middle of the creator's slider.</summary>
        public const float DefaultDnaValue = 0.5f;

        /// <summary>Healthy weight used when a character has no appearance DNA to read.</summary>
        public const float DefaultHealthyKg = 75f;

        public static float PercentFromDialogueHunger(int hunger)
        {
            var clamped = hunger < 0 ? 0 : hunger;
            if (clamped > 100)
            {
                clamped = 100;
            }

            return 1f - 0.25f * clamped / 100f;
        }

        public static BodyState ForRecruit(float healthyKg, int hunger, BodyTuning t)
        {
            var tuning = t ?? new BodyTuning();
            var percent = PercentFromDialogueHunger(hunger);
            return new BodyState
            {
                HealthyKg = healthyKg,
                BodyKg = healthyKg * percent,
                FedKcal = tuning.FedCapKcal * 0.5f,
                Hydration = 50f,
                IntakeBudgetKcal = tuning.MaxIntakeKcalPerDay
            };
        }

        public static float HealthyKgFromDna(float height01, float upperWeight01, float lowerWeight01)
        {
            var raw = 55f + 45f * (0.5f * height01 + 0.25f * upperWeight01 + 0.25f * lowerWeight01);
            if (raw < 55f)
            {
                return 55f;
            }

            return raw > 100f ? 100f : raw;
        }

        /// <summary>
        ///     Healthy weight for a unit. A character with no appearance DNA reads the flat default, so
        ///     a unit built without a UMA avatar is 75 kg rather than a made-up DNA value.
        /// </summary>
        public static float HealthyKg(bool hasDna, float height01, float upperWeight01, float lowerWeight01)
        {
            if (!hasDna)
            {
                return DefaultHealthyKg;
            }

            return HealthyKgFromDna(Dna01(height01), Dna01(upperWeight01), Dna01(lowerWeight01));
        }

        private static float Dna01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }
    }
}
