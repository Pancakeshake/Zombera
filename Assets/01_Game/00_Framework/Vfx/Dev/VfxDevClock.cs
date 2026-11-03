#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>
    ///     Keeps the dev stepping clock in one domain. The allocation loop advances a simulated clock by
    ///     thousands of frames; a later probe that restarts at Time.unscaledTime must re-anchor the 4 Hz tick
    ///     and the camera refresh, otherwise both stay parked in the simulated future and never run.
    /// </summary>
    public static class VfxDevClock
    {
        public static bool IsBackwards(float now, float lastNow) => now < lastNow;

        public static float Reanchor(float now, float lastNow, float scheduled)
        {
            return IsBackwards(now, lastNow) ? now : scheduled;
        }
    }
}
#endif
