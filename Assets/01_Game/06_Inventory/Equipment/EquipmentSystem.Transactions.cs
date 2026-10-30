#region

using System;
using System.Linq;
using Zombera.Data;

#endregion

namespace Zombera.Inventory
{
    public sealed partial class EquipmentSystem
    {
        private readonly struct EquipmentMutation
        {
            public readonly ItemDefinition RemovedItem;
            public readonly ItemDefinition AddedItem;
            public readonly EquipmentSlot Slot;
            public readonly bool RemoveStats;
            public readonly bool AddStats;
            public readonly bool RemoveExistingVisual;
            public readonly bool RefreshWeaponAndAppearance;
            public readonly bool PublishChangedEvent;

            public EquipmentMutation(
                ItemDefinition removedItem,
                ItemDefinition addedItem,
                EquipmentSlot slot,
                bool removeStats,
                bool addStats,
                bool removeExistingVisual,
                bool refreshWeaponAndAppearance,
                bool publishChangedEvent)
            {
                RemovedItem = removedItem;
                AddedItem = addedItem;
                Slot = slot;
                RemoveStats = removeStats;
                AddStats = addStats;
                RemoveExistingVisual = removeExistingVisual;
                RefreshWeaponAndAppearance = refreshWeaponAndAppearance;
                PublishChangedEvent = publishChangedEvent;
            }
        }

        public event Action OnEquipmentChanged;

        /// <summary>
        ///     Legacy-only equip path, used for slots the core model does not represent (Face) and
        ///     when a def is not in the catalog. The public <c>Equip</c> lives in the CoreBridge
        ///     partial and moves the instance out of the bag through <see cref="UnitEquipment" />.
        /// </summary>
        private bool EquipLegacyOnly(EquipmentSlot slot, ItemDefinition itemDefinition)
        {
            if (itemDefinition == null) return false;

            var resolvedSlot = ResolveRequestedSlot(slot, itemDefinition);

            // Keep one equipped binding per item; move between slots when needed.
            RemoveDuplicateItemBindings(itemDefinition, resolvedSlot);

            for (var i = 0; i < equippedItems.Count; i++)
            {
                if (equippedItems[i].slot != resolvedSlot) continue;

                var replacingDifferentItem = equippedItems[i].item != itemDefinition;
                var replacedItem = equippedItems[i].item;

                var binding = equippedItems[i];
                binding.item = itemDefinition;
                equippedItems[i] = binding;

                ApplyEquipmentMutation(new EquipmentMutation(
                    replacedItem,
                    itemDefinition,
                    resolvedSlot,
                    replacingDifferentItem,
                    replacingDifferentItem,
                    true,
                    true,
                    true));

                return true;
            }

            equippedItems.Add(new EquipmentSlotBinding(resolvedSlot, itemDefinition));

            ApplyEquipmentMutation(new EquipmentMutation(
                null,
                itemDefinition,
                resolvedSlot,
                false,
                true,
                false,
                true,
                true));

            return true;
        }

        public void ClearAll()
        {
            EnsureCoreBridge();

            // Save restore calls this before rebuilding the inventory from its own document. Returning
            // the old instances to the bag would duplicate them, so the core slots are dropped only.
            _coreEquipment.Clear();
            equippedItems.Clear();

            RebuildEquippedVisuals();
            RefreshWeaponFromEquipment();
            SyncEquipmentAppearanceFromEquipment();
            OnEquipmentChanged?.Invoke();
        }

        // ReSharper disable once UnusedMember.Global
        private bool UnequipLegacyOnly(EquipmentSlot slot)
        {
            for (var i = 0; i < equippedItems.Count; i++)
            {
                if (equippedItems[i].slot != slot) continue;

                var removedItem = equippedItems[i].item;
                equippedItems.RemoveAt(i);

                ApplyEquipmentMutation(new EquipmentMutation(
                    removedItem,
                    null,
                    slot,
                    true,
                    false,
                    true,
                    true,
                    true));

                return true;
            }

            return false;
        }

