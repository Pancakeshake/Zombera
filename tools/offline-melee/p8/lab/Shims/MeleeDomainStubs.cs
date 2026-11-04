// Real-name domain stubs for the P2 melee combat lab. Only the members the linked manager,
// DamageSystem, UnitKnockout and the real UnitStats.Melee partial read are present.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Data;

namespace Zombera.Characters
{
    /// <summary>Append-only persistence keys, values copied from LIVE so the manager's reads match.</summary>
    public enum UnitStatKey
    {
        Strength = 0,
        Shooting = 1,
        Melee = 2,
        Medical = 3,
        Engineering = 4,
        Toughness = 5,
        Constitution = 6,
        Agility = 7,
        Endurance = 8,
        Scavenging = 9,
        Stealth = 10,
        Perception = 11,
        Crafting = 12,
        Cooking = 13,
        Vigilance = 14,
        Negotiation = 15,
        Mechanics = 16,
        Leadership = 17
    }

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
        public UnitHealth Health;
        public UnitInventory Inventory;
        public UnitController Controller;
        public UnitCombat Combat;
        public MonoBehaviour OptionalAI;
    }

    public sealed class UnitHealth : Component, IDamageable
    {
        public Unit Owner;
        public float CurrentHealth = 100000f;
        public float MaxHealth = 100000f;

        /// <summary>Mirrors LIVE: the source of the last applied damage, used by Die() attribution.</summary>
        public GameObject LastDamageSource;

        /// <summary>Mirrors LIVE UnitHealth.Died; raised by the killing application.</summary>
        public event System.Action Died;

        public bool IsDead { get; private set; }

        public void TakeDamage(float amount, GameObject source = null)
        {
            if (IsDead || amount <= 0f) return;

            LastDamageSource = source;
            CurrentHealth -= amount;
            HealthLog.DamageTaken(this, amount);
            if (CurrentHealth > 0f) return;

            CurrentHealth = 0f;
            IsDead = true;
            if (Owner != null) Owner.IsAlive = false;
            Died?.Invoke();
            if (Owner != null)
            {
                var death = new UnitDeathEvent
                {
                    UnitId = Owner.name,
                    Role = Owner.Role,
                    Position = transform.position,
                    UnitObject = gameObject,
                    DamageSource = LastDamageSource
                };
                DeathLog.Record(death);
                CoreEventBus.PublishGlobal(death);
            }

        }

        public void Heal(float amount)
        {
            CurrentHealth += Mathf.Max(0f, amount);
        }

        public void Die()
        {
            if (IsDead) return;

            IsDead = true;
            CurrentHealth = 0f;
            if (Owner != null) Owner.IsAlive = false;
            Died?.Invoke();
        }

        public float GetDamageMultiplier(DamageType damageType)
        {
            return 1f;
        }

        public void SetMaxHealth(float max, bool refill)
        {
            MaxHealth = max;
            if (refill || CurrentHealth > max) CurrentHealth = max;
        }

        /// <summary>Mirrors LIVE UnitHealth.ResetHealthToMax: clears death, refills, keeps the same body.</summary>
        public void ResetHealthToMax()
        {
            CurrentHealth = MaxHealth;
            IsDead = false;
            if (Owner != null) Owner.IsAlive = true;
        }

        /// <summary>Mirrors LIVE UnitHealth.Revive: only a dead unit returns, at a fraction of max.</summary>
        public void Revive(float healthFraction = 0.5f)
        {
            if (!IsDead) return;

            IsDead = false;
            CurrentHealth = Mathf.Clamp01(healthFraction) * MaxHealth;
            if (Owner != null) Owner.IsAlive = true;
        }

        public void AddDamageResistance(DamageType damageType, float amount)
        {
        }

        public void RemoveDamageResistance(DamageType damageType, float amount)
        {
        }
    }

    /// <summary>Counts real damage applications (one per lethal/failure takedown, one per hit).</summary>
    public static class HealthLog
    {
        public static readonly List<float> DamageApplied = new();

        public static void Clear() => DamageApplied.Clear();

        public static void DamageTaken(UnitHealth health, float amount) => DamageApplied.Add(amount);
    }

    /// <summary>Mirrors the LIVE UnitDeathEvent stream so tests can assert count and recorded source.</summary>
    public static class DeathLog
    {
        public static readonly List<UnitDeathEvent> Deaths = new();

        public static int Count => Deaths.Count;

        public static GameObject LastSource => Deaths.Count == 0 ? null : Deaths[Deaths.Count - 1].DamageSource;

        public static void Clear() => Deaths.Clear();

        public static void Record(UnitDeathEvent death) => Deaths.Add(death);
    }

    public sealed class UnitController : Component
    {
        public bool IsKnockedOut { get; private set; }
        public bool HasMoveTarget { get; private set; }
        public bool IsMoving { get; private set; }
        public Vector3 MoveTarget { get; private set; }
        public int StopCalls { get; private set; }

        public void MoveTo(Vector3 worldPosition)
        {
            MoveTarget = worldPosition;
            HasMoveTarget = true;
            IsMoving = true;
        }

        public void Stop()
        {
            StopCalls++;
            HasMoveTarget = false;
            IsMoving = false;
        }

        public void SetKnockedOut(bool knockedOut)
        {
            IsKnockedOut = knockedOut;
        }

        public void HoldStaminaRegen(float now)
        {
        }
    }

    public sealed class UnitInventory : Component
    {
        public float CarryRatio;
    }

    /// <summary>
    ///     Stub carrying the real <c>UnitStats.Melee</c> partial. Its XP store uses the real
    ///     <see cref="SkillXpCost"/> curve, matching the P2 <c>EvaluateXpRequirement</c> change.
    /// </summary>
    public sealed partial class UnitStats : Component
    {
        public const int MinSkillLevel = 1;
        public const int MaxSkillLevel = 100;

        // Public fields: the offline-combat regression tests set these directly.
        public int Strength = MinSkillLevel;
        public int Agility = MinSkillLevel;
        public int Shooting = MinSkillLevel;
        public int Melee = MinSkillLevel;

        private readonly float[] _experience = new float[32];

        public float Stamina = 100f;

        public int GetStatValue(UnitStatKey key)
        {
            switch (key)
            {
                case UnitStatKey.Strength: return Strength;
                case UnitStatKey.Agility: return Agility;
                case UnitStatKey.Shooting: return Shooting;
                case UnitStatKey.Melee: return Melee;
                default: return MinSkillLevel;
            }
        }

        public int GetStatLevel(UnitStatKey key) => GetStatValue(key);

        public float GetStatExperience(UnitStatKey key) => _experience[(int)key];

        /// <summary>Test setup only; production writes levels through SetStat.</summary>
        public void SetStatValue(UnitStatKey key, int level, float xp = 0f)
        {
            var clamped = (int)Mathf.Clamp((float)level, MinSkillLevel, MaxSkillLevel);
            switch (key)
            {
                case UnitStatKey.Strength: Strength = clamped; break;
                case UnitStatKey.Agility: Agility = clamped; break;
                case UnitStatKey.Shooting: Shooting = clamped; break;
                case UnitStatKey.Melee: Melee = clamped; break;
            }

            _experience[(int)key] = Mathf.Max(0f, xp);
        }

        public float StaminaRegenPerSecondIdle => 8f;
        public float StaminaRegenPerSecondWalk => 4f;

        public float GetAgilityDodgeChance() => 0f;

        public float GetMeleeAttackSpeedMultiplier() => 1f;

        public float ApplyMeleeDamageScaling(float baseDamage) => baseDamage;

        public float ApplyStrengthDamageScaling(float baseDamage) => baseDamage;

        public float GetStrengthDamageMultiplier() => 1f;

        public bool IsHeavyCarry(float carryRatio01) => false;

        public void RecordWeightedCombatHit(bool armed)
        {
        }

        public void RecordMeleeHit()
        {
        }

        public void RecordRangedHit()
        {
        }

        public void DrainStamina(float amount)
        {
            if (amount <= 0f) return;
            Stamina = Mathf.Max(0f, Stamina - amount);
        }

        public void DrainStaminaNoRegenDelay(float amount)
        {
            if (amount <= 0f) return;
            Stamina = Mathf.Max(0f, Stamina - amount);
            _meleeStaminaWindowUntil = Time.time + 2f;
        }

        private float _meleeStaminaWindowUntil;

        public bool IsInMeleeStaminaWindow => Time.time < _meleeStaminaWindowUntil;

        public void RegenStamina(float amount)
        {
            if (amount <= 0f) return;
            Stamina = Mathf.Min(100f, Stamina + amount);
        }

        private void AddExperienceInternal(UnitStatKey key, float amount)
        {
            if (amount <= 0f) return;
            if (key is not (UnitStatKey.Melee or UnitStatKey.Shooting or UnitStatKey.Strength)) return;

            var index = (int)key;
            var level = GetStatValue(key);
            if (level >= MaxSkillLevel) return;

            var xp = _experience[index] + amount;
            while (level < MaxSkillLevel)
            {
                var required = SkillXpCost.XpToNext(level);
                if (xp < required) break;
                xp -= required;
                level++;
            }

            if (level >= MaxSkillLevel)
            {
                level = MaxSkillLevel;
                xp = 0f;
            }

            switch (key)
            {
                case UnitStatKey.Strength: Strength = level; break;
                case UnitStatKey.Shooting: Shooting = level; break;
                case UnitStatKey.Melee: Melee = level; break;
            }

            _experience[index] = xp;
        }
    }
}

