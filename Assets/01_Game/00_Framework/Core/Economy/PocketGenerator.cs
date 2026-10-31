// Deterministic 0-3 item pocket, shared by civilian stock, pickpocket and body loot.
using System.Collections.Generic;

namespace Zombera.Economy
{
    public static class PocketGenerator
    {
        private static readonly string[] PocketItems =
        {
            "food_canned", "food_energy_bar", "food_water", "med_bandage",
            "ammo_9mm", "mat_scrap_metal", "mat_duct_tape"
        };

        public static List<NpcWalletLine> Generate(uint pocketSeed, EconomyTuning tuning)
        {
            return Generate(pocketSeed, tuning, StockTemplate.Pockets);
        }

        /// <summary>0-3 items; a specialty template biases exactly ONE of them to that trade's stock.</summary>
        public static List<NpcWalletLine> Generate(
            uint pocketSeed,
            EconomyTuning tuning,
            StockTemplate specialty)
        {
            var settings = tuning ?? EconomyTuning.Default;
            var rng = new SplitMixRandom(EconomyHash.Mix(pocketSeed ^ 0xA5A5A5A5UL));
            var count = rng.NextInt(settings.PocketMaxItems + 1);
            var lines = new List<NpcWalletLine>(count);
            for (var i = 0; i < count; i++)
            {
                var defId = PocketItems[rng.NextInt(PocketItems.Length)];
                lines.Add(new NpcWalletLine(
                    defId,
                    settings.DefaultItemQuality,
                    1,
                    0,
                    WalletLineSource.Pocket));
            }

            if (count > 0 && specialty != StockTemplate.Pockets)
            {
                var pool = StockGenerator.ItemsFor(specialty);
                var index = rng.NextInt(count);
                lines[index] = new NpcWalletLine(
                    pool[rng.NextInt(pool.Length)],
                    settings.DefaultItemQuality,
                    1,
                    0,
                    WalletLineSource.Pocket);
            }

            return lines;
        }
    }
}
