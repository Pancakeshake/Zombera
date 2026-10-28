using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// One authored per-weather gameplay row. Kept Unity-free so the offline harness can link it;
    /// <see cref="WorldEnvironmentProfile"/> owns the serialized array.
    /// </summary>
    [Serializable]
    public sealed class WeatherTuningRow
    {
        public string WeatherId = "Clear";
        public string EnviroTypeName = "Clear Sky";
        public float Rain01;
        public float LightDim01;
        public float TransitionGameMinutes = WeatherTuningDefaults.TransitionGameMinutes;
        public WeatherFogTuning Fog = new();
    }

    /// <summary>
    /// Authored fog target for one weather. Kept Unity-free (the night colour is four floats and
    /// the time-of-day curve is a serialized hour/value key list) because this file is linked by
    /// the offline harness. Every value is serialized on <see cref="WeatherTuningRow"/>.
    /// </summary>
    [Serializable]
    public sealed class WeatherFogTuning
    {
        /// <summary>Distance at which the weather is ~90% faded (the far-clip hide distance).</summary>
        public float VisibilityMeters = 300f;
        /// <summary>1 = fog takes the sky colour; lower values keep more of the authored tint.</summary>
        public float ColorBlend = 1f;
        /// <summary>Fraction of the density in fog layer 1; the rest goes to layer 2.</summary>
        public float Layer1Fraction = 0.7f;
        public float FogHeight;
        public float FogHeight2;
        public float FogHeightFalloff;
        public float FogHeightFalloff2;
        public float NightColorR = 0.10f;
        public float NightColorG = 0.12f;
        public float NightColorB = 0.16f;
        public float NightColorA = 1f;
        public float[] DensityCurveHours = WeatherTuningDefaults.CreateFogCurveHours();
        public float[] DensityCurveValues = WeatherTuningDefaults.CreateFogCurveValues();

        /// <summary>Linear time-of-day density multiplier over hour 0..24 (wraps).</summary>
        public float EvaluateDensityMultiplier(float hour)
        {
            var hours = DensityCurveHours;
            var values = DensityCurveValues;
            if (hours == null || values == null || hours.Length == 0 || values.Length == 0)
                return 1f;

            var last = Math.Min(hours.Length, values.Length) - 1;
            if (last <= 0)
                return Math.Max(0f, values[0]);

            var wrapped = WrapHour(hour);
            if (wrapped <= hours[0])
                return Math.Max(0f, values[0]);
            if (wrapped >= hours[last])
                return Math.Max(0f, values[last]);

            for (var i = 1; i <= last; i++)
            {
                if (wrapped > hours[i]) continue;
                var span = hours[i] - hours[i - 1];
                var t = span <= 0f ? 0f : (wrapped - hours[i - 1]) / span;
                return Math.Max(0f, values[i - 1] + (values[i] - values[i - 1]) * t);
            }

            return Math.Max(0f, values[last]);
        }

        private static float WrapHour(float hour)
        {
            if (float.IsNaN(hour) || float.IsInfinity(hour))
                return 12f;

            var wrapped = hour % 24f;
            return wrapped < 0f ? wrapped + 24f : wrapped;
        }
    }

    /// <summary>Code-side defaults for the authored tuning rows (mirrored in WorldEnvironmentProfile.asset).</summary>
    public static class WeatherTuningDefaults
    {
        public const float TransitionGameMinutes = 30f;

        public static WeatherTuningRow[] Create()
        {
            return new[]
            {
                Row("Clear", "Clear Sky", 0f, 0f, 300f),
                Row("Cloudy", "Cloudy 1", 0f, 0.25f, 250f),
                Row("Rain", "Rain", 0.7f, 0.45f, 180f),
                Row("Storm", "Storm", 1f, 0.65f, 120f),
                Row("Foggy", "Foggy", 0f, 0.35f, 60f),
                Row("Snow", "Snow", 0f, 0.3f, 200f)
            };
        }

        public static float[] CreateFogCurveHours() =>
            new[] { 0f, 5f, 6.5f, 9f, 18f, 19.5f, 21f, 24f };

        public static float[] CreateFogCurveValues() =>
            new[] { 0.9f, 1f, 1.3f, 1f, 1f, 1.1f, 0.9f, 0.9f };

        /// <summary>
        /// Resolves an authored gameplay id (case-insensitive) or its Enviro preset alias to the
        /// canonical row id. Used by debug forcing so an unknown id can be rejected before publish.
        /// </summary>
        public static bool TryResolveWeatherId(string weatherId, out string canonical)
        {
            canonical = null;
            if (string.IsNullOrEmpty(weatherId)) return false;

            var rows = Create();
            for (var i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (row == null) continue;
                if (!string.Equals(row.WeatherId, weatherId, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(row.EnviroTypeName, weatherId, StringComparison.OrdinalIgnoreCase))
                    continue;

                canonical = row.WeatherId;
                return true;
            }

            return false;
        }

        private static WeatherTuningRow Row(
            string weatherId,
            string enviroTypeName,
            float rain01,
            float lightDim01,
            float visibilityMeters)
        {
            return new WeatherTuningRow
            {
                WeatherId = weatherId,
                EnviroTypeName = enviroTypeName,
                Rain01 = rain01,
                LightDim01 = lightDim01,
                TransitionGameMinutes = TransitionGameMinutes,
                Fog = CreateFog(visibilityMeters)
            };
        }

        private static WeatherFogTuning CreateFog(float visibilityMeters)
        {
            return new WeatherFogTuning
            {
                VisibilityMeters = visibilityMeters,
                ColorBlend = 1f,
                Layer1Fraction = 0.7f,
                FogHeight = 0f,
                FogHeight2 = 0f,
                // Clear Sky's preset falloffs are both flat; authored here so every weather
                // starts from the clearest layer shape.
                FogHeightFalloff = 0f,
                FogHeightFalloff2 = 0f,
                NightColorR = 0.10f,
                NightColorG = 0.12f,
                NightColorB = 0.16f,
                NightColorA = 1f,
                DensityCurveHours = CreateFogCurveHours(),
                DensityCurveValues = CreateFogCurveValues()
            };
        }
    }

    /// <summary>
    /// Unity-free debug-force policy so the director and the offline harness validate ids the same
    /// way. Profile-specific tuning rows are resolved by the director before delegating here.
    /// </summary>
    public static class WeatherForce
    {
        /// <summary>Resolves a configured schedule id or an authored default row id.</summary>
        public static bool TryResolve(
            WeatherSchedule schedule,
            string weatherId,
            out string canonical)
        {
            if (schedule != null && schedule.TryResolveWeatherId(weatherId, out canonical))
                return true;

            return WeatherTuningDefaults.TryResolveWeatherId(weatherId, out canonical);
        }

        /// <summary>Validates and applies a force request without consuming RNG state.</summary>
        public static bool TryApply(
            WeatherSchedule schedule,
            string weatherId,
            float holdGameHours)
        {
            if (schedule == null || !TryResolve(schedule, weatherId, out var canonical))
                return false;

            return schedule.Force(canonical, holdGameHours);
        }
    }

    /// <summary>
    /// Deterministic weather interval, weighted selection and save/restore state. No UnityEngine:
    /// the game-time authority and the offline tests exercise the same implementation.
    /// </summary>
    public sealed class WeatherSchedule
    {
        private readonly string[] _weatherIds;
        private readonly float[] _weights;
        private readonly float _totalWeight;
        private readonly float _minHours;
        private readonly float _maxHours;
        private DeterministicRng _rng;

        public WeatherSchedule(
            string[] weatherIds,
            float[] weights,
            float minHours,
            float maxHours,
            DeterministicRng rng)
        {
            _weatherIds = weatherIds != null && weatherIds.Length > 0
                ? (string[])weatherIds.Clone()
                : new[] { "Clear" };

            _weights = new float[_weatherIds.Length];
            var provided = weights != null ? Math.Min(weights.Length, _weights.Length) : 0;
            for (var i = 0; i < provided; i++)
                _weights[i] = Math.Max(0f, weights[i]);

            _totalWeight = Sum(_weights);
            _minHours = Math.Max(0f, minHours);
            _maxHours = Math.Max(_minHours, maxHours);
            _rng = rng;
            ActiveWeatherId = _weatherIds[0];
        }

        public string ActiveWeatherId { get; private set; }
        public float HoursUntilNextChange { get; private set; }
        public float HoursAccumulated { get; private set; }
        public DeterministicRng Rng => _rng;

        /// <summary>Seeds the starting weather and rolls the first interval.</summary>
        public void Seed(string startingWeatherId)
        {
            ActiveWeatherId = Normalize(startingWeatherId);
            HoursUntilNextChange = RollInterval();
            HoursAccumulated = 0f;
        }

        /// <summary>Accumulates game hours and returns true on the tick a change is due.</summary>
        public bool Advance(float deltaGameHours)
        {
            if (!(deltaGameHours > 0f)) return false;

            HoursAccumulated += deltaGameHours;
            if (HoursAccumulated < HoursUntilNextChange) return false;

            ActiveWeatherId = PickNextWeather();
            HoursUntilNextChange = RollInterval();
            HoursAccumulated = 0f;
            return true;
        }

        /// <summary>Game hours left before the next change; this is what a save must store.</summary>
        public float CaptureHoursRemaining() =>
            Math.Max(0f, HoursUntilNextChange - HoursAccumulated);

        /// <summary>
        /// Restores a save. The next change lands at the same game hour because the stored value is
        /// the remaining interval and the accumulator restarts at zero.
        /// </summary>
        public void Restore(string activeWeatherId, float hoursRemaining)
        {
            ActiveWeatherId = Normalize(activeWeatherId);
            HoursAccumulated = 0f;
            HoursUntilNextChange = hoursRemaining > 0f ? hoursRemaining : RollInterval();
        }

        public void RestoreRng(ulong state, ulong stream) =>
            _rng = DeterministicRng.FromState(state, stream);

        /// <summary>
        /// Resolves a configured weather id (case-insensitive) without touching the RNG. Returns the
        /// authored spelling so a forced id matches what the weighted draw would have produced.
        /// </summary>
        public bool TryResolveWeatherId(string weatherId, out string canonical)
        {
            canonical = null;
            if (string.IsNullOrEmpty(weatherId)) return false;

            for (var i = 0; i < _weatherIds.Length; i++)
            {
                if (!string.Equals(_weatherIds[i], weatherId, StringComparison.OrdinalIgnoreCase))
                    continue;

                canonical = _weatherIds[i];
                return true;
            }

            return false;
        }

        /// <summary>
        /// Debug/test force: makes an already-validated weather id active for the hold window
        /// without drawing from the RNG. Callers resolve the id against their known rows first.
        /// The interval is clamped to a positive minimum so the next <see cref="Advance"/> does not
        /// immediately overwrite the forced state.
        /// </summary>
        public bool Force(string weatherId, float holdGameHours)
        {
            if (string.IsNullOrEmpty(weatherId)) return false;

            ActiveWeatherId = weatherId;
            HoursAccumulated = 0f;
            HoursUntilNextChange = holdGameHours >= 0.01f ? holdGameHours : 0.01f;
            return true;
        }

        public float RollInterval()
        {
            if (_maxHours <= 0f) return 0f;
            var t = _rng != null ? _rng.NextFloat01() : 0.5f;
            return _minHours + (_maxHours - _minHours) * t;
        }

        /// <summary>One weighted draw. Public so the distribution can be tested directly.</summary>
        public string PickNextWeather()
        {
            if (_totalWeight <= 0f) return ActiveWeatherId;

            var pick = (_rng != null ? _rng.NextFloat01() : 0.5f) * _totalWeight;
            var cursor = 0f;
            for (var i = 0; i < _weatherIds.Length; i++)
            {
                cursor += _weights[i];
                if (pick <= cursor) return _weatherIds[i];
            }

            return _weatherIds[^1];
        }

        private static string Normalize(string weatherId) =>
            string.IsNullOrEmpty(weatherId) ? "Clear" : weatherId;

        private static float Sum(float[] values)
        {
            var total = 0f;
            for (var i = 0; i < values.Length; i++)
                total += values[i];
            return total;
        }
    }
}
