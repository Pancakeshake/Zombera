namespace Zombera.Vfx.Runtime
{
    /// <summary>The one place the water-ripple lifetime, speed and source strengths live. Pure, no allocation.</summary>
    public static class VfxRippleRules
    {
        public const float Lifetime = 2.4f;
        public const float Speed = 1.5f;
        public const float RainStrength = 1f;
        public const float InteractionStrength = 1f;

        public static float FootstepStrength(bool zombie)
        {
            return zombie ? 0.45f : 0.7f;
        }

        public static float ImpactStrength(float strength01)
        {
            return Clamp(0.35f + 0.65f * strength01, 0.2f, 1f);
        }

        /// <summary>Seconds a dry road takes to soak fully in steady rain.</summary>
        public const float WetSoakSeconds = 40f;

        /// <summary>Seconds a fully wet road takes to dry once the rain stops.</summary>
        public const float WetDrySeconds = 180f;

        /// <summary>Wetness the rain settles at: rain of 0.5 or more soaks the surface fully.</summary>
        public static float WetnessTarget(float rain01)
        {
            return Clamp(rain01 * 2f, 0f, 1f);
        }

        /// <summary>
        /// Moves wetness toward <see cref="WetnessTarget"/> at a constant rate: up over
        /// <see cref="WetSoakSeconds"/>, down over <see cref="WetDrySeconds"/>, so a shower leaves the
        /// road wet for a while after it stops. A zero or negative step leaves wetness unchanged.
        /// </summary>
        public static float WetnessStep(float wetness, float rain01, float deltaSeconds)
        {
            if (deltaSeconds <= 0f) return wetness;
            var target = WetnessTarget(rain01);
            if (target > wetness) return Clamp(wetness + deltaSeconds / WetSoakSeconds, wetness, target);
            return Clamp(wetness - deltaSeconds / WetDrySeconds, target, wetness);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            return value > max ? max : value;
        }
    }
}
