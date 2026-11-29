// ModularCharacterRig.Appearance.cs
// Drives BlendShape morphs across body parts, stumps, and worn garments, plus per-character shader tint/state
// and direct compatibility with CharacterAppearanceProfile JSON payloads.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Characters.Modular
{
    public sealed partial class ModularCharacterRig
    {
        private readonly Dictionary<string, float> _morphWeights =
            new Dictionary<string, float>(16, StringComparer.OrdinalIgnoreCase);

        private Color _skinColor = Color.white;
        private Color _hairColor = new Color(0.28f, 0.19f, 0.12f, 1f);
        private Color _eyeColor = new Color(0.25f, 0.45f, 0.65f, 1f);
        private float _heightScale = 1f;
        private float _bloodAmount;
        private float _infectedProgress;
        private float _wetness;

        public Color SkinColor => _skinColor;
        public Color HairColor => _hairColor;
        public Color EyeColor => _eyeColor;
        public float HeightScale => _heightScale;
        public float BloodAmount => _bloodAmount;
        public float InfectedProgress => _infectedProgress;

        /// <summary>
        ///     Applies an existing pure-JSON <see cref="CharacterAppearanceProfile"/> directly onto this rig
        ///     without changing save or co-op payload schemas.
        /// </summary>
        public void ApplyProfile(
            CharacterAppearanceProfile profile,
            ModularCharacterCatalog catalog = null,
            bool clearExistingWardrobe = false)
        {
            EnsureInitialized();
            if (profile == null) return;

            SetSkinColor(profile.skinColor);
            SetHairColor(profile.hairColor);
            SetEyeColor(profile.eyeColor);
            ApplyProfileBodyValues(profile.bodyValues);

            if (clearExistingWardrobe)
                ClearAllGarments();

            var resolvedCatalog = catalog != null ? catalog : ModularCharacterCatalog.LoadDefault();
            if (resolvedCatalog != null && profile.wardrobeSelection != null)
                ApplyProfileWardrobe(profile.wardrobeSelection, resolvedCatalog, _hairColor);
        }

        /// <summary>Captures the rig's current gender, morphs, colors, and wardrobe into a save-compatible profile.</summary>
        public CharacterAppearanceProfile CaptureProfile()
        {
            EnsureInitialized();
            var profile = CharacterAppearanceProfile.CreateDefault();
            profile.raceName = ModularRigRules.GetCanonicalRaceName(_gender);
            profile.skinColor = _skinColor;
            profile.hairColor = _hairColor;
            profile.eyeColor = _eyeColor;

            profile.bodyValues.Clear();
            profile.bodyValues.Add(new CharacterDnaEntry("height", GetHeightDna01()));
            for (var i = 0; i < ModularRigRules.CuratedMorphNames.Length; i++)
            {
                var morphName = ModularRigRules.CuratedMorphNames[i];
                profile.bodyValues.Add(new CharacterDnaEntry(morphName, GetMorphDna01(morphName)));
            }

            profile.wardrobeSelection.entries.Clear();
            foreach (var kv in _equippedBySlot)
            {
                if (kv.Value?.Definition == null) continue;
                profile.wardrobeSelection.SetRecipe(
                    ModularRigRules.ToLegacySlotName(kv.Key),
                    kv.Value.Definition.GarmentId);
            }

            profile.Sanitize();
            return profile;
        }

        public float GetHeightDna01()
        {
            return ModularRigRules.HeightScaleToDna01(_heightScale);
        }

        public float GetMorphDna01(string dnaName)
        {
            if (string.IsNullOrWhiteSpace(dnaName)) return 0.5f;
            if (string.Equals(dnaName, "height", StringComparison.OrdinalIgnoreCase))
                return GetHeightDna01();

            return ModularRigRules.BlendShapeWeightToDna01(GetMorphWeight(dnaName));
        }

        /// <summary>Sets a BlendShape morph by normalized DNA value (0..1, 0.5 = neutral).</summary>
        public void SetMorphFromDna01(string dnaName, float normalized01)
        {
            if (string.IsNullOrWhiteSpace(dnaName)) return;

            if (string.Equals(dnaName, "height", StringComparison.OrdinalIgnoreCase))
            {
                SetHeightScale(ModularRigRules.HeightDna01ToScale(normalized01));
                return;
            }

            var weight = ModularRigRules.Dna01ToBlendShapeWeight(normalized01);
            SetMorphWeight(dnaName, weight);
        }

        /// <summary>Sets a BlendShape morph directly in Unity's 0..100 weight range.</summary>
        public void SetMorphWeight(string morphName, float weight0To100)
        {
            EnsureInitialized();
            if (string.IsNullOrWhiteSpace(morphName)) return;

            var clamped = Mathf.Clamp(weight0To100, 0f, 100f);
            _morphWeights[morphName] = clamped;

            ApplyMorphToList(_allBodyParts, morphName, clamped);
            ApplyMorphToList(_allStumps, morphName, clamped);

            foreach (var kv in _equippedBySlot)
                ApplyMorphToList(kv.Value.Renderers, morphName, clamped);
        }

        public float GetMorphWeight(string morphName)
        {
            if (string.IsNullOrWhiteSpace(morphName)) return 0f;
            return _morphWeights.TryGetValue(morphName, out var val) ? val : 0f;
        }

        public void ResetAllMorphs()
        {
            EnsureInitialized();
            _morphWeights.Clear();
            SetHeightScale(1f);

            for (var i = 0; i < ModularRigRules.CuratedMorphNames.Length; i++)
            {
                var name = ModularRigRules.CuratedMorphNames[i];
                ApplyMorphToList(_allBodyParts, name, 0f);
                ApplyMorphToList(_allStumps, name, 0f);
                foreach (var kv in _equippedBySlot)
                    ApplyMorphToList(kv.Value.Renderers, name, 0f);
            }
        }

        public void SetHeightScale(float uniformScale)
        {
            _heightScale = Mathf.Clamp(uniformScale, ModularRigRules.MinHeightScale, ModularRigRules.MaxHeightScale);
            transform.localScale = new Vector3(_heightScale, _heightScale, _heightScale);
        }

        public void SetSkinColor(Color color)
        {
            EnsureInitialized();
            color.a = 1f;
            _skinColor = color;
            PushBodyShaderProperties();
        }

        public void SetHairColor(Color color)
        {
            EnsureInitialized();
            color.a = 1f;
            _hairColor = color;
            SetSlotTint(ModularWardrobeSlot.Hair, _hairColor);
            SetSlotTint(ModularWardrobeSlot.Beard, _hairColor);
        }

        public void SetEyeColor(Color color)
        {
            EnsureInitialized();
            color.a = 1f;
            _eyeColor = color;
            PushBodyShaderProperties();
        }

        public void SetBloodAmount(float amount01)
        {
            EnsureInitialized();
            _bloodAmount = Mathf.Clamp01(amount01);
            PushBodyShaderProperties();
            UpdateAllGarmentsVisibilityAndProps();
        }

        public void SetInfectedProgress(float progress01)
        {
            EnsureInitialized();
            _infectedProgress = Mathf.Clamp01(progress01);
            PushBodyShaderProperties();
            UpdateAllGarmentsVisibilityAndProps();
        }

        public void SetWetness(float wetness01)
        {
            EnsureInitialized();
            _wetness = Mathf.Clamp01(wetness01);
            PushBodyShaderProperties();
            UpdateAllGarmentsVisibilityAndProps();
        }

        private void ApplyProfileBodyValues(List<CharacterDnaEntry> entries)
        {
            if (entries == null) return;

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.dnaName)) continue;
                SetMorphFromDna01(entry.dnaName, entry.dnaValue);
            }
        }

        private void ApplyProfileWardrobe(
            CharacterWardrobeSelection selection,
            ModularCharacterCatalog catalog,
            Color hairColor)
        {
            if (selection.entries == null) return;

            for (var i = 0; i < selection.entries.Count; i++)
            {
                var entry = selection.entries[i];
                if (string.IsNullOrWhiteSpace(entry.recipeName))
                {
                    if (ModularRigRules.TryParseWardrobeSlot(entry.slotName, out var clearSlot))
                        UnequipSlot(clearSlot);
                    continue;
                }

                if (!catalog.TryResolveGarment(entry.recipeName, out var def)) continue;

                Color? tint = (def.Slot == ModularWardrobeSlot.Hair || def.Slot == ModularWardrobeSlot.Beard)
                    ? hairColor
                    : null;
                EquipGarment(def, tint);
            }
        }

        private void ApplyActiveMorphsToRenderers(List<SkinnedMeshRenderer> renderers)
        {
            if (renderers == null || _morphWeights.Count == 0) return;

            foreach (var kv in _morphWeights)
                ApplyMorphToList(renderers, kv.Key, kv.Value);
        }

        private static void ApplyMorphToList(List<SkinnedMeshRenderer> renderers, string morphName, float weight)
        {
            if (renderers == null) return;

            for (var i = 0; i < renderers.Count; i++)
            {
                var smr = renderers[i];
                if (smr == null || smr.sharedMesh == null) continue;

                var idx = smr.sharedMesh.GetBlendShapeIndex(morphName);
                if (idx >= 0)
                    smr.SetBlendShapeWeight(idx, weight);
            }
        }

        private void PushBodyShaderProperties()
        {
            if (_bodyPropBlock == null) _bodyPropBlock = new MaterialPropertyBlock();
            if (_eyePropBlock == null) _eyePropBlock = new MaterialPropertyBlock();
            if (_mouthPropBlock == null) _mouthPropBlock = new MaterialPropertyBlock();

            _bodyPropBlock.Clear();
            _bodyPropBlock.SetColor(BaseColorId, _skinColor);
            _bodyPropBlock.SetFloat(BodyHideMaskId, (float)(uint)_activeBodyHideMask);
            _bodyPropBlock.SetFloat(SeveredZoneMaskId, 0f);
            _bodyPropBlock.SetFloat(BloodAmountId, _bloodAmount);
            _bodyPropBlock.SetFloat(InfectedProgressId, _infectedProgress);
            _bodyPropBlock.SetFloat(WetnessId, _wetness);

            // Subtle eye tint keeps sclera natural bright white while shifting iris hue cleanly.
            var eyeTint = Color.Lerp(Color.white, _eyeColor, 0.45f);
            eyeTint.a = 1f;
            _eyePropBlock.Clear();
            _eyePropBlock.SetColor(BaseColorId, eyeTint);
            _eyePropBlock.SetFloat(BodyHideMaskId, 0f);
            _eyePropBlock.SetFloat(SeveredZoneMaskId, 0f);
            _eyePropBlock.SetFloat(BloodAmountId, _bloodAmount * 0.25f);
            _eyePropBlock.SetFloat(InfectedProgressId, _infectedProgress * 0.55f);
            _eyePropBlock.SetFloat(WetnessId, Mathf.Max(0.55f, _wetness));

            _mouthPropBlock.Clear();
            _mouthPropBlock.SetColor(BaseColorId, Color.white);
            _mouthPropBlock.SetFloat(BodyHideMaskId, 0f);
            _mouthPropBlock.SetFloat(SeveredZoneMaskId, 0f);
            _mouthPropBlock.SetFloat(BloodAmountId, _bloodAmount);
            _mouthPropBlock.SetFloat(InfectedProgressId, _infectedProgress);
            _mouthPropBlock.SetFloat(WetnessId, Mathf.Max(0.45f, _wetness));

            for (var i = 0; i < _allBodyParts.Count; i++)
            {
                var part = _allBodyParts[i];
                if (part == null) continue;
                if (part == _bodyHead && part.sharedMesh != null && part.sharedMesh.subMeshCount >= 3)
                {
                    part.SetPropertyBlock(_bodyPropBlock, 0);
                    part.SetPropertyBlock(_eyePropBlock, 1);
                    part.SetPropertyBlock(_mouthPropBlock, 2);
                }
                else
                {
                    part.SetPropertyBlock(_bodyPropBlock);
                }
            }
        }
    }
}
