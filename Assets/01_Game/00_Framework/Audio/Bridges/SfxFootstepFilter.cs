namespace Zombera.Audio
{
    /// <summary>
    ///     Pure per-candidate gate shared by the footstep tracker and the EditMode tests: a stationary or
    ///     idle actor emits nothing, and an actor below the minimum speed is treated as stationary.
    /// </summary>
    public static class SfxFootstepFilter
    {
        public static bool IsAudible(bool isIdle, float speedMetersPerSecond, float minSpeedMetersPerSecond)
        {
            if (isIdle) return false;
            return speedMetersPerSecond > 0f && speedMetersPerSecond >= minSpeedMetersPerSecond;
        }
    }
}
