// Scope: pure weather -> per-bed target gains and thunder flags. No Unity state, no allocation.

using System;
using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>Target state for the three weather beds plus the two thunder one-shots.</summary>
    public readonly struct SfxWeatherTargets
    {
        public readonly float Light;
        public readonly float Heavy;
        public readonly float StormWind;
        public readonly bool Strikes;
        public readonly bool Distant;

        public SfxWeatherTargets(float light, float heavy, float stormWind, bool strikes, bool distant)
        {
            Light = light;
            Heavy = heavy;
            StormWind = stormWind;
            Strikes = strikes;
            Distant = distant;
        }
    }

    /// <summary>
    ///     Maps <c>GameEnvironment.WeatherId</c> / <c>Rain01</c> to the weather layer's targets.
    ///     Unknown ids behave like rain without thunder; the six known ids are compared ordinally.
    /// </summary>
    public static class SfxWeatherMix
    {
        private const float RainReference = 0.7f;
        private const float StormLight = 0.3f;
        private const float StormHeavyFloor = 0.6f;

        public static SfxWeatherTargets Targets(string weatherId, float rain01)
        {
            if (string.Equals(weatherId, "Storm", StringComparison.Ordinal))
            {
                var heavy = Mathf.Max(StormHeavyFloor, Mathf.Clamp01(rain01));
                return new SfxWeatherTargets(StormLight, heavy, 1f, true, true);
            }

            if (string.Equals(weatherId, "Rain", StringComparison.Ordinal))
                return new SfxWeatherTargets(Mathf.Clamp01(rain01 / RainReference), 0f, 0f, false, true);

            if (IsQuiet(weatherId)) return default;

            return new SfxWeatherTargets(Mathf.Clamp01(rain01 / RainReference), 0f, 0f, false, false);
        }

        /// <summary>Gain of the calm wind bed: it ducks out while the storm-wind bed plays, so two
        /// wind loops never stack.</summary>
        public static float AmbientWindGain(string weatherId, float rain01)
        {
            return 1f - Targets(weatherId, rain01).StormWind;
        }

        private static bool IsQuiet(string weatherId)
        {
            return weatherId == null ||
                   string.Equals(weatherId, "Clear", StringComparison.Ordinal) ||
                   string.Equals(weatherId, "Cloudy", StringComparison.Ordinal) ||
                   string.Equals(weatherId, "Foggy", StringComparison.Ordinal) ||
                   string.Equals(weatherId, "Snow", StringComparison.Ordinal);
        }
    }
}
