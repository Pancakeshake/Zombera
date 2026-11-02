// Minimal offline stand-in for Population's pure traffic-target policy, whose real file also pulls in
// DensityField/PopulationStore (not linked by the traffic harness). Only the target arithmetic the
// Traffic seam tests assert is reproduced; the constants match the real policy.

using System;

namespace Zombera.World.Population
{
    public static class TrafficTargetPolicy
    {
        public const int DefaultMaxCars = 40;
        public const int FullSizeResidents = 130;
        public const float PeoplePerCar = 5.9f;
        public const int DayFloor = 10;
        public const int NightFloor = 3;

        public static int ResolveTrafficTarget(int livingNearby, float hour, float outbreakProgress, int maxCars)
        {
            if (maxCars < 0) maxCars = 0;
            if (livingNearby < 0) livingNearby = 0;

            var people = livingNearby / PeoplePerCar * TimeOfDayFactor(hour);
            var target = Math.Max(FloorForHour(hour), people);
            if (float.IsNaN(target) || target < 0f) target = 0f;
            if (target > maxCars) target = maxCars;
            return (int)Math.Round(target * (1f - Clamp01(outbreakProgress)));
        }

        public static int? Resolve(int livingNearby, float hour, float outbreakProgress, int maxCars,
            bool storeReady, bool insideCity)
        {
            if (!storeReady || !insideCity) return null;
            return ResolveTrafficTarget(livingNearby, hour, outbreakProgress, maxCars);
        }

        public static float FloorForHour(float hour)
        {
            if (float.IsNaN(hour)) return DayFloor;
            var h = hour;
            if (h < 0f) h = 0f;
            if (h >= 24f) h -= 24f * (float)Math.Floor(h / 24f);
            if (h < 5f) return NightFloor;
            if (h < 8f) return NightFloor + (h - 5f) / 3f * (DayFloor - NightFloor);
            if (h < 18f) return DayFloor;
            if (h < 22f) return DayFloor - (h - 18f) / 4f * (DayFloor - NightFloor);
            return NightFloor;
        }

        private static float TimeOfDayFactor(float hour)
        {
            if (float.IsNaN(hour)) return 1f;
            var h = hour;
            if (h < 0f) h = 0f;
            if (h >= 24f) h -= 24f * (float)Math.Floor(h / 24f);
            if (h < 5f) return 0.3f;
            if (h < 8f) return 0.3f + (h - 5f) / 3f * 0.7f;
            if (h < 18f) return 1f;
            if (h < 22f) return 1f - (h - 18f) / 4f * 0.7f;
            return 0.3f;
        }

        private static float Clamp01(float value)
        {
            if (float.IsNaN(value) || value < 0f) return 0f;
            return value > 1f ? 1f : value;
        }
    }
}
