// CombatDecisionCore.cs — Pure deterministic combat and melee exchange evaluation inside Zombera.Sim
// (noEngineReferences: true). Unity's CombatResolver delegates here; offline and Unity share exact math.

using System;
using Zombera.Combat.Melee;
using Zombera.Sim;
using Zombera.World.Population;

namespace Zombera.Combat
{
    public readonly struct MeleeExchangeOutcome
    {
        public readonly MeleeOutcome Band;
        public readonly bool Parried;
        public readonly bool Blocked;
        public readonly float FinalDamage;
        public readonly float HitChance01;
        public readonly float Roll01;

        public MeleeExchangeOutcome(MeleeOutcome band, bool parried, bool blocked, float finalDamage,
            float hitChance01, float roll01)
        {
            Band = band;
            Parried = parried;
            Blocked = blocked;
            FinalDamage = finalDamage;
            HitChance01 = hitChance01;
            Roll01 = roll01;
        }
    }

    public static class CombatDecisionCore
    {
        public const float DefaultMinHitChance01 = 0.10f;
        public const float DefaultMaxHitChance01 = 0.95f;

        /// <summary>Pure deterministic attack evaluation shared by Unity CombatResolver and offline sim.</summary>
        public static CombatResult EvaluateAttack(
            int accuracy,
            int evasion,
            float baseDamage,
            float hitRoll01,
            float criticalRoll01,
            float hitBias01 = 0f,
            float criticalChance01 = 0.05f,
            float criticalMultiplier = 1.5f,
            float minHitChance01 = DefaultMinHitChance01,
            float maxHitChance01 = DefaultMaxHitChance01)
        {
            var clampedDamage = SimMath.Max(0f, baseDamage);
            var chance = 0.50f + (accuracy - evasion) * 0.01f + hitBias01;
            chance = SimMath.Clamp(chance, SimMath.Clamp01(minHitChance01), SimMath.Clamp01(maxHitChance01));

            var safeHitRoll = SimMath.Clamp01(hitRoll01);
            var safeCriticalRoll = SimMath.Clamp01(criticalRoll01);

            if (safeHitRoll > chance)
                return new CombatResult(false, false, 0f, chance, safeHitRoll, safeCriticalRoll);

            var isCritical = safeCriticalRoll <= SimMath.Clamp01(criticalChance01);
            var multiplier = isCritical ? SimMath.Max(1f, criticalMultiplier) : 1f;
            var damage = clampedDamage * multiplier;
            return new CombatResult(true, isCritical, damage, chance, safeHitRoll, safeCriticalRoll);
        }

        /// <summary>Deterministic seeded overload using Zombera.Sim's splitmix64 DeterministicRng.</summary>
        public static CombatResult ResolveAttack(
            DeterministicRng rng,
            int accuracy,
            int evasion,
            float baseDamage,
            float hitBias01 = 0f,
            float criticalChance01 = 0.05f,
            float criticalMultiplier = 1.5f)
        {
            var hitRoll = rng != null ? (float)rng.NextDouble() : 0.5f;
            var critRoll = rng != null ? (float)rng.NextDouble() : 0.5f;
            return EvaluateAttack(accuracy, evasion, baseDamage, hitRoll, critRoll, hitBias01,
                criticalChance01, criticalMultiplier);
        }

        /// <summary>
        ///     Pure melee swing combining <see cref="MeleeAccuracyModel"/>, <see cref="MeleeDamageModel"/>,
        ///     and <see cref="MeleeDefenseRules"/> with deterministic RNG.
        /// </summary>
        public static MeleeExchangeOutcome ResolveMeleeSwing(
            DeterministicRng rng,
            MeleeClass weaponClass,
            float weaponBaseDamage,
            float attackerMeleeLevel,
            float attackerStrengthLevel,
            float defenderAgilityLevel,
            float defenderMeleeLevel,
            bool defenderBlocking,
            float blockHoldSeconds)
        {
            var profile = MeleeClassProfiles.For(weaponClass);
            var chances = MeleeAccuracyModel.Compute(profile, attackerMeleeLevel, attackerStrengthLevel, defenderAgilityLevel);
            var roll = rng != null ? (float)rng.NextDouble() : 0.5f;
            var outcome = roll < chances.Hit
                ? MeleeOutcome.Hit
                : (roll < chances.Hit + chances.Graze ? MeleeOutcome.Graze : MeleeOutcome.Miss);
            if (outcome == MeleeOutcome.Miss)
                return new MeleeExchangeOutcome(MeleeOutcome.Miss, false, false, 0f, chances.Hit, roll);

            if (defenderBlocking)
            {
                var parryWindow = MeleeDefenseRules.ParryWindowSeconds(defenderMeleeLevel);
                if (blockHoldSeconds >= 0f && blockHoldSeconds <= parryWindow)
                    return new MeleeExchangeOutcome(outcome, true, true, 0f, chances.Hit, roll);
            }

            var dmg = MeleeDamageModel.FinalDamage(weaponBaseDamage, attackerStrengthLevel, profile.GrazeDamageFraction, outcome);
            if (defenderBlocking)
            {
                var reduction = MeleeDefenseRules.DamageReduction(defenderMeleeLevel);
                dmg *= SimMath.Clamp01(1f - reduction);
            }

            return new MeleeExchangeOutcome(outcome, false, defenderBlocking, dmg, chances.Hit, roll);
        }
    }
}
