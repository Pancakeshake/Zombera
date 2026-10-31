// Deterministic trader stock: 8-20 lines from (seed, restockDay), using a local SplitMix64 source.
using System.Collections.Generic;

namespace Zombera.Economy
{
    public static class StockGenerator
    {
        private static readonly string[] GrocerItems =
        {
            "food_canned", "food_water", "food_energy_bar", "mat_duct_tape"
        };

        private static readonly string[] MedicalItems =
        {
            "med_bandage", "med_painkillers", "med_antibiotics", "med_vitamins"
        };

        private static readonly string[] HardwareItems =
        {
            "mat_scrap_metal", "mat_duct_tape", "weapon_fire_axe",
            "weapon_sledgehammer", "weapon_fryingpan"
        };

        private static readonly string[] WeaponItems =
        {
            "ammo_9mm", "ammo_12_gauge", "ammo_556", "weapon_glock",
            "weapon_revolver", "weapon_shotgun", "weapon_katana"
        };

        private static readonly string[] PocketItems =
        {
            "food_canned", "food_energy_bar", "food_water", "med_bandage",
            "ammo_9mm", "mat_scrap_metal", "mat_duct_tape"
        };

        private static readonly string[] PocketFoodItems =
        {
            "food_canned", "food_energy_bar", "food_water"
        };

        private static readonly string[] PocketMedicalItems =
        {
            "med_bandage", "med_painkillers", "med_antibiotics", "med_vitamins"
        };

        private static readonly string[] PocketMaterialItems =
        {
            "mat_scrap_metal", "mat_duct_tape"
        };

        public static List<NpcWalletLine> GenerateTraderLines(
            int seed,
            int restockDay,
            StockTemplate template,
            EconomyTuning tuning)
        {
            var settings = tuning ?? EconomyTuning.Default;
            var rng = new SplitMixRandom(EconomyHash.Combine(seed, restockDay));
            var span = settings.TraderStockMax - settings.TraderStockMin;
            var count = settings.TraderStockMin + rng.NextInt(span + 1);
            var pool = ItemsFor(template);
            var lines = new List<NpcWalletLine>(count);
            var quantitySpan = settings.TraderStockQuantityMax - settings.TraderStockQuantityMin;
            for (var i = 0; i < count; i++)
            {
                var defId = pool[rng.NextInt(pool.Length)];
                var quantity = settings.TraderStockQuantityMin + rng.NextInt(quantitySpan + 1);
                lines.Add(new NpcWalletLine(
                    defId,
                    settings.DefaultItemQuality,
                    quantity,
                    0,
                    WalletLineSource.Template));
            }

            return lines;
        }

        internal static string[] ItemsFor(StockTemplate template)
        {
            switch (template)
            {
                case StockTemplate.Grocer:
                    return GrocerItems;
                case StockTemplate.Medical:
                    return MedicalItems;
                case StockTemplate.Hardware:
                    return HardwareItems;
                case StockTemplate.Weapons:
                    return WeaponItems;
                case StockTemplate.PocketFood:
                    return PocketFoodItems;
                case StockTemplate.PocketMedical:
                    return PocketMedicalItems;
                case StockTemplate.PocketMaterial:
                    return PocketMaterialItems;
                default:
                    return PocketItems;
            }
        }
    }
}
