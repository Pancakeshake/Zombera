// Scenario driver for the P2 melee lab. Calls the REAL manager entry points and reads the real
// event payloads; it does not re-implement any combat math.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Core;
using Zombera.Data;

namespace Zombera.OfflineCombat
{
    /// <summary>Deterministic IRandomSource for forced hit/graze/miss and crit/dodge draws.</summary>
    public sealed class SequenceRandomSource : IRandomSource
    {
        private readonly Queue<float> _values = new();

        public int Draws { get; private set; }

        public SequenceRandomSource(params float[] values)
        {
            foreach (var value in values) _values.Enqueue(value);
        }

        public float NextFloat01()
        {
            Draws++;
            return _values.Count > 0 ? _values.Dequeue() : 0.5f;
        }
    }

    public sealed class FightResult
    {
        public MeleeClass Class;
        public int MeleeLevel;
        public int StrengthLevel;
        public int Seed;
        public float DurationSeconds;
        public float DamageDealt;
        public int Hits;
        public int Grazes;
        public int Misses;
        public int Windups;
        public int Resolved;
        public float MeanStaggerChance01;
        public float StaminaAt0;
        public float StaminaAt15;
        public float StaminaAt30;
        public float StaminaAt60;

        public float Dps => DurationSeconds > 0f ? DamageDealt / DurationSeconds : 0f;
        public float HitsPerSecond => DurationSeconds > 0f ? (Hits + Grazes) / DurationSeconds : 0f;
        public float GrazesPerSecond => DurationSeconds > 0f ? Grazes / DurationSeconds : 0f;
        public float MissesPerSecond => DurationSeconds > 0f ? Misses / DurationSeconds : 0f;
        public float SwingsPerMinute => DurationSeconds > 0f ? Windups * 60f / DurationSeconds : 0f;
        public bool MeleeRegen;
    }

    public static class MeleeSim
    {
        public const float StepSeconds = 1f / 60f;
        public const float AttackAttemptInterval = 0.12f;

        public static Unit SpawnArmed(string name, UnitRole role, UnitFaction faction, int melee, int strength,
            MeleeClass meleeClass, out MeleeWeaponData weaponData)
        {
            var go = new GameObject(name);
            var unit = go.AddComponent<Unit>();
            unit.Role = role;
            unit.Faction = faction;

            var stats = go.AddComponent<UnitStats>();
            stats.SetStatValue(UnitStatKey.Melee, melee);
            // HEAD's ResolveMeleeLevel reads the weapon's speciality skill (Blades/Blunt), not the
            // generic Melee stat, so the fixture must seed the same key the manager reads.
            stats.SetStatValue(CombatSpecialityMap.MeleeSkillKey(meleeClass), melee);
            stats.SetStatValue(UnitStatKey.Strength, strength);
            stats.SetStatValue(UnitStatKey.Agility, 1);

            var health = go.AddComponent<UnitHealth>();
            health.MaxHealth = 100000f;
            health.CurrentHealth = 100000f;
            health.Owner = unit;

            var inventory = go.AddComponent<UnitInventory>();
            var controller = go.AddComponent<UnitController>();

            unit.Stats = stats;
            unit.Health = health;
            unit.Inventory = inventory;
            unit.Controller = controller;

            weaponData = new MeleeWeaponData
            {
                meleeClass = meleeClass,
                weightKg = meleeClass == MeleeClass.Blunt ? 4f : 1f,
                requiredStrength = 1,
                reachMeters = meleeClass == MeleeClass.Blade ? 1.7f : 1.6f,
                takedown = MeleeTakedownModel.For(meleeClass)
            };

            var weapon = new WeaponData
            {
                weaponCategory = WeaponCategory.Melee,
                baseDamage = MeleeClassProfiles.For(meleeClass).LightDamage,
                effectiveRange = 2f,
                meleeWeaponData = weaponData
            };

            var weapons = go.AddComponent<WeaponSystem>();
            weapons.OwnerUnit = unit;
            weapons.OwnerStats = stats;
            weapons.EquippedWeapon = weapon;

            return unit;
        }

        public static Unit SpawnTarget(string name, UnitRole role, UnitFaction faction, float health = 100000f)
        {
            var go = new GameObject(name);
            var unit = go.AddComponent<Unit>();
            unit.Role = role;
            unit.Faction = faction;

            var stats = go.AddComponent<UnitStats>();
            stats.SetStatValue(UnitStatKey.Melee, 1);
            stats.SetStatValue(UnitStatKey.Strength, 1);
            stats.SetStatValue(UnitStatKey.Agility, 1);

            var healthComponent = go.AddComponent<UnitHealth>();
            healthComponent.MaxHealth = health;
            healthComponent.CurrentHealth = health;
            healthComponent.Owner = unit;

            unit.Stats = stats;
            unit.Health = healthComponent;
            unit.Inventory = go.AddComponent<UnitInventory>();
            unit.Controller = go.AddComponent<UnitController>();
            return unit;
        }

        public static CombatEncounterManager NewManager()
        {
            var manager = new CombatEncounterManager();
            Reflect.Set(manager, "tickScheduler", new CombatTickScheduler());
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", manager);
            return manager;
        }

