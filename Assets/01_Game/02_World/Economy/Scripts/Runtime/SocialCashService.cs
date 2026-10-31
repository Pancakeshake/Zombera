// NPC Dialogue's cash seam: cash is an item, moved through the one Inventory transaction path.
using System;
using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Inventory;
using Zombera.Social;

namespace Zombera.Economy.Host
{
    public sealed class SocialCashService : ISocialCashService
    {
        private static readonly ItemStackKey CashKey = new ItemStackKey(
            EconomyIds.CurrencyCash,
            EconomyIds.CurrencyCashQuality,
            0);
        private readonly EconomyService _owner;

        public SocialCashService(EconomyService owner)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        }

        public bool HasCurrency(Unit unit)
        {
            if (!_owner.TryResolveStore(unit, out var store)) return false;
            if (!CashWorth.AcceptsCash(_owner.CollapseAt(unit.transform.position))) return false;
            return store.Count(in CashKey) > 0;
        }

        public int CashOf(Unit unit)
        {
            return _owner.TryResolveStore(unit, out var store) ? store.Count(in CashKey) : 0;
        }

        public int NpcCashOf(string npcKey)
        {
            return _owner.TryGetWallet(npcKey, out var wallet) ? wallet.Cash : 0;
        }

        public void SeedNpc(string npcKey, in NpcSeedInputs inputs)
        {
            _owner.SeedNpc(npcKey, in inputs);
        }

        public bool TryGiveFromNpc(string npcKey, int amount, Unit receiver, out int given)
        {
            given = 0;
            if (amount <= 0 || !_owner.TryGetWallet(npcKey, out var wallet)) return false;
            if (!_owner.TryResolveStore(receiver, out var receiverStore)) return false;

            var paid = Math.Min(amount, wallet.Cash);
            if (paid <= 0) return false;

            var tx = new ItemTransaction();
            tx.Add(wallet, receiverStore, in CashKey, paid, 0);
            if (ItemTransactions.TryApply(in tx) != ItemTransactionResult.Ok) return false;

            given = paid;
            return true;
        }

        public bool TryPayToNpc(Unit payer, string npcKey, int amount, out int paid)
        {
            paid = 0;
            if (amount <= 0 || payer == null) return false;
            if (!_owner.TryResolveStore(payer, out var payerStore)) return false;
            if (!CashWorth.AcceptsCash(_owner.CollapseAt(payer.transform.position))) return false;

            IItemStore target = SinkItemStore.Instance;
            if (!string.Equals(npcKey, EconomyIds.SinkPolice, StringComparison.Ordinal))
            {
                if (!_owner.TryGetWallet(npcKey, out var wallet)) return false;
                target = wallet;
            }

            var offered = Math.Min(amount, payerStore.Count(in CashKey));
            if (offered <= 0) return false;

            var tx = new ItemTransaction();
            tx.Add(payerStore, target, in CashKey, offered, 0);
            if (ItemTransactions.TryApply(in tx) != ItemTransactionResult.Ok) return false;

            paid = offered;
            return true;
        }

        /// <summary>Discards cash for a sink key while still going through ItemTransactions.TryApply.</summary>
        private sealed class SinkItemStore : IItemStore
        {
            public static readonly SinkItemStore Instance = new SinkItemStore();

            public string StoreId => "sink";
            public ItemOwner Owner => ItemOwner.Household("sink:police");
            public int Version => 0;
            public long ReservationViewOwnerKey { get; set; }

            public int Count(string defId) => 0;
            public int Count(in ItemStackKey key) => 0;
            public int CountTag(string tag) => 0;
            public int CountStolen(string defId) => 0;

            public bool CanAdd(in ItemStackKey key, int qty)
            {
                return qty > 0 && !string.IsNullOrEmpty(key.DefId);
            }

            public bool TryAdd(in ItemStackKey key, int qty)
            {
                return CanAdd(in key, qty);
            }

            public bool CanAdd(string defId, int quantity)
            {
                return quantity > 0 && !string.IsNullOrEmpty(defId);
            }

            public bool CanAdd(ItemInstance instance, int quantity)
            {
                return instance != null && quantity > 0;
            }

            public bool TryAdd(ItemInstance instance, out ItemInstance stored)
            {
                stored = instance;
                return instance != null && instance.Quantity > 0;
            }

            public bool TryAdd(
                string defId,
                int quantity,
                ItemQuality quality = ItemQuality.Common,
                long stolenFromOwnerKey = 0L)
            {
                return quantity > 0 && !string.IsNullOrEmpty(defId);
            }

            public bool TryRemove(in ItemStackKey key, int qty, List<ItemInstance> takenOrNull) => false;
            public bool TryRemove(string defId, int quantity, List<ItemInstance> taken) => false;
            public bool TryRemoveTag(string tag, int quantity, List<ItemInstance> taken) => false;
            public bool TryRemoveInstance(long instanceId, int quantity, List<ItemInstance> taken) => false;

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

            public int RemoveAll(List<ItemInstance> taken) => 0;
            public IReadOnlyList<ItemInstance> Contents => Array.Empty<ItemInstance>();

            public void CopyInstances(List<ItemInstance> buffer)
            {
            }

            public int CopyInstances(ItemInstance[] buffer, int offset) => 0;
        }
    }
}
