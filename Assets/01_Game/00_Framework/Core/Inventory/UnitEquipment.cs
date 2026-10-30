using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed partial class UnitEquipment
    {
        private const int SlotCount = 12;
        private readonly ItemInstance[] _slots = new ItemInstance[SlotCount];
        private readonly ItemCatalog _catalog;
        private EquipSlot _activeSlot;

        public UnitEquipment(int unitId)
            : this(unitId, null)
        {
        }

        public UnitEquipment(int unitId, ItemCatalog catalog)
        {
            UnitId = unitId;
            _catalog = catalog;
        }

        public int UnitId { get; }

        public EquipSlot ActiveSlot { get { return _activeSlot; } }

        public int Count
        {
            get
            {
                var count = 0;
                for (var i = 1; i < SlotCount; i++)
                {
                    if (_slots[i] != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public event Action<UnitEquipment, ItemInstance, EquipSlot> OnEquipped;
        public event Action<UnitEquipment, EquipSlot> OnUnequipped;
        public event Action<UnitEquipment, EquipSlot, EquipSlot> OnActiveSlotChanged;

        public bool TryGet(EquipSlot slot, out ItemInstance instance)
        {
            instance = null;
            if (!IsValidIndex(slot))
            {
                return false;
            }

            instance = _slots[(int)slot];
            return instance != null;
        }

        public void CopyEquipped(List<KeyValuePair<EquipSlot, ItemInstance>> buffer)
        {
            if (buffer == null)
            {
                return;
            }

            for (var i = 1; i < SlotCount; i++)
            {
                if (_slots[i] != null)
                {
                    buffer.Add(new KeyValuePair<EquipSlot, ItemInstance>((EquipSlot)i, _slots[i]));
                }
            }
        }

        public bool SetActiveSlot(EquipSlot slot)
        {
            if (!IsValidIndex(slot) || _slots[(int)slot] == null)
            {
                return false;
            }

            if (_activeSlot == slot)
            {
                return true;
            }

            var previous = _activeSlot;
            _activeSlot = slot;
            OnActiveSlotChanged?.Invoke(this, previous, slot);
            return true;
        }

        public float TotalWeightKg(ItemCatalog catalog)
        {
            if (catalog == null)
            {
                return 0f;
            }

            var total = 0f;
            for (var i = 1; i < SlotCount; i++)
            {
                var item = _slots[i];
                if (item != null && catalog.TryGet(item.DefId, out var def))
                {
                    total += def.WeightKg * item.Quantity;
                }
            }

            return total;
        }

        private static bool IsValidIndex(EquipSlot slot)
        {
            var index = (int)slot;
            return index > 0 && index < SlotCount;
        }
    }
}