namespace Zombera.Factions
{
    using Zombera.Characters;

    public static class FactionManager
    {
        /// <summary>Test switch: false makes every pair allied.</summary>
        public static bool Hostile = true;

        public static bool AreUnitsHostile(Unit a, Unit b) => Hostile;
    }
}

namespace Zombera.Combat
{
    public enum DamageType
    {
        Generic = 0,
        Melee = 1,
        Ranged = 2,
        Explosion = 3,
        Fire = 4
    }

    public enum WeaponCategory
    {
        Pistol,
        Rifle,
        Shotgun,
        Melee,
        Throwable,
        Bow
    }

    public sealed class WeaponSystem : Component
    {
        public Unit OwnerUnit;
        public UnitStats OwnerStats;
        public WeaponData EquippedWeapon;
        public bool IsRangedWeaponEquipped;
        public bool HasFirearmEquipped;

        public bool TryAttackTarget(IDamageable target) => false;

        public void Reload()
        {
        }
    }

    public sealed class TargetingSystem : Component
    {
        public IDamageable ResolveHybridTarget(IDamageable marked,
            System.Collections.Generic.IReadOnlyList<IDamageable> visibleTargets, Vector3 origin)
        {
            if (marked != null) return marked;
            return visibleTargets != null && visibleTargets.Count > 0 ? visibleTargets[0] : null;
        }
    }

