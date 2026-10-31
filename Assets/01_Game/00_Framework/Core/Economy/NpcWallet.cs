// Per-NPC cash and stock as an IItemStore, with deterministic generation and daily restock.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Inventory;

namespace Zombera.Economy
{
    public sealed partial class NpcWallet : IItemStore
    {
        private const string KeySeparator = "\u0001";
        private readonly EconomyTuning _tuning;
        private readonly string _key;
        private readonly long _ownerKey;
        private readonly int _startCash;
        private readonly bool _isTrader;
        private readonly StockTemplate _template;
        private readonly int _seed;
        private readonly int _generationDay;
        private readonly List<NpcWalletLine> _baseLines;
        private List<NpcWalletLine> _lines;
        private int _cash;
        private int _restockDay;
        private int _lastAdvancedDay;
        private int _trustGainedDay;
        private int _trustGainedToday;

        public NpcWallet(
            string key,
            int startCash,
            bool isTrader,
            StockTemplate template,
            int seed,
            int generationDay,
            int restockDay,
            EconomyTuning tuning)
            : this(key, startCash, isTrader, template, seed, generationDay, restockDay, tuning, 0)
        {
        }

        public NpcWallet(
            string key,
            int startCash,
            bool isTrader,
            StockTemplate template,
            int seed,
            int generationDay,
            int restockDay,
            EconomyTuning tuning,
            long ownerKey)
        {
            _tuning = tuning ?? EconomyTuning.Default;
            _key = key ?? string.Empty;
            _ownerKey = ownerKey != 0 ? ownerKey : EconomyKeys.OwnerKeyFromWalletKey(_key);
            _startCash = Math.Max(0, startCash);
            _isTrader = isTrader;
            _template = template;
            _seed = seed;
            _generationDay = generationDay;
            _lastAdvancedDay = generationDay;
            _cash = _startCash;
            _lines = isTrader
                ? StockGenerator.GenerateTraderLines(seed, generationDay, template, _tuning)
                : PocketGenerator.Generate((uint)seed, _tuning, template);
            AssignLineIds();
            _baseLines = CloneLines(_lines);
            _restockDay = restockDay;
        }

        public NpcWallet(
            string key,
            int startCash,
            bool isTrader,
            StockTemplate template,
            int seed,
            int generationDay,
            EconomyTuning tuning)
            : this(key, startCash, isTrader, template, seed, generationDay, generationDay, tuning, 0)
        {
        }

        public NpcWallet(
            string key,
            int startCash,
            bool isTrader,
            StockTemplate template,
            int seed,
            int generationDay,
            EconomyTuning tuning,
            long ownerKey)
            : this(key, startCash, isTrader, template, seed, generationDay, generationDay, tuning, ownerKey)
        {
        }

        public static NpcWallet Create(
            string key,
            int profileCash,
            bool isTrader,
            StockTemplate template,
            int seed,
            int day,
            EconomyTuning tuning)
        {
            return Create(key, profileCash, isTrader, template, seed, day, tuning, 0);
        }

        public static NpcWallet Create(
            string key,
            int profileCash,
            bool isTrader,
            StockTemplate template,
            int seed,
            int day,
            EconomyTuning tuning,
            long ownerKey)
        {
            var startCash = isTrader ? TillFor(profileCash) : Math.Max(0, profileCash);
            return new NpcWallet(key, startCash, isTrader, template, seed, day, day, tuning, ownerKey);
        }

        public string Key
        {
            get { return _key; }
        }

        public string StoreId
        {
            get { return _key; }
        }

        public long OwnerKey
        {
            get { return _ownerKey; }
        }

        public bool IsTrader
        {
            get { return _isTrader; }
        }

        public StockTemplate Template
        {
            get { return _template; }
        }

        public int StartCash
        {
            get { return _startCash; }
        }

        public int Cash
        {
            get { return _cash; }
        }

        public int Seed
        {
            get { return _seed; }
        }

        public int GenerationDay
        {
            get { return _generationDay; }
        }

        public int RestockDay
        {
            get { return _restockDay; }
        }

        public int LastAdvancedDay
        {
            get { return _lastAdvancedDay; }
        }

        public int TrustGainedDay
        {
            get { return _trustGainedDay; }
        }

        public int TrustGainedToday
        {
            get { return _trustGainedToday; }
        }

        public IReadOnlyList<NpcWalletLine> Lines
        {
            get { return _lines; }
        }

        internal IReadOnlyList<NpcWalletLine> BaseLines
        {
            get { return _baseLines; }
        }

        public static int TillFor(int profileCash)
        {
            var cash = profileCash < 0 ? 0 : profileCash;
            var tuning = EconomyTuning.Default;
            var till = (long)tuning.TillMultiplier * cash + tuning.TillFlat;
            return till > tuning.TillCap ? tuning.TillCap : (int)till;
        }

        public int Held(string defId)
        {
            return Count(defId);
        }

        public int TryRecordTrustGain(int day)
        {
            if (day != _trustGainedDay)
            {
                _trustGainedDay = day;
                _trustGainedToday = 0;
            }

            if (_trustGainedToday >= _tuning.TrustGainDailyCap)
            {
                return 0;
            }

            _trustGainedToday += _tuning.TrustGainPerTrade;
            return _tuning.TrustGainPerTrade;
        }

        private static string CompositeKey(string defId, byte quality, long stolenFromOwnerKey)
        {
            return (defId ?? string.Empty)
                + KeySeparator
                + stolenFromOwnerKey.ToString(CultureInfo.InvariantCulture)
                + KeySeparator
                + quality.ToString(CultureInfo.InvariantCulture);
        }
    }
}
