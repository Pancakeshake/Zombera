// NpcWallet IItemStore responsibility: exact-stack counts, merges, removal and contents.
using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Economy
{
    public sealed partial class NpcWallet
    {
        public ItemOwner Owner
        {
            get { return ResolveOwner(); }
        }

        public IReadOnlyList<ItemInstance> Contents
        {
            get
            {
                var contents = new List<ItemInstance>(_lines.Count + 1);
                if (_cash > 0)
                {
                    contents.Add(CashInstance(_cash));
                }

                for (var i = 0; i < _lines.Count; i++)
                {
                    var line = _lines[i];
                    if (line.Removed || line.Quantity <= 0)
                    {
                        continue;
                    }

                    contents.Add(LineInstance(line, line.Quantity));
                }

                return contents;
            }
        }

        public int Count(string defId)
        {
            if (IsCash(defId))
            {
                return _cash;
            }

            var total = 0;
            for (var i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                if (!line.Removed && string.Equals(line.DefId, defId, StringComparison.Ordinal))
                {
                    total += line.Quantity;
                }
            }

            return total;
        }

        public int Count(in ItemStackKey key)
        {
            if (IsCash(key.DefId))
            {
                return key.Quality == EconomyIds.CurrencyCashQuality && key.StolenFromOwnerKey == 0
                    ? _cash
                    : 0;
            }

            return TotalMatching(key.DefId, key.Quality, key.StolenFromOwnerKey);
        }

        public int CountStolen(string defId)
        {
            if (IsCash(defId))
            {
                return 0;
            }

            var total = 0;
            for (var i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                if (!line.Removed
                    && line.StolenFromOwnerKey != 0
                    && string.Equals(line.DefId, defId, StringComparison.Ordinal))
                {
                    total += line.Quantity;
                }
            }

            return total;
        }

        public bool CanAdd(in ItemStackKey key, int quantity)
        {
            if (string.IsNullOrEmpty(key.DefId) || quantity <= 0)
            {
                return false;
            }

            if (IsCash(key.DefId))
            {
                return key.Quality == EconomyIds.CurrencyCashQuality && key.StolenFromOwnerKey == 0;
            }

            return true;
        }

        public bool TryAdd(in ItemStackKey key, int quantity)
        {
            if (!CanAdd(in key, quantity))
            {
                return false;
            }

            if (IsCash(key.DefId))
            {
                if (key.Quality != EconomyIds.CurrencyCashQuality || key.StolenFromOwnerKey != 0)
                {
                    return false;
                }

                var total = (long)_cash + quantity;
                _cash = total > int.MaxValue ? int.MaxValue : (int)total;
                BumpVersion();
                return true;
            }

            var removed = FindLine(key.DefId, key.Quality, key.StolenFromOwnerKey, WalletLineSource.Player, true);
            if (removed != null)
            {
                removed.Quantity += quantity;
                removed.Removed = false;
                BumpVersion();
                return true;
            }

            var player = FindLine(key.DefId, key.Quality, key.StolenFromOwnerKey, WalletLineSource.Player, false);
            if (player != null)
            {
                player.Quantity += quantity;
                BumpVersion();
                return true;
            }

            _lines.Add(new NpcWalletLine(
                key.DefId,
                key.Quality,
                quantity,
                key.StolenFromOwnerKey,
                WalletLineSource.Player)
            {
                InstanceId = NextInstanceId()
            });
            BumpVersion();
            return true;
        }

        public bool TryRemove(in ItemStackKey key, int quantity, List<ItemInstance> takenOrNull)
        {
            if (string.IsNullOrEmpty(key.DefId) || quantity <= 0)
            {
                return false;
            }

            if (IsCash(key.DefId))
            {
                return TryRemoveCash(in key, quantity, takenOrNull);
            }

            if (TotalMatching(key.DefId, key.Quality, key.StolenFromOwnerKey) < quantity)
            {
                return false;
            }

            var remaining = quantity;
            for (var i = 0; i < _lines.Count && remaining > 0; i++)
            {
                var line = _lines[i];
                if (line.Removed
                    || !string.Equals(line.DefId, key.DefId, StringComparison.Ordinal)
                    || line.Quality != key.Quality
                    || line.StolenFromOwnerKey != key.StolenFromOwnerKey)
                {
                    continue;
                }

                var take = line.Quantity < remaining ? line.Quantity : remaining;
                line.Quantity -= take;
                remaining -= take;
                AddTaken(takenOrNull, line, take);
                if (line.Quantity == 0)
                {
                    line.Removed = true;
                }
            }

            CleanupPlayerLines();
            BumpVersion();
            return true;
        }

        private bool TryRemoveCash(in ItemStackKey key, int quantity, List<ItemInstance> takenOrNull)
        {
            if (key.Quality != EconomyIds.CurrencyCashQuality
                || key.StolenFromOwnerKey != 0
                || _cash < quantity)
            {
                return false;
            }

            _cash -= quantity;
            if (takenOrNull != null)
            {
                takenOrNull.Add(CashInstance(quantity));
            }

            BumpVersion();
            return true;
        }

        private static void AddTaken(
            List<ItemInstance> takenOrNull,
            NpcWalletLine line,
            int quantity)
        {
            if (takenOrNull == null)
            {
                return;
            }

            takenOrNull.Add(LineInstance(line, quantity));
        }

        private void CleanupPlayerLines()
        {
            for (var i = _lines.Count - 1; i >= 0; i--)
            {
                var line = _lines[i];
                if (line.Source == WalletLineSource.Player && line.Removed)
                {
                    _lines.RemoveAt(i);
                }
            }
        }

        private int TotalMatching(string defId, byte quality, long stolenFromOwnerKey)
        {
            var total = 0;
            for (var i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                if (!line.Removed
                    && line.Quality == quality
                    && line.StolenFromOwnerKey == stolenFromOwnerKey
                    && string.Equals(line.DefId, defId, StringComparison.Ordinal))
                {
                    total += line.Quantity;
                }
            }

            return total;
        }

        private NpcWalletLine FindLine(
            string defId,
            byte quality,
            long stolenFromOwnerKey,
            WalletLineSource source,
            bool removed)
        {
            for (var i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                if (line.Removed == removed
                    && line.Source == source
                    && line.Quality == quality
                    && line.StolenFromOwnerKey == stolenFromOwnerKey
                    && string.Equals(line.DefId, defId, StringComparison.Ordinal))
                {
                    return line;
                }
            }

            return null;
        }

        private static bool IsCash(string defId)
        {
            return string.Equals(defId, EconomyIds.CurrencyCash, StringComparison.Ordinal);
        }
    }
}
