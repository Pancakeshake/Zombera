#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Combat
{
    /// <summary>
    ///     Centralized damage application and mitigation hook point.
    ///     Supports per-damage-type armor/resistance via UnitHealth.GetDamageMultiplier.
    /// </summary>
    public static class DamageSystem
    {
        public static void ApplyDamage(IDamageable target, float amount, GameObject source = null)
        {
            ApplyDamage(target, amount, DamageType.Generic, source);
        }

        public static void ApplyDamage(IDamageable target, float amount, DamageType damageType,
            GameObject source = null)
        {
            if (target == null || target.IsDead || amount <= 0f)
            {
                LogXpDebug(
                    $"Skip ApplyDamage target={DescribeDamageable(target)} dead={target is { IsDead: true }} amount={amount:0.###} type={damageType} source={DescribeSource(source)}");
                return;
            }

            var sourceStats = ResolveSourceStats(source);
            ApplyDamageInternal(target, amount, damageType, sourceStats, source);
        }

        public static void ApplyDamage(IDamageable target, float amount, UnitStats sourceStats, DamageType damageType = DamageType.Generic, GameObject sourceObject = null)
        {
            if (target == null || target.IsDead || amount <= 0f) return;
            ApplyDamageInternal(target, amount, damageType, sourceStats, sourceObject);
        }

        private static void ApplyDamageInternal(IDamageable target, float amount, DamageType damageType, UnitStats sourceStats, GameObject sourceObject)
        {
            var mitigated = amount;

            // Apply resistance if the target is a UnitHealth with resistance data.
            if (target is UnitHealth unitHealth) mitigated *= unitHealth.GetDamageMultiplier(damageType);

            if (mitigated <= 0f)
            {
                LogXpDebug(
                    $"Skip ApplyDamage mitigated<=0 target={DescribeDamageable(target)} raw={amount:0.###} mitigated={mitigated:0.###} type={damageType} source={DescribeSource(sourceObject)}");
                return;
            }

            var wasAliveBeforeHit = !target.IsDead;
            target.TakeDamage(mitigated, sourceObject);
            LogXpDebug(
                $"ApplyDamage target={DescribeDamageable(target)} raw={amount:0.###} mitigated={mitigated:0.###} type={damageType} source={DescribeSource(sourceObject)}");

            RecordTrace(target, mitigated, damageType, sourceObject);

            if (sourceStats != null)
                AwardAttackerSkillProgressionInternal(sourceStats, damageType, target, sourceObject, mitigated, wasAliveBeforeHit);
        }

        // ── Damage trace ────────────────────────────────────────────────────────────────────────────────
        //
        // WHY THIS EXISTS. Melee damage reaches a target through TWO independent routes - WeaponSystem applies
        // it directly through UnitCombat.Attack, and CombatEncounterManager applies its own on each resolved
        // exchange. Both are legitimate, and that makes "the damage feels way too high" impossible to diagnose by
        // reading either one: the only question that matters is whether ONE swing produces one damage event or
        // two, and nothing recorded which call site produced a given number.
        //
        // The caller is captured from the stack, because the source GameObject alone cannot distinguish the two
        // routes - both pass the attacker. Opt-in, so it costs nothing until a probe turns it on, and ring-buffered
        // so a long fight cannot grow memory without bound.

        /// <summary>When true, every applied damage event is recorded for later inspection.</summary>
        public static bool TraceEnabled { get; set; }

        private const int TraceCapacity = 512;
        private static readonly TraceEntry[] TraceRing = new TraceEntry[TraceCapacity];
        private static int _traceCount;
        private static int _traceNext;

        public readonly struct TraceEntry
        {
            public readonly float Time;
            public readonly string Target;
            public readonly string Source;
            public readonly float Amount;
            public readonly DamageType Type;
            public readonly string Caller;

            public TraceEntry(float time, string target, string source, float amount, DamageType type, string caller)
            {
                Time = time;
                Target = target;
                Source = source;
                Amount = amount;
                Type = type;
                Caller = caller;
            }
        }

        private static void RecordTrace(IDamageable target, float amount, DamageType type, GameObject source)
        {
            if (!TraceEnabled) return;

            TraceRing[_traceNext] = new TraceEntry(
                Time.time,
                DescribeDamageable(target),
                DescribeSource(source),
                amount,
                type,
                ResolveCaller());

            _traceNext = (_traceNext + 1) % TraceCapacity;
            if (_traceCount < TraceCapacity) _traceCount++;
        }

        /// <summary>First non-DamageSystem frame in the stack, i.e. the code that decided to apply damage.</summary>
        private static string ResolveCaller()
        {
            var trace = new System.Diagnostics.StackTrace(2, false);

            for (var i = 0; i < trace.FrameCount; i++)
            {
                var method = trace.GetFrame(i)?.GetMethod();
                if (method == null) continue;

                var declaring = method.DeclaringType?.Name;
                if (string.IsNullOrEmpty(declaring)) continue;
                if (declaring == nameof(DamageSystem)) continue;

                return declaring + "." + method.Name;
            }

            return "(unknown)";
        }

        /// <summary>Every recorded damage event, oldest first.</summary>
        public static List<TraceEntry> GetTrace()
        {
            var result = new List<TraceEntry>(_traceCount);
            var start = _traceCount < TraceCapacity ? 0 : _traceNext;

            for (var i = 0; i < _traceCount; i++)
                result.Add(TraceRing[(start + i) % TraceCapacity]);

            return result;
        }

        /// <summary>Forgets everything recorded so far, so a window can be measured cleanly.</summary>
        public static void ClearTrace()
        {
            _traceCount = 0;
            _traceNext = 0;
            System.Array.Clear(TraceRing, 0, TraceRing.Length);
        }

        // ReSharper disable once UnusedMember.Global
        public static void ApplyDamage(UnitHealth target, float amount, GameObject source = null)
        {
            ApplyDamage((IDamageable)target, amount, DamageType.Generic, source);
        }

        public static void ApplyDamage(UnitHealth target, float amount, DamageType damageType, GameObject source = null)
        {
            ApplyDamage((IDamageable)target, amount, damageType, source);
        }

        private static void AwardAttackerSkillProgressionInternal(
            UnitStats sourceStats,
            DamageType damageType,
            IDamageable target,
            GameObject sourceObject,
            float damage,
            bool wasAliveBeforeHit)
        {
            // Melee XP is awarded once per melee route by CombatEncounterManager (PLAN §3 bug table);
            // DamageSystem no longer pays melee XP, so one swing cannot be paid twice. Shooting is
            // paid ON HIT for both arrows and bullets, once, through the confirmed-hit ring.
            if (damageType != DamageType.Ranged) return;

            var targetUnit = target is Component targetComponent
                ? targetComponent.GetComponentInParent<Unit>()
                : null;
            var targetObject = targetUnit != null
                ? targetUnit.gameObject
                : target is Component component ? component.gameObject : null;
            var attackerUnit = sourceObject != null ? sourceObject.GetComponentInParent<Unit>() : null;
            var targetId = targetObject != null ? targetObject.GetInstanceID() : 0;
            var eligible = FirearmXpEligibility.IsEligible(attackerUnit, targetObject, wasAliveBeforeHit, damage);
            var skillKey = eligible ? ResolveRangedSkillKey(attackerUnit) : UnitStatKey.Shooting;
            sourceStats.RecordConfirmedHit(skillKey, targetId, eligible, 3f, Time.time);
        }

        private static UnitStatKey ResolveRangedSkillKey(Unit attackerUnit)
        {
            if (attackerUnit == null) return UnitStatKey.Shooting;

            var weaponSystem = attackerUnit.GetComponent<WeaponSystem>();
            return weaponSystem != null ? weaponSystem.EquippedRangedSkillKey : UnitStatKey.Shooting;
        }

        private static UnitStats ResolveSourceStats(GameObject source)
        {
            var unit = source.GetComponent<Unit>();
            if (unit == null) unit = source.GetComponentInParent<Unit>();

            if (unit == null) unit = source.GetComponentInChildren<Unit>();

            if (unit != null && unit.Stats != null) return unit.Stats;

            var weaponSystem = source.GetComponent<WeaponSystem>();
            if (weaponSystem == null) weaponSystem = source.GetComponentInParent<WeaponSystem>();

            if (weaponSystem == null) weaponSystem = source.GetComponentInChildren<WeaponSystem>();

            if (weaponSystem != null)
            {
                if (weaponSystem.OwnerUnit != null && weaponSystem.OwnerUnit.Stats != null)
                    return weaponSystem.OwnerUnit.Stats;

                if (weaponSystem.OwnerStats != null) return weaponSystem.OwnerStats;
            }

            var stats = source.GetComponent<UnitStats>();
            if (stats == null) stats = source.GetComponentInParent<UnitStats>();

            if (stats == null) stats = source.GetComponentInChildren<UnitStats>();

            return stats;
        }

        [System.Diagnostics.Conditional("DAMAGE_XP_DEBUG")]
        private static void LogXpDebug(string message)
        {
            Debug.Log($"[XP DEBUG][DamageSystem] {message}");
        }

        private static string DescribeDamageable(IDamageable target)
        {
            return target switch
            {
                null => "null",
                Component component => component.gameObject.name,
                _ => target.GetType().Name
            };
        }

        private static string DescribeSource(GameObject source)
        {
            return source != null ? source.name : "null";
        }
    }
}