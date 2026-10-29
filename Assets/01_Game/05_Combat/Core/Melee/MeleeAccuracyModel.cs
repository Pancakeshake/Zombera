// Melee hit/graze/miss chances and the one-draw outcome band: PLAN.md §3, pure C# math.
using System;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Combat.Melee
{
    /// <summary>PLAN.md §3 outcome band. Miss is also the enum default so a zeroed struct is safe.</summary>
    public enum MeleeOutcome
    {
        Miss = 0,
        Graze = 1,
        Hit = 2
    }

    /// <summary>Resolved unconditional shares for one swing; they always sum to 1.</summary>
    public readonly struct MeleeChances
    {
        public readonly float Hit;
        public readonly float Graze;
        public readonly float Miss;

        public MeleeChances(float hit, float graze, float miss)
        {
            Hit = hit;
            Graze = graze;
            Miss = miss;
        }
    }

    /// <summary>
    /// PLAN.md §3 accuracy model. <c>m</c>, <c>s</c> and <c>a</c> are all
    /// <see cref="SkillProgressionCurve.Eased"/> of the raw level, and the per-class
    /// deltas are derived so the Melee-1 and Melee-100 endpoints equal the §1 table
    /// at s = a = 0.
    /// </summary>
    public static class MeleeAccuracyModel
    {
        /// <summary>Hard floor on hit chance, even against a maxed Agility defender (PLAN §3).</summary>
        public const float MinHitChance = 0.20f;

        /// <summary>Hard cap on hit chance; no flinch draw, unlike the gun cap (PLAN §3).</summary>
        public const float MaxHitChance = 0.95f;

        /// <summary>Miss can never drop below 5% (PLAN §3).</summary>
        public const float MinMissChance = 0.05f;

        /// <summary>Strength adds up to +5 percentage points (PLAN §3/§4).</summary>
        public const float StrengthHitBonus = 0.05f;

        /// <summary>A maxed Agility defender subtracts up to 15 percentage points (PLAN §3).</summary>
        public const float AgilityHitPenalty = 0.15f;

        public const float MinGrazeChance = 0.02f;
        public const float MaxGrazeChance = 0.30f;

        /// <summary>hit = clamp(baseHit + perSkill*m + .05*s - .15*a, .20, .95).</summary>
        public static MeleeChances Compute(
            in MeleeClassProfile profile,
            float meleeLevel,
            float strengthLevel,
            float defenderAgilityLevel)
        {
            var m = SkillProgressionCurve.Eased(meleeLevel);
            var s = SkillProgressionCurve.Eased(strengthLevel);
            var a = SkillProgressionCurve.Eased(defenderAgilityLevel);

            var hitRaw = profile.HitChanceAtMeleeOne
                         + (profile.HitChancePerSkill * m)
                         + (StrengthHitBonus * s)
                         - (AgilityHitPenalty * a);
            var hit = Math.Clamp(hitRaw, MinHitChance, MaxHitChance);

            var grazeRaw = Math.Clamp(
                profile.GrazeChanceAtMeleeOne + (profile.GrazeChancePerSkill * m),
                MinGrazeChance,
                MaxGrazeChance);
            // Cap graze so miss = 1 - hit - graze stays at or above 5% (PLAN §3).
            var grazeCap = Math.Max(0f, 1f - hit - MinMissChance);
            var graze = Math.Min(grazeRaw, grazeCap);

            return new MeleeChances(hit, graze, 1f - hit - graze);
        }

        /// <summary>
        /// One uniform draw per swing (PLAN §3): roll &lt; hit is a Hit, roll &lt; hit + graze is a
        /// Graze, otherwise a Miss. Never draws more than once.
        /// </summary>
        public static MeleeOutcome Roll(in MeleeChances chances, IRandomSource rng)
        {
            var roll = rng.NextFloat01();
            if (roll < chances.Hit)
            {
                return MeleeOutcome.Hit;
            }

            return roll < chances.Hit + chances.Graze ? MeleeOutcome.Graze : MeleeOutcome.Miss;
        }
    }
}
