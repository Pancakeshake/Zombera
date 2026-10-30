namespace Zombera.Inventory
{
    /// <summary>
    /// Save-only restore hooks for <see cref="UnitEquipment"/>. Saved instances keep their ids and
    /// arrive outside a bag, so they are placed directly instead of going through
    /// <see cref="UnitEquipment.Equip"/> (which validates hints and removes from a bag).
    /// </summary>
    public sealed partial class UnitEquipment
    {
        /// <summary>
        /// Drops every equipped instance without returning it to a bag. Used by
        /// <c>EquipmentSystem.ClearAll</c> before a save restore, where the inventory side is being
        /// rebuilt from its own document and a return-to-bag would duplicate the items.
        /// </summary>
        public void Clear()
        {
            ClearForRestore();
        }

        internal void ClearForRestore()
        {
            for (var i = 1; i < SlotCount; i++)
            {
                _slots[i] = null;
            }

            _activeSlot = EquipSlot.None;
        }

        internal bool TryRestore(EquipSlot slot, ItemInstance instance)
        {
            if (instance == null)
            {
                return false;
            }

            var index = (int)slot;
            if (index <= 0 || index >= SlotCount || _slots[index] != null)
            {
                return false;
            }

            _slots[index] = instance;
            return true;
        }

        internal void RestoreActiveSlot(EquipSlot slot)
        {
            var index = (int)slot;
            if (index > 0 && index < SlotCount && _slots[index] != null)
            {
                _activeSlot = slot;
            }
        }
    }
}
