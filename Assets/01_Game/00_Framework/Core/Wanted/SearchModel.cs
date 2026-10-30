// Search clock, growing radius, deterministic golden-angle points and the house-search gate.
using System;

namespace Zombera.Wanted
{
    public static class SearchModel
    {
        private const float GoldenAngle = 2.39996323f;
        private const float GoldenFraction = 0.61803398875f;

        public static float Radius(float elapsedSeconds, WantedTuning tuning)
        {
            if (tuning == null) return 0f;
            float elapsed = elapsedSeconds < 0f ? 0f : elapsedSeconds;
            float radius = tuning.SearchRadiusStartMeters + tuning.SearchRadiusGrowthMetersPerSecond * elapsed;
            return radius > tuning.SearchRadiusMaxMeters ? tuning.SearchRadiusMaxMeters : radius;
        }

        public static void PointAt(float anchorX, float anchorZ, int index, float radius, out float x, out float z)
        {
            if (index < 0) index = 0;
            float safeRadius = radius < 0f ? 0f : radius;
            float fraction = index * GoldenFraction;
            fraction -= MathF.Floor(fraction);
            float distance = safeRadius * MathF.Sqrt(fraction);
            float angle = index * GoldenAngle;
            x = anchorX + distance * MathF.Cos(angle);
            z = anchorZ + distance * MathF.Sin(angle);
        }

        public static bool HousesAllowed(int stars, WantedTuning tuning)
        {
            if (tuning == null) return false;
            return stars >= tuning.HouseSearchStars;
        }

        public static float SearchSeconds(int stars, WantedTuning tuning)
        {
            if (tuning == null || tuning.SearchSecondsByStar == null || tuning.SearchSecondsByStar.Length == 0) return 0f;
            int index = stars < 0 ? 0 : stars;
            if (index >= tuning.SearchSecondsByStar.Length) index = tuning.SearchSecondsByStar.Length - 1;
            return tuning.SearchSecondsByStar[index];
        }
    }
}