    public static class CombatPermission
    {
        public static bool CanAttack(Unit attacker, Unit target)
        {
            return Zombera.Factions.FactionManager.AreUnitsHostile(attacker, target);
        }
    }

    public static class CombatTuningConfig
    {
        public static float EngageRangeOr(float fallback) => fallback;
        public static float DisengageRangeOr(float fallback) => fallback;
        public static float AttackScanRadiusOr(float fallback) => fallback;
        public static float FacingTurnSpeedOr(float fallback) => fallback;
    }
}

namespace Zombera.Combat.Firearms
{
    public enum FirearmClass
    {
        None = 0,
        Pistol = 1,
        Rifle = 2,
        Shotgun = 3
    }

    public enum FireMode
    {
        Single = 0,
        Semi = 1,
        Auto = 2,
        Burst = 3
    }
}

namespace Zombera.Core
{
    public interface IGameEvent
    {
    }

    public enum GameState
    {
        MainMenu,
        LoadingWorld,
        Playing,
        Paused
    }

    public static class GameManagerGateway
    {
        public static GameManagerProxy Instance { get; } = new();
    }

    public sealed class GameManagerProxy
    {
        public GameState CurrentState { get; set; } = GameState.Playing;
    }
}

namespace Zombera.Inventory
{
    public enum LootLocationType
    {
        None,
        Container,
        Corpse,
        Ground
    }

    public enum EncumbranceState
    {
        Light,
        Medium,
        Heavy,
        Overburdened
    }
}

namespace Zombera.Systems
{
    public enum SquadCommandType
    {
        Move,
        Attack,
        Hold,
        Follow
    }

    public sealed class SquadMember : MonoBehaviour
    {
    }
}

namespace Zombera.Data
{
    /// <summary>Minimal stand-in: the linked WeaponData only names this type.</summary>
    public sealed class BowWeaponData : ScriptableObject
    {
        public int animationFps = 30;
        public int releaseFrame = 8;
        public int closeImpactFrame = 9;
        public int mediumImpactFrame = 12;
        public int farImpactFrame = 16;
        public float closeRangeMaxMeters = 10f;
        public float mediumRangeMaxMeters = 25f;
    }
}
