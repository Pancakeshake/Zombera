// NpcWallet persistence responsibility: delta snapshots, apply/rollback of saved deltas.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.Economy
{
    public sealed partial class NpcWallet
    {
        internal bool HasPersistedState()
        {
            if (_cash != _startCash
                || _restockDay != _generationDay
                || _lastAdvancedDay != _generationDay
                || _trustGainedDay != 0
                || _trustGainedToday != 0)
            {
                return true;
            }

            return BuildDeltas().Count > 0;
        }

        internal List<WalletDelta> BuildDeltas()
        {
            var baseTotals = Aggregate(_baseLines, false);
            var currentTotals = Aggregate(_lines, true);
            var keys = new List<string>(baseTotals.Count + currentTotals.Count);
            foreach (var key in baseTotals.Keys)
            {
                keys.Add(key);
            }

            foreach (var key in currentTotals.Keys)
            {
                if (!baseTotals.ContainsKey(key))
                {
                    keys.Add(key);
                }
            }

            keys.Sort(StringComparer.Ordinal);
            var deltas = new List<WalletDelta>(keys.Count);
            for (var i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                baseTotals.TryGetValue(key, out var baseQty);
                currentTotals.TryGetValue(key, out var currentQty);
                var delta = currentQty - baseQty;
                var removed = currentQty == 0 && baseQty > 0;
                if (delta == 0 && !removed)
                {
                    continue;
                }

                var parts = key.Split(new[] { KeySeparator }, StringSplitOptions.None);
                if (parts.Length != 4)
                {
                    throw new FormatException("wallet delta key: expected 4 fields.");
                }

                var source = (WalletLineSource)int.Parse(parts[3], CultureInfo.InvariantCulture);
                var quality = byte.Parse(parts[2], CultureInfo.InvariantCulture);
                var stolen = long.Parse(parts[1], CultureInfo.InvariantCulture);
                deltas.Add(new WalletDelta(parts[0], delta, source, removed, quality, stolen));
            }

            return deltas;
        }

        internal void ApplyPersisted(
            int cashDelta,
            int lastAdvancedDay,
            int trustDay,
            int trustToday,
            IReadOnlyList<WalletDelta> deltas)
        {
            var cash = (long)_startCash + cashDelta;
            _cash = cash < 0 ? 0 : (cash > int.MaxValue ? int.MaxValue : (int)cash);
            _lastAdvancedDay = lastAdvancedDay;
            _trustGainedDay = trustDay;
            _trustGainedToday = trustToday;
            if (deltas == null)
            {
                return;
            }

            for (var i = 0; i < deltas.Count; i++)
            {
                ApplyDelta(deltas[i]);
            }

            AssignLineIds();
            BumpVersion();
        }

        private void ApplyDelta(WalletDelta delta)
        {
            if (delta.Delta > 0)
            {
                AddPersisted(delta);
                return;
            }

            if (delta.Delta < 0)
            {
                RemovePersisted(delta, -delta.Delta);
            }

            if (delta.Removed)
            {
                MarkRemoved(delta);
            }
        }

        private void AddPersisted(WalletDelta delta)
        {
            var line = FindLine(delta.DefId, delta.Quality, delta.StolenFromOwnerKey, delta.Source, true);
            if (line != null)
            {
                line.Quantity += delta.Delta;
                line.Removed = false;
                return;
            }

            _lines.Add(new NpcWalletLine(
                delta.DefId,
                delta.Quality,
                delta.Delta,
                delta.StolenFromOwnerKey,
                delta.Source));
        }

        private void RemovePersisted(WalletDelta delta, int amount)
        {
            var remaining = amount;
            for (var i = 0; i < _lines.Count && remaining > 0; i++)
            {
                var line = _lines[i];
                if (line.Removed
                    || line.Source != delta.Source
                    || line.Quality != delta.Quality
                    || line.StolenFromOwnerKey != delta.StolenFromOwnerKey
                    || !string.Equals(line.DefId, delta.DefId, StringComparison.Ordinal))
                {
                    continue;
                }

                var take = line.Quantity < remaining ? line.Quantity : remaining;
                line.Quantity -= take;
                remaining -= take;
                if (line.Quantity == 0)
                {
                    line.Removed = true;
                }
            }
        }

        private void MarkRemoved(WalletDelta delta)
        {
            var found = false;
            for (var i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                if (line.Source != delta.Source
                    || line.Quality != delta.Quality
                    || line.StolenFromOwnerKey != delta.StolenFromOwnerKey
                    || !string.Equals(line.DefId, delta.DefId, StringComparison.Ordinal))
                {
                    continue;
                }

                line.Quantity = 0;
                line.Removed = true;
                found = true;
            }

            if (!found)
            {
                _lines.Add(new NpcWalletLine(
                    delta.DefId,
                    delta.Quality,
                    0,
                    delta.StolenFromOwnerKey,
                    delta.Source)
                {
                    Removed = true
                });
            }
        }

        private static Dictionary<string, int> Aggregate(List<NpcWalletLine> lines, bool skipRemoved)
        {
            var totals = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (skipRemoved && line.Removed)
                {
                    continue;
                }

                var key = CompositeKey(line.DefId, line.Quality, line.StolenFromOwnerKey)
                    + KeySeparator
                    + ((int)line.Source).ToString(CultureInfo.InvariantCulture);
                totals.TryGetValue(key, out var current);
                totals[key] = current + line.Quantity;
            }

            return totals;
        }

        private static List<NpcWalletLine> CloneLines(List<NpcWalletLine> lines)
        {
            var clone = new List<NpcWalletLine>(lines.Count);
            for (var i = 0; i < lines.Count; i++)
            {
                clone.Add(lines[i].Clone());
            }

            return clone;
        }
    }
}
