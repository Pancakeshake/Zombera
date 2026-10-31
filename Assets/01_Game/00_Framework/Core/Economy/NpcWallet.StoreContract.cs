// NpcWallet's full IItemStore surface: stable line ids, tag/no-reservation stubs and bulk copy helpers.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Inventory;

namespace Zombera.Economy
{
    public sealed partial class NpcWallet
    {
        private int _version;
        private long _nextInstanceId = 1L;
        private long _reservationViewOwnerKey;

        public int Version
        {
            get { return _version; }
        }

        // A wallet has no reservations: callers that need one get "unavailable" and Release is a no-op.
        public long ReservationViewOwnerKey
        {
            get { return _reservationViewOwnerKey; }
            set { _reservationViewOwnerKey = value; }
        }

        public bool TryReserve(
            in ItemStackKey key,
            long instanceId,
            int qty,
            long ownerKey,
            out long reservationId)
        {
            reservationId = 0L;
            return false;
        }

        public void Release(long reservationId)
        {
        }

        public int CountTag(string tag)
        {
            return 0;
        }

        public bool CanAdd(string defId, int quantity)
        {
            return CanAdd(new ItemStackKey(defId, (byte)ItemQuality.Common, 0L), quantity);
        }

        public bool CanAdd(ItemInstance instance, int quantity)
        {
            if (instance == null)
            {
                return false;
            }

            return CanAdd(
                new ItemStackKey(instance.DefId, (byte)instance.Quality, instance.StolenFromOwnerKey),
                quantity);
        }

        public bool TryAdd(ItemInstance instance, out ItemInstance stored)
        {
            stored = null;
            if (instance == null || instance.Quantity <= 0 || string.IsNullOrEmpty(instance.DefId))
            {
                return false;
            }

            var key = new ItemStackKey(
                instance.DefId,
                (byte)instance.Quality,
                instance.StolenFromOwnerKey);
            if (!TryAdd(in key, instance.Quantity))
            {
                return false;
            }

            stored = instance;
            return true;
        }

        public bool TryAdd(
            string defId,
            int quantity,
            ItemQuality quality = ItemQuality.Common,
            long stolenFromOwnerKey = 0L)
        {
            return TryAdd(new ItemStackKey(defId, (byte)quality, stolenFromOwnerKey), quantity);
        }

        public bool TryRemove(string defId, int quantity, List<ItemInstance> taken)
        {
            if (string.IsNullOrEmpty(defId) || quantity <= 0)
            {
                return false;
            }

            if (IsCash(defId))
            {
                return TryRemoveCash(
                    new ItemStackKey(EconomyIds.CurrencyCash, EconomyIds.CurrencyCashQuality, 0),
                    quantity,
                    taken);
            }

            if (Count(defId) < quantity)
            {
                return false;
            }

            var remaining = quantity;
            for (var i = 0; i < _lines.Count && remaining > 0; i++)
            {
                var line = _lines[i];
                if (line.Removed
                    || line.Quantity <= 0
                    || !string.Equals(line.DefId, defId, StringComparison.Ordinal))
                {
                    continue;
                }

                var take = line.Quantity < remaining ? line.Quantity : remaining;
                line.Quantity -= take;
                remaining -= take;
                AddTaken(taken, line, take);
                if (line.Quantity == 0)
                {
                    line.Removed = true;
                }
            }

            CleanupPlayerLines();
            BumpVersion();
            return remaining == 0;
        }

        public bool TryRemoveTag(string tag, int quantity, List<ItemInstance> taken)
        {
            return false;
        }

        public bool TryRemoveInstance(long instanceId, int quantity, List<ItemInstance> taken)
        {
            if (quantity <= 0)
            {
                return false;
            }

            if (instanceId == 0L)
            {
                return TryRemoveCash(
                    new ItemStackKey(EconomyIds.CurrencyCash, EconomyIds.CurrencyCashQuality, 0),
                    quantity,
                    taken);
            }

            for (var i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                if (line.Removed || line.InstanceId != instanceId || line.Quantity < quantity)
                {
                    continue;
                }

                line.Quantity -= quantity;
                AddTaken(taken, line, quantity);
                if (line.Quantity == 0)
                {
                    line.Removed = true;
                }

                CleanupPlayerLines();
                BumpVersion();
                return true;
            }

            return false;
        }

        public int RemoveAll(List<ItemInstance> taken)
        {
            var count = _lines.Count + (_cash > 0 ? 1 : 0);
            if (taken != null)
            {
                if (_cash > 0)
                {
                    taken.Add(CashInstance(_cash));
                }

                for (var i = 0; i < _lines.Count; i++)
                {
                    var line = _lines[i];
                    if (!line.Removed && line.Quantity > 0)
                    {
                        taken.Add(LineInstance(line, line.Quantity));
                    }
                }
            }

            _lines.Clear();
            _cash = 0;
            BumpVersion();
            return count;
        }

        public void CopyInstances(List<ItemInstance> buffer)
        {
            if (buffer == null)
            {
                return;
            }

            var contents = Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                buffer.Add(contents[i]);
            }
        }

        public int CopyInstances(ItemInstance[] buffer, int offset)
        {
            if (buffer == null || offset < 0 || offset >= buffer.Length)
            {
                return 0;
            }

            var contents = Contents;
            var count = contents.Count;
            if (count > buffer.Length - offset)
            {
                count = buffer.Length - offset;
            }

            for (var i = 0; i < count; i++)
            {
                buffer[offset + i] = contents[i];
            }

            return count;
        }

        private void AssignLineIds()
        {
            for (var i = 0; i < _lines.Count; i++)
            {
                if (_lines[i].InstanceId == 0L)
                {
                    _lines[i].InstanceId = NextInstanceId();
                }
            }
        }

        private long NextInstanceId()
        {
            var id = _nextInstanceId;
            if (_nextInstanceId < long.MaxValue)
            {
                _nextInstanceId++;
            }

            return id;
        }

        private void BumpVersion()
        {
            unchecked
            {
                _version++;
            }
        }

        private ItemOwner ResolveOwner()
        {
            if (_key.Length > 2 && _key[0] == 'p' && _key[1] == ':'
                && int.TryParse(
                    _key.Substring(2),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var personId))
            {
                return ItemOwner.Person(personId);
            }

            return ItemOwner.Household(_key);
        }

        internal static ItemInstance LineInstance(NpcWalletLine line, int quantity)
        {
            return new ItemInstance(
                line.InstanceId,
                line.DefId,
                quantity,
                (ItemQuality)line.Quality,
                1f,
                1f)
            {
                StolenFromOwnerKey = line.StolenFromOwnerKey
            };
        }

        internal static ItemInstance CashInstance(int quantity)
        {
            return new ItemInstance(0L, EconomyIds.CurrencyCash, quantity, ItemQuality.Common, 1f, 1f);
        }
    }
}
