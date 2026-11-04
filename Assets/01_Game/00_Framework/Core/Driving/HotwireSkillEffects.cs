// Electrician-skill hotwire bundle: time and alarm chance lerped on the shared front-loaded skill curve.
using Zombera.Characters;

namespace Zombera.Driving
{
    /// <summary>Immutable hotwire seconds and alarm chance produced by an Electrician level; no allocation to read.</summary>
    public readonly struct HotwireSkillEffects
    {
        private readonly float _hotwireSeconds;
        private readonly float _alarmChance;

        private HotwireSkillEffects(float hotwireSeconds, float alarmChance)
        {
            _hotwireSeconds = hotwireSeconds;
            _alarmChance = alarmChance;
        }

        public float HotwireSeconds => _hotwireSeconds;

        public float AlarmChance => _alarmChance;

        /// <summary>Effects for an Electrician level on the shared eased curve; clamped by the curve itself.</summary>
        public static HotwireSkillEffects From(int electricianLevel, DrivingTuning t)
        {
            var eased = SkillProgressionCurve.Eased(electricianLevel);
            return new HotwireSkillEffects(
                Lerp(t.HotwireSecondsAtMin, t.HotwireSecondsAtMax, eased),
                Lerp(t.AlarmChanceAtMin, t.AlarmChanceAtMax, eased));
        }

        /// <summary>No skill influence: no hotwire time, no alarm chance.</summary>
        public static HotwireSkillEffects Neutral => new HotwireSkillEffects(0f, 0f);

        private static float Lerp(float from, float to, float t)
        {
            return from + ((to - from) * t);
        }
    }
}
