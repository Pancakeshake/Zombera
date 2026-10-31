// One stock/pocket line inside an NPC wallet, keyed by defId + quality + stolen owner.
using Zombera.Inventory;

namespace Zombera.Economy
{
    public sealed class NpcWalletLine
    {
        public NpcWalletLine(
            string defId,
            byte quality,
            int quantity,
            long stolenFromOwnerKey,
            WalletLineSource source)
        {
            DefId = defId ?? string.Empty;
            Quality = quality;
            Quantity = quantity;
            StolenFromOwnerKey = stolenFromOwnerKey;
            Source = source;
        }

        public string DefId { get; internal set; }
        public byte Quality { get; internal set; }
        public int Quantity { get; internal set; }
        public long StolenFromOwnerKey { get; internal set; }
        public WalletLineSource Source { get; internal set; }
        public bool Removed { get; internal set; }

        /// <summary>Wallet-local stable id; 0 means cash. IItemStore transactions address a line by it.</summary>
        public long InstanceId { get; internal set; }

        public ItemStackKey Key
        {
            get { return new ItemStackKey(DefId, Quality, StolenFromOwnerKey); }
        }

        public NpcWalletLine Clone()
        {
            return new NpcWalletLine(DefId, Quality, Quantity, StolenFromOwnerKey, Source)
            {
                Removed = Removed,
                InstanceId = InstanceId
            };
        }
    }
}
