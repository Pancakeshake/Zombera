using System;

namespace Zombera.Inventory
{
    public sealed class ItemInstance
    {
        internal ItemInstance(
            long instanceId,
            string defId,
            int quantity,
            ItemQuality quality,
            float condition,
            float maxCondition)
        {
            InstanceId = instanceId;
            DefId = defId ?? string.Empty;
            Quantity = quantity;
            Quality = quality;
            Condition = condition;
            MaxCondition = maxCondition;
        }

        public long InstanceId { get; }
        public string DefId { get; }
        public int Quantity { get; internal set; }
        public ItemQuality Quality { get; internal set; }
        public float Condition { get; internal set; }
        public float MaxCondition { get; internal set; }
        public int LoadedRounds { get; set; }
        public long StolenFromOwnerKey { get; internal set; }
        public ItemFlags Flags { get; internal set; }

        public ItemInstance CloneWithNewId(ItemInstanceIdAllocator ids)
        {
            if (ids == null)
            {
                throw new ArgumentNullException(nameof(ids));
            }

            return Copy(ids.Allocate());
        }

        public ItemInstance CloneForJournal()
        {
            return Copy(InstanceId);
        }

        private ItemInstance Copy(long instanceId)
        {
            return new ItemInstance(instanceId, DefId, Quantity, Quality, Condition, MaxCondition)
            {
                LoadedRounds = LoadedRounds,
                StolenFromOwnerKey = StolenFromOwnerKey,
                Flags = Flags
            };
        }
    }
}
