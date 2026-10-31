using System;
using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;
using Zombera.LogicTests.InventoryCraft.Shims;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     A plain <see cref="IInventoryHolder" /> with the same public semantics a unit bag has:
    ///     stacks merge by item, GetQuantity counts units, and Add/Remove are all-or-nothing.
    ///     The two veto sets let a test model a documented failure ("this inventory cannot take that
    ///     output any more") without touching the code under test.
    /// </summary>
    public sealed class FakeInventory : IInventoryHolder
    {
        private readonly List<ItemStack> _items = new List<ItemStack>();

        public float WeightLimit { get; set; } = 100f;
        public HashSet<ItemDefinition> RejectAdds { get; } = new HashSet<ItemDefinition>();
        public HashSet<ItemDefinition> RejectRemoves { get; } = new HashSet<ItemDefinition>();

        public float CurrentWeight
        {
            get
            {
                var total = 0f;
                for (var i = 0; i < _items.Count; i++)
                {
                    total += _items[i].item.weight * _items[i].quantity;
                }

                return total;
            }
        }

        public IReadOnlyList<ItemStack> Items { get { return _items; } }

        public event Action OnInventoryChanged;

        public bool AddItem(ItemDefinition itemDefinition, int quantity)
        {
            if (itemDefinition == null || quantity <= 0 || RejectAdds.Contains(itemDefinition))
            {
                return false;
            }

            for (var i = 0; i < _items.Count; i++)
            {
                if (ReferenceEquals(_items[i].item, itemDefinition))
                {
                    _items[i] = new ItemStack(itemDefinition, _items[i].quantity + quantity);
                    OnInventoryChanged?.Invoke();
                    return true;
                }
            }

            _items.Add(new ItemStack(itemDefinition, quantity));
            OnInventoryChanged?.Invoke();
            return true;
        }

        public bool RemoveItem(ItemDefinition itemDefinition, int quantity)
        {
            if (itemDefinition == null || quantity <= 0 || RejectRemoves.Contains(itemDefinition))
            {
                return false;
            }

            if (GetQuantity(itemDefinition) < quantity)
            {
                return false;
            }

            for (var i = 0; i < _items.Count; i++)
            {
                if (!ReferenceEquals(_items[i].item, itemDefinition))
                {
                    continue;
                }

                var left = _items[i].quantity - quantity;
                if (left == 0)
                {
                    _items.RemoveAt(i);
                }
                else
                {
                    _items[i] = new ItemStack(itemDefinition, left);
                }

                OnInventoryChanged?.Invoke();
                return true;
            }

            return false;
        }

        public float GetWeight()
        {
            return CurrentWeight;
        }

        public int GetQuantity(ItemDefinition itemDefinition)
        {
            if (itemDefinition == null)
            {
                return 0;
            }

            var total = 0;
            for (var i = 0; i < _items.Count; i++)
            {
                if (ReferenceEquals(_items[i].item, itemDefinition))
                {
                    total += _items[i].quantity;
                }
            }

            return total;
        }

        /// <summary>Every unit in the bag, across all stacks. Conservation checks use this.</summary>
        public int TotalUnits()
        {
            var total = 0;
            for (var i = 0; i < _items.Count; i++)
            {
                total += _items[i].quantity;
            }

            return total;
        }

        public ItemStack[] Snapshot()
        {
            return _items.ToArray();
        }
    }

    internal static class Support
    {
        // Item ids are save keys, so content for one id is one asset: Def("wood") must hand back the
        // same instance everywhere in a test or reference-identity bags would never see the same item.
        private static readonly Dictionary<string, ItemDefinition> _defs =
            new Dictionary<string, ItemDefinition>(StringComparer.Ordinal);

        public static ItemDefinition Def(
            string itemId,
            float weight = 1f,
            params string[] tags)
        {
            var tagList = tags ?? Array.Empty<string>();
            var key = itemId + "|" + weight.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                      "|" + string.Join(",", tagList);
            if (_defs.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var def = new ItemDefinition
            {
                itemId = itemId,
                displayName = itemId,
                weight = weight,
                tags = tagList
            };
            _defs[key] = def;
            return def;
        }

        public static CraftingIngredient Ingredient(ItemDefinition item, int amount)
        {
            return new CraftingIngredient { item = item, amount = amount };
        }

        public static CraftingIngredient TagIngredient(string tag, int amount)
        {
            return new CraftingIngredient { useTag = true, requiredTag = tag, amount = amount };
        }

        public static CraftingOutput Output(ItemDefinition item, int amount)
        {
            return new CraftingOutput { item = item, amount = amount };
        }

        public static CraftingRecipe Recipe(
            string recipeId,
            IEnumerable<CraftingIngredient> ingredients,
            IEnumerable<CraftingOutput> outputs,
            float baseCraftSeconds = 10f,
            string requiredSkillType = "",
            int requiredSkillLevel = 0,
            CraftingStationType station = CraftingStationType.None)
        {
            return new CraftingRecipe
            {
                recipeId = recipeId,
                displayName = recipeId,
                ingredients = new List<CraftingIngredient>(ingredients),
                outputs = new List<CraftingOutput>(outputs),
                baseCraftSeconds = baseCraftSeconds,
                requiredSkillType = requiredSkillType,
                requiredSkillLevel = requiredSkillLevel,
                requiredStationType = station
            };
        }

        public static ItemDef CoreDef(
            string id,
            float weightKg = 1f,
            float volumeL = 1f,
            string[] tags = null,
            bool stackable = true,
            int maxStack = 99,
            ItemCategory category = ItemCategory.Generic)
        {
            return new ItemDef(
                id,
                id,
                category,
                tags ?? Array.Empty<string>(),
                weightKg,
                volumeL,
                stackable,
                maxStack,
                0,
                0,
                0,
                string.Empty,
                string.Empty,
                0f,
                EquipSlotHint.None);
        }

        public static ItemContainer Container(
            string storeId,
            ItemOwner owner,
            ItemCatalog catalog,
            float maxWeightKg = 1000f,
            ItemInstanceIdAllocator ids = null)
        {
            return new ItemContainer(
                storeId,
                owner,
                new WeightCapacity(() => maxWeightKg),
                ids ?? new ItemInstanceIdAllocator(),
                catalog);
        }

        public static ItemCatalog Catalog(params ItemDef[] defs)
        {
            return new ItemCatalog(defs);
        }

        /// <summary>Presents a <see cref="FakeInventory" /> as the unit bag the registry accepts.</summary>
        public static UnitInventory Bag(FakeInventory inventory)
        {
            return new UnitInventory { Inner = inventory };
        }
    }

    /// <summary>Counts theft reports so "reports once" is observable.</summary>
    internal sealed class RecordingTheftReporter : ITheftReporter
    {
        public readonly List<KeyValuePair<long, WorldPoint>> Reports =
            new List<KeyValuePair<long, WorldPoint>>();

        public int ReportTheft(object actor, WorldPoint p, long ownerStolenKey)
        {
            Reports.Add(new KeyValuePair<long, WorldPoint>(ownerStolenKey, p));
            return 1;
        }
    }

    /// <summary>Residency seam with both surfaces (per-person and the aggregate D4 query).</summary>
    internal sealed class FakeResidency : IHouseResidency, IHouseResidencyQuery
    {
        public readonly Dictionary<string, int[]> Residents = new Dictionary<string, int[]>(StringComparer.Ordinal);
        public readonly Dictionary<int, bool> Alive = new Dictionary<int, bool>();
        public readonly HashSet<int> Unknown = new HashSet<int>();
        public int QueryCalls;

        public bool TryGetResidency(string stableKey, out int residents, out int living)
        {
            QueryCalls++;
            if (!Residents.TryGetValue(stableKey ?? string.Empty, out var ids))
            {
                residents = 0;
                living = 0;
                return false;
            }

            residents = ids.Length;
            living = 0;
            for (var i = 0; i < ids.Length; i++)
            {
                if (IsAlive(ids[i]))
                {
                    living++;
                }
            }

            return true;
        }

        public int CopyResidentsByStableKey(string stableKey, int[] buffer)
        {
            if (!Residents.TryGetValue(stableKey ?? string.Empty, out var ids))
            {
                return 0;
            }

            var count = Math.Min(ids.Length, buffer.Length);
            Array.Copy(ids, buffer, count);
            return ids.Length;
        }

        public bool TryGetPersonAlive(int personId, out bool aliveHuman)
        {
            if (Unknown.Contains(personId))
            {
                aliveHuman = false;
                return false;
            }

            aliveHuman = IsAlive(personId);
            return true;
        }

        public bool TryGetHouseWealth(string stableKey, out int tier0to3)
        {
            tier0to3 = 0;
            return false;
        }

        private bool IsAlive(int personId)
        {
            return Alive.TryGetValue(personId, out var alive) && alive;
        }
    }

    /// <summary>Residency seam WITHOUT the aggregate query, so the cache-transfer path uses the fallback.</summary>
    internal sealed class PersonOnlyResidency : IHouseResidency
    {
        public readonly Dictionary<string, int[]> Residents = new Dictionary<string, int[]>(StringComparer.Ordinal);
        public readonly Dictionary<int, bool> Alive = new Dictionary<int, bool>();
        public readonly HashSet<int> Unknown = new HashSet<int>();
        public int BufferLengthSeen = -1;

        public int CopyResidentsByStableKey(string stableKey, int[] buffer)
        {
            BufferLengthSeen = buffer.Length;
            if (!Residents.TryGetValue(stableKey ?? string.Empty, out var ids))
            {
                return 0;
            }

            var count = Math.Min(ids.Length, buffer.Length);
            Array.Copy(ids, buffer, count);
            return ids.Length;
        }

        public bool TryGetPersonAlive(int personId, out bool aliveHuman)
        {
            if (Unknown.Contains(personId))
            {
                aliveHuman = false;
                return false;
            }

            aliveHuman = Alive.TryGetValue(personId, out var alive) && alive;
            return true;
        }

        public bool TryGetHouseWealth(string stableKey, out int tier0to3)
        {
            tier0to3 = 0;
            return false;
        }
    }
}
