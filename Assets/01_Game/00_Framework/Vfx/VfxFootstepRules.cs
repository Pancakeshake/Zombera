using Zombera.Vfx;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Pure surface/water-depth mapping for footstep movement effects.</summary>
    public static class VfxFootstepRules
    {
        public const float SplashDepth = 0.05f;
        public const string DustKey = "movement.footstep.dust";
        public const string MudKey = "movement.footstep.mud";
        public const string SplashKey = "movement.splash";

        /// <summary>Returns an empty string when this surface/depth combination has no movement effect.</summary>
        public static string KeyFor(SurfaceKind surface, float waterDepth)
        {
            if (waterDepth >= SplashDepth) return SplashKey;
            if (surface == SurfaceKind.Mud) return MudKey;
            if (surface == SurfaceKind.Dirt
                || surface == SurfaceKind.Sand
                || surface == SurfaceKind.Snow
                || surface == SurfaceKind.Grass)
            {
                return DustKey;
            }

            return string.Empty;
        }
    }
}
