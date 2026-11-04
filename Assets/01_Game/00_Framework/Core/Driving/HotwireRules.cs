// Hotwire resolution: one alarm draw only for a locked car, on the shared random-source seam.
using Zombera.Core;

namespace Zombera.Driving
{
    public struct HotwireContext
    {
        public int ElectricianLevel;
        public bool IsLocked;
    }

    public struct HotwireOutcome
    {
        public float Seconds;
        public bool AlarmTriggered;
        public float AlarmChance;
        public float Xp;
    }

    /// <summary>Hotwire time and car-alarm roll; unlocked cars consume no randomness.</summary>
    public static class HotwireRules
    {
        public static HotwireOutcome Resolve(in HotwireContext c, IRandomSource rng, DrivingTuning t)
        {
            if (!c.IsLocked)
            {
                return new HotwireOutcome
                {
                    Seconds = 0f,
                    AlarmTriggered = false,
                    AlarmChance = 0f,
                    Xp = 0f
                };
            }

            var fx = HotwireSkillEffects.From(c.ElectricianLevel, t);
            var alarmTriggered = rng.NextFloat01() < fx.AlarmChance;
            return new HotwireOutcome
            {
                Seconds = fx.HotwireSeconds,
                AlarmTriggered = alarmTriggered,
                AlarmChance = fx.AlarmChance,
                Xp = t.HotwireSuccessXp
            };
        }
    }
}
