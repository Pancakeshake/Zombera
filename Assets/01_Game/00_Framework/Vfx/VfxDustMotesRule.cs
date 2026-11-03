namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     Director-owned dust-mote visibility. Motes show at or below the threshold and stay until the camera is
    ///     2 m above it, so a camera hovering on the boundary does not acquire/release every tick.
    /// </summary>
    public static class VfxDustMotesRule
    {
        public const float HysteresisMeters = 2f;

        public static bool ShouldShow(float heightAboveGround, bool currentlyShown, float threshold)
        {
            if (threshold < 0f) threshold = 0f;
            var limit = currentlyShown ? threshold + HysteresisMeters : threshold;
            return heightAboveGround <= limit;
        }
    }
}
