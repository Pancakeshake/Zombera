// Pure occupation -> trader/civilian profile table from PLAN section 4.
using System;

namespace Zombera.Economy
{
    public sealed class OccupationTradeProfile
    {
        public readonly string Occupation;
        public readonly bool IsTrader;
        public readonly StockTemplate Template;
        public readonly double BaseSpread;

        public OccupationTradeProfile(string occupation, bool isTrader, StockTemplate template, double baseSpread)
        {
            Occupation = occupation ?? string.Empty;
            IsTrader = isTrader;
            Template = template;
            BaseSpread = baseSpread;
        }

        /// <summary>Population profile (wallet key p:). A store-owner occupation only trades on a winning roll.</summary>
        public static OccupationTradeProfile For(string occupation, int seed)
        {
            return For(occupation, false, seed);
        }

        /// <summary>Profile for an authored NPC (wallet key a:); authored weapon owners always trade.</summary>
        public static OccupationTradeProfile ForAuthored(string occupation)
        {
            return For(occupation, true, 0);
        }

        /// <summary>Profile from the wallet key: `a:` is authored, `p:`/`s:`/`c:` are population.</summary>
        public static OccupationTradeProfile ForWallet(string occupation, string walletKey, int seed)
        {
            return For(occupation, IsAuthored(walletKey), seed);
        }

        /// <summary>The three catalog occupations that map to a trader template but need the owner roll.</summary>
        public static bool IsOwnerOccupation(string occupation)
        {
            switch (Normalize(occupation))
            {
                case "shopkeeper":
                case "pharmacist":
                case "hardware store owner":
                    return true;
                default:
                    return false;
            }
        }

        public static OccupationTradeProfile For(string occupation, bool isAuthored, int seed)
        {
            var key = Normalize(occupation);
            var tuning = EconomyTuning.Default;
            switch (key)
            {
                case "shopkeeper":
                    return Owner(occupation, StockTemplate.Grocer, StockTemplate.PocketFood, isAuthored, seed, tuning);
                case "pharmacist":
                    return Owner(occupation, StockTemplate.Medical, StockTemplate.PocketMedical, isAuthored, seed, tuning);
                case "hardware store owner":
                    return Owner(occupation, StockTemplate.Hardware, StockTemplate.PocketMaterial, isAuthored, seed, tuning);
                case "gun store owner":
                case "sporting goods owner":
                    return isAuthored
                        ? Trader(occupation, StockTemplate.Weapons, tuning)
                        : Civilian(occupation, StockTemplate.Pockets, tuning);
                case "butcher":
                case "clerk":
                    return Civilian(occupation, StockTemplate.PocketFood, tuning);
                case "nurse":
                case "paramedic":
                    return Civilian(occupation, StockTemplate.PocketMedical, tuning);
                case "mechanic":
                case "welder":
                case "machinist":
                case "electrician":
                    return Civilian(occupation, StockTemplate.PocketMaterial, tuning);
                default:
                    return Civilian(occupation, StockTemplate.Pockets, tuning);
            }
        }

        /// <summary>Owner roll: a store has one owner, not every clerk; 15% of seeds own the store.</summary>
        private static OccupationTradeProfile Owner(
            string occupation,
            StockTemplate traderTemplate,
            StockTemplate pocketTemplate,
            bool isAuthored,
            int seed,
            EconomyTuning tuning)
        {
            if (isAuthored || IsOwnerRoll(seed, tuning))
            {
                return Trader(occupation, traderTemplate, tuning);
            }

            return Civilian(occupation, pocketTemplate, tuning);
        }

        private static bool IsOwnerRoll(int seed, EconomyTuning tuning)
        {
            var bits = EconomyHash.Combine(seed, 0) >> 11;
            var u = bits * (1.0 / 9007199254740992.0);
            return u < tuning.TraderOwnerChance;
        }

        private static bool IsAuthored(string walletKey)
        {
            return !string.IsNullOrEmpty(walletKey)
                && walletKey.Length >= 2
                && walletKey[0] == 'a'
                && walletKey[1] == ':';
        }

        private static OccupationTradeProfile Trader(string occupation, StockTemplate template, EconomyTuning tuning)
        {
            return new OccupationTradeProfile(occupation, true, template, tuning.TraderBaseSpread);
        }

        private static OccupationTradeProfile Civilian(
            string occupation,
            StockTemplate template,
            EconomyTuning tuning)
        {
            return new OccupationTradeProfile(occupation, false, template, tuning.CivilianBaseSpread);
        }

        private static string Normalize(string occupation)
        {
            return occupation == null ? string.Empty : occupation.Trim().ToLowerInvariant();
        }
    }
}
