// Block/parry rules from PLAN.md §3: pure functions over floats and a forward-vs-attacker dot.
using System;
using Zombera.Characters;

namespace Zombera.Combat.Melee
{
    /// <summary>Result of resolving one incoming hit against a raised block (PLAN §3).</summary>
    public readonly struct MeleeBlockResult
    {
        public readonly bool Blocked;
        public readonly bool Broke;
        public readonly bool Parried;

        /// <summary>Damage the defender takes after reduction (0 on a parry; full on a broken/absent block).</summary>
        public readonly float DamageTaken;

        public readonly float StaminaSpent;

        /// <summary>0.6 s on a parry, 0.5 s on a block break, otherwise 0.</summary>
        public readonly float AttackerStunSeconds;

        /// <summary>1.0 s parry cooldown or block-break lockout, otherwise 0.</summary>
        public readonly float LockoutSeconds;

        public MeleeBlockResult(
            bool blocked,
            bool broke,
            bool parried,
            float damageTaken,
            float staminaSpent,
            float attackerStunSeconds,
            float lockoutSeconds)
        {
            Blocked = blocked;
            Broke = broke;
            Parried = parried;
            DamageTaken = damageTaken;
            StaminaSpent = staminaSpent;
            AttackerStunSeconds = attackerStunSeconds;
            LockoutSeconds = lockoutSeconds;
        }
    }

    /// <summary>
    /// PLAN.md §3 direct-control block rules. The caller supplies whether the attacker is inside
    /// the 120-degree arc (dot &gt;= 0.5) and whether the hit landed inside the parry window; this
    /// class owns no Unity types or state.
    /// </summary>
    public static class MeleeDefenseRules
    {
        public const float HoldStaminaPerSecond = 2f;
        public const float LightBlockStaminaCost = 8f;
        public const float HeavyBlockStaminaCost = 14f;
        public const float BlockArcDot = 0.5f;
        public const float BaseDamageReduction = 0.50f;
        public const float DamageReductionPerMeleeSkill = 0.15f;
        public const float BaseParryWindowSeconds = 0.10f;
        public const float ParryWindowPerMeleeSkill = 0.10f;
        public const float ParryAttackerStunSeconds = 0.6f;
        public const float ParryCooldownSeconds = 1.0f;
        public const float BlockBreakStunSeconds = 0.5f;
        public const float BlockBreakLockoutSeconds = 1.0f;

        /// <summary>PROVISIONAL (pending the user's stamina decision): base cost of one dodge.</summary>
        public const float DodgeBaseStaminaCost = 12f;

        /// <summary>120-degree full block: dot &gt;= 0.5, no block outside.</summary>
        public static bool IsWithinBlockArc(float dot)
        {
            return dot >= BlockArcDot;
        }

        /// <summary>
        /// Dot of the defender's forward vector against the direction to the attacker, from
        /// x/z components. Zero-length vectors return 0 (outside the arc) instead of dividing by zero.
        /// </summary>
        public static float AttackDot(float forwardX, float forwardZ, float attackerX, float attackerZ)
        {
            var forwardLength = MathF.Sqrt((forwardX * forwardX) + (forwardZ * forwardZ));
            var attackerLength = MathF.Sqrt((attackerX * attackerX) + (attackerZ * attackerZ));
            if (forwardLength <= 0.0001f || attackerLength <= 0.0001f)
            {
                return 0f;
            }

            return ((forwardX * attackerX) + (forwardZ * attackerZ)) / (forwardLength * attackerLength);
        }

        /// <summary>Damage reduction: 0.50 + 0.15*m (0.50 at Melee 1, 0.65 at Melee 100).</summary>
        public static float DamageReduction(float meleeLevel)
        {
            var m = SkillProgressionCurve.Eased(meleeLevel);
            return Math.Min(1f, BaseDamageReduction + (DamageReductionPerMeleeSkill * m));
        }

        /// <summary>Parry window: 0.10 + 0.10*m seconds (0.10 at Melee 1, 0.20 at Melee 100).</summary>
        public static float ParryWindowSeconds(float meleeLevel)
        {
            var m = SkillProgressionCurve.Eased(meleeLevel);
            return BaseParryWindowSeconds + (ParryWindowPerMeleeSkill * m);
        }

        /// <summary>
        ///     PROVISIONAL (pending the user's stamina decision): 12 * (1 - 0.25 * Eased(Agility)).
        ///     12 / ~10.0 / 9 stamina at Agility 1 / 50 / 100.
        /// </summary>
        public static float DodgeStaminaCost(float agilityLevel)
        {
            return DodgeBaseStaminaCost * (1f - (0.25f * SkillProgressionCurve.Eased(agilityLevel)));
        }

        /// <summary>
        /// Stamina cost of one blocked hit: light 8 / heavy 14, x(1 - 0.25*s) x(1 - 0.15*m).
        /// </summary>
        public static float BlockStaminaCost(bool heavy, float meleeLevel, float strengthLevel)
        {
            var baseCost = heavy ? HeavyBlockStaminaCost : LightBlockStaminaCost;
            var m = SkillProgressionCurve.Eased(meleeLevel);
            var s = SkillProgressionCurve.Eased(strengthLevel);
            return baseCost * (1f - (0.25f * s)) * (1f - (0.15f * m));
        }

        /// <summary>The block breaks when stamina is strictly below the cost (PLAN §3).</summary>
        public static bool BlockBreaks(float defenderStamina, float staminaCost)
        {
            return defenderStamina < staminaCost;
        }

        /// <summary>
        /// Resolve one hit. Outside the arc -> no block. Below cost -> broken block (0.5 s stun,
        /// 1.0 s lockout, full damage). Inside the parry window -> 0 damage, attacker stunned 0.6 s
        /// with a 1.0 s cooldown. Otherwise a normal block at the class reduction.
        /// </summary>
        public static MeleeBlockResult Resolve(
            float incomingDamage,
            bool heavy,
            float meleeLevel,
            float strengthLevel,
            float defenderStamina,
            bool withinArc,
            bool withinParryWindow)
        {
            if (!withinArc)
            {
                return new MeleeBlockResult(false, false, false, incomingDamage, 0f, 0f, 0f);
            }

            var cost = BlockStaminaCost(heavy, meleeLevel, strengthLevel);
            if (BlockBreaks(defenderStamina, cost))
            {
                return new MeleeBlockResult(
                    false,
                    true,
                    false,
                    incomingDamage,
                    0f,
                    BlockBreakStunSeconds,
                    BlockBreakLockoutSeconds);
            }

            if (withinParryWindow)
            {
                return new MeleeBlockResult(
                    true,
                    false,
                    true,
                    0f,
                    cost,
                    ParryAttackerStunSeconds,
                    ParryCooldownSeconds);
            }

            var reduction = DamageReduction(meleeLevel);
            return new MeleeBlockResult(true, false, false, incomingDamage * (1f - reduction), cost, 0f, 0f);
        }
    }
}
