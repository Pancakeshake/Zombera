// Handling multipliers for the combat specialities. Effective level lives in SpecialityRules.
namespace Zombera.Characters
{
    /// <summary>
    /// The handling multipliers. Level 1 is the day-one value and changes nothing.
    /// </summary>
    public static class CombatSpecialityTuning
    {
        public const float ReloadSecondsAtMax = 0.80f;
        public const float RecoilMultiplierAtMax = 0.85f;
        public const float SwingStaminaMultiplierAtMax = 0.85f;
        public const float SwingSpeedMultiplierAtMax = 1.10f;

        public static float ReloadSecondsMultiplier(float specialityLevel)
        {
            return MultiplierAt(ReloadSecondsAtMax, specialityLevel);
        }

        public static float RecoilMultiplier(float specialityLevel)
        {
            return MultiplierAt(RecoilMultiplierAtMax, specialityLevel);
        }

        public static float SwingStaminaMultiplier(float specialityLevel)
        {
            return MultiplierAt(SwingStaminaMultiplierAtMax, specialityLevel);
        }

        /// <summary>Not called by product code yet: the swing clock waits for the controller change.</summary>
        public static float SwingSpeedMultiplier(float specialityLevel)
        {
            return MultiplierAt(SwingSpeedMultiplierAtMax, specialityLevel);
        }

        private static float MultiplierAt(float atMax, float specialityLevel)
        {
            if (specialityLevel <= 1f)
            {
                return 1f;
            }

            return 1f + ((atMax - 1f) * SkillProgressionCurve.Eased(specialityLevel));
        }
    }
}
