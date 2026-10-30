// Slow fatigue need: awake/bed/ground rates, stop/resume hysteresis, needs multiplier and clock-jump sleep credit.
using System;

namespace Zombera.Jobs
{
    public static class FatigueModel
    {
        public const float AwakeRatePerHour = 1f / 16f;
        public const float BedRatePerHour = 1f / 6f;
        public const float GroundRatePerHour = 1f / 10f;
        public const float StopThreshold = 1f;
        public const float ResumeThreshold = 0.7f;
        public const float NeedsKnee = 0.3f;
        public const float NeedsFloor = 0.6f;

        public static void Advance(MemberJobProfile profile, float gameHours, bool sleeping, bool inBed)
        {
            if (profile == null || gameHours <= 0f)
            {
                return;
            }

            var delta = sleeping
                ? -gameHours * (inBed ? BedRatePerHour : GroundRatePerHour)
                : gameHours * AwakeRatePerHour;

            profile.Fatigue01 = Clamp01(profile.Fatigue01 + delta);
            UpdateHysteresis(profile);
        }

        // A jump credits only sleepers: at most one hour of sleep credit per jumped hour, never work.
        public static void CreditJump(MemberJobProfile profile, float jumpedHours, bool inBed)
        {
            if (profile == null || jumpedHours <= 0f)
            {
                return;
            }

            // One jumped hour can never credit more than one hour of sleep.
            var creditHours = jumpedHours;
            var rate = inBed ? BedRatePerHour : GroundRatePerHour;
            profile.Fatigue01 = Clamp01(profile.Fatigue01 - (creditHours * rate));
            UpdateHysteresis(profile);
        }

        public static bool MayClaim(MemberJobProfile profile) =>
            profile != null && !profile.FatigueStopped && profile.Fatigue01 < StopThreshold;

        public static float NeedsMultiplier(float fatigue)
        {
            var value = fatigue;
            if (value < 0f)
            {
                value = 0f;
            }
            else if (value > 1f)
            {
                value = 1f;
            }

            if (value <= NeedsKnee)
            {
                return 1f;
            }

            var t = (value - NeedsKnee) / (1f - NeedsKnee);
            return 1f + ((NeedsFloor - 1f) * t);
        }

        private static void UpdateHysteresis(MemberJobProfile profile)
        {
            if (profile.Fatigue01 >= StopThreshold)
            {
                profile.FatigueStopped = true;
            }
            else if (profile.Fatigue01 < ResumeThreshold)
            {
                profile.FatigueStopped = false;
            }
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }
    }
}
