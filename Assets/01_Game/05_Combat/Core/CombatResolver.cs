#region

using UnityEngine;

#endregion

namespace Zombera.Combat
{
    /// <summary>
    ///     Pure combat math helper with no scene dependencies.
    /// </summary>
    public static class CombatResolver
    {
        public const float DefaultMinHitChance01 = 0.10f;
        public const float DefaultMaxHitChance01 = 0.95f;

        public static CombatResult ResolveAttack(
            int accuracy,
            int evasion,
            float baseDamage,
            float hitBias01 = 0f,
            float criticalChance01 = 0.05f,
            float criticalMultiplier = 1.5f)
        {
            return EvaluateAttack(
                accuracy,
                evasion,
                baseDamage,
                Random.value,
                Random.value,
                hitBias01,
                criticalChance01,
                criticalMultiplier);
        }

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
            return CombatDecisionCore.EvaluateAttack(
                accuracy,
                evasion,
                baseDamage,
                hitRoll01,
                criticalRoll01,
                hitBias01,
                criticalChance01,
                criticalMultiplier,
                minHitChance01,
                maxHitChance01);
        }
    }
}