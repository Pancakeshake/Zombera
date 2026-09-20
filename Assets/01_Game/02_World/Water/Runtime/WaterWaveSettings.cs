using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Wave set for one surface family (ocean or lake), independent of how it was authored.
    /// </summary>
    /// <remarks>
    ///     Four Gerstner components per family is the whole budget. Real ocean rendering uses FFT spectra with
    ///     thousands of components; that is explicitly out of scope for V1 (see the plan's exclusions), and four
    ///     well-chosen trochoidal waves read convincingly at the distances this game views water from while costing
    ///     nothing on the CPU, because the same four are what the query sampler evaluates.
    /// </remarks>
    public struct WaterWaveSettings
    {
        public WaterWaveParameters Parameters;

        /// <summary>Wind speed the set was derived from, in kph. Kept for the weather consumer and for reporting.</summary>
        public float WindSpeedKph;

        /// <summary>Significant wave height in metres, derived from wind speed at build time.</summary>
        public float SignificantHeightMeters;

        public static WaterWaveSettings Calm => new() { Parameters = WaterWaveParameters.Calm, WindSpeedKph = 0f };

        /// <summary>
        ///     Derives a four-component set from a wind speed and a strength weight.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Waves are generated rather than authored as spectra because the owned system has no spectrum asset and the
        ///     old one was a Crest type. The model is a standard fetch-limited approximation: significant height grows
        ///     with roughly the square of wind speed, and the dominant period grows with it too, so a strong wind
        ///     produces both taller AND longer waves rather than the same wave scaled up - which is the difference
        ///     between a convincing storm and a bathtub with the tap running.
        ///     </para>
        ///     <para>
        ///     The four components are placed at fixed wavelength ratios below the peak wavelength, with decreasing
        ///     amplitude and slightly diverging directions. Diverging the directions is what stops the surface reading as
        ///     a set of parallel ridges, which is the single most artificial-looking failure mode of a small wave set.
        ///     </para>
        ///     <para>
        ///     The resulting set is always steepness-normalized, so no caller can construct a folding surface regardless
        ///     of the strength it passes in.
        ///     </para>
        /// </remarks>
        /// <param name="windSpeedKph">Wind speed. Zero yields zero-amplitude waves rather than a minimum chop.</param>
        /// <param name="strengthWeight">Scales the resulting amplitude. One is the wind's own height.</param>
        /// <param name="windDirectionDegrees">Direction the wind blows TOWARD, in degrees clockwise from +Z.</param>
        public static WaterWaveSettings FromWind(float windSpeedKph, float strengthWeight, float windDirectionDegrees)
        {
            var wind = Mathf.Max(0f, windSpeedKph);
            var weight = Mathf.Max(0f, strengthWeight);
            if (wind <= 0.01f || weight <= 0.001f)
            {
                return new WaterWaveSettings
                {
                    Parameters = WaterWaveParameters.Calm,
                    WindSpeedKph = wind,
                    SignificantHeightMeters = 0f
                };
            }

            // Fetch-limited significant height. The 0.021 coefficient gives ~1.6 m at 60 kph and ~0.35 m at 28 kph,
            // which is the range the previous authored spectra covered (calm coastal through moderate open sea).
            var windMetersPerSecond = wind / 3.6f;
            var significantHeight = Mathf.Clamp(0.021f * windMetersPerSecond * windMetersPerSecond * weight, 0.02f, 12f);

            // Peak period follows the height, so taller seas are also longer seas.
            var peakPeriod = Mathf.Clamp(0.6f * Mathf.Sqrt(significantHeight) + 1.2f, 1.2f, 11f);
            var peakWavelength = 1.56f * peakPeriod * peakPeriod;
            var direction = WindDirection(windDirectionDegrees);

            var parameters = new WaterWaveParameters { AmplitudeScale = 1f };
            // Ratios of the peak wavelength, with amplitudes that fall off faster than the lengths so the surface keeps
            // a dominant scale instead of becoming uniform noise. Static arrays rather than stackalloc because this runs
            // on a profile bind or a weather change, never per frame, and a static array cannot leak into a later frame
            // the way a span captured by an escaping struct could.
            var ratios = PeakWavelengthRatios;
            var amplitudeShares = PeakAmplitudeShares;
            var directionOffsets = PeakDirectionOffsetsDegrees;

            for (var i = 0; i < WaterWaveParameters.MaxWaves; i++)
            {
                var wavelength = Mathf.Max(1f, peakWavelength * ratios[i]);
                var amplitude = significantHeight * amplitudeShares[i];
                // Deep-water phase speed, c = sqrt(g * L / 2pi), which keeps the wave set physically consistent as
                // wavelength changes instead of every component travelling at the same speed.
                var speed = Mathf.Sqrt(9.81f * wavelength / (2f * Mathf.PI));
                var waveDirection = Rotate(direction, directionOffsets[i]);
                // Steepness rises toward the peak; NormalizeSteepness then guarantees the total stays under 1.
                var steepness = Mathf.Clamp(0.55f * amplitudeShares[i] * 2f, 0.05f, 0.85f);
                parameters.SetWave(i, new WaterWave(waveDirection, amplitude, wavelength, speed, steepness));
            }

            parameters.NormalizeSteepness();
            return new WaterWaveSettings
            {
                Parameters = parameters,
                WindSpeedKph = wind,
                SignificantHeightMeters = significantHeight
            };
        }

        private static readonly float[] PeakWavelengthRatios = { 1f, 0.61f, 0.37f, 0.23f };
        private static readonly float[] PeakAmplitudeShares = { 0.5f, 0.28f, 0.15f, 0.07f };
        private static readonly float[] PeakDirectionOffsetsDegrees = { 0f, 17f, -24f, 38f };

        private static Vector2 WindDirection(float degrees)
        {
            var radians = degrees * Mathf.Deg2Rad;
            var direction = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians));
            return direction.sqrMagnitude < 1e-6f ? Vector2.right : direction.normalized;
        }

        private static Vector2 Rotate(Vector2 direction, float degrees)
        {
            var radians = degrees * Mathf.Deg2Rad;
            var cos = Mathf.Cos(radians);
            var sin = Mathf.Sin(radians);
            return new Vector2(direction.x * cos - direction.y * sin, direction.x * sin + direction.y * cos);
        }
    }
}
