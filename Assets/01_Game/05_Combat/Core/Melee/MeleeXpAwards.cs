// Melee/Strength/Endurance XP awards from PLAN.md §3: confirmed hits only, nothing on a swing or miss.
using System;

namespace Zombera.Combat.Melee
{
    /// <summary>
    /// PLAN.md §3 award table. The caller applies the per-target falloff
    /// (<c>Zombera.Characters.TargetXpFalloff</c>) before recording; these are base awards.
    /// </summary>
    public static class MeleeXpAwards
    {
        public const float MeleeXpOnHit = 3f;
        public const float MeleeXpOnGraze = 1f;
        public const float MeleeXpOnKill = 5f;
        public const float StrengthXpOnKill = 2f;
        public const float AssassinateTakedownXp = 10f;
        public const float KnockoutTakedownXp = 6f;
        public const float EnduranceXpPerBlockedStamina = 0.02f;

        /// <summary>Melee XP for one resolved hit: 3 hit / 1 graze / 0 miss, plus 5 on a kill.</summary>
        public static float MeleeXp(MeleeOutcome outcome, bool killed)
        {
            var award = MeleeXpForOutcome(outcome);
            return killed ? award + MeleeXpOnKill : award;
        }

        /// <summary>
        /// Strength XP per confirmed hit: 0.75 + 0.5*min(1, weightKg/4), i.e. 0.75 unarmed,
        /// 0.875 at 1 kg and 1.25 at 4 kg or more. Graze pays half; kill adds 2.
        /// </summary>
        public static float StrengthHitXp(float weightKg)
        {
            var weight = weightKg > 0f ? weightKg : 0f;
            return 0.75f + (0.5f * Math.Min(1f, weight / 4f));
        }

        /// <summary>Strength XP for one resolved hit; 0 on a miss.</summary>
        public static float StrengthXp(MeleeOutcome outcome, float weightKg, bool killed)
        {
            var award = StrengthHitXp(weightKg);
            switch (outcome)
            {
                case MeleeOutcome.Hit:
                    break;
                case MeleeOutcome.Graze:
                    award *= 0.5f;
                    break;
                default:
                    return 0f;
            }

            return killed ? award + StrengthXpOnKill : award;
        }

        /// <summary>Melee XP on a successful takedown: +10 assassinate / +6 knockout.</summary>
        public static float TakedownMeleeXp(TakedownKind kind)
        {
            switch (kind)
            {
                case TakedownKind.Assassinate:
                    return AssassinateTakedownXp;
                case TakedownKind.Knockout:
                    return KnockoutTakedownXp;
                default:
                    return 0f;
            }
        }

        /// <summary>Endurance XP for blocking: 0.02 per stamina spent (PLAN §3).</summary>
        public static float EnduranceXpFromBlock(float staminaSpent)
        {
            var spent = staminaSpent > 0f ? staminaSpent : 0f;
            return spent * EnduranceXpPerBlockedStamina;
        }

        private static float MeleeXpForOutcome(MeleeOutcome outcome)
        {
            switch (outcome)
            {
                case MeleeOutcome.Hit:
                    return MeleeXpOnHit;
                case MeleeOutcome.Graze:
                    return MeleeXpOnGraze;
                default:
                    return 0f;
            }
        }
    }
}
