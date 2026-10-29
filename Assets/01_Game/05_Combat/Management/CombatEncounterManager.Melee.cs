// Scope: Melee P2 attack resolution. Owns the injectable RNG seam, the P0 accuracy/damage band,
// stamina gating, reach and ALL blocked-hit math (PLAN §3 / direct-control seam).
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Combat.Melee;
using Zombera.Core;
using Zombera.Data;
using Zombera.Factions;

namespace Zombera.Combat
{
    public sealed partial class CombatEncounterManager
    {
        /// <summary>Legacy fallback reach when no MeleeWeaponData is equipped (PLAN §6).</summary>
        public const float LegacyMeleeReachMeters = 1.5f;

        private IRandomSource _randomSource;

        /// <summary>
        ///     P2 RNG seam. One draw per swing at request time for the hit/graze/miss band, a second
        ///     for the existing critical roll, and one for the Agility dodge. The default is a seeded
        ///     <see cref="SystemRandomSource"/>, so production is random but the sequence is one source.
        /// </summary>
        public IRandomSource RandomSource
        {
            get => _randomSource ??= new SystemRandomSource(System.Environment.TickCount);
            set => _randomSource = value;
        }

        /// <summary>
        ///     Stealth / direct-control seam: the equipped weapon's class, or <see cref="MeleeClass.Unarmed"/>
        ///     when nothing melee is equipped. No allocation.
        /// </summary>
        public MeleeClass GetMeleeClass(Unit attacker)
        {
            var data = ResolveMeleeWeaponData(attacker);
            return data != null ? data.meleeClass : MeleeClass.Unarmed;
        }

        // ── Blocked-hit seam (direct-control implements IMeleeBlockState) ───────────────

        private struct BlockStateEntry
        {
            public Unit Unit;
            public IMeleeBlockState State;
        }

        private const int BlockStateCacheSize = 16;
        private readonly BlockStateEntry[] _blockStateCache = new BlockStateEntry[BlockStateCacheSize];
        private int _blockStateNext;
        private static readonly Dictionary<Type, MethodInfo> StunMethods = new();

        /// <summary>
        ///     Cached per-defender block lookup: one GetComponent per unit ever seen, never per hit,
        ///     and no allocation on the hit path.
        /// </summary>
        private IMeleeBlockState ResolveBlockState(Unit defender)
        {
            for (var i = 0; i < _blockStateCache.Length; i++)
            {
                if (ReferenceEquals(_blockStateCache[i].Unit, defender)) return _blockStateCache[i].State;
            }

            var state = defender.GetComponent<IMeleeBlockState>();
            _blockStateCache[_blockStateNext] = new BlockStateEntry { Unit = defender, State = state };
            _blockStateNext = (_blockStateNext + 1) % BlockStateCacheSize;
            return state;
        }

        /// <summary>
        ///     Melee owns every blocked-hit calculation. Called once per incoming hit part, after the
        ///     hit/graze roll and before damage is applied, on both routes.
        /// </summary>
        private float ResolveBlockedPart(Unit attacker, Unit defender, float damage, bool heavy, float nowSeconds,
            out bool parried, out float attackerStunSeconds)
        {
            parried = false;
            attackerStunSeconds = 0f;

            var block = ResolveBlockState(defender);
            if (block == null || !block.IsBlocking) return damage;

            var defenderForward = defender.transform.forward;
            var toAttacker = attacker.transform.position - defender.transform.position;
            var dot = MeleeDefenseRules.AttackDot(defenderForward.x, defenderForward.z, toAttacker.x, toAttacker.z);
            var withinArc = MeleeDefenseRules.IsWithinBlockArc(dot);

            var meleeLevel = ResolveMeleeLevel(defender);
            var strengthLevel = ResolveStrengthLevel(defender);
            var parryWindow = MeleeDefenseRules.ParryWindowSeconds(meleeLevel);
            var elapsed = nowSeconds - block.BlockStartedTime;
            var withinParry = elapsed >= 0f && elapsed <= parryWindow;

            var result = MeleeDefenseRules.Resolve(damage, heavy, meleeLevel, strengthLevel,
                ResolveStamina(defender), withinArc, withinParry);

            if (result.Broke)
            {
                block.ForceBlockBreak(MeleeDefenseRules.BlockBreakLockoutSeconds);
                PublishMeleeBlockedHit(attacker, defender, result);
                return result.DamageTaken;
            }

            if (!result.Blocked) return result.DamageTaken;

            var defenderStats = ResolveStats(defender);
            defenderStats?.DrainStaminaNoRegenDelay(result.StaminaSpent);
            PublishMeleeBlockedHit(attacker, defender, result);

            if (!result.Parried) return result.DamageTaken;

            parried = true;
            attackerStunSeconds = result.AttackerStunSeconds;
            return 0f;
        }

