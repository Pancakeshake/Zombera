// Weight-band, hunger and thirst multipliers read by combat, stamina, movement and work speed.
namespace Zombera.Needs
{
    using BandType = Zombera.Needs.WeightBand;

    public enum WeightBand
    {
        Critical = 0,
        Starving = 1,
        Underweight = 2,
        Thin = 3,
        Healthy = 4,
        Overweight = 5,
        Obese = 6
    }

    public readonly struct BodyEffects
    {
        public readonly float StrengthMul;
        public readonly float StaminaMul;
        public readonly float WorkMul;
        public readonly float MoveMul;
        public readonly float MaxHealthMul;
        public readonly bool AllowSprint;
        public readonly bool AllowHealing;
        public readonly bool Hungry;
        public readonly bool ThirstWarning;
        public readonly BandType Band;

        public BandType WeightBand
        {
            get { return Band; }
        }

        private BodyEffects(
            float strengthMul,
            float staminaMul,
            float workMul,
            float moveMul,
            float maxHealthMul,
            bool allowSprint,
            bool allowHealing,
            bool hungry,
            bool thirstWarning,
            BandType band)
        {
            StrengthMul = strengthMul;
            StaminaMul = staminaMul;
            WorkMul = workMul;
            MoveMul = moveMul;
            MaxHealthMul = maxHealthMul;
            AllowSprint = allowSprint;
            AllowHealing = allowHealing;
            Hungry = hungry;
            ThirstWarning = thirstWarning;
            Band = band;
        }

        public static BodyEffects For(BodyState s)
        {
            if (s == null)
            {
                return new BodyEffects(1f, 1f, 1f, 1f, 1f, true, true, false, false, BandType.Healthy);
            }

            var percent = BodyModel.PercentOfHealthy(s);
            var band = BandFor(percent);
            var strength = 0f;
            var stamina = 0f;
            var workMove = 0f;
            var maxHealth = 1f;
            var sprint = true;
            var healing = true;
            BandMults(band, percent, out strength, out stamina, out workMove, out maxHealth, out sprint, out healing);

            var hungry = s.FedKcal <= 0f;
            var work = workMove;
            var move = workMove;
            if (hungry)
            {
                work *= 0.9f;
            }

            var thirstWarning = s.Hydration <= 75f;
            if (s.Hydration < 25f)
            {
                work *= 0.5f;
                move *= 0.5f;
                sprint = false;
            }
            else if (s.Hydration < 50f)
            {
                work *= 0.8f;
            }

            return new BodyEffects(strength, stamina, work, move, maxHealth, sprint, healing, hungry, thirstWarning, band);
        }

        private static BandType BandFor(float percent)
        {
            if (percent < 65f)
            {
                return BandType.Critical;
            }

            if (percent < 70f)
            {
                return BandType.Starving;
            }

            if (percent < 80f)
            {
                return BandType.Underweight;
            }

            if (percent < 90f)
            {
                return BandType.Thin;
            }

            if (percent < 115f)
            {
                return BandType.Healthy;
            }

            return percent < 130f ? BandType.Overweight : BandType.Obese;
        }

        private static void BandMults(
            BandType band,
            float percent,
            out float strength,
            out float stamina,
            out float workMove,
            out float maxHealth,
            out bool sprint,
            out bool healing)
        {
            maxHealth = 1f;
            sprint = true;
            healing = true;
            switch (band)
            {
                case BandType.Critical:
                    strength = 0.35f;
                    stamina = 0.3f;
                    workMove = 0.4f;
                    maxHealth = 0.5f;
                    sprint = false;
                    healing = false;
                    return;
                case BandType.Starving:
                    strength = 0.55f;
                    stamina = 0.5f;
                    workMove = 0.6f;
                    sprint = false;
                    healing = false;
                    return;
                case BandType.Underweight:
                    strength = 0.75f;
                    stamina = 0.7f;
                    workMove = 0.85f;
                    return;
                case BandType.Thin:
                    strength = 0.9f;
                    stamina = 0.9f;
                    workMove = 0.95f;
                    return;
                case BandType.Overweight:
                    strength = 1.05f;
                    stamina = 0.9f;
                    workMove = 0.95f;
                    return;
                case BandType.Obese:
                    strength = 1f;
                    stamina = 0.75f;
                    workMove = 0.85f;
                    sprint = percent <= 150f;
                    return;
                default:
                    strength = 1f;
                    stamina = 1f;
                    workMove = 1f;
                    return;
            }
        }
    }
}
