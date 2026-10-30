#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Inventory
{
    /// <summary>
    ///     The adapter between the legacy <see cref="EquipmentSystem" /> API (ItemDefinition bindings,
    ///     UMA/weapon visual sync) and the core <see cref="UnitEquipment" /> model. Equipping now MOVES
    ///     the instance out of the unit's core bag; unequipping moves it back through the same store.
    /// </summary>
    public sealed partial class EquipmentSystem
    {
        private readonly List<KeyValuePair<EquipSlot, ItemInstance>> _equippedBuffer = new(12);
        private UnitEquipment _coreEquipment;
        private UnitInventory _inventory;

        public event Action<EquipmentSystem, ItemInstance, EquipSlot> OnEquipped;
        public event Action<EquipmentSystem, EquipSlot> OnUnequipped;
        public event Action<EquipmentSystem, EquipSlot, EquipSlot> OnActiveSlotChanged;

        /// <summary>The core equipment slots for this unit, created lazily on first use.</summary>
        public UnitEquipment CoreEquipment
        {
            get
            {
                EnsureCoreBridge();
                return _coreEquipment;
            }
        }

        /// <summary>Sum of the equipped defs' authored CarryBonusKg (backpacks, capes).</summary>
        public float CarryBonusKg
        {
            get
            {
                if (_coreEquipment == null) return 0f;

                _equippedBuffer.Clear();
                _coreEquipment.CopyEquipped(_equippedBuffer);
                var total = 0f;
                for (var i = 0; i < _equippedBuffer.Count; i++)
                {
                    if (InventoryRuntime.Catalog.TryGet(_equippedBuffer[i].Value.DefId, out var def))
                    {
                        total += def.CarryBonusKg;
                    }
                }

                return total;
            }
        }

        /// <summary>Sum of equipped instance weight, so a moved-out item still counts for carry.</summary>
        public float TotalEquippedWeightKg
        {
            get
            {
                if (_coreEquipment == null) return 0f;
                return _coreEquipment.TotalWeightKg(InventoryRuntime.Catalog);
            }
        }

        public bool Equip(EquipmentSlot slot, ItemDefinition itemDefinition)
        {
            if (itemDefinition == null) return false;

            EnsureCoreBridge();
            if (!InventoryRuntime.TryGetDef(itemDefinition.itemId, out var def))
            {
                return EquipLegacyOnly(slot, itemDefinition);
            }

            var resolvedSlot = ResolveRequestedSlot(slot, itemDefinition);
            var equipSlot = EquipSlotMapping.FromLegacy((int)resolvedSlot, def);
            if (equipSlot == EquipSlot.None)
            {
                // Face has no core slot; keep the legacy binding path rather than silently dropping it.
                return EquipLegacyOnly(resolvedSlot, itemDefinition);
            }

            if (_coreEquipment.TryGet(equipSlot, out var already) &&
                string.Equals(already.DefId, def.Id, StringComparison.Ordinal))
            {
                return true;
            }

            var inventory = ResolveInventory();
            if (inventory == null) return false;
            var bag = inventory.Bag;

            RemoveDuplicateDefBindings(itemDefinition, def, equipSlot, bag);

            var replacedItem = GetEquippedItem(resolvedSlot);
            ItemInstance previous = null;
            if (_coreEquipment.TryGet(equipSlot, out previous) &&
                _coreEquipment.Unequip(equipSlot, bag) != EquipResult.Ok)
            {
                return false;
            }

            IItemStore equipSource = bag;
            if (!TryFindBagInstance(bag, def.Id, out var instance) &&
                !TryCreateOrphanInstance(def, out instance, out equipSource))
            {
                RestorePrevious(equipSlot, previous, bag);
                return false;
            }

            if (_coreEquipment.Equip(equipSlot, instance, equipSource) != EquipResult.Ok)
            {
                RestorePrevious(equipSlot, previous, bag);
                return false;
            }

            WriteLegacyBinding(resolvedSlot, itemDefinition);
            ApplyEquipmentMutation(new EquipmentMutation(
                replacedItem,
                itemDefinition,
                resolvedSlot,
                replacedItem != null && replacedItem != itemDefinition,
                true,
                replacedItem != null,
                true,
                true));

            OnEquipped?.Invoke(this, instance, equipSlot);
            inventory.NotifyInventoryChanged();
            return true;
        }

        // ReSharper disable once UnusedMember.Global
        public bool Unequip(EquipmentSlot slot)
        {
            EnsureCoreBridge();
            var index = FindBindingIndex(slot);
            if (index < 0) return false;

            var item = equippedItems[index].item;
            var equipSlot = EquipSlot.None;
            if (item != null && InventoryRuntime.TryGetDef(item.itemId, out var def))
            {
                equipSlot = EquipSlotMapping.FromLegacy((int)slot, def);
            }

            var inventory = ResolveInventory();
            if (equipSlot != EquipSlot.None && inventory != null)
            {
                var result = _coreEquipment.Unequip(equipSlot, inventory.Bag);
                if (result != EquipResult.Ok && result != EquipResult.NotInBag)
                {
                    // Bag rejected the item (over capacity): the slot stays equipped.
                    return false;
                }
            }

            equippedItems.RemoveAt(index);
            ApplyEquipmentMutation(new EquipmentMutation(item, null, slot, true, false, true, true, true));
            OnUnequipped?.Invoke(this, equipSlot);
            if (inventory != null) inventory.NotifyInventoryChanged();
            return true;
        }

        /// <summary>Quick swap: both items stay equipped, only the in-hand slot changes.</summary>
        public bool SetActiveSlot(EquipSlot slot)
        {
            EnsureCoreBridge();
            var previous = _coreEquipment.ActiveSlot;
            if (!_coreEquipment.SetActiveSlot(slot)) return false;
            if (previous != slot) OnActiveSlotChanged?.Invoke(this, previous, slot);
            return true;
        }

        /// <summary>Legacy-slot convenience overload for callers that still speak EquipmentSlot.</summary>
        public bool SetActiveSlot(EquipmentSlot slot)
        {
            return SetActiveSlot(MapLegacySlotForQuickSwap(slot));
        }

        /// <summary>
        ///     Rebuilds the serialized/legacy <see cref="EquipmentSlotBinding" /> list from the core
        ///     slots. Save restore fills the core equipment directly, so without this the UMA/weapon
        ///     sync and the legacy API would still describe the pre-load loadout.
        /// </summary>
        public void RebuildFromCoreEquipment()
        {
            EnsureCoreBridge();
            equippedItems.Clear();

            _equippedBuffer.Clear();
            _coreEquipment.CopyEquipped(_equippedBuffer);
            for (var i = 0; i < _equippedBuffer.Count; i++)
            {
                if (!InventoryRuntime.TryGetDefinition(_equippedBuffer[i].Value.DefId, out var definition))
                {
                    continue;
                }

                var legacySlot = EquipSlotMapping.ToLegacy(_equippedBuffer[i].Key);
                if (legacySlot < 0) continue;
                equippedItems.Add(new EquipmentSlotBinding((EquipmentSlot)legacySlot, definition));
            }

            RebuildEquippedVisuals();
            RefreshWeaponFromEquipment();
            SyncEquipmentAppearanceFromEquipment();
            OnEquipmentChanged?.Invoke();
        }

        private void EnsureCoreBridge()
        {
            if (_coreEquipment != null) return;
            _coreEquipment = new UnitEquipment(GetInstanceID(), InventoryRuntime.Catalog);
        }

        private UnitInventory ResolveInventory()
        {
            if (_inventory == null) _inventory = GetComponent<UnitInventory>();
            return _inventory;
        }

        private int FindBindingIndex(EquipmentSlot slot)
        {
            for (var i = 0; i < equippedItems.Count; i++)
            {
                if (equippedItems[i].slot == slot) return i;
            }

            return -1;
        }

        private void WriteLegacyBinding(EquipmentSlot slot, ItemDefinition item)
        {
            for (var i = 0; i < equippedItems.Count; i++)
            {
                if (equippedItems[i].slot != slot) continue;

                var binding = equippedItems[i];
                binding.item = item;
                equippedItems[i] = binding;
                return;
            }

            equippedItems.Add(new EquipmentSlotBinding(slot, item));
        }

        private void RemoveDuplicateDefBindings(
            ItemDefinition item,
            ItemDef def,
            EquipSlot keepSlot,
            IItemStore bag)
        {
            for (var i = equippedItems.Count - 1; i >= 0; i--)
            {
                var binding = equippedItems[i];
                if (binding.item != item) continue;

                var otherSlot = EquipSlotMapping.FromLegacy((int)binding.slot, def);
                if (otherSlot == keepSlot) continue;

                if (otherSlot != EquipSlot.None)
                {
                    _coreEquipment.Unequip(otherSlot, bag);
                }

                equippedItems.RemoveAt(i);
                ApplyEquipmentMutation(new EquipmentMutation(
                    binding.item,
                    null,
                    binding.slot,
                    true,
                    false,
                    true,
                    false,
                    false));
            }
        }

        private void RestorePrevious(EquipSlot slot, ItemInstance previous, IItemStore bag)
        {
            if (previous == null) return;
            _coreEquipment.Equip(slot, previous, bag);
        }

        private static bool TryFindBagInstance(IItemStore bag, string defId, out ItemInstance instance)
        {
            instance = null;
            var contents = bag.Contents;
            if (contents == null) return false;

            for (var i = 0; i < contents.Count; i++)
            {
                if (!string.Equals(contents[i].DefId, defId, StringComparison.Ordinal)) continue;
                instance = contents[i];
                return true;
            }

            return false;
        }

        /// <summary>
        /// Legacy compatibility for restore paths (PlayerSaveProvider applies equipment before it
        /// restores the inventory) and for scene-authored loadouts: an item that is not in the bag is
        /// still equippable, exactly as the old binding-only model allowed.
        /// </summary>
        private bool TryCreateOrphanInstance(ItemDef def, out ItemInstance instance, out IItemStore source)
        {
            instance = InventoryRuntime.Factory.Create(def.Id);
            var temp = new ItemContainer(
                "equip-orphan:" + GetInstanceID() + ":" + instance.InstanceId,
                ItemOwner.None,
                new VolumeCapacity(float.PositiveInfinity, Array.Empty<string>()),
                InventoryRuntime.Ids,
                InventoryRuntime.Catalog);
            source = temp;
            return temp.TryAdd(instance, out _);
        }

        private static EquipSlot MapLegacySlotForQuickSwap(EquipmentSlot slot)
        {
            switch (slot)
            {
                case EquipmentSlot.LeftHand:
                    return EquipSlot.Primary;
                case EquipmentSlot.RightHand:
                    return EquipSlot.Secondary;
                case EquipmentSlot.LeftHip:
                    return EquipSlot.Holster;
                case EquipmentSlot.Belt:
                    return EquipSlot.Tool;
                case EquipmentSlot.Head:
                    return EquipSlot.Helmet;
                case EquipmentSlot.Chest:
                    return EquipSlot.Chest;
                case EquipmentSlot.Legs:
                    return EquipSlot.Legs;
                case EquipmentSlot.Feet:
                    return EquipSlot.Feet;
                case EquipmentSlot.Back:
                    return EquipSlot.Cape;
                default:
                    return EquipSlot.None;
            }
        }

        /// <summary>
        ///     Seeds the core slots from the pre-authored serialized bindings. They predate the bag
        ///     model, so the item is placed in core equipment directly (it was already owned); no bag
        ///     copy is removed.
        /// </summary>
        private void SeedCoreEquipmentFromBindings()
        {
            EnsureCoreBridge();
            if (_coreEquipment.Count > 0 || equippedItems.Count == 0) return;

            var catalog = InventoryRuntime.Catalog;
            var seedBag = new ItemContainer(
                "equip-seed:" + GetInstanceID(),
                ItemOwner.None,
                new VolumeCapacity(float.PositiveInfinity, Array.Empty<string>()),
                InventoryRuntime.Ids,
                catalog);

            for (var i = 0; i < equippedItems.Count; i++)
            {
                var item = equippedItems[i].item;
                if (item == null || !catalog.TryGet(item.itemId, out var def)) continue;

                var slot = EquipSlotMapping.FromLegacy((int)equippedItems[i].slot, def);
                if (slot == EquipSlot.None || _coreEquipment.TryGet(slot, out _)) continue;

                if (!seedBag.TryAdd(def.Id, 1)) continue;
                var instance = seedBag.Contents[seedBag.Contents.Count - 1];
                _coreEquipment.Equip(slot, instance, seedBag);
            }
        }
    }
}
