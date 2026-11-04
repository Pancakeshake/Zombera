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

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            return value > max ? max : value;
        }
    }
}
