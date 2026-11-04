// Deterministic melee chance/XP/Strength data for Make-Curves.ps1, written as JSON (one source of truth).
using System;
using System.Globalization;
using System.Text;
using Zombera.Characters;
using Zombera.Combat.Melee;

namespace Zombera.OfflineMelee.Tests
{
    public static class CurveGenerator
    {
        public static readonly int[] TableLevels = { 1, 25, 50, 75, 100 };

        private static readonly MeleeClass[] Classes =
        {
            MeleeClass.Blade,
            MeleeClass.Blunt,
            MeleeClass.Improvised,
            MeleeClass.Unarmed
        };

        public static string GenerateJson()
        {
            var builder = new StringBuilder(128 * 1024);
            builder.Append("{\"skillCurve\":\"Eased = 1 - (1 - (L-1)/99)^log2(3)\"");
            builder.Append(",\"chanceAssumption\":\"Strength 1, defender Agility 1\"");
            builder.Append(",\"classes\":[");
            for (var i = 0; i < Classes.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                AppendClass(builder, Classes[i]);
            }

            builder.Append("],\"levelCurve\":[");
            AppendLevelCurve(builder);
            builder.Append("],\"strength\":[");
            AppendStrengthCurve(builder);
            builder.Append("],\"takedown\":[");
            AppendTakedownTable(builder);
            builder.Append("],\"knockoutInteractions\":{\"canLoot\":true,\"canTie\":false,\"canKill\":false}}");
            return builder.ToString();
        }

        private static void AppendClass(StringBuilder builder, MeleeClass meleeClass)
        {
            var profile = MeleeClassProfiles.For(meleeClass);
            builder.Append("{\"name\":\"").Append(meleeClass.ToString()).Append('"');
            builder.Append(",\"class\":").Append(((int)meleeClass).ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"profile\":{");
            builder.Append("\"reach\":").Append(Num(profile.ReachMeters));
            builder.Append(",\"lightSwing\":").Append(Num(profile.LightSwingSeconds));
            builder.Append(",\"heavySwing\":").Append(Num(profile.HeavySwingSeconds));
            builder.Append(",\"lightStamina\":").Append(Num(profile.LightStaminaCost));
            builder.Append(",\"heavyStamina\":").Append(Num(profile.HeavyStaminaCost));
            builder.Append(",\"grazeFraction\":").Append(Num(profile.GrazeDamageFraction));
            builder.Append(",\"lightDamage\":").Append(Num(profile.LightDamage));
            builder.Append(",\"heavyDamage\":").Append(Num(profile.HeavyDamage));
            builder.Append(",\"lightKnockback\":").Append(Num(profile.LightKnockbackMeters));
            builder.Append(",\"heavyKnockback\":").Append(Num(profile.HeavyKnockbackMeters));
            builder.Append(",\"baseStagger\":").Append(Num(profile.BaseStaggerChance));
            builder.Append(",\"staggerMultiplier\":").Append(Num(profile.StaggerDurationMultiplier));
            builder.Append("},\"series\":[");

            for (var level = 1; level <= 100; level++)
            {
                if (level > 1)
                {
                    builder.Append(',');
                }

                AppendChances(builder, level, MeleeAccuracyModel.Compute(in profile, level, 1f, 1f));
            }

            builder.Append("],\"table\":[");
            for (var i = 0; i < TableLevels.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                var level = TableLevels[i];
                AppendChances(builder, level, MeleeAccuracyModel.Compute(in profile, level, 1f, 1f));
            }

            builder.Append("]}");
        }

        private static void AppendChances(StringBuilder builder, int level, in MeleeChances chances)
        {
            builder.Append("{\"level\":").Append(level.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"hit\":").Append(Num(chances.Hit));
            builder.Append(",\"graze\":").Append(Num(chances.Graze));
            builder.Append(",\"miss\":").Append(Num(chances.Miss));
            builder.Append('}');
        }

        private static void AppendLevelCurve(StringBuilder builder)
        {
            for (var level = 1; level <= 100; level++)
            {
                if (level > 1)
                {
                    builder.Append(',');
                }

                var oldCumulative = OldCumulativeXp(level);
                builder.Append("{\"level\":").Append(level.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"newCost\":").Append(SkillXpCost.XpToNext(level).ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"oldCost\":").Append((20 + (4 * (level - 1))).ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"newCumulative\":").Append(SkillXpCost.CumulativeXp(level).ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"oldCumulative\":").Append(oldCumulative.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"newHits\":").Append(SkillXpCost.HitsToReach(level, 3f).ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"oldHits\":").Append(Hits(oldCumulative).ToString(CultureInfo.InvariantCulture));
                builder.Append('}');
            }
        }

        private static void AppendStrengthCurve(StringBuilder builder)
        {
            for (var strength = 1; strength <= 100; strength++)
            {
                if (strength > 1)
                {
                    builder.Append(',');
                }

                builder.Append("{\"level\":").Append(strength.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\"damage\":").Append(Num(MeleeStrengthModel.DamageMultiplier(strength)));
                builder.Append(",\"stamina\":").Append(Num(MeleeStrengthModel.SwingStaminaMultiplier(strength, 0f)));
                builder.Append(",\"knockback\":").Append(Num(MeleeStrengthModel.KnockbackMultiplier(strength)));
                builder.Append(",\"koSeconds\":").Append(Num(MeleeTakedownModel.KnockoutDurationSeconds(strength)));
                builder.Append(",\"stagger\":[");
                for (var i = 0; i < Classes.Length; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    var profile = MeleeClassProfiles.For(Classes[i]);
                    builder.Append("{\"class\":\"").Append(Classes[i].ToString()).Append('"');
                    builder.Append(",\"chance\":").Append(Num(MeleeStrengthModel.StaggerChance(profile.BaseStaggerChance, strength)));
                    builder.Append(",\"seconds\":").Append(Num(
                        MeleeStrengthModel.StaggerDurationSeconds(strength, profile.StaggerDurationMultiplier)));
                    builder.Append('}');
                }

                builder.Append("]}");
            }
        }

        private static void AppendTakedownTable(StringBuilder builder)
        {
            for (var i = 0; i < Classes.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                var meleeClass = Classes[i];
                var kind = MeleeTakedownModel.For(meleeClass);
                builder.Append("{\"class\":\"").Append(meleeClass.ToString()).Append('"');
                builder.Append(",\"kind\":\"").Append(kind.ToString()).Append('"');
                builder.Append(",\"noise\":").Append(Num(MeleeTakedownModel.NoiseRadiusMeters(meleeClass)));
                builder.Append(",\"perform\":").Append(Num(MeleeTakedownModel.PerformSeconds(meleeClass)));
                builder.Append(",\"koSecondsAtStrength50\":").Append(
                    kind == TakedownKind.Knockout ? Num(MeleeTakedownModel.KnockoutDurationSeconds(50f)) : "0");
                builder.Append('}');
            }
        }

        private static int OldCumulativeXp(int level)
        {
            var steps = level - 1;
            return steps * (20 + (2 * (steps - 1)));
        }

        private static int Hits(int xp)
        {
            return (int)Math.Round(xp / 3.0, MidpointRounding.AwayFromZero);
        }

        private static string Num(float value)
        {
            return value.ToString("0.#####", CultureInfo.InvariantCulture);
        }
    }
}
