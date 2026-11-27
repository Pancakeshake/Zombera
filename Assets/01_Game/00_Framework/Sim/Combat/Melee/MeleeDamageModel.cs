// Final melee damage: class base x Strength x outcome scale. PLAN §3/§4 define no Melee-skill damage term.
using System;

namespace Zombera.Combat.Melee
{
    /// <summary>
    /// PLAN.md §4 damage: base x <see cref="MeleeStrengthModel.DamageMultiplier"/> x outcome scale
    /// (Hit 1, Graze = class fraction, Miss 0). Melee-skill damage scaling is deliberately absent:
    /// §3/§4 give no exact formula for it, so P0 does not invent one.
    /// </summary>
    public static class MeleeDamageModel
    {
        /// <summary>Outcome-only multiplier: Hit 1, Graze = class fraction, Miss 0.</summary>
        public static float OutcomeScale(in MeleeClassProfile profile, MeleeOutcome outcome)
        {
            switch (outcome)
            {
                case MeleeOutcome.Hit:
                    return 1f;
                case MeleeOutcome.Graze:
                    return profile.GrazeDamageFraction;
                default:
                    return 0f;
            }
        }

        /// <summary>Base damage x Strength multiplier x outcome scale; 0 on a miss.</summary>
        public static float FinalDamage(
            float baseDamage,
            float strengthLevel,
            float grazeFraction,
            MeleeOutcome outcome)
        {
            if (outcome == MeleeOutcome.Miss)
            {
                return 0f;
            }

            var scale = outcome == MeleeOutcome.Graze ? grazeFraction : 1f;
            return baseDamage * MeleeStrengthModel.DamageMultiplier(strengthLevel) * scale;
        }

        /// <summary>Damage of one light or heavy class swing at the given outcome.</summary>
        public static float SwingDamage(
            in MeleeClassProfile profile,
            bool heavy,
            float strengthLevel,
            MeleeOutcome outcome)
        {
            var baseDamage = heavy ? profile.HeavyDamage : profile.LightDamage;
            return FinalDamage(baseDamage, strengthLevel, profile.GrazeDamageFraction, outcome);
        }

        /// <summary>A failed takedown resolves as a normal hit x2 (PLAN §5.3).</summary>
        public static float TakedownFailureDamage(float normalHitDamage)
        {
            return normalHitDamage * 2f;
        }
    }
}
