// Stand-ins for Unity-coupled game types the linked files name.
//
// None of these carries logic that the suite asserts on: every one is a data holder or a seam whose
// REAL implementation needs the Unity engine (a MonoBehaviour unit, a scene-search InventoryManager,
// a Resources-backed runtime singleton). The logic under test — the crafting transaction/queue, the
// loot transfer, the container cache, capacity usage and equip slots — stays in the linked files.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Inventory
{
    /// <summary>
    ///     Stand-in for the <c>ScriptableObject</c> item asset. Only the fields the crafting path reads
    ///     are present; the real asset also carries visuals, weapon data and the core-model block.
    /// </summary>
    public class ItemDefinition : ScriptableObject
    {
        public string itemId;
        public string displayName;
        public float weight = 1f;
        public float volumeL;
        public bool stackable = true;
        public int maxStack = 99;
        public string[] tags = System.Array.Empty<string>();
    }

    /// <summary>Stand-in for the legacy stack record projected from a unit's bag.</summary>
    public struct ItemStack
    {
        public ItemDefinition item;
        public int quantity;

        public ItemStack(ItemDefinition item, int quantity)
        {
            this.item = item;
            this.quantity = quantity;
        }
    }

    /// <summary>
    ///     Stand-in for the Unity <c>Resources</c>-backed runtime singleton. The container session cache
    ///     only reads the shared instance-id allocator and catalog from it.
    /// </summary>
    public static class InventoryRuntime
    {
        public static ItemInstanceIdAllocator Ids { get; set; } = new ItemInstanceIdAllocator();
        public static ItemCatalog Catalog { get; set; } = new ItemCatalog(new ItemDef[0]);
    }

    /// <summary>Case-for-case copy of the enum in 06_Inventory/Looting/LootTable.cs:76.</summary>
    public enum LootLocationType
    {
        House = 0,
        Hospital = 1,
        PoliceStation = 2,
        MilitaryBase = 3
    }
}

namespace Zombera.Characters
{
    /// <summary>Contract for a bag the crafting transaction can spend from (UnitInterfaces.cs:38).</summary>
    public interface IInventoryHolder
    {
        float WeightLimit { get; }
        float CurrentWeight { get; }
        IReadOnlyList<ItemStack> Items { get; }
        bool AddItem(ItemDefinition itemDefinition, int quantity);
        bool RemoveItem(ItemDefinition itemDefinition, int quantity);
        float GetWeight();
        int GetQuantity(ItemDefinition itemDefinition);
        event System.Action OnInventoryChanged;
    }

    /// <summary>
    ///     Stand-in for the unit's bag adapter. The real <c>UnitInventory</c> is a MonoBehaviour that
    ///     wraps an <c>ItemContainer</c>; here the container is supplied directly.
    /// </summary>
    public class UnitInventory : IInventoryHolder
    {
        public IItemStore Bag { get; set; }
        public IInventoryHolder Inner { get; set; }

        public float WeightLimit { get { return Inner == null ? 0f : Inner.WeightLimit; } }
        public float CurrentWeight { get { return Inner == null ? 0f : Inner.CurrentWeight; } }
        public IReadOnlyList<ItemStack> Items { get { return Inner == null ? new List<ItemStack>() : Inner.Items; } }

        public bool AddItem(ItemDefinition itemDefinition, int quantity)
        {
            return Inner != null && Inner.AddItem(itemDefinition, quantity);
        }

        public bool RemoveItem(ItemDefinition itemDefinition, int quantity)
        {
            return Inner != null && Inner.RemoveItem(itemDefinition, quantity);
        }

        public float GetWeight()
        {
            return Inner == null ? 0f : Inner.GetWeight();
        }

        public int GetQuantity(ItemDefinition itemDefinition)
        {
            return Inner == null ? 0 : Inner.GetQuantity(itemDefinition);
        }

        public event System.Action OnInventoryChanged
        {
            add { if (Inner != null) Inner.OnInventoryChanged += value; }
            remove { if (Inner != null) Inner.OnInventoryChanged -= value; }
        }
    }

