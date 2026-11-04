// Lab-only stores: the real Inventory ItemContainer over the same item-values catalog the prices use.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.MoneyLab
{
    public static class LabStores
    {
        private static Zombera.Inventory.ItemCatalog _catalog;

        public static ItemContainer Create(string storeId)
        {
            return new ItemContainer(
                storeId,
                ItemOwner.Player,
                new WeightCapacity(() => float.MaxValue / 4f),
                new ItemInstanceIdAllocator(),
                Catalog());
        }

        private static Zombera.Inventory.ItemCatalog Catalog()
        {
            if (_catalog != null)
            {
                return _catalog;
            }

            var values = ItemValueTable.Parse(File.ReadAllText(LabPaths.ItemValuesPath));
            var defs = new List<ItemDef>(values.Count);
            for (int i = 0; i < values.Ids.Count; i++)
            {
                ItemValue value = values.Get(values.Ids[i]);
                bool cash = string.Equals(value.DefId, EconomyIds.CurrencyCash, StringComparison.Ordinal);
                defs.Add(new ItemDef(
                    value.DefId,
                    value.Display,
                    cash ? Zombera.Inventory.ItemCategory.Currency : value.Category,
                    Array.Empty<string>(),
                    (float)value.Weight,
                    0f,
                    value.MaxStack > 1,
                    value.MaxStack,
                    1,
                    0,
                    (int)value.Value,
                    string.Empty,
                    string.Empty,
                    0f,
                    EquipSlotHint.None));
            }

            _catalog = new Zombera.Inventory.ItemCatalog(defs);
            return _catalog;
        }
    }
}
