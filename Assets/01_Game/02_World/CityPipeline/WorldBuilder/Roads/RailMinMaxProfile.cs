using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Closed-form grade-limited vertical profile for one fixed alignment. The upper/lower grade cones
    ///     bound every legal profile; their midpoint is the grade-legal profile with the smallest worst
    ///     cut or fill, so a route is judged by this profile before it is accepted.
    /// </summary>
    public static class RailMinMaxProfile
    {
        public static float[] Solve(float[] stationMeters, float[] ground, float grade)
        {
            if (stationMeters == null || ground == null)
                throw new ArgumentNullException(nameof(stationMeters));
            var count = ground.Length;
            if (count == 0)
                return Array.Empty<float>();
            if (stationMeters.Length != count)
                throw new ArgumentException("station and ground arrays must have the same length", nameof(ground));
            var ratio = Math.Max(0f, grade);
            var upper = new float[count];
            var lower = new float[count];
            FillEnvelopes(stationMeters, ground, ratio, upper, lower);
            var profile = new float[count];
            for (var i = 0; i < count; i++)
                profile[i] = 0.5f * (upper[i] + lower[i]);
            return profile;
        }

        /// <summary>Move from the cut-only cone toward the min-max midpoint until no fill exceeds the cap.</summary>
        public static float[] SolveWithFillCap(float[] stationMeters, float[] ground, float grade, float maxFill)
        {
            var ratio = Math.Max(0f, grade);
            var count = ground.Length;
            var upper = new float[count];
            var lower = new float[count];
            FillEnvelopes(stationMeters, ground, ratio, upper, lower);
            var profile = new float[count];
            var low = 0f;
            var high = 1f;
            for (var pass = 0; pass < 24; pass++)
            {
                var weight = 0.5f * (low + high);
                var worstFill = -float.PositiveInfinity;
                for (var i = 0; i < count; i++)
                {
                    profile[i] = upper[i] + (lower[i] - upper[i]) * weight;
                    worstFill = Math.Max(worstFill, profile[i] - ground[i]);
                }
                if (worstFill <= maxFill)
                    low = weight;
                else
                    high = weight;
            }
            for (var i = 0; i < count; i++)
                profile[i] = upper[i] + (lower[i] - upper[i]) * low;
            return profile;
        }

        private static void FillEnvelopes(float[] stations, float[] ground, float ratio, float[] upper, float[] lower)
        {
            var count = stations.Length;
            var cone = float.PositiveInfinity;
            for (var i = 0; i < count; i++)
            {
                cone = Math.Min(cone, ground[i] - ratio * stations[i]);
                upper[i] = cone + ratio * stations[i];
            }
            cone = float.PositiveInfinity;
            for (var i = count - 1; i >= 0; i--)
            {
                cone = Math.Min(cone, ground[i] + ratio * stations[i]);
                upper[i] = Math.Min(upper[i], cone - ratio * stations[i]);
            }
            cone = float.NegativeInfinity;
            for (var i = 0; i < count; i++)
            {
                cone = Math.Max(cone, ground[i] + ratio * stations[i]);
                lower[i] = cone - ratio * stations[i];
            }
            cone = float.NegativeInfinity;
            for (var i = count - 1; i >= 0; i--)
            {
                cone = Math.Max(cone, ground[i] - ratio * stations[i]);
                lower[i] = Math.Max(lower[i], cone + ratio * stations[i]);
            }
        }
    }
}
