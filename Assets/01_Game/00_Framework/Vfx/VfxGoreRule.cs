using Zombera.Vfx;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Pure gore decision shared by the impact path and the offline tests.</summary>
    public static class VfxGoreRule
    {
        /// <summary>True when an effect/decal may be shown for the surface at this gore level.</summary>
        public static bool AllowsBlood(SurfaceKind surface, int goreLevel)
        {
            if (goreLevel > 0) return true;
            return surface != SurfaceKind.Flesh && surface != SurfaceKind.Zombie;
        }
    }
}