        /// <summary>
        ///     Melee's blocked-hit event, published only from the IMeleeBlockState path. The legacy
        ///     PublishBlockedHit(...) calls stay in place for direct-control's later switch-over;
        ///     before that unit type implements the interface this method cannot fire.
        /// </summary>
        private static void PublishMeleeBlockedHit(Unit attacker, Unit defender, in MeleeBlockResult result)
        {
            CoreEventBus.PublishGlobal(new UnitBlockedHitEvent
            {
                Defender = defender,
                Attacker = attacker,
                Position = defender.transform.position,
                DamageAfterBlock = result.DamageTaken,
                Parried = result.Parried
            });
        }
        private static float ResolveStamina(Unit unit)
        {
            var stats = ResolveStats(unit);
            return stats != null ? stats.Stamina : 0f;
        }

        /// <summary>
        ///     Applies a parry stun to the ATTACKER through its existing AI stun consumer
        ///     (<c>ApplyCombatStun</c>). Looked up once per AI type, so a parry (not a normal hit)
        ///     is the only path that reflects.
        /// </summary>
        private static void TryStunAttacker(Unit attacker, float seconds)
        {
            if (attacker == null || seconds <= 0f) return;

            var ai = attacker.OptionalAI;
            if (ai == null) return;

            var type = ai.GetType();
            if (!StunMethods.TryGetValue(type, out var method))
            {
                method = type.GetMethod("ApplyCombatStun", BindingFlags.Public | BindingFlags.Instance,
                    null, new[] { typeof(float) }, null);
                StunMethods[type] = method;
            }

            method?.Invoke(ai, new object[] { seconds });
        }

        /// <summary>Legacy encounter base damage, kept for prefab compatibility; P0 class rows drive melee now.</summary>
        public float EncounterBaseDamage => baseDamage;

        /// <summary>Legacy encounter hit bias, kept for prefab compatibility; the P0 band drives melee now.</summary>
        public float EncounterHitBias01 => hitBias01;

        /// <summary>Legacy serialized contact fraction, kept for prefab compatibility; P1 row fractions win.</summary>
        public float DefaultAttackHitFraction => attackHitFraction;

        private static UnitStats ResolveStats(Unit unit)
        {
            if (unit == null) return null;
            return unit.Stats != null ? unit.Stats : unit.GetComponent<UnitStats>();
        }

        private static MeleeWeaponData ResolveMeleeWeaponData(Unit unit)
        {
            var weapons = unit != null ? unit.GetComponent<WeaponSystem>() : null;
            var weapon = weapons != null ? weapons.EquippedWeapon : null;
            return weapon != null ? weapon.meleeWeaponData : null;
        }

        private static WeaponData ResolveEquippedWeapon(Unit unit)
        {
            var weapons = unit != null ? unit.GetComponent<WeaponSystem>() : null;
            return weapons != null ? weapons.EquippedWeapon : null;
        }

        /// <summary>
        ///     Light/heavy base damage. The equipped weapon's own baseDamage wins for the light row
        ///     (weapon assets author it); the class row supplies the heavy ratio and the unarmed value.
        /// </summary>
        private static float ResolveBaseDamage(Unit attacker, in MeleeClassProfile profile, bool heavy)
        {
            var weapon = ResolveEquippedWeapon(attacker);
            var classLight = profile.LightDamage;
            if (weapon == null || weapon.baseDamage <= 0f) return heavy ? profile.HeavyDamage : classLight;

            if (!heavy) return weapon.baseDamage;
            if (classLight <= 0.01f) return weapon.baseDamage;

            return weapon.baseDamage * (profile.HeavyDamage / classLight);
        }

        private MeleeClassProfile ResolveMeleeProfile(Unit attacker)
        {
            var data = ResolveMeleeWeaponData(attacker);
            if (data != null) return data.ResolveProfile();

            return MeleeClassProfiles.For(MeleeClass.Unarmed);
        }

