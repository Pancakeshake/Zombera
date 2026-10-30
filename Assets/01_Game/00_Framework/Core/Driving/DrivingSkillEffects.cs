// Driving-skill effect bundle: every value lerped on the shared front-loaded skill curve.
using Zombera.Characters;

namespace Zombera.Driving
{
    /// <summary>Immutable multipliers and rates produced by a Driving level; no allocation to read.</summary>
    public readonly struct DrivingSkillEffects
    {
        private readonly float _topSpeedMultiplier;
        private readonly float _accelerationMultiplier;
        private readonly float _handlingMultiplier;
        private readonly float _crashDamageMultiplier;
        private readonly float _hotwireSeconds;
        private readonly float _alarmChance;
        private readonly float _noiseMultiplier;

        private DrivingSkillEffects(
            float topSpeedMultiplier,
            float accelerationMultiplier,
            float handlingMultiplier,
            float crashDamageMultiplier,
            float hotwireSeconds,
            float alarmChance,
            float noiseMultiplier)
        {
            _topSpeedMultiplier = topSpeedMultiplier;
            _accelerationMultiplier = accelerationMultiplier;
            _handlingMultiplier = handlingMultiplier;
            _crashDamageMultiplier = crashDamageMultiplier;
            _hotwireSeconds = hotwireSeconds;
            _alarmChance = alarmChance;
            _noiseMultiplier = noiseMultiplier;
        }

        public float TopSpeedMultiplier => _topSpeedMultiplier;

        public float AccelerationMultiplier => _accelerationMultiplier;

        public float HandlingMultiplier => _handlingMultiplier;

        public float CrashDamageMultiplier => _crashDamageMultiplier;

        public float HotwireSeconds => _hotwireSeconds;

        public float AlarmChance => _alarmChance;

        public float NoiseMultiplier => _noiseMultiplier;

        /// <summary>Effects for a Driving level on the shared eased curve; clamped by the curve itself.</summary>
        public static DrivingSkillEffects From(float drivingLevel, DrivingTuning t)
        {
            var eased = SkillProgressionCurve.Eased(drivingLevel);
            return new DrivingSkillEffects(
                Lerp(t.TopSpeedAtMin, t.TopSpeedAtMax, eased),
                Lerp(t.AccelAtMin, t.AccelAtMax, eased),
                Lerp(t.HandlingAtMin, t.HandlingAtMax, eased),
                Lerp(t.CrashDamageAtMin, t.CrashDamageAtMax, eased),
                Lerp(t.HotwireSecondsAtMin, t.HotwireSecondsAtMax, eased),
                Lerp(t.AlarmChanceAtMin, t.AlarmChanceAtMax, eased),
                Lerp(t.NoiseAtMin, t.NoiseAtMax, eased));
        }

        /// <summary>No skill influence: multipliers 1, no hotwire time, no alarm chance.</summary>
        public static DrivingSkillEffects Neutral => new DrivingSkillEffects(1f, 1f, 1f, 1f, 0f, 0f, 1f);

        private static float Lerp(float from, float to, float t)
        {
            return from + ((to - from) * t);
        }
    }
}
