// Strength scaling for melee: PLAN.md §4 with the user-approved 2.0x damage ceiling.
using System;
using Zombera.Characters;

namespace Zombera.Combat.Melee
{
    /// <summary>
    /// PLAN.md §4 Strength effects. <c>s = SkillProgressionCurve.Eased(strengthLevel)</c>.
    /// Requirement shortfall is caller-supplied (0 at or above the weapon requirement), so
    /// nothing here needs the weapon data and no bonus or penalty applies when shortfall is 0.
    /// </summary>
    public static class MeleeStrengthModel
    {
        /// <summary>User-approved decision 2: 1.0x at Strength 1, 2.0x at Strength 100.</summary>
        public const float MaxDamageMultiplier = 2.0f;

        public const float MinKnockbackMultiplier = 0.5f;
        public const float MaxKnockbackMultiplier = 1.5f;
        public const float StaggerChancePerStrength = 0.22f;
        public const float MaxStaggerChance = 0.65f;
        public const float MaxStaggerSeconds = 1.2f;
        public const float StaminaReductionAtMaxStrength = 0.25f;
        public const float MaxSwingTimeMultiplier = 1.5f;
        public const float HitPenaltyPerShortfall = 0.005f;
        public const float MaxHitPenalty = 0.20f;
        public const float StaminaPenaltyPerShortfall = 0.01f;
        public const float MaxStaminaPenaltyMultiplier = 1.75f;

        /// <summary>Eased Strength 0..1 (shared curve; melee never defines a second copy).</summary>
        public static float Strength01(float strengthLevel)
        {
            return SkillProgressionCurve.Eased(strengthLevel);
        }

        /// <summary>Melee damage multiplier: lerp(1.0, 2.0, s) — 1.00 / 1.66 / 2.00 at Strength 1/50/100.</summary>
        public static float DamageMultiplier(float strengthLevel)
        {
            return Lerp(1f, MaxDamageMultiplier, Strength01(strengthLevel));
        }

        /// <summary>Class knockback step: class value x lerp(0.5, 1.5, s).</summary>
        public static float KnockbackMultiplier(float strengthLevel)
        {
            return Lerp(MinKnockbackMultiplier, MaxKnockbackMultiplier, Strength01(strengthLevel));
        }

        /// <summary>Stagger chance: clamp(base + 0.22*s, 0, 0.65).</summary>
        public static float StaggerChance(float baseChance, float strengthLevel)
        {
            return Math.Clamp(
                baseChance + (StaggerChancePerStrength * Strength01(strengthLevel)),
                0f,
                MaxStaggerChance);
        }

        /// <summary>Stagger duration: (0.5 + 0.6*s) x class multiplier, capped at 1.2 s (PLAN §4).</summary>
        public static float StaggerDurationSeconds(float strengthLevel, float classMultiplier)
        {
            var seconds = (0.5f + (0.6f * Strength01(strengthLevel))) * classMultiplier;
            return Math.Min(MaxStaggerSeconds, seconds);
        }

        /// <summary>Points below the weapon's Strength requirement; 0 at or above it.</summary>
        public static float Shortfall(float strengthLevel, int requiredStrength)
        {
            var missing = requiredStrength - strengthLevel;
            return missing > 0f ? missing : 0f;
        }

        /// <summary>Swing time penalty: x(1 + 0.02*shortfall), capped at 1.5x.</summary>
        public static float SwingTimeMultiplier(float shortfall)
        {
            return Math.Min(MaxSwingTimeMultiplier, 1f + (0.02f * NonNegative(shortfall)));
        }

        /// <summary>Hit penalty: -0.005*shortfall, capped at -0.20.</summary>
        public static float HitChancePenalty(float shortfall)
        {
            return -Math.Min(MaxHitPenalty, HitPenaltyPerShortfall * NonNegative(shortfall));
        }

        /// <summary>Stamina penalty from shortfall alone: x(1 + 0.01*shortfall), capped at 1.75x.</summary>
        public static float StaminaPenaltyMultiplier(float shortfall)
        {
            return Math.Min(MaxStaminaPenaltyMultiplier, 1f + (StaminaPenaltyPerShortfall * NonNegative(shortfall)));
        }

        /// <summary>Total swing-stamina multiplier: Strength discount x shortfall penalty.</summary>
        public static float SwingStaminaMultiplier(float strengthLevel, float shortfall)
        {
            var discount = 1f - (StaminaReductionAtMaxStrength * Strength01(strengthLevel));
            return discount * StaminaPenaltyMultiplier(shortfall);
        }

        /// <summary>Stamina actually spent by one swing.</summary>
        public static float SwingStamina(float baseCost, float strengthLevel, float shortfall)
        {
            return baseCost * SwingStaminaMultiplier(strengthLevel, shortfall);
        }

        private static float NonNegative(float value)
        {
            return value > 0f ? value : 0f;
        }

        private static float Lerp(float from, float to, float t)
        {
            return from + ((to - from) * t);
        }
    }
}
