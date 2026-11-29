// Stable item lists from item-values.json, sorted by id so every seeded pick is reproducible.
using System;
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.Inventory;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public sealed class ItemCatalog
    {
        public readonly List<ItemValue> Food = new List<ItemValue>();
        public readonly List<ItemValue> Medical = new List<ItemValue>();
        public readonly List<ItemValue> Ammo = new List<ItemValue>();
        public readonly List<ItemValue> Material = new List<ItemValue>();
        public readonly List<ItemValue> FoodAndMedical = new List<ItemValue>();
        public readonly List<ItemValue> All = new List<ItemValue>();
        public readonly List<ItemValue> Scavenge = new List<ItemValue>();

        public ItemCatalog(ItemValueTable values)
        {
            IReadOnlyList<string> ids = values.Ids;
            for (int i = 0; i < ids.Count; i++)
            {
                ItemValue item = values.Get(ids[i]);
                if (string.Equals(item.DefId, EconomyIds.CurrencyCash, StringComparison.Ordinal))
                {
                    continue;
                }

                All.Add(item);
                switch (item.Category)
                {
                    case ItemCategory.Food:
                        Food.Add(item);
                        break;
                    case ItemCategory.Medical:
                        Medical.Add(item);
                        break;
                    case ItemCategory.Ammo:
                        Ammo.Add(item);
                        break;
                    case ItemCategory.Material:
                        Material.Add(item);
                        break;
                }
            }

            FoodAndMedical.AddRange(Food);
            FoodAndMedical.AddRange(Medical);
            // S2 scavenges the pre-existing loot table; crafting's new ids are not authored loot yet.
            AddLootRows(Scavenge, Food);
            AddLootRows(Scavenge, Medical);
            AddLootRows(Scavenge, Ammo);
            AddLootRows(Scavenge, Material);
        }

        private static void AddLootRows(List<ItemValue> target, List<ItemValue> source)
        {
            for (int i = 0; i < source.Count; i++)
            {
                if (source[i].Source != "crafting")
                {
                    target.Add(source[i]);
                }
            }
        }

        public static ItemValue Pick(List<ItemValue> pool, ISocialRandom random)
        {
            int index = (int)(random.NextFloat01() * pool.Count);
            if (index < 0)
            {
                index = 0;
            }

            return index >= pool.Count ? pool[pool.Count - 1] : pool[index];
        }
    }

    /// <summary>The 1200 vu/day scavenge assumption (60 before the x20 price rescale), split into random Food/Medical/Ammo/Material lines.</summary>
    public static class ScavengeGenerator
    {
        public const double VuPerDay = 1200.0;

        public static void Generate(ItemCatalog catalog, World world, int seed, int day, ISocialRandom random)
        {
            double remaining = VuPerDay;
            int attempts = 0;
            while (remaining > 0.001 && attempts < 64)
            {
                attempts++;
                ItemValue item = ItemCatalog.Pick(catalog.Scavenge, random);
                if (item.Value > remaining + 0.0001)
                {
                    continue;
                }

                int max = (int)Math.Floor(remaining / item.Value);
                if (max < 1)
                {
                    max = 1;
                }

                int quantity = max > 30 ? 30 : max;
                var key = new Zombera.Inventory.ItemStackKey(item.DefId, 1, 0);
                if (!world.Player.TryAdd(in key, quantity))
                {
                    break;
                }

                remaining -= quantity * item.Value;
            }
        }
    }
}
