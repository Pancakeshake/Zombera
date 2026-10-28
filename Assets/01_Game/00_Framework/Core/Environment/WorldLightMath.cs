// WorldLightMath.cs
// Pure, Unity-free world-light math. The game clock owns time; Enviro 3 only renders.
// This file must stay linkable into a plain .NET project, so it has no UnityEngine reference.

using System;

namespace Zombera.Core.Environment
{
    public static class WorldLightMath
    {
        /// <summary>Light level never falls below this, even when the sun is fully down.</summary>
        public const float MoonlightFloor = 0.08f;

        /// <summary>Visibility that maps to full <see cref="Visibility01"/>.</summary>
        public const float ReferenceVisibilityMeters = 1500f;

        private const float HoursPerDay = 24f;
        private const float NoonHour = 12f;
        private const float EnviroDensityScale = 0.01f;

        // Shipped DayNightDefaultsProfile sunIntensity keys, normalised to t = hour / 24.
        private static readonly float[] _keyT = { 0f, 0.22f, 0.27f, 0.5f, 0.73f, 0.78f, 1f };
        private static readonly float[] _keyValue = { 0f, 0f, 0.30f, 1f, 0.30f, 0f, 0f };
        private static readonly float _log2Of10 = (float)(Math.Log(10.0) / Math.Log(2.0));

        /// <summary>Piecewise-linear sun intensity over the day, wrapping every 24 hours.</summary>
        public static float Sun01(float hour)
        {
            var t = WrapHour(hour) / HoursPerDay;

            for (var i = 1; i < _keyT.Length; i++)
            {
                if (t > _keyT[i])
                {
                    continue;
                }

                var lowerT = _keyT[i - 1];
                var span = _keyT[i] - lowerT;
                var lerp = span <= 0f ? 0f : (t - lowerT) / span;
                return _keyValue[i - 1] + (_keyValue[i] - _keyValue[i - 1]) * lerp;
            }

            return 0f;
        }

        /// <summary>
        /// Ambient light: the brighter of the dimmed sun and the dimmed moonlight floor.
        /// NaN hour is treated as noon, NaN or out-of-range weather dim as 0 / clamped.
        /// </summary>
        public static float Ambient01(float hour, float weatherDim01)
        {
            var dim = Clamp01(weatherDim01);
            var sun = Sun01(hour);
            var floor = MoonlightFloor * (1f - 0.5f * dim);
            var direct = sun * (1f - dim);
            return Clamp01(Math.Max(floor, direct));
        }

        /// <summary>
        /// Enviro height-fog ground model: distance at which 90% of light is occluded.
        /// Non-positive or NaN density means no fog, i.e. infinite visibility.
        /// </summary>
        public static float VisibilityMetersFromDensity(float fogDensitySum)
        {
            if (!(fogDensitySum > 0f))
            {
                return float.PositiveInfinity;
            }

            return _log2Of10 / (fogDensitySum * EnviroDensityScale);
        }

        /// <summary>Visibility normalised to <see cref="ReferenceVisibilityMeters"/>, clamped to [0.05, 1].</summary>
        public static float Visibility01(float visibilityMeters)
        {
            if (float.IsNaN(visibilityMeters))
            {
                return 1f;
            }

            return Clamp(visibilityMeters / ReferenceVisibilityMeters, 0.05f, 1f);
        }

        private static float WrapHour(float hour)
        {
            if (float.IsNaN(hour) || float.IsInfinity(hour))
            {
                return NoonHour;
            }

            var wrapped = hour % HoursPerDay;
            return wrapped < 0f ? wrapped + HoursPerDay : wrapped;
        }

        private static float Clamp01(float value)
        {
            if (float.IsNaN(value) || value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
