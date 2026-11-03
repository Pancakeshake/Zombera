// Minimal stand-ins for the game types the linked Stats / DamageSystem sources touch but that are
// NOT under test: the unit composition root, the event bus, and the combat helpers.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Characters
{
    public enum UnitRole
    {
        Player,
        SquadMember,
        Survivor,
        Enemy,
        Zombie
    }

    public interface IDamageable
    {
        bool IsDead { get; }

        void TakeDamage(float amount, GameObject source = null);

        void Heal(float amount);

        void Die();
    }

    public interface IDamageNotifiable
    {
        void OnDamagedBy(GameObject source);
    }

    /// <summary>Stand-in for the real unit composition root. Only the members UnitStats/UnitHealth read.</summary>
    public class Unit : MonoBehaviour
    {
        public string UnitId = "unit";
        public UnitRole Role = UnitRole.SquadMember;
        public UnitStats Stats;
    }

    public class UnitLootDropper : MonoBehaviour
    {
        public void OnUnitDied()
        {
        }
    }
}

namespace Zombera.Core
{
    using Zombera.Characters;

    public static class PopulationPersonId
    {
        public static string Of(Component unit) => unit != null ? unit.name : string.Empty;
    }

    /// <summary>Captures every published event so tests can inspect the damage/death payloads.</summary>
    public static class CoreEventBus
    {
        public static readonly List<object> Published = new();

        public static void PublishGlobal<T>(T message) => Published.Add(message);

        public static void Clear() => Published.Clear();
    }

    public sealed class UnitDamagedEvent
    {
        public string UnitId;
        public UnitRole Role;
        public float Amount;
        public float CurrentHealth;
        public float MaxHealth;
        public Vector3 Position;
        public GameObject UnitObject;
        public GameObject DamageSource;
    }

    public sealed class UnitDeathEvent
    {
        public string UnitId;
        public string PersonId;
        public UnitRole Role;
        public Vector3 Position;
        public GameObject UnitObject;
        public GameObject DamageSource;
    }

    /// <summary>Payload published by the linked UnitStats.Leveled partial; only its shape is needed.</summary>
    public sealed class SkillLeveledEvent
    {
        public string UnitId;
        public GameObject UnitObject;
        public UnitStatKey SkillKey;
        public int PreviousLevel;
        public int NewLevel;
        public Vector3 Position;
    }
}

namespace Zombera.Combat
{
    using Zombera.Characters;

    /// <summary>
    ///     Stand-in for the real eligibility rule (its own file has faction/knockout dependencies).
    ///     Only its opening guard is reproduced: a hit needs a live target, positive damage, a target
    ///     object and a known attacker. DamageSystem's award decision is what this suite tests.
    /// </summary>
    internal static class FirearmXpEligibility
    {
        internal static bool IsEligible(Unit attacker, GameObject targetObject, bool wasAliveBeforeHit,
            float damage)
        {
            return wasAliveBeforeHit && damage > 0f && targetObject != null && attacker != null;
        }
    }

    public class WeaponSystem : MonoBehaviour
    {
        public Unit OwnerUnit;
        public UnitStats OwnerStats;

        /// <summary>
        ///     The real property returns the equipped firearm's category skill and Shooting when nothing is
        ///     equipped. This stand-in never holds a firearm, so it mirrors the documented no-weapon case;
        ///     the firearm-to-skill mapping itself is not part of this suite.
        /// </summary>
        public UnitStatKey EquippedRangedSkillKey => UnitStatKey.Shooting;
    }
}

namespace Zombera.Inventory
{
    // Placeholder so UnitHealth's `using Zombera.Inventory;` resolves. Nothing here is linked.
    internal static class InventoryNamespaceMarker
    {
    }
}
