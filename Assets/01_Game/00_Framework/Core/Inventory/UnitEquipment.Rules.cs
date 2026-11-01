using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed partial class UnitEquipment
    {
        public EquipResult Equip(EquipSlot slot, ItemInstance instance, IItemStore bag)
        {
            if (!IsValidIndex(slot))
            {
                return EquipResult.NoSuchSlot;
            }

            if (instance == null)
            {
                return EquipResult.NotInBag;
            }

            if (_slots[(int)slot] != null)
            {
                return EquipResult.SlotBusy;
            }

            var catalog = ResolveCatalog(bag);
            if (catalog != null && catalog.TryGet(instance.DefId, out var def))
            {
                var hintResult = CheckHint(def, slot);
                if (hintResult != EquipResult.Ok)
                {
                    return hintResult;
                }

                if (EquipRules.IsDenied(def, slot, CollectOccupyingDefs(catalog)))
                {
                    return EquipResult.DeniedByRule;
                }
            }

            if (bag == null)
            {
                return EquipResult.BagRejected;
            }

            if (!bag.TryRemoveInstance(instance.InstanceId, instance.Quantity, null))
            {
                return EquipResult.NotInBag;
            }

            _slots[(int)slot] = instance;
            OnEquipped?.Invoke(this, instance, slot);
            return EquipResult.Ok;
        }

        public EquipResult Unequip(EquipSlot slot, IItemStore bag)
        {
            if (!IsValidIndex(slot))
            {
                return EquipResult.NoSuchSlot;
            }

            var instance = _slots[(int)slot];
            if (instance == null)
            {
                return EquipResult.NotInBag;
            }

            // The bag's limit subtracts equipped weight, so the item leaves the slot before the bag weighs it.
            _slots[(int)slot] = null;
            if (bag == null || !bag.TryAdd(instance, out _))
            {
                _slots[(int)slot] = instance;
                return EquipResult.BagRejected;
            }

            ClearActiveSlot(slot);
            OnUnequipped?.Invoke(this, slot);
            return EquipResult.Ok;
        }

        private void ClearActiveSlot(EquipSlot slot)
        {
            if (_activeSlot != slot)
            {
                return;
            }

            _activeSlot = EquipSlot.None;
            OnActiveSlotChanged?.Invoke(this, slot, EquipSlot.None);
        }

        private static EquipResult CheckHint(ItemDef def, EquipSlot slot)
        {
            if (EquipSlots.IsGarmentSlot(slot))
            {
                if (def.EquipSlotHint != EquipSlotHint.Garment)
                {
                    return EquipResult.WrongSlotHint;
                }

                if (!EquipSlots.TryParse(def.WardrobeSlot, out var wardrobe) || wardrobe != slot)
                {
                    return EquipResult.WrongSlotHint;
                }

                return EquipResult.Ok;
            }

            if (EquipSlots.IsWeaponSlot(slot))
            {
                // None is deliberately permissive: the legacy 54 assets were never authored with a
                // core hint, and a weapon such as a pistol may go into either hand. Authored hints
                // still pin an item to one slot.
                if (def.EquipSlotHint == EquipSlotHint.None)
                {
                    return EquipResult.Ok;
                }

                return def.EquipSlotHint == HintFor(slot)
                    ? EquipResult.Ok
                    : EquipResult.WrongSlotHint;
            }

            return EquipResult.NoSuchSlot;
        }

        private static EquipSlotHint HintFor(EquipSlot slot)
        {
            switch (slot)
            {
                case EquipSlot.Primary:
                    return EquipSlotHint.Primary;
                case EquipSlot.Secondary:
                    return EquipSlotHint.Secondary;
                case EquipSlot.Holster:
                    return EquipSlotHint.Holster;
                case EquipSlot.Melee:
                    return EquipSlotHint.Melee;
                case EquipSlot.Tool:
                    return EquipSlotHint.Tool;
                default:
                    return EquipSlotHint.None;
            }
        }

        private List<ItemDef> CollectOccupyingDefs(ItemCatalog catalog)
        {
            var list = new List<ItemDef>();
            if (catalog == null)
            {
                return list;
            }

            for (var i = 1; i < SlotCount; i++)
            {
                var item = _slots[i];
                if (item != null && catalog.TryGet(item.DefId, out var def))
                {
                    list.Add(def);
                }
            }

            return list;
        }

        private ItemCatalog ResolveCatalog(IItemStore bag)
        {
            if (_catalog != null)
            {
                return _catalog;
            }

            return bag is ItemContainer container ? container.Catalog : null;
        }
    }
}