        private static bool IsHeavyMeleeStyle(CombatAttackStyle style)
        {
            return style is CombatAttackStyle.SwordHeavyA
                or CombatAttackStyle.SwordHeavyB
                or CombatAttackStyle.BluntHeavy
                or CombatAttackStyle.ImprovisedHeavy
                or CombatAttackStyle.Combo;
        }

        private float ResolveMeleeReach(Unit attacker)
        {
            var data = ResolveMeleeWeaponData(attacker);
            if (data != null && data.reachMeters > 0f) return data.reachMeters;

            return Mathf.Max(0.1f, requiredMeleeHitRange > 0f ? requiredMeleeHitRange : LegacyMeleeReachMeters);
        }

        private static float ResolveStrengthLevel(Unit unit)
        {
            var stats = ResolveStats(unit);
            return stats != null ? stats.GetStatValue(UnitStatKey.Strength) : MinStatLevel;
        }

        private static float ResolveMeleeLevel(Unit unit)
        {
            var stats = ResolveStats(unit);
            return stats != null ? stats.GetStatValue(UnitStatKey.Melee) : MinStatLevel;
        }

        private static float ResolveAgilityLevel(Unit unit)
        {
            var stats = ResolveStats(unit);
            return stats != null ? stats.GetStatValue(UnitStatKey.Agility) : MinStatLevel;
        }

        private static float ResolveShortfall(Unit attacker, float strengthLevel)
        {
            var data = ResolveMeleeWeaponData(attacker);
            var required = data != null ? data.requiredStrength : 1;
            return MeleeStrengthModel.Shortfall(strengthLevel, required);
        }

        /// <summary>Class stamina x Strength discount x below-requirement penalty (PLAN §4).</summary>
        private float ResolveSwingStaminaCost(Unit attacker, in MeleeClassProfile profile, bool heavy)
        {
            var baseCost = heavy ? profile.HeavyStaminaCost : profile.LightStaminaCost;
            var strength = ResolveStrengthLevel(attacker);
            return MeleeStrengthModel.SwingStamina(baseCost, strength, ResolveShortfall(attacker, strength));
        }

        /// <summary>
        ///     Refuses the swing when the pool cannot pay for it, otherwise drains at swing start.
        ///     Never lets the pool go negative.
        /// </summary>
        private static bool HasSwingStamina(Unit attacker, float cost)
        {
            var stats = ResolveStats(attacker);
            return stats == null || stats.Stamina + 1e-4f >= Mathf.Max(0f, cost);
        }

        private static bool TrySpendSwingStamina(Unit attacker, float cost)
        {
            var stats = ResolveStats(attacker);
            if (stats == null) return true;

            var safeCost = Mathf.Max(0f, cost);
            if (stats.Stamina + 1e-4f < safeCost) return false;

            stats.DrainStaminaNoRegenDelay(safeCost);
            return true;
        }

        private static float MinStatLevel => UnitStats.MinSkillLevel;

        // ── Attack resolution ───────────────────────────────────────────────────────────

        /// <summary>
        ///     P2 replacement for the legacy 30% Shooting/30% Strength encounter formula: one P0
        ///     hit/graze/miss draw, the existing critical draw, the P0 damage model and then the
        ///     Agility dodge roll that used to follow the old band.
        /// </summary>
        private CombatResult ResolveAttack(Unit attacker, Unit defender, in CombatSwingProfile profile)
        {
            var meleeProfile = ResolveMeleeProfile(attacker);
            var meleeLevel = ResolveMeleeLevel(attacker);
            var strengthLevel = ResolveStrengthLevel(attacker);
            var defenderAgility = ResolveAgilityLevel(defender);

            var chances = MeleeAccuracyModel.Compute(meleeProfile, meleeLevel, strengthLevel, defenderAgility);
            chances = ApplyShortfall(chances, ResolveShortfall(attacker, strengthLevel));

            var roll = RandomSource.NextFloat01();
            var outcome = Classify(chances, roll);
            var criticalRoll = RandomSource.NextFloat01();
            var isCritical = outcome == MeleeOutcome.Hit && criticalRoll <= Mathf.Clamp01(criticalChance01);

            var heavy = IsHeavyMeleeStyle(profile.Style);
            var baseDamage = ResolveBaseDamage(attacker, meleeProfile, heavy);
            var damage = MeleeDamageModel.FinalDamage(
                baseDamage, strengthLevel, meleeProfile.GrazeDamageFraction, outcome);
            if (isCritical) damage *= Mathf.Max(1f, criticalMultiplier);

            var result = new CombatResult(
                outcome == MeleeOutcome.Hit,
                isCritical,
                damage,
                chances.Hit,
                roll,
                criticalRoll,
                outcome == MeleeOutcome.Graze);

            // Agility dodges a hit or a graze after the band; a miss is already a miss.
            if (outcome == MeleeOutcome.Miss) return result;

            var defenderStats = ResolveStats(defender);
            if (defenderStats == null) return result;

            var dodgeChance = defenderStats.GetAgilityDodgeChance();
            if (dodgeChance <= 0f || RandomSource.NextFloat01() >= dodgeChance) return result;

            return CreateBlockedHitResult();
        }

