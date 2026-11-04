// Base work rates (game-minutes per m3 at skill 0, shovel) and crew wall-time.
using System;

namespace Zombera.Landscaping
{
    public readonly struct CrewMember
    {
        public readonly float Eased;
        public readonly float ToolMultiplier;
        public readonly float QualityMultiplier;

        public CrewMember(float eased, float toolMultiplier, float qualityMultiplier = 1f)
        {
            Eased = eased < 0f ? 0f : (eased > 1f ? 1f : eased);
            ToolMultiplier = toolMultiplier <= 0f ? 0f : toolMultiplier;
            QualityMultiplier = qualityMultiplier <= 0f ? 0f : qualityMultiplier;
        }
    }

    public static class WorkRates
    {
        public const float DigGameMinutesPerCubicMetre = 30f;
        public const float FillGameMinutesPerCubicMetre = 20f;
        public const float SmoothGameMinutesPerCubicMetre = 10f;
        public const float StoneGameMinutesPerCubicMetre = 90f;
        public const float RealSecondsPerGameHour = 50f;

        public const float HandsMultiplier = 0.25f;

        /// <summary>tool_dig tier: 0 improvised, 1 shovel, 2 steel. Hands are -1.</summary>
        public static float ToolMultiplier(int tier)
        {
            switch (tier)
            {
                case -1:
                    return HandsMultiplier;
                case 0:
                    return 0.6f;
                case 1:
                    return 1.0f;
                case 2:
                    return 1.3f;
                default:
                    return HandsMultiplier;
            }
        }

        /// <summary>Crafted quality 0..4: 0.9 / 1.0 / 1.05 / 1.1 / 1.15.</summary>
        public static float QualityMultiplier(int quality)
        {
            switch (quality)
            {
                case 0:
                    return 0.9f;
                case 1:
                    return 1.0f;
                case 2:
                    return 1.05f;
                case 3:
                    return 1.1f;
                case 4:
                    return 1.15f;
                default:
                    return 1.0f;
            }
        }

        public static float WeatherMultiplier(float rain01)
        {
            float rain = rain01 <= 0f ? 0f : (rain01 >= 1f ? 1f : rain01);
            return 1f - 0.2f * rain;
        }

        /// <summary>Game-minutes at skill 0 with a shovel and no weather penalty.</summary>
        public static float WorkAmountGameMinutes(float cutM3, float fillM3,
                                                  LandscapeOp op, float stoneFraction)
        {
            float cut = cutM3 > 0f ? cutM3 : 0f;
            float fill = fillM3 > 0f ? fillM3 : 0f;
            float stone = stoneFraction <= 0f ? 0f : (stoneFraction >= 1f ? 1f : stoneFraction);
            float cutRate = DigGameMinutesPerCubicMetre * (1f - stone) + StoneGameMinutesPerCubicMetre * stone;
            switch (op)
            {
                case LandscapeOp.Raise:
                    return fill * FillGameMinutesPerCubicMetre;
                case LandscapeOp.Lower:
                    return cut * cutRate;
                case LandscapeOp.Flatten:
                    return cut * cutRate + fill * FillGameMinutesPerCubicMetre;
                case LandscapeOp.Smooth:
                    return (cut + fill) * SmoothGameMinutesPerCubicMetre;
                default:
                    return 0f;
            }
        }

        /// <summary>Wall game-hours for a crew; the board supplies each worker's eased value.</summary>
        public static float WallGameHours(float workAmountGameMinutes, CrewMember[] crew, float rain01 = 0f)
        {
            if (workAmountGameMinutes <= 0f || crew == null || crew.Length == 0)
            {
                return 0f;
            }

            double rate = 0.0;
            for (int i = 0; i < crew.Length; i++)
            {
                rate += (1.0 + crew[i].Eased) * crew[i].ToolMultiplier * crew[i].QualityMultiplier;
            }

            rate *= WeatherMultiplier(rain01);
            if (rate <= 0.0)
            {
                return 0f;
            }

            return (float)(workAmountGameMinutes / (rate * 60.0));
        }

        public static float RealSecondsForGameHours(float gameHours)
        {
            return gameHours * RealSecondsPerGameHour;
        }

        public static float RealMinutesForGameHours(float gameHours)
        {
            return gameHours * RealSecondsPerGameHour / 60f;
        }
    }
}
