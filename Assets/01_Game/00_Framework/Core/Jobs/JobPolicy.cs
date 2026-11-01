// Pure claim-time policy filters: range leash, the night buddy/light rule and quiet hours.
using System;

namespace Zombera.Jobs
{
    public struct JobPolicyContext
    {
        public float Hour;
        public bool IsNight;
        public ThreatPosture Posture;
        public bool QuietHours;
        public JobVec2 BaseAnchor;
        public bool HasBase;
        public float BaseRadius;
        public JobVec2 LeaderPosition;
        public bool HasLeader;

        // Keeps the base fields consistent: a missing base has no anchor and no radius.
        public void SetBase(bool hasBase, float x, float z, float radius)
        {
            HasBase = hasBase;
            BaseAnchor = hasBase ? new JobVec2(x, z) : JobVec2.Zero;
            BaseRadius = hasBase ? radius : 0f;
        }
    }

    public static class JobPolicy
    {
        public const float DefaultBaseRadius = 60f;
        public const float NearbyRadius = 60f;
        public const float NightBuddyRadius = 15f;
        public const float NightStartHour = 21f;
        public const float DawnStartHour = 5f;
        public const float DayStartHour = 7f;
        public const float DuskStartHour = 18f;

        public static bool IsNightHour(float hour)
        {
            var normalized = NormalizeHour(hour);
            return normalized >= NightStartHour || normalized < DawnStartHour;
        }

        public static bool IsNight(float hour) => IsNightHour(hour);

        public static int HourIndex(float hour)
        {
            var normalized = NormalizeHour(hour);
            var index = (int)normalized;
            return index >= DaySchedule.HourCount ? DaySchedule.HourCount - 1 : index;
        }

        public static bool PassesLeash(in JobPolicyContext context, RangeLeash leash, JobVec2 jobPosition)
        {
            switch (leash)
            {
                case RangeLeash.Base:
                    return PassesBaseLeash(in context, jobPosition);
                case RangeLeash.Nearby:
                    return PassesNearbyLeash(in context, jobPosition);
                default:
                    return true;
            }
        }

        // Outdoor jobs at night need a buddy or a lit spot; guard and patrol stand watch regardless.
        public static bool PassesNight(
            in JobPolicyContext context,
            bool outdoor,
            string columnId,
            bool hasBuddy,
            bool isLit)
        {
            if (!context.IsNight || !outdoor || JobColumns.IsGuardOrPatrol(columnId))
            {
                return true;
            }

            return hasBuddy || isLit;
        }

        public static bool PassesNight(
            in JobPolicyContext context,
            bool outdoor,
            bool hasBuddy,
            bool isLit) => PassesNight(in context, outdoor, null, hasBuddy, isLit);

        public static bool PassesQuietHours(in JobPolicyContext context, NoiseClass noise)
        {
            if (!context.QuietHours || noise < NoiseClass.Loud)
            {
                return true;
            }

            return !(context.IsNight || context.Posture == ThreatPosture.Wary);
        }

        private static bool PassesBaseLeash(in JobPolicyContext context, JobVec2 jobPosition)
        {
            if (!context.HasBase)
            {
                return true;
            }

            var radius = context.BaseRadius > 0f ? context.BaseRadius : DefaultBaseRadius;
            return jobPosition.DistanceSq(context.BaseAnchor) <= radius * radius;
        }

        private static bool PassesNearbyLeash(in JobPolicyContext context, JobVec2 jobPosition)
        {
            if (!context.HasBase && !context.HasLeader)
            {
                return true;
            }

            var limitSq = NearbyRadius * NearbyRadius;
            if (context.HasBase && jobPosition.DistanceSq(context.BaseAnchor) <= limitSq)
            {
                return true;
            }

            return context.HasLeader && jobPosition.DistanceSq(context.LeaderPosition) <= limitSq;
        }

        private static float NormalizeHour(float hour)
        {
            var normalized = hour % DaySchedule.HourCount;
            if (normalized < 0f)
            {
                normalized += DaySchedule.HourCount;
            }

            return normalized;
        }
    }
}
