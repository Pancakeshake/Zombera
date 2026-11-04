#region

using System;

#endregion

namespace Zombera.Combat
{
    /// <summary>Distance band that picks the impact frame of a bow shot.</summary>
    public enum BowShotBand
    {
        Close,
        Medium,
        Far
    }

    /// <summary>
    ///     Serialized bow animation timing, copied out of <c>BowWeaponData</c> so the timing math stays pure.
    /// </summary>
    public readonly struct BowShotTuning
    {
        public readonly int ReleaseFrame;
        public readonly int CloseImpactFrame;
        public readonly int MediumImpactFrame;
        public readonly int FarImpactFrame;
        public readonly float CloseRangeMaxMeters;
        public readonly float MediumRangeMaxMeters;
        public readonly int AnimationFps;

        public BowShotTuning(
            int releaseFrame,
            int closeImpactFrame,
            int mediumImpactFrame,
            int farImpactFrame,
            float closeRangeMaxMeters,
            float mediumRangeMaxMeters,
            int animationFps)
        {
            ReleaseFrame = releaseFrame;
            CloseImpactFrame = closeImpactFrame;
            MediumImpactFrame = mediumImpactFrame;
            FarImpactFrame = farImpactFrame;
            CloseRangeMaxMeters = closeRangeMaxMeters;
            MediumRangeMaxMeters = mediumRangeMaxMeters;
            AnimationFps = animationFps;
        }

        /// <summary>The user-picked table, used when no BowWeaponData asset is available.</summary>
        public static BowShotTuning Defaults => new(8, 9, 12, 16, 10f, 25f, 30);
    }

    /// <summary>
    ///     Pure timing for a shot synchronized to the BowShoot clip: band -> impact frame -> flight time.
    /// </summary>
    /// <remarks>
    ///     No Unity types. The clip is 0.667 s at 30 fps; the arrow leaves at frame 8 and lands on the
    ///     user-picked frame for the release-distance band. The projectile solve takes the flight time as an
    ///     override, so the arrow reaches the target at that frame instead of at distance/speed.
    /// </remarks>
    public static class BowShotTiming
    {
        public const int DefaultAnimationFps = 30;

        /// <summary>Band boundaries are inclusive at the top: 10.0 is close, 10.01 is medium.</summary>
        public static BowShotBand ResolveBand(
            float distanceMeters,
            float closeRangeMaxMeters,
            float mediumRangeMaxMeters)
        {
            if (distanceMeters <= closeRangeMaxMeters) return BowShotBand.Close;
            if (distanceMeters <= mediumRangeMaxMeters) return BowShotBand.Medium;
            return BowShotBand.Far;
        }

        public static int ResolveImpactFrame(in BowShotTuning tuning, BowShotBand band)
        {
            return band switch
            {
                BowShotBand.Close => tuning.CloseImpactFrame,
                BowShotBand.Medium => tuning.MediumImpactFrame,
                _ => tuning.FarImpactFrame
            };
        }

        public static float ResolveReleaseSeconds(in BowShotTuning tuning)
        {
            return Math.Max(0, tuning.ReleaseFrame) / (float)ResolveFps(tuning);
        }

        /// <summary>Seconds from <c>TriggerBowRelease</c> to the impact frame.</summary>
        public static float ResolveImpactSeconds(float distanceMeters, in BowShotTuning tuning)
        {
            var band = ResolveBand(distanceMeters, tuning.CloseRangeMaxMeters, tuning.MediumRangeMaxMeters);
            return Math.Max(0, ResolveImpactFrame(tuning, band)) / (float)ResolveFps(tuning);
        }

        /// <summary>(impactFrame - releaseFrame) / fps; never negative.</summary>
        public static float ResolveFlightSeconds(float distanceMeters, in BowShotTuning tuning)
        {
            var fps = ResolveFps(tuning);
            var impactFrame = ResolveImpactFrame(
                tuning,
                ResolveBand(distanceMeters, tuning.CloseRangeMaxMeters, tuning.MediumRangeMaxMeters));
            var flightFrames = Math.Max(0, impactFrame - Math.Max(0, tuning.ReleaseFrame));
            return flightFrames / (float)fps;
        }

        /// <summary>
        ///     The pure release gate: the shot only spawns while its target, weapon and owner are still valid.
        /// </summary>
        public static bool CanRelease(bool targetAlive, bool sameWeaponEquipped, bool ownerAlive)
        {
            return targetAlive && sameWeaponEquipped && ownerAlive;
        }

        /// <summary>
        ///     Vertical launch speed that reaches a target <paramref name="verticalOffsetMeters" /> higher after
        ///     exactly <paramref name="flightSeconds" /> under the given gravity. Used by the travel-time override.
        /// </summary>
        public static float ResolveVerticalLaunchVelocity(
            float verticalOffsetMeters,
            float gravityMagnitude,
            float gravityScale,
            float flightSeconds)
        {
            if (flightSeconds <= 0f) return 0f;

            return verticalOffsetMeters / flightSeconds
                   + 0.5f * Math.Abs(gravityMagnitude) * Math.Max(0f, gravityScale) * flightSeconds;
        }

        /// <summary>Planar speed that covers <paramref name="planarDistanceMeters" /> in the flight time.</summary>
        public static float ResolvePlanarSpeed(float planarDistanceMeters, float flightSeconds)
        {
            return flightSeconds <= 0f ? 0f : planarDistanceMeters / flightSeconds;
        }

        private static int ResolveFps(in BowShotTuning tuning)
        {
            return tuning.AnimationFps > 0 ? tuning.AnimationFps : DefaultAnimationFps;
        }
    }
}