        public static FightResult Run(MeleeClass meleeClass, int melee, int strength, float durationSeconds, int seed, bool meleeRegen = true)
        {
            SimRandom.Reseed(seed);
            var clock = new SimClock();
            clock.Reset(1f);
            SimClockHost.Current = clock;
            CoreEventBus.Clear();
            HealthLog.Clear();

            var attacker = SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, melee, strength,
                meleeClass, out _);
            var target = SpawnTarget("reference-zombie", UnitRole.Zombie, UnitFaction.Zombie);
            attacker.transform.position = Vector3.zero;
            attacker.transform.forward = Vector3.forward;
            target.transform.position = new Vector3(0f, 0f, 1f);

            var manager = NewManager();
            manager.RandomSource = new SystemRandomSource(seed);
            var weaponSystem = attacker.GetComponent<WeaponSystem>();
            var attack = (System.Func<bool>)(() => weaponSystem.TryAttackTarget(target.Health));

            var result = new FightResult
            {
                Class = meleeClass,
                MeleeLevel = melee,
                StrengthLevel = strength,
                Seed = seed,
                DurationSeconds = durationSeconds,
                StaminaAt0 = attacker.Stats.Stamina,
                MeleeRegen = meleeRegen
            };

            var startHealth = target.Health.CurrentHealth;
            var nextAttempt = 0f;
            var sampled15 = false;
            var sampled30 = false;
            var sampled60 = false;

            while (clock.Time < durationSeconds)
            {
                clock.Step(StepSeconds);

                if (clock.Time >= nextAttempt)
                {
                    nextAttempt += AttackAttemptInterval;
                    manager.TryRequestDirectSwing(attacker, target.Health, attack);
                }

                Reflect.Call(manager, "Update");

                if (meleeRegen)
                {
                    var stats = attacker.Stats;
                    var rate = stats.IsInMeleeStaminaWindow
                        ? stats.StaminaRegenPerSecondWalk
                        : stats.StaminaRegenPerSecondIdle;
                    stats.RegenStamina(rate * clock.DeltaTime);
                }


                if (!sampled15 && clock.Time >= 15f)
                {
                    sampled15 = true;
                    result.StaminaAt15 = attacker.Stats.Stamina;
                }

                if (!sampled30 && clock.Time >= 30f)
                {
                    sampled30 = true;
                    result.StaminaAt30 = attacker.Stats.Stamina;
                }

                if (!sampled60 && clock.Time >= 60f)
                {
                    sampled60 = true;
                    result.StaminaAt60 = attacker.Stats.Stamina;
                }
            }

            if (!sampled60) result.StaminaAt60 = attacker.Stats.Stamina;

            result.DamageDealt = Mathf.Max(0f, startHealth - target.Health.CurrentHealth);
            Summarize(result, attacker, manager);
            return result;
        }

        private static void Summarize(FightResult result, Unit attacker, CombatEncounterManager manager)
        {
            var staggerTotal = 0f;
            for (var i = 0; i < CoreEventBus.Resolved.Count; i++)
            {
                var resolved = CoreEventBus.Resolved[i];
                if (!ReferenceEquals(resolved.Attacker, attacker)) continue;

                result.Resolved++;
                staggerTotal += resolved.AttackerStunChance01;
                if (resolved.DidHit) result.Hits++;
                else if (resolved.IsGraze) result.Grazes++;
                else result.Misses++;
            }

            for (var i = 0; i < CoreEventBus.Windups.Count; i++)
            {
                if (ReferenceEquals(CoreEventBus.Windups[i].Attacker, attacker)) result.Windups++;
            }

            result.MeanStaggerChance01 = result.Resolved > 0 ? staggerTotal / result.Resolved : 0f;
            _ = manager;
        }

        /// <summary>One forced swing; returns the single resolved tick (or null).</summary>
        public static CombatTickResolvedEvent? OneSwing(MeleeClass meleeClass, int melee, int strength,
            IRandomSource rng, out float damageToHealth, out float resolvedAt, out UnitStats attackerStats,
            out float staminaAfter)
        {
            var clock = new SimClock();
            clock.Reset(1f);
            SimClockHost.Current = clock;
            CoreEventBus.Clear();
            HealthLog.Clear();

            var attacker = SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, melee, strength,
                meleeClass, out _);
            var target = SpawnTarget("reference-zombie", UnitRole.Zombie, UnitFaction.Zombie);
            attacker.transform.forward = Vector3.forward;
            target.transform.position = new Vector3(0f, 0f, 1f);

            var manager = NewManager();
            manager.RandomSource = rng;
            var weaponSystem = attacker.GetComponent<WeaponSystem>();
            manager.TryRequestDirectSwing(attacker, target.Health, () => weaponSystem.TryAttackTarget(target.Health));

            var startHealth = target.Health.CurrentHealth;
            for (var frame = 0; frame < 120 && CoreEventBus.Resolved.Count == 0; frame++)
            {
                clock.Step(StepSeconds);
                Reflect.Call(manager, "Update");
            }

            damageToHealth = Mathf.Max(0f, startHealth - target.Health.CurrentHealth);
            resolvedAt = CoreEventBus.ResolvedTimes.Count > 0 ? CoreEventBus.ResolvedTimes[0] : -1f;
            attackerStats = attacker.Stats;
            staminaAfter = attacker.Stats.Stamina;
            return CoreEventBus.Resolved.Count > 0 ? CoreEventBus.Resolved[0] : (CombatTickResolvedEvent?)null;
        }
    }
}
