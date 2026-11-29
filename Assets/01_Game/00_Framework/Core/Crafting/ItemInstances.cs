// C6 core seam over Inventory item instances: repair, salvage and trap deployment need the durable
// instance identity (InstanceId survives save/load), not just counts. The adapter owns the Inventory
// types; this file stays engine-free and carries only primitive state.
using System.Collections.Generic;

namespace Zombera.Crafting
{
    /// <summary>One item instance as the crafting rules see it. No Inventory types leak into the core.</summary>
    public struct ItemInstanceState
    {
        public long InstanceId;
        public string DefId;
        public IReadOnlyList<string> Tags;
        public int Quantity;
        public float Condition;
        public float MaxCondition;
        public int QualityTier;

        internal bool HasAnyTag(IReadOnlyList<string> wanted)
        {
            for (var i = 0; i < wanted.Count; i++)
            {
                if (ItemInstanceUtil.HasTags(Tags, wanted[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    ///     Instance-level view of the bag-first store set. <see cref="TryTakeInstance"/> removes exactly
    ///     <c>quantity</c> units and reports the split instance, so a stack salvage never destroys the
    ///     whole stack by accident.
    /// </summary>
    public interface IItemInstances
    {
        bool TryGetInstance(long instanceId, out ItemInstanceState instance);

        bool TryFindInstance(string defId, out ItemInstanceState instance);

        /// <summary>First bag instance whose def carries <paramref name="tag"/>; repair target lookup.</summary>
        bool TryFindInstanceWithTag(string tag, out ItemInstanceState instance);

        bool TryTakeInstance(long instanceId, int quantity, out ItemInstanceState taken);

        /// <summary>Writes a repaired condition pair through Inventory's own item state.</summary>
        bool TrySetCondition(long instanceId, float condition, float maxCondition);
    }

    /// <summary>Read-only list helpers used by the lab and the adapters without LINQ.</summary>
    public static class ItemInstanceUtil
    {
        public static bool HasTags(IReadOnlyList<string> tags, string wanted)
        {
            if (tags == null || string.IsNullOrEmpty(wanted))
            {
                return false;
            }

            for (var i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i], wanted, System.StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
