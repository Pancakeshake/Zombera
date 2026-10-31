// Persisted wallet deltas: p:/s:/a: only, sorted ordinal, one deterministic string.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Economy
{
    internal readonly struct WalletDelta
    {
        public readonly string DefId;
        public readonly int Delta;
        public readonly WalletLineSource Source;
        public readonly bool Removed;
        public readonly byte Quality;
        public readonly long StolenFromOwnerKey;

        public WalletDelta(
            string defId,
            int delta,
            WalletLineSource source,
            bool removed,
            byte quality,
            long stolenFromOwnerKey)
        {
            DefId = defId ?? string.Empty;
            Delta = delta;
            Source = source;
            Removed = removed;
            Quality = quality;
            StolenFromOwnerKey = stolenFromOwnerKey;
        }
    }

    public sealed class NpcWalletLedger
    {
        private const string Header = "v1";
        private const char FieldSeparator = '|';
        private const char LineSeparator = ';';
        private const char ValueSeparator = ',';
        private readonly SortedDictionary<string, NpcWallet> _wallets =
            new SortedDictionary<string, NpcWallet>(StringComparer.Ordinal);

        public int Count
        {
            get { return _wallets.Count; }
        }

        public IReadOnlyList<string> Keys
        {
            get
            {
                var keys = new string[_wallets.Count];
                _wallets.Keys.CopyTo(keys, 0);
                return keys;
            }
        }

        public NpcWallet GetOrCreate(
            string key,
            int startCash,
            bool isTrader,
            StockTemplate template,
            int seed,
            int generationDay,
            int restockDay,
            EconomyTuning tuning)
        {
            if (key != null && _wallets.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var wallet = new NpcWallet(key, startCash, isTrader, template, seed, generationDay, restockDay, tuning);
            _wallets[wallet.Key] = wallet;
            return wallet;
        }

        public NpcWallet GetOrCreate(
            string key,
            int startCash,
            bool isTrader,
            StockTemplate template,
            int seed,
            int generationDay,
            EconomyTuning tuning)
        {
            return GetOrCreate(key, startCash, isTrader, template, seed, generationDay, generationDay, tuning);
        }

        public bool TryGet(string key, out NpcWallet wallet)
        {
            wallet = null;
            return key != null && _wallets.TryGetValue(key, out wallet);
        }

        public NpcWallet Get(string key)
        {
            if (key != null && _wallets.TryGetValue(key, out var wallet))
            {
                return wallet;
            }

            throw new KeyNotFoundException("NPC wallet not found: " + (key ?? "<null>"));
        }

        public void AdvanceDay(int day, double collapse01)
        {
            foreach (var pair in _wallets)
            {
                pair.Value.AdvanceDay(day, collapse01);
            }
        }

        public string Serialise()
        {
            var builder = new StringBuilder();
            foreach (var pair in _wallets)
            {
                var wallet = pair.Value;
                if (!IsPersistedKey(wallet.Key) || !wallet.HasPersistedState())
                {
                    continue;
                }

                if (builder.Length == 0)
                {
                    builder.Append(Header);
                }

                builder.Append('\n');
                AppendWallet(builder, wallet);
            }

            return builder.ToString();
        }

        public void Deserialise(string text, EconomyTuning tuning)
        {
            _wallets.Clear();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            var records = text.Split('\n');
            for (var i = 1; i < records.Length; i++)
            {
                var record = records[i];
                if (record.Length == 0)
                {
                    continue;
                }

                LoadWallet(record, tuning);
            }
        }

        private static void AppendWallet(StringBuilder builder, NpcWallet wallet)
        {
            builder.Append(wallet.Key).Append(FieldSeparator);
            builder.Append(wallet.StartCash.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator);
            builder.Append(wallet.IsTrader ? '1' : '0').Append(FieldSeparator);
            builder.Append(((int)wallet.Template).ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator);
            builder.Append(wallet.Seed.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator);
            builder.Append(wallet.GenerationDay.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator);
            builder.Append(wallet.RestockDay.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator);
            builder.Append(wallet.LastAdvancedDay.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator);
            builder.Append(wallet.TrustGainedDay.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator);
            builder.Append(wallet.TrustGainedToday.ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator);
            builder.Append((wallet.Cash - wallet.StartCash).ToString(CultureInfo.InvariantCulture)).Append(FieldSeparator);

            var deltas = wallet.BuildDeltas();
            for (var i = 0; i < deltas.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(LineSeparator);
                }

                var delta = deltas[i];
                builder.Append(delta.DefId).Append(ValueSeparator);
                builder.Append(delta.Delta.ToString(CultureInfo.InvariantCulture)).Append(ValueSeparator);
                builder.Append(((int)delta.Source).ToString(CultureInfo.InvariantCulture)).Append(ValueSeparator);
                builder.Append(delta.Removed ? '1' : '0').Append(ValueSeparator);
                builder.Append(delta.Quality.ToString(CultureInfo.InvariantCulture)).Append(ValueSeparator);
                builder.Append(delta.StolenFromOwnerKey.ToString(CultureInfo.InvariantCulture));
            }
        }

        private void LoadWallet(string record, EconomyTuning tuning)
        {
            var fields = record.Split(FieldSeparator);
            if (fields.Length < 12)
            {
                throw new FormatException("wallet ledger: expected 12 fields.");
            }

            var key = fields[0];
            var startCash = ParseInt(fields[1]);
            var isTrader = fields[2] == "1";
            var template = (StockTemplate)ParseInt(fields[3]);
            var seed = ParseInt(fields[4]);
            var generationDay = ParseInt(fields[5]);
            var restockDay = ParseInt(fields[6]);
            var lastAdvancedDay = ParseInt(fields[7]);
            var trustDay = ParseInt(fields[8]);
            var trustToday = ParseInt(fields[9]);
            var cashDelta = ParseInt(fields[10]);
            var deltas = ParseDeltas(fields[11]);
            var wallet = new NpcWallet(
                key,
                startCash,
                isTrader,
                template,
                seed,
                generationDay,
                restockDay,
                tuning);
            wallet.ApplyPersisted(cashDelta, lastAdvancedDay, trustDay, trustToday, deltas);
            _wallets[key] = wallet;
        }

        private static List<WalletDelta> ParseDeltas(string text)
        {
            var deltas = new List<WalletDelta>();
            if (string.IsNullOrEmpty(text))
            {
                return deltas;
            }

            var lines = text.Split(LineSeparator);
            for (var i = 0; i < lines.Length; i++)
            {
                var parts = lines[i].Split(ValueSeparator);
                if (parts.Length < 6)
                {
                    throw new FormatException("wallet ledger: expected 6 line fields.");
                }

                deltas.Add(new WalletDelta(
                    parts[0],
                    ParseInt(parts[1]),
                    (WalletLineSource)ParseInt(parts[2]),
                    parts[3] == "1",
                    byte.Parse(parts[4], CultureInfo.InvariantCulture),
                    ParseLong(parts[5])));
            }

            return deltas;
        }

        private static int ParseInt(string text)
        {
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                return value;
            }

            throw new FormatException("wallet ledger: bad integer '" + text + "'.");
        }

        private static long ParseLong(string text)
        {
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                return value;
            }

            throw new FormatException("wallet ledger: bad long '" + text + "'.");
        }

        private static bool IsPersistedKey(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length < 2)
            {
                return false;
            }

            return (key[0] == 'p' || key[0] == 's' || key[0] == 'a') && key[1] == ':';
        }
    }
}
