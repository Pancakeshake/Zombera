// Scope: pure prison math shared by the hourly step, talk and escape helpers.
namespace Zombera.Prison
{
    /// <summary>Stateless prison rules. Every random decision goes through the supplied random source.</summary>
    public static partial class PrisonRules
    {
        /// <summary>Guards divided by prisoners, capped at one; zero without guards.</summary>
        public static float CoverageOf(int guardsInRange, int prisonersInZone)
        {
            if (guardsInRange <= 0)
            {
                return 0f;
            }

            var prisoners = prisonersInZone < 1 ? 1 : prisonersInZone;
            var coverage = (float)guardsInRange / prisoners;
            return coverage > 1f ? 1f : coverage;
        }

        /// <summary>Escape skill multiplier: 0.5 at zero skill, 2.0 at lockpicking and strength 100.</summary>
        public static float SkillFactor(in PrisonerSkills s)
        {
            return 0.5f + (s.Lockpicking / 100f) + (s.Strength / 200f);
        }

        /// <summary>Desperation in 0-1 from hunger and low mood.</summary>
        public static float Desperation(in PrisonerRecord r)
        {
            return (0.5f * r.Hunger01) + (0.5f * (1f - r.Mood01));
        }

        /// <summary>Mood the prisoner drifts toward, set by hunger, injury, restraint and labour.</summary>
        public static float MoodTarget(in PrisonerRecord r)
        {
            var target = 0.6f
                - (0.4f * r.Hunger01)
                - (0.2f * (1f - r.HpFraction))
                - (0.05f * (int)r.Restraint);
            if (r.Labour)
            {
                target -= 0.05f;
            }

            return Clamp01(target);
        }

        /// <summary>Restraint used for escape rolls: labour pins the prisoner to the labour quality.</summary>
        public static RestraintQuality EffectiveRestraint(in PrisonerRecord r, PrisonTuning t)
        {
            return r.Labour ? t.LabourRestraint : r.Restraint;
        }

        /// <summary>Applies the once-per-labour-day mood loss.</summary>
        public static void ApplyLabourDay(ref PrisonerRecord r, PrisonTuning t)
        {
            r.Mood01 -= t.LabourMoodLossPerDay;
            if (r.Mood01 < 0f)
            {
                r.Mood01 = 0f;
            }
        }

        /// <summary>Heals the lasting injury after a fed day.</summary>
        public static void ApplyFedDayHealing(ref PrisonerRecord r, PrisonTuning t)
        {
            r.InjuryHp -= t.InjuryHealPerFedDay;
            if (r.InjuryHp < 0f)
            {
                r.InjuryHp = 0f;
            }
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }
    }
}
