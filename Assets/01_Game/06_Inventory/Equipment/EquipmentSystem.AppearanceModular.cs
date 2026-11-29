// EquipmentSystem.AppearanceModular.cs
// Synchronous equipment-to-ModularCharacterRig garment sync, preserving EquipmentWardrobeLedger underlying outfit tracking.

using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters.Modular;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Inventory
{
    public sealed partial class EquipmentSystem
    {
        private readonly EquipmentWardrobeLedger _wardrobeLedger = new();
        private readonly List<string> _wornSlots = new(8);
        private readonly List<string> _claimedSlots = new(8);

        private void SyncEquipmentAppearanceFromEquipment(bool rebuildCharacter = true)
        {
            _ = rebuildCharacter;
            if (!syncEquipmentAppearanceFromEquipment) return;
            if (!TryResolveModularRig(out var rig)) return;

            var catalog = ModularCharacterCatalog.LoadDefault();
            if (catalog == null) return;

            ApplyEquippedGarments(rig, catalog);
            ReleaseUnwornSlots(rig, catalog);
        }

        private bool TryResolveModularRig(out ModularCharacterRig rig)
        {
            if (_cachedModularRig == null)
                _cachedModularRig = GetComponentInChildren<ModularCharacterRig>(true);

            rig = _cachedModularRig;
            return rig != null;
        }

        private void ApplyEquippedGarments(ModularCharacterRig rig, ModularCharacterCatalog catalog)
        {
            _wornSlots.Clear();

            for (var i = 0; i < equippedItems.Count; i++)
            {
                var binding = equippedItems[i];
                if (binding.item == null) continue;
                if (!TryResolveGarmentWrite(binding, catalog, out var slot, out var definition)) continue;

                var slotName = ModularRigRules.ToLegacySlotName(slot);
                _wornSlots.Add(slotName);
                WriteWorn(rig, slot, slotName, definition);
            }
        }

        private static bool TryResolveGarmentWrite(
            EquipmentSlotBinding binding,
            ModularCharacterCatalog catalog,
            out ModularWardrobeSlot slot,
            out ModularGarmentDefinition definition)
        {
            slot = ModularWardrobeSlot.Chest;
            definition = null;

            var item = binding.item;
            if (item == null) return false;

            var candidateId = ResolveGarmentCandidateId(item);
            if (string.IsNullOrEmpty(candidateId)) return false;
            if (!catalog.TryResolveGarment(candidateId, out definition) || definition == null) return false;

            if (!string.IsNullOrWhiteSpace(item.appearanceWardrobeSlotOverride) &&
                ModularRigRules.TryParseWardrobeSlot(item.appearanceWardrobeSlotOverride, out var overrideSlot))
            {
                slot = overrideSlot;
                return true;
            }

            slot = TryMapEquipmentSlot(binding.slot, out var mappedSlot) ? mappedSlot : definition.Slot;
            if (definition.Slot == ModularWardrobeSlot.OuterChest && slot == ModularWardrobeSlot.Chest)
                slot = ModularWardrobeSlot.OuterChest;

            return true;
        }

        private static string ResolveGarmentCandidateId(ItemDefinition item)
        {
            if (!string.IsNullOrWhiteSpace(item.appearanceWardrobeRecipeName))
                return item.appearanceWardrobeRecipeName;

            if (item.appearanceWardrobeRecipe != null && !string.IsNullOrWhiteSpace(item.appearanceWardrobeRecipe.name))
                return item.appearanceWardrobeRecipe.name;

            return string.Empty;
        }

        private static bool TryMapEquipmentSlot(EquipmentSlot slot, out ModularWardrobeSlot wardrobeSlot)
        {
            switch (slot)
            {
                case EquipmentSlot.Head:
                    wardrobeSlot = ModularWardrobeSlot.Helmet;
                    return true;
                case EquipmentSlot.Face:
                    wardrobeSlot = ModularWardrobeSlot.Face;
                    return true;
                case EquipmentSlot.Chest:
                    wardrobeSlot = ModularWardrobeSlot.Chest;
                    return true;
                case EquipmentSlot.Back:
                    wardrobeSlot = ModularWardrobeSlot.Back;
                    return true;
                case EquipmentSlot.Legs:
                    wardrobeSlot = ModularWardrobeSlot.Legs;
                    return true;
                case EquipmentSlot.Feet:
                    wardrobeSlot = ModularWardrobeSlot.Feet;
                    return true;
                case EquipmentSlot.Belt:
                    wardrobeSlot = ModularWardrobeSlot.Waist;
                    return true;
                default:
                    wardrobeSlot = ModularWardrobeSlot.Chest;
                    return false;
            }
        }

        private void WriteWorn(
            ModularCharacterRig rig,
            ModularWardrobeSlot slot,
            string slotName,
            ModularGarmentDefinition definition)
        {
            var current = CurrentGarmentId(rig, slot);
            _wardrobeLedger.Record(slotName, current, definition.GarmentId);
            if (current == definition.GarmentId) return;

            rig.EquipGarment(definition);
        }

        private void ReleaseUnwornSlots(ModularCharacterRig rig, ModularCharacterCatalog catalog)
        {
            _wardrobeLedger.CopySlots(_claimedSlots);

            for (var i = 0; i < _claimedSlots.Count; i++)
            {
                var slotName = _claimedSlots[i];
                if (_wornSlots.Contains(slotName)) continue;
                if (!ModularRigRules.TryParseWardrobeSlot(slotName, out var slot)) continue;
                if (!_wardrobeLedger.TryRelease(slotName, CurrentGarmentId(rig, slot), out var restore)) continue;

                if (!string.IsNullOrEmpty(restore) && catalog.TryResolveGarment(restore, out var restoreDef))
                    rig.EquipGarment(restoreDef);
                else
                    rig.UnequipSlot(slot);
            }
        }

        private static string CurrentGarmentId(ModularCharacterRig rig, ModularWardrobeSlot slot)
        {
            var def = rig.GetEquippedDefinition(slot);
            return def != null ? def.GarmentId : string.Empty;
        }

        /// <summary>
        ///     For a save: rewrites worn equipment in a captured profile back to what the character wears under it, so
        ///     equipment is restored only from its own save data.
        /// </summary>
        public void WriteUnderlyingWardrobe(CharacterWardrobeSelection selection)
        {
            if (selection == null) return;

            var slots = new List<string>(8);
            _wardrobeLedger.CopySlots(slots);

            for (var i = 0; i < slots.Count; i++)
            {
                var slotName = slots[i];
                if (!_wardrobeLedger.TryGetUnderlying(slotName, selection.GetRecipe(slotName), out var underlying)) continue;

                selection.SetRecipe(slotName, underlying);
            }
        }
    }
}
