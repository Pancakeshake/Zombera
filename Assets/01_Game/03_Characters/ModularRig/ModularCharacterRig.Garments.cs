// ModularCharacterRig.Garments.cs
// Synchronous modular garment equip/unequip, shared-skeleton bone binding, and BodyHideZone bitmask sync.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Characters.Modular
{
    public sealed partial class ModularCharacterRig
    {
        private sealed class EquippedGarmentInstance
        {
            public ModularGarmentDefinition Definition;
            public GameObject RootObject;
            public readonly List<SkinnedMeshRenderer> Renderers = new(2);
            public Color Tint = Color.white;
        }

        private readonly Dictionary<ModularWardrobeSlot, EquippedGarmentInstance> _equippedBySlot = new(12);
        private readonly List<ModularWardrobeSlot> _slotScratch = new(12);
        private BodyHideZone _activeBodyHideMask = BodyHideZone.None;

        public BodyHideZone ActiveBodyHideMask => _activeBodyHideMask;
        public int EquippedGarmentCount => _equippedBySlot.Count;

        public bool IsSlotEquipped(ModularWardrobeSlot slot) => _equippedBySlot.ContainsKey(slot);

        public ModularGarmentDefinition GetEquippedDefinition(ModularWardrobeSlot slot)
        {
            return _equippedBySlot.TryGetValue(slot, out var inst) ? inst.Definition : null;
        }

        public void CopyEquippedGarments(List<KeyValuePair<ModularWardrobeSlot, ModularGarmentDefinition>> destination)
        {
            if (destination == null) return;
            destination.Clear();
            foreach (var kv in _equippedBySlot)
            {
                if (kv.Value != null && kv.Value.Definition != null)
                    destination.Add(new KeyValuePair<ModularWardrobeSlot, ModularGarmentDefinition>(kv.Key, kv.Value.Definition));
            }
        }

        public void SetSlotTint(ModularWardrobeSlot slot, Color tint)
        {
            if (!_equippedBySlot.TryGetValue(slot, out var inst) || inst == null) return;
            inst.Tint = tint;
            UpdateSingleGarmentVisibilityAndProps(inst);
        }

        public bool EquipGarment(ModularGarmentDefinition definition, Color? tintOverride = null)
        {
            EnsureInitialized();
            if (definition == null) return false;

            var slot = definition.Slot;
            UnequipSlot(slot);

            var prefab = definition.GetPrefab(_gender);
            if (prefab == null)
            {
                Debug.LogWarning($"[ModularCharacterRig] Garment '{definition.GarmentId}' has no prefab for {_gender}.", this);
                return false;
            }

            var sourceRenderers = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (sourceRenderers == null || sourceRenderers.Length == 0)
            {
                Debug.LogWarning($"[ModularCharacterRig] Garment '{definition.GarmentId}' prefab has no SkinnedMeshRenderer.", this);
                return false;
            }

            var holder = new GameObject($"Garment_{slot}_{definition.GarmentId}")
            {
                layer = gameObject.layer
            };
            holder.transform.SetParent(_garmentContainer, false);

            var instance = new EquippedGarmentInstance
            {
                Definition = definition,
                RootObject = holder,
                Tint = tintOverride ?? definition.DefaultTint
            };

            var totalMissingBones = BindAllGarmentRenderers(sourceRenderers, definition, holder, instance);
            if (totalMissingBones > 0)
            {
                Debug.LogWarning(
                    $"[ModularCharacterRig] Garment '{definition.GarmentId}' had {totalMissingBones} bone(s) " +
                    $"missing on '{name}'; fell back to skeleton root.", this);
            }

            _equippedBySlot[slot] = instance;
            ApplyActiveMorphsToRenderers(instance.Renderers);
            UpdateSingleGarmentVisibilityAndProps(instance);
            RecomputeBodyHideMask();
            return true;
        }

        public bool UnequipSlot(ModularWardrobeSlot slot)
        {
            if (!_equippedBySlot.TryGetValue(slot, out var existing)) return false;

            _equippedBySlot.Remove(slot);
            DestroyInstanceObject(existing.RootObject);
            RecomputeBodyHideMask();
            return true;
        }

        public void ClearAllGarments()
        {
            if (_equippedBySlot.Count == 0) return;

            _slotScratch.Clear();
            foreach (var slot in _equippedBySlot.Keys)
                _slotScratch.Add(slot);

            for (var i = 0; i < _slotScratch.Count; i++)
            {
                var inst = _equippedBySlot[_slotScratch[i]];
                DestroyInstanceObject(inst.RootObject);
            }

            _equippedBySlot.Clear();
            RecomputeBodyHideMask();
        }

        /// <summary>Clears all worn clothing/gear slots while preserving Hair and Beard.</summary>
        public void ClearClothingSlots()
        {
            if (_equippedBySlot.Count == 0) return;

            _slotScratch.Clear();
            foreach (var slot in _equippedBySlot.Keys)
            {
                if (slot != ModularWardrobeSlot.Hair && slot != ModularWardrobeSlot.Beard)
                    _slotScratch.Add(slot);
            }

            if (_slotScratch.Count == 0) return;

            for (var i = 0; i < _slotScratch.Count; i++)
            {
                var slot = _slotScratch[i];
                var inst = _equippedBySlot[slot];
                _equippedBySlot.Remove(slot);
                DestroyInstanceObject(inst.RootObject);
            }

            RecomputeBodyHideMask();
        }

        private int BindAllGarmentRenderers(
            SkinnedMeshRenderer[] sourceRenderers,
            ModularGarmentDefinition definition,
            GameObject holder,
            EquippedGarmentInstance instance)
        {
            var missingTotal = 0;
            for (var i = 0; i < sourceRenderers.Length; i++)
            {
                var src = sourceRenderers[i];
                if (src == null || src.sharedMesh == null) continue;

                var child = new GameObject(src.name)
                {
                    layer = gameObject.layer
                };
                child.transform.SetParent(holder.transform, false);
                var dst = child.AddComponent<SkinnedMeshRenderer>();

                ModularBoneBinder.BindGarment(src, dst, _skeletonRoot, _boneMap, out var missing);
                missingTotal += missing;

                if (definition.MaterialOverride != null)
                    dst.sharedMaterial = definition.MaterialOverride;

                instance.Renderers.Add(dst);
            }

            return missingTotal;
        }

        private void RecomputeBodyHideMask()
        {
            var mask = BodyHideZone.None;
            foreach (var kv in _equippedBySlot)
            {
                var inst = kv.Value;
                if (inst.Definition == null) continue;
                if ((inst.Definition.HideWhenSevered & _severedZones) != 0) continue;
                mask |= inst.Definition.HideBodyZones;
            }

            _activeBodyHideMask = mask;
            PushBodyShaderProperties();
        }

        private void UpdateAllGarmentsVisibilityAndProps()
        {
            foreach (var kv in _equippedBySlot)
                UpdateSingleGarmentVisibilityAndProps(kv.Value);
        }

        private void UpdateSingleGarmentVisibilityAndProps(EquippedGarmentInstance instance)
        {
            if (instance == null || instance.Definition == null) return;

            var hiddenBySever = (instance.Definition.HideWhenSevered & _severedZones) != 0;
            if (instance.RootObject != null)
                instance.RootObject.SetActive(!hiddenBySever);

            if (hiddenBySever) return;

            _garmentPropBlock.Clear();
            _garmentPropBlock.SetColor(BaseColorId, instance.Tint);
            _garmentPropBlock.SetFloat(SeveredZoneMaskId, (float)(byte)_severedZones);
            _garmentPropBlock.SetFloat(BloodAmountId, _bloodAmount);
            _garmentPropBlock.SetFloat(InfectedProgressId, _infectedProgress * 0.35f);
            _garmentPropBlock.SetFloat(WetnessId, _wetness);

            for (var i = 0; i < instance.Renderers.Count; i++)
                instance.Renderers[i].SetPropertyBlock(_garmentPropBlock);
        }

        private static void DestroyInstanceObject(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying)
                Destroy(go);
            else
                DestroyImmediate(go);
        }
    }
}

