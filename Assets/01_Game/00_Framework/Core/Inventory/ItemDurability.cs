using System;

namespace Zombera.Inventory
{
    public static class ItemDurability
    {
        public static event Action<ItemInstance> ItemBroken;

        public static ItemWearResult ApplyWear(ItemInstance instance, ItemDef def, int uses)
        {
            if (instance == null)
            {
                return new ItemWearResult(false, false, 0f);
            }

            if (def == null || uses <= 0 || def.MaxDurability <= 0)
            {
                return new ItemWearResult(false, false, instance.Condition);
            }

            var wasPositive = instance.Condition > 0f;
            var loss = (float)uses / def.MaxDurability;
            var next = instance.Condition - loss;
            if (next < 0f)
            {
                next = 0f;
            }

            instance.Condition = next;
            var broke = wasPositive && next <= 0f;
            if (broke)
            {
                ItemBroken?.Invoke(instance);
            }

            return new ItemWearResult(true, broke, next);
        }
    }
}
