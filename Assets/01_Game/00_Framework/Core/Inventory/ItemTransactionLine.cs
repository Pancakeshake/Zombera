namespace Zombera.Inventory
{
    public readonly struct ItemTransactionLine
    {
        internal ItemTransactionLine(
            IItemStore from,
            IItemStore to,
            in ItemStackKey key,
            long instanceId,
            int quantity,
            long markStolenFrom,
            bool matchAnyKey)
        {
            From = from;
            To = to;
            Key = key;
            InstanceId = instanceId;
            Quantity = quantity;
            MarkStolenFrom = markStolenFrom;
            MatchAnyKey = matchAnyKey;
        }

        public IItemStore From { get; }
        public IItemStore To { get; }
        public ItemStackKey Key { get; }
        public long InstanceId { get; }
        public int Quantity { get; }
        public long MarkStolenFrom { get; }
        internal bool MatchAnyKey { get; }
    }
}
