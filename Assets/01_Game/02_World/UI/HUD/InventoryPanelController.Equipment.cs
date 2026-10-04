using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Inventory;

namespace Zombera.UI
{
    public sealed partial class InventoryPanelController
    {
        private void RefreshEquipmentViews()
        {
            var equipmentSystem = ResolveEquipmentSystem();

            foreach (var pair in _equipmentSlotViews)
                UpdateEquipmentSlotView(pair.Value, equipmentSystem);

            // After ResolveEquipmentSystem, so the preview can fingerprint the loadout it is showing.
            RefreshEquipmentPreview();
        }

        private static void UpdateEquipmentSlotView(EquipmentSlotView view, EquipmentSystem equipmentSystem)
        {
            if (view == null) return;

            var equippedItem = equipmentSystem != null
                ? equipmentSystem.GetEquippedItem(view.Slot)
                : null;

            var iconSprite = equippedItem != null ? equippedItem.inventoryIcon : null;

            if (view.Icon != null)
            {
                view.Icon.sprite = iconSprite;
                view.Icon.color = Color.white;
                view.Icon.enabled = iconSprite != null;
            }

            ApplySlotHint(view, equippedItem, iconSprite);

            view.DropTarget?.ResetVisual();
        }

        /// <summary>
        ///     Drives the card's label as a PLACEHOLDER rather than as a caption.
        /// </summary>
        /// <remarks>
        ///     An empty card used to be a bare dark rectangle, so a panel of nine of them said nothing about
        ///     which slot was which. The label now names the slot while the slot is empty and gets out of the
        ///     way the moment there is an icon to draw - the cards are icon-only when filled, and a caption
        ///     over the garment would defeat that. The one case that keeps text is an equipped item with no
        ///     inventory icon, where naming the item is strictly better than leaving a blank card.
        /// </remarks>
        private static void ApplySlotHint(EquipmentSlotView view, ItemDefinition equippedItem, Sprite iconSprite)
        {
            if (view.ItemHint == null) return;

            if (iconSprite != null)
            {
                view.ItemHint.text = string.Empty;
                view.ItemHint.gameObject.SetActive(false);
                return;
            }

            view.ItemHint.text = equippedItem != null ? ResolveItemName(equippedItem) : view.DefaultHint;
            view.ItemHint.gameObject.SetActive(true);
        }

        /// <summary>
        ///     Player-facing name of a slot, for the empty-card placeholder.
        /// </summary>
        /// <remarks>
        ///     NOT <c>Enum.GetName</c>, and not the enum name at all. <see cref="EquipmentSlot" /> declares the
        ///     canonical silhouette names as aliases over legacy values - <c>LeftHand = PrimaryWeapon</c>,
        ///     <c>Chest = Body</c>, <c>Belt = Utility</c> - and <c>Enum.GetName</c> answers with the FIRST
        ///     declared name for a value, so slot 0 would print "PrimaryWeapon" and slot 4 "Utility". The
        ///     prefab's GameObjects are named for the canonical aliases (Slot_LeftHand, Slot_Chest, Slot_Belt),
        ///     so this switch is also what keeps the placeholder agreeing with the object it belongs to.
        /// </remarks>
        private static string ResolveSlotDisplayName(EquipmentSlot slot)
        {
            return slot switch
            {
                EquipmentSlot.LeftHand => "Left Hand",
                EquipmentSlot.RightHand => "Right Hand",
                EquipmentSlot.Head => "Head",
                EquipmentSlot.Chest => "Chest",
                EquipmentSlot.Belt => "Belt",
                EquipmentSlot.Face => "Face",
                EquipmentSlot.Back => "Back",
                EquipmentSlot.Legs => "Legs",
                EquipmentSlot.Feet => "Feet",
                _ => slot.ToString()
            };
        }

        public EquipmentSystem GetCurrentEquipmentSystem()
        {
            return ResolveEquipmentSystem();
        }

        private EquipmentSystem ResolveEquipmentSystem()
        {
            if (_currentUnit == null)
            {
                _currentEquipmentSystem = null;
                UnhookEquipment();
                return null;
            }

            if (_currentEquipmentSystem == null)
                _currentEquipmentSystem = ResolveOrProvisionEquipmentSystem(_currentUnit);

            HookEquipment();

            return _currentEquipmentSystem;
        }

        private static EquipmentSystem ResolveOrProvisionEquipmentSystem(Unit unit)
        {
            var existing = FindEquipmentSystemOnUnit(unit);
            if (existing != null) return existing;

            return AutoProvisionEquipmentSystem(unit);
        }

        private static EquipmentSystem AutoProvisionEquipmentSystem(Unit unit)
        {
            EnsureWeaponSystemProvisioning(unit);

            var equipmentSystem = unit.gameObject.AddComponent<EquipmentSystem>();
            InventoryPanelDiagnostics.LogAutoProvisionedEquipment(unit, equipmentSystem);
            return equipmentSystem;
        }

        private static void EnsureWeaponSystemProvisioning(Unit unit)
        {
            var weaponSystem = FindWeaponSystemOnUnit(unit);
            if (weaponSystem == null)
                _ = unit.gameObject.AddComponent<WeaponSystem>();
        }

        private static EquipmentSystem FindEquipmentSystemOnUnit(Unit unit)
        {
            if (unit == null) return null;

            return unit.GetComponent<EquipmentSystem>()
                   ?? unit.GetComponentInChildren<EquipmentSystem>(true)
                   ?? unit.GetComponentInParent<EquipmentSystem>();
        }

        private static WeaponSystem FindWeaponSystemOnUnit(Unit unit)
        {
            if (unit == null) return null;

            return unit.GetComponent<WeaponSystem>()
                   ?? unit.GetComponentInChildren<WeaponSystem>(true)
                   ?? unit.GetComponentInParent<WeaponSystem>();
        }

        private bool TryEquipItemToSlot(ItemDefinition item, EquipmentSlot slot)
        {
            if (item == null) return false;

            var equipmentSystem = ResolveEquipmentSystem();
            if (equipmentSystem == null)
            {
                InventoryPanelDiagnostics.LogEquipMissingSystem(this);
                return false;
            }

            var equipped = InventoryPanelActionLayer.TryEquip(equipmentSystem, slot, item);
            if (equipped) RefreshEquipmentViews();

            return equipped;
        }

        private void TryUnequipItem(ItemDefinition item)
        {
            if (item == null) return;

            var equipmentSystem = ResolveEquipmentSystem();
            if (equipmentSystem == null) return;

            if (InventoryPanelActionLayer.TryUnequip(equipmentSystem, item))
                RefreshEquipmentViews();
        }

        private static EquipmentSlot ResolveDefaultEquipSlot(ItemDefinition item)
        {
            if (item == null) return EquipmentSlot.Belt;

            if (item.enforceSpecificEquipSlot) return item.forcedEquipSlot;

            if (item.equippedArmorData != null) return item.equippedArmorData.equipSlot;

            if (item.itemType == ItemType.Weapon || item.equippedWeaponData != null) return EquipmentSlot.RightHand;

            return EquipmentSlot.Belt;
        }
    }
}
