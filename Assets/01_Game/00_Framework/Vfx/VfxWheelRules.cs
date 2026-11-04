namespace Zombera.Vfx.Runtime
{
    /// <summary>What a rear wheel pair should emit on the current surface.</summary>
    public enum VfxWheelEffect
    {
        None = 0,
        Dust = 1,
        Spray = 2,
        Mud = 3,
        Snow = 4,
        Splash = 5
    }

    /// <summary>
    ///     Pure wheel surface/rate table from design §4.1 and §3.5. Rain promotes dirt and grass to mud and
    ///     turns paved surfaces into spray; the rate is speed times a per-surface factor, clamped to 0..1.
    /// </summary>
    public static class VfxWheelRules
    {
        public const int MaxVehicles = 5;
        public const int MaxOthers = MaxVehicles - 1;
        public const float NearBandMeters = 25f;
        public const float RainWetThreshold = 0.35f;
        public const float SplashDepth = 0.05f;
        public const float OnRate01 = 0.08f;
        public const float OffRate01 = 0.04f;
        public const float OneShotIntervalSeconds = 0.25f;
        public const float StrengthReferenceSpeed = 20f;

        public const string DustKey = "wheel.dust";
        public const string SprayKey = "wheel.spray";
        public const string MudKey = "wheel.mud";
        public const string SnowKey = "impact.bullet.snow";
        public const string SplashKey = "movement.splash";

        /// <summary>Design §3.5: rain above 0.35 promotes dirt and grass to mud.</summary>
        public static SurfaceKind PromoteForRain(SurfaceKind surface, float rain01)
        {
            if (rain01 <= RainWetThreshold) return surface;
            if (surface == SurfaceKind.Dirt || surface == SurfaceKind.Grass) return SurfaceKind.Mud;
            return surface;
        }

        public static VfxWheelEffect EffectFor(SurfaceKind surface, float rain01)
        {
            var promoted = PromoteForRain(surface, rain01);
            if (IsPaved(promoted)) return rain01 > RainWetThreshold ? VfxWheelEffect.Spray : VfxWheelEffect.None;

            switch (promoted)
            {
                case SurfaceKind.Dirt:
                case SurfaceKind.Sand:
                case SurfaceKind.Grass:
                    return VfxWheelEffect.Dust;
                case SurfaceKind.Mud:
                    return VfxWheelEffect.Mud;
                case SurfaceKind.Snow:
                    return VfxWheelEffect.Snow;
                case SurfaceKind.Water:
                    return VfxWheelEffect.Splash;
                default:
                    return VfxWheelEffect.None;
            }
        }

        /// <summary>Rate per metre per second: dirt and sand are the fullest trail, grass only dusts on wheels.</summary>
        public static float SurfaceFactor(SurfaceKind surface, float rain01)
        {
            switch (EffectFor(surface, rain01))
            {
                case VfxWheelEffect.Spray: return 0.05f;
                case VfxWheelEffect.Dust: return surface == SurfaceKind.Grass ? 0.04f : 0.08f;
                case VfxWheelEffect.Mud: return 0.06f;
                case VfxWheelEffect.Snow: return 0.05f;
                case VfxWheelEffect.Splash: return 0.07f;
                default: return 0f;
            }
        }

        /// <summary>speed × surface factor, clamped to the 0..1 range the backend expects.</summary>
        public static float RateFor(SurfaceKind surface, float speed, float rain01)
        {
            var rate = (speed < 0f ? -speed : speed) * SurfaceFactor(surface, rain01);
            if (rate < 0f) return 0f;
            return rate > 1f ? 1f : rate;
        }

        /// <summary>Speed/surface hysteresis: start at OnRate01, keep until the rate falls below OffRate01.</summary>
        public static bool ShouldHold(bool held, float rate01)
        {
            return held ? rate01 > OffRate01 : rate01 >= OnRate01;
        }

        public static float StrengthFor(float speed)
        {
            var value = (speed < 0f ? -speed : speed) / StrengthReferenceSpeed;
            if (value < 0f) return 0f;
            return value > 1f ? 1f : value;
        }

        private static bool IsPaved(SurfaceKind surface)
        {
            return surface == SurfaceKind.Concrete
                   || surface == SurfaceKind.Brick
                   || surface == SurfaceKind.Plaster
                   || surface == SurfaceKind.Metal;
        }
    }
}