        private void ApplyEquipmentMutation(EquipmentMutation mutation)
        {
            // Keep side effects in a stable order: stats -> visuals -> weapon sync -> UMA sync -> event.
            if (mutation.RemoveStats && mutation.RemovedItem != null)
                RemoveStatBonuses(mutation.RemovedItem);

            if (mutation.AddStats && mutation.AddedItem != null)
                ApplyStatBonuses(mutation.AddedItem);

            if (mutation.RemoveExistingVisual)
                RemoveVisualAttachment(mutation.Slot);

            // THE SAME OWNERSHIP RULE AS RebuildEquippedVisuals, applied to the incremental path.
            //
            // This used to call ApplyVisualAttachment unconditionally, while RebuildEquippedVisuals skipped
            // the hand and holster slots on the grounds that WeaponSystem draws them. Both ran, so equipping a
            // weapon at runtime produced TWO visuals on one bone at the same position: measured on a katana in
            // the right hand, 'Katana_Equipped' (this path, socket + equippedVisualLocal* fields) and
            // 'Katana_WeaponView' (WeaponSystem, socket + per-slot offsets + muzzle). Two copies of the same
            // mesh z-fighting in the hand is what that looks like on screen.
            //
            // Gating on IsWeaponDrawnSlot - the predicate defined just below, over the slot vocabulary this
            // system owns - is what makes the two paths agree. The comment on that method already states the
            // consequence of disagreement: "an item would either get two visuals or none".
            if (mutation.AddedItem != null && !IsWeaponDrawnSlot(mutation.Slot))
                ApplyVisualAttachment(mutation.Slot, mutation.AddedItem);

            // Hand and holster slots are drawn by WeaponSystem, which owns the sockets and the per-slot
            // offsets for them. This is the push that makes an equipped weapon appear in the hand on the same
            // frame it is equipped; without it the item only ever reached the combat stats.
            if (IsWeaponDrawnSlot(mutation.Slot)) weaponSystem?.RefreshSlotVisual(mutation.Slot);

            if (mutation.RefreshWeaponAndAppearance)
            {
                RefreshWeaponFromEquipment();
                SyncEquipmentAppearanceFromEquipment();
            }

            if (mutation.PublishChangedEvent)
                OnEquipmentChanged?.Invoke();
        }

        /// <summary>
        ///     True for the slots whose visual belongs to <c>WeaponSystem</c> rather than to this system's own
        ///     attachment path.
        /// </summary>
        /// <remarks>
        ///     ONE LIST, ONE OWNER. <c>RebuildEquippedVisuals</c> skips the hand slots and <c>WeaponSystem</c>
        ///     draws them; if the two disagreed about which slots those are, an item would either get two visuals
        ///     or none. Keeping the predicate here - the system that owns the slot vocabulary - is what stops
        ///     that drift, and it is why this is a named method rather than an inline condition at the call site.
        /// </remarks>
        private static bool IsWeaponDrawnSlot(EquipmentSlot slot)
        {
            return slot is EquipmentSlot.RightHand
                or EquipmentSlot.LeftHand
                or EquipmentSlot.Back
                or EquipmentSlot.Chest
                or EquipmentSlot.Belt;
        }

        private static EquipmentSlot ResolveRequestedSlot(EquipmentSlot requestedSlot, ItemDefinition item)
        {
            return item is { enforceSpecificEquipSlot: true } ? item.forcedEquipSlot : requestedSlot;
        }

        private void RemoveDuplicateItemBindings(ItemDefinition item, EquipmentSlot keepSlot)
        {
            for (var i = equippedItems.Count - 1; i >= 0; i--)
            {
                var binding = equippedItems[i];
                if (binding.item != item || binding.slot == keepSlot) continue;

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

        public ItemDefinition GetEquippedItem(EquipmentSlot slot)
        {
            for (var i = 0; i < equippedItems.Count; i++)
                if (equippedItems[i].slot == slot)
                    return equippedItems[i].item;

            return null;
        }

        private void RefreshWeaponFromEquipment()
        {
            var desiredWeapon = ResolveEquippedWeaponData();
            if (weaponSystem?.EquippedWeapon == desiredWeapon) return;

            weaponSystem?.EquipWeapon(desiredWeapon);
            SettleAmmoReserve();
        }

        private WeaponData ResolveEquippedWeaponData()
        {
            var equippedRightHandItem = GetEquippedItem(EquipmentSlot.RightHand);
            if (equippedRightHandItem != null && equippedRightHandItem.equippedWeaponData != null)
                return equippedRightHandItem.equippedWeaponData;

            var equippedLeftHandItem = GetEquippedItem(EquipmentSlot.LeftHand);
            if (equippedLeftHandItem != null && equippedLeftHandItem.equippedWeaponData != null)
                return equippedLeftHandItem.equippedWeaponData;

            return equippedItems
                .Select(binding => binding.item?.equippedWeaponData)
                .FirstOrDefault(weaponData => weaponData != null);
        }
    }
}
