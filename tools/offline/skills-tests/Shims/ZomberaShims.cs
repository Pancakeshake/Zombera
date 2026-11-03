// Stubs for the non-linked gameplay types the real stat and save sources touch. They model only the
// members used by those sources; behaviour is intentionally minimal.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Characters
{
    public enum UnitRole
    {
        Player,
        SquadMember,
        Zombie,
        Civilian
    }

    public sealed class Unit : MonoBehaviour
    {
        public string UnitId { get; private set; } = "offline-unit";
        public UnitRole Role { get; private set; } = UnitRole.Player;
        public UnitStats Stats { get; private set; }
        public UnitHealth Health { get; private set; }
        public bool IsAlive => Health == null || !Health.IsDead;

        private void Awake()
        {
            Stats = GetComponent<UnitStats>();
            Health = GetComponent<UnitHealth>();
        }
    }

    public sealed class UnitHealth : MonoBehaviour
    {
        public float MaxHealth { get; private set; } = 100f;
        public float CurrentHealth { get; private set; } = 100f;
        public bool IsDead => CurrentHealth <= 0f;

        public void SetMaxHealth(float value, bool refillCurrentHealth)
        {
            MaxHealth = value < 1f ? 1f : value;
            if (refillCurrentHealth) CurrentHealth = MaxHealth;
        }

        public void ResetHealthToMax()
        {
            CurrentHealth = MaxHealth;
        }
    }
}

namespace Zombera.Core
{
    public interface IGameEvent { }

    public struct SkillLeveledEvent : IGameEvent
    {
        public string UnitId { get; set; }
        public GameObject UnitObject { get; set; }
        public UnitStatKey SkillKey { get; set; }
        public int PreviousLevel { get; set; }
        public int NewLevel { get; set; }
        public Vector3 Position { get; set; }
    }

    public sealed class CoreEventBus : MonoBehaviour
    {
        public static void PublishGlobal<TEvent>(TEvent gameEvent) where TEvent : struct, IGameEvent { }

        public void Subscribe<TEvent>(System.Action<TEvent> listener) where TEvent : struct, IGameEvent { }

        public void Unsubscribe<TEvent>(System.Action<TEvent> listener) where TEvent : struct, IGameEvent { }
    }
}

namespace Zombera.Inventory
{
    public sealed class ItemDefinition
    {
        public string itemId;
    }

    public sealed class InventoryStack
    {
        public ItemDefinition item;
        public int quantity;
    }

    public sealed class UnitInventory
    {
        public List<InventoryStack> Items { get; } = new();
        public float CurrentWeight { get; set; }
    }

    public sealed class InventorySaveData
    {
        public List<string> itemIds = new();
        public List<int> quantities = new();
        public List<ItemInstanceSaveData> itemInstances = new();
        public float currentWeight;
    }

    public sealed class ItemInstanceSaveData
    {
        public string instanceId;
        public string itemId;
        public int quantity;
        public float durability;
    }
}