        private static MeleeChances ApplyShortfall(in MeleeChances chances, float shortfall)
        {
            if (shortfall <= 0f) return chances;

            var hit = Mathf.Clamp(
                chances.Hit + MeleeStrengthModel.HitChancePenalty(shortfall),
                MeleeAccuracyModel.MinHitChance,
                MeleeAccuracyModel.MaxHitChance);
            var grazeCap = Mathf.Max(0f, 1f - hit - MeleeAccuracyModel.MinMissChance);
            var graze = Mathf.Min(chances.Graze, grazeCap);
            return new MeleeChances(hit, graze, 1f - hit - graze);
        }

        private static MeleeOutcome Classify(in MeleeChances chances, float roll)
        {
            if (roll < chances.Hit) return MeleeOutcome.Hit;
            return roll < chances.Hit + chances.Graze ? MeleeOutcome.Graze : MeleeOutcome.Miss;
        }

        private static MeleeOutcome OutcomeOf(in CombatResult result)
        {
            if (result.IsGraze) return MeleeOutcome.Graze;
            return result.DidHit ? MeleeOutcome.Hit : MeleeOutcome.Miss;
        }

        private static int PartCountOf(in CombatSwingProfile profile)
        {
            return profile.HitCount > 1 ? profile.HitCount : 1;
        }

        // ── XP (PLAN §3: one confirmed-hit call site per melee route) ───────────────────

        private void AwardMeleeXp(Unit attacker, Unit defender, MeleeOutcome outcome, bool eligible,
            float nowSeconds)
        {
            var stats = ResolveStats(attacker);
            if (stats == null || defender == null || !eligible) return;

            var weightKg = ResolveMeleeWeaponData(attacker)?.weightKg ?? 0f;
            var targetId = defender.GetInstanceID();
            var killed = defender.Health != null && defender.Health.IsDead;

            stats.RecordConfirmedHit(UnitStatKey.Melee, targetId, true,
                MeleeXpAwards.MeleeXp(outcome, false), nowSeconds);
            stats.RecordConfirmedHit(UnitStatKey.Strength, targetId, true,
                MeleeXpAwards.StrengthXp(outcome, weightKg, false), nowSeconds);

            if (!killed) return;

            stats.RecordKill(UnitStatKey.Melee, targetId, true, MeleeXpAwards.MeleeXpOnKill, nowSeconds);
            stats.RecordKill(UnitStatKey.Strength, targetId, true, MeleeXpAwards.StrengthXpOnKill, nowSeconds);
        }

        /// <summary>
        ///     Eligibility is computed here, from the target state after damage was applied: alive at
        ///     the moment of the hit, hostile, not knocked out and the hit dealt damage. The caller of
        ///     <see cref="UnitStats.RecordConfirmedHit"/> passes this through.
        /// </summary>
        private static bool IsXpTargetEligible(Unit attacker, Unit defender)
        {
            if (!defender.IsAlive) return false;
            if (!FactionManager.AreUnitsHostile(attacker, defender)) return false;

            var knockout = defender.GetComponent<UnitKnockout>();
            return knockout == null || !knockout.IsOut;
        }

        private void PublishMeleeNoise(Unit attacker)
        {
            if (attacker == null) return;

            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = attacker.transform.position,
                Radius = Mathf.Max(1f, ResolveMeleeReach(attacker) * 3f),
                NoiseType = NoiseType.Generic,
                Source = attacker.gameObject
            });
        }
    }
}