    /// <summary>Stand-in for the unit stats component: the two members the crafting path reads.</summary>
    public class UnitStats
    {
        private readonly Dictionary<UnitStatKey, int> _levels = new Dictionary<UnitStatKey, int>();

        public readonly List<KeyValuePair<UnitStatKey, float>> ExperienceAwarded =
            new List<KeyValuePair<UnitStatKey, float>>();

        public void SetStatLevel(UnitStatKey key, int level)
        {
            _levels[key] = level;
        }

        public int GetStatLevel(UnitStatKey key)
        {
            return _levels.TryGetValue(key, out var level) ? level : 0;
        }

        public void RecordStatExperience(UnitStatKey key, float amount)
        {
            ExperienceAwarded.Add(new KeyValuePair<UnitStatKey, float>(key, amount));
        }
    }

    /// <summary>Stand-in for the unit composition root: only the members the crafting path touches.</summary>
    public interface IUnit
    {
        string UnitId { get; }
        UnitInventory Inventory { get; }
        UnitStats Stats { get; }
    }

    /// <summary>Stand-in for the <c>Unit</c> MonoBehaviour (a unit root the confiscator receives).</summary>
    public class Unit : MonoBehaviour, IUnit
    {
        public string UnitId { get; set; }
        public UnitInventory Inventory { get; set; }
        public UnitStats Stats { get; set; }
    }
}

namespace Zombera.Systems
{
    /// <summary>Stand-in for the survivor trait set read by the crafting speed bonus.</summary>
    public class SurvivorController
    {
        public readonly List<string> Traits = new List<string>();
    }
}

namespace Zombera.Building.Crafting
{
    using Zombera.Inventory.Crafting;

    /// <summary>
    ///     Stand-in for the scene station registry. Offline there are no stations, so
    ///     <c>Registered</c> is the only way to express "a usable station exists".
    /// </summary>
    public class CraftingStation
    {
        public static CraftingStation Registered { get; set; }

        public static CraftingStation FindAvailable(CraftingStationType type, Vector3 unitPosition)
        {
            return type == CraftingStationType.None ? null : Registered;
        }
    }
}

namespace Zombera.Characters
{
    /// <summary>Stand-in for the active-unit registry read by the crafting queue.</summary>
    public class UnitManager
    {
        public static bool HasInstance { get; set; }
        public static UnitManager Instance { get; } = new UnitManager();

        public readonly List<Unit> ActiveUnits = new List<Unit>();

        public IReadOnlyList<Unit> GetAllActiveUnits()
        {
            return ActiveUnits;
        }
    }
}

namespace Zombera.Inventory
{
    using Zombera.Characters;

    /// <summary>Stand-in for the scene-global inventory the queue falls back to when no unit owns it.</summary>
    public class InventoryManager : MonoBehaviour, IInventoryHolder
    {
        public IInventoryHolder Inner { get; set; }

        public float WeightLimit { get { return Inner == null ? 0f : Inner.WeightLimit; } }
        public float CurrentWeight { get { return Inner == null ? 0f : Inner.CurrentWeight; } }
        public IReadOnlyList<ItemStack> Items { get { return Inner == null ? new List<ItemStack>() : Inner.Items; } }

        public bool AddItem(ItemDefinition itemDefinition, int quantity)
        {
            return Inner != null && Inner.AddItem(itemDefinition, quantity);
        }

        public bool RemoveItem(ItemDefinition itemDefinition, int quantity)
        {
            return Inner != null && Inner.RemoveItem(itemDefinition, quantity);
        }

        public float GetWeight()
        {
            return Inner == null ? 0f : Inner.GetWeight();
        }

        public int GetQuantity(ItemDefinition itemDefinition)
        {
            return Inner == null ? 0 : Inner.GetQuantity(itemDefinition);
        }

        public event System.Action OnInventoryChanged
        {
            add { if (Inner != null) Inner.OnInventoryChanged += value; }
            remove { if (Inner != null) Inner.OnInventoryChanged -= value; }
        }
    }
}
