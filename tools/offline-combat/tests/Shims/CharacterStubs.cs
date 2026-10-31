// Domain stubs for the character types the linked combat code touches. Real namespace and type names,
// only the members the linked sources read. Everything is a plain managed object, so null checks are
// reference checks and nothing reaches Unity native code.

using System.Collections.Generic;
using UnityEngine;
using Zombera.Combat;
using Zombera.OfflineCombat;

namespace Zombera.Characters
{
    public interface IDamageable
    {
        bool IsDead { get; }
        void TakeDamage(float amount, GameObject source = null);
        void Heal(float amount);
        void Die();
    }

    public interface IAttackable
    {
        bool Attack(IReadOnlyList<IDamageable> visibleTargets);
        void Reload();
        IDamageable ChooseTarget(IReadOnlyList<IDamageable> visibleTargets);
    }

    public enum UnitFaction
    {
        Survivor,
        Zombie,
        Bandit
    }

    public enum UnitRole
    {
        Player,
        SquadMember,
        Survivor,
        Enemy,
        Zombie,
        Bandit
    }

    public sealed class Unit : Component
    {
        public bool IsAlive = true;
        public UnitRole Role;
        public UnitFaction Faction;
        public UnitStats Stats;
        public UnitInventory Inventory;
        public UnitHealth Health;
        public UnitController Controller;
        public UnitCombat Combat;
    }

    public sealed class UnitHealth : Component, IDamageable
    {
        public Unit Owner;
        public float CurrentHealth = 100000f;

        public event System.Action<float> Damaged;
        public event System.Action Died;

        public bool IsDead { get; private set; }

        public void TakeDamage(float amount, GameObject source = null)
        {
            CurrentHealth -= amount;
            Damaged?.Invoke(amount);
            CombatRecorder.OnDamage(this, source);
        }

        public void Heal(float amount)
        {
            CurrentHealth += amount;
        }

        public void Die()
        {
            IsDead = true;
        }

        /// <summary>Benign stub: every damage type is taken at face value.</summary>
        public float GetDamageMultiplier(DamageType damageType)
        {
            return 1f;
        }
    }

    public sealed class UnitStats : Component
    {
        public int Melee = 10;
        public int Shooting = 10;
        public int Strength = 10;
        public int Agility = 10;

        public float GetMeleeAttackSpeedMultiplier() => 1f;

        public float ApplyMeleeDamageScaling(float baseDamage) => baseDamage;

        public float ApplyStrengthDamageScaling(float baseDamage) => baseDamage;

        public float GetAgilityDodgeChance() => 0f;

        public float GetMeleeKnockbackChance() => 0f;

        public float GetStrengthKnockbackChanceBonus() => 0f;

        public bool IsHeavyCarry(float carryRatio01) => false;

        public void RecordWeightedCombatHit(bool armed) { }

        public void RecordMeleeHit() { }

        public void RecordRangedHit() { }
    }

    public sealed class UnitInventory : Component
    {
        public float CarryRatio;
    }

    public sealed class UnitController : Component
    {
        public void Stop() { }
    }
}

namespace Zombera.Factions
{
    using Zombera.Characters;

    public static class FactionManager
    {
        /// <summary>Benign stub: every pair the scenario builds is hostile.</summary>
        public static bool AreUnitsHostile(Unit a, Unit b) => true;
    }
}
