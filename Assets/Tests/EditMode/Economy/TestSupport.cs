// Shared fixtures for the money tests: reference table, contexts, keys and canonical store snapshots.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.Tests.Economy
{
    internal static class TestSupport
    {
        public const string ReferenceJson =
            "{\"schema\":1,\"items\":[" +
            "{\"id\":\"food_canned\",\"category\":\"Food\",\"value\":120}," +
            "{\"id\":\"med_bandage\",\"category\":\"Medical\",\"value\":200}," +
            "{\"id\":\"med_painkillers\",\"category\":\"Medical\",\"value\":500}," +
            "{\"id\":\"ammo_9mm\",\"category\":\"Ammo\",\"value\":40}," +
            "{\"id\":\"weapon_glock\",\"category\":\"Weapon\",\"value\":5000}," +
            "{\"id\":\"jacket\",\"category\":\"Generic\",\"value\":800}," +
            "{\"id\":\"mat_scrap_metal\",\"category\":\"Material\",\"value\":40}," +
            "{\"id\":\"currency_cash\",\"category\":\"Material\",\"value\":1}]}";

        public static ItemValueTable ReferenceTable()
        {
            return ItemValueTable.Parse(ReferenceJson);
        }

        /// <summary>Real Inventory in-memory store; every catalog item weighs 1 kg so capacity is in units.</summary>
        public static ItemContainer CreateStore(string storeId, int capacityUnits)
        {
            return new ItemContainer(
                storeId,
                ItemOwner.Player,
                new WeightCapacity(() => capacityUnits),
                new ItemInstanceIdAllocator(),
                Catalog());
        }

        private static ItemCatalog Catalog()
        {
            if (s_catalog != null)
            {
                return s_catalog;
            }

            var values = File.Exists(FindItemValuesJson())
                ? ItemValueTable.Parse(File.ReadAllText(FindItemValuesJson()))
                : ReferenceTable();
            var defs = new List<ItemDef>(values.Count);
            for (var i = 0; i < values.Ids.Count; i++)
            {
                var value = values.Get(values.Ids[i]);
                var category = value.DefId == EconomyIds.CurrencyCash
                    ? ItemCategory.Currency
                    : value.Category;
                defs.Add(new ItemDef(
                    value.DefId,
                    value.Display,
                    category,
                    Array.Empty<string>(),
                    1f,
                    0f,
                    true,
                    1000000,
                    1,
                    0,
                    (int)value.Value,
                    string.Empty,
                    string.Empty,
                    0f,
                    EquipSlotHint.None));
            }

            s_catalog = new ItemCatalog(defs);
            return s_catalog;
        }

        private static ItemCatalog s_catalog;

        public static PriceModel ReferencePrices()
        {
            return new PriceModel(ReferenceTable());
        }

        public static PlayerTradeSkills Skills(int level)
        {
            return new PlayerTradeSkills(level, level);
        }

        public static ItemStackKey CleanKey(string defId)
        {
            return new ItemStackKey(defId, EconomyTuning.Default.DefaultItemQuality, 0);
        }

        public static ItemStackKey StolenKey(string defId, int personId)
        {
            return new ItemStackKey(
                defId,
                EconomyTuning.Default.DefaultItemQuality,
                EconomyKeys.PersonOwnerKey(personId));
        }

        public static ItemStackKey CashKey()
        {
            return new ItemStackKey(
                EconomyIds.CurrencyCash,
                EconomyIds.CurrencyCashQuality,
                0);
        }

        public static TraderContext Trader(double collapse01)
        {
            return new TraderContext(true, 0.30, false, 1.0, 0.0, 0.0, collapse01, 0);
        }

        public static TraderContext Trader(double collapse01, double trust, double mood, long ownerKey)
        {
            return new TraderContext(true, 0.30, false, 1.0, trust, mood, collapse01, ownerKey);
        }

        public static TraderContext Civilian(double collapse01)
        {
            return new TraderContext(false, 0.45, false, 1.0, 0.0, 0.0, collapse01, 0);
        }

        public static NpcWallet TraderWallet(string key, int cash, int seed)
        {
            return new NpcWallet(key, cash, true, StockTemplate.Medical, seed, 0, EconomyTuning.Default);
        }

        public static void RemoveAll(NpcWallet wallet, string defId)
        {
            while (true)
            {
                var line = FirstActiveLine(wallet, defId);
                if (line == null)
                {
                    return;
                }

                var key = line.Key;
                var quantity = line.Quantity;
                if (!wallet.TryRemove(in key, quantity, null))
                {
                    return;
                }
            }
        }

        public static string Snapshot(IItemStore store)
        {
            var contents = store.Contents;
            var entries = new List<string>(contents.Count);
            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                entries.Add(item.DefId
                    + "|" + item.Quantity.ToString(CultureInfo.InvariantCulture)
                    + "|" + ((byte)item.Quality).ToString(CultureInfo.InvariantCulture)
                    + "|" + item.StolenFromOwnerKey.ToString(CultureInfo.InvariantCulture));
            }

            entries.Sort(StringComparer.Ordinal);
            return store.StoreId + ":" + string.Join(";", entries);
        }

        public static string Snapshot(params IItemStore[] stores)
        {
            var entries = new List<string>(stores.Length);
            for (var i = 0; i < stores.Length; i++)
            {
                entries.Add(Snapshot(stores[i]));
            }

            entries.Sort(StringComparer.Ordinal);
            return string.Join("||", entries);
        }

        public static string FindItemValuesJson()
        {
            var starts = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
            for (var s = 0; s < starts.Length; s++)
            {
                var directory = new DirectoryInfo(starts[s]);
                for (var depth = 0; depth < 14 && directory != null; depth++)
                {
                    var candidate = Path.Combine(directory.FullName, "tools", "money", "item-values.json");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }

                    directory = directory.Parent;
                }
            }

            throw new FileNotFoundException("tools/money/item-values.json not found from " + starts[0]);
        }

        public static string LineSnapshot(List<NpcWalletLine> lines)
        {
            var entries = new List<string>(lines.Count);
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                entries.Add(line.DefId
                    + "|" + line.Quantity.ToString(CultureInfo.InvariantCulture)
                    + "|" + line.Quality.ToString(CultureInfo.InvariantCulture)
                    + "|" + line.StolenFromOwnerKey.ToString(CultureInfo.InvariantCulture)
                    + "|" + ((int)line.Source).ToString(CultureInfo.InvariantCulture));
            }

            return string.Join(";", entries);
        }

        private static NpcWalletLine FirstActiveLine(NpcWallet wallet, string defId)
        {
            for (var i = 0; i < wallet.Lines.Count; i++)
            {
                var line = wallet.Lines[i];
                if (!line.Removed
                    && line.Quantity > 0
                    && string.Equals(line.DefId, defId, StringComparison.Ordinal))
                {
                    return line;
                }
            }

            return null;
        }
    }
}
