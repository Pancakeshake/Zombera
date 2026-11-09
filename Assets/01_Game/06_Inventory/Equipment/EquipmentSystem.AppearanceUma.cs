#region

using System;
using System.Collections.Generic;
using UMA;
using UMA.CharacterSystem;
using UnityEngine;
using Zombera.Core;
using Zombera.UI.Menus.CharacterCreation;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace Zombera.Inventory
{
    public sealed partial class EquipmentSystem
    {
        private readonly EquipmentWardrobeLedger _wardrobeLedger = new();
        private readonly List<string> _wornSlots = new(8);
        private readonly List<string> _claimedSlots = new(8);
        private static readonly HashSet<string> _warnedMissingRaceRecipes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private void SyncEquipmentAppearanceFromEquipment(bool rebuildCharacter = true)
        {
            if (!syncEquipmentAppearanceFromEquipment) return;
            if (!TryResolveAvatar(out var avatar)) return;

            var changed = ApplyEquippedWardrobeEntries(avatar);
            changed |= ReleaseUnwornSlots(avatar);

            TryRebuildAvatarIfNeeded(avatar, changed, rebuildCharacter);
        }

        private bool TryResolveAvatar(out DynamicCharacterAvatar avatar)
        {
            avatar = _cachedAvatar != null ? _cachedAvatar : GetComponentInChildren<DynamicCharacterAvatar>();
            return avatar != null;
        }

        private bool ApplyEquippedWardrobeEntries(DynamicCharacterAvatar avatar)
        {
            _wornSlots.Clear();
            var changed = false;

            foreach (var binding in equippedItems)
            {
                if (binding.item == null) continue;
                if (!TryResolveWardrobeWrite(avatar, binding, out var slotName, out var recipeName)) continue;

                _wornSlots.Add(slotName);
                changed |= WriteWorn(avatar, slotName, recipeName);
            }

            return changed;
        }

        private static bool TryResolveWardrobeWrite(
            DynamicCharacterAvatar avatar,
            EquipmentSlotBinding binding,
            out string slotName,
            out string recipeName)
        {
            var overrideSlot = binding.item.appearanceWardrobeSlotOverride;
            var recipeAsset = binding.item.appearanceWardrobeRecipe as UMAWardrobeRecipe;
            if (recipeAsset != null)
            {
                recipeName = ResolveRaceRecipe(avatar, recipeAsset.name);
                slotName = string.IsNullOrEmpty(overrideSlot) ? recipeAsset.wardrobeSlot : overrideSlot;
                return !string.IsNullOrEmpty(slotName);
            }

            recipeName = ResolveRaceRecipe(avatar, binding.item.appearanceWardrobeRecipeName);
            slotName = string.IsNullOrEmpty(overrideSlot) ? UmaWardrobeSlotMap.MapForEquipmentSync(binding.slot) : overrideSlot;
            return !string.IsNullOrEmpty(recipeName) && !string.IsNullOrEmpty(slotName);
        }

        private static string ResolveRaceRecipe(DynamicCharacterAvatar avatar, string recipeName)
        {
            if (avatar == null) return recipeName;

            var race = avatar.activeRace;
            var raceName = race != null ? race.name : null;
            var resolved = GarmentPairRules.RecipeForRace(recipeName, raceName, WardrobeRecipeExists);
            if (!string.Equals(resolved, recipeName, StringComparison.OrdinalIgnoreCase)) return resolved;

            WarnIfRaceRecipeMissing(recipeName, raceName);
            return recipeName;
        }

        private static void WarnIfRaceRecipeMissing(string recipeName, string raceName)
        {
            if (raceName == null || string.IsNullOrEmpty(recipeName)) return;

            var wantsFemale = GarmentPairRules.RaceSuffix(raceName) == "_F";
            var isMaleRecipe = recipeName.EndsWith("_M_Recipe", StringComparison.OrdinalIgnoreCase);
            var isFemaleRecipe = recipeName.EndsWith("_F_Recipe", StringComparison.OrdinalIgnoreCase);
            if ((!isMaleRecipe && !isFemaleRecipe) ||
                (wantsFemale && isFemaleRecipe) ||
                (!wantsFemale && isMaleRecipe))
            {
                return;
            }

            if (!_warnedMissingRaceRecipes.Add(recipeName)) return;

            var suffixLength = "_M_Recipe".Length;
            var missing = recipeName.Substring(0, recipeName.Length - suffixLength) +
                          GarmentPairRules.RaceSuffix(raceName) + "_Recipe";
            Debug.LogWarning("[EquipmentSystem] Race '" + raceName + "' wants wardrobe recipe '" +
                             missing + "' for '" + recipeName + "', but it was not found; keeping the original.");
        }

        private static bool WardrobeRecipeExists(string recipeName)
        {
            var indexer = UMAAssetIndexer.Instance;
            return indexer != null && indexer.GetAsset<UMAWardrobeRecipe>(recipeName) != null;
        }

        private bool WriteWorn(DynamicCharacterAvatar avatar, string slotName, string recipeName)
        {
            var current = CurrentRecipe(avatar, slotName);
            _wardrobeLedger.Record(slotName, current, recipeName);
            if (current == recipeName) return false;

            avatar.SetSlot(slotName, recipeName);
            return true;
        }

        private bool ReleaseUnwornSlots(DynamicCharacterAvatar avatar)
        {
            var changed = false;
            _wardrobeLedger.CopySlots(_claimedSlots);

            foreach (var slotName in _claimedSlots)
            {
                if (_wornSlots.Contains(slotName)) continue;
                if (!_wardrobeLedger.TryRelease(slotName, CurrentRecipe(avatar, slotName), out var restore)) continue;

                if (string.IsNullOrEmpty(restore))
                    avatar.ClearSlot(slotName);
                else
                    avatar.SetSlot(slotName, restore);
                changed = true;
            }

            return changed;
        }

        private static string CurrentRecipe(DynamicCharacterAvatar avatar, string slotName)
        {
            return avatar.WardrobeRecipes.TryGetValue(slotName, out var recipe) && recipe != null
                ? recipe.name
                : string.Empty;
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

            foreach (var slotName in slots)
            {
                if (!_wardrobeLedger.TryGetUnderlying(slotName, selection.GetRecipe(slotName), out var underlying)) continue;

                selection.SetRecipe(slotName, underlying);
            }
        }

        private void TryRebuildAvatarIfNeeded(DynamicCharacterAvatar avatar, bool changed, bool rebuildCharacter)
        {
            if (!changed || !rebuildCharacter || avatar == null || avatar.umaData == null) return;

            // Resolve UMA library references at runtime instead of relying on serialized cross-scene links.
            UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
            UmaAnimationControllerUtility.EnsureAnimationController(avatar);

            if (!Application.isPlaying)
            {
                // Keep editor guard semantics to avoid recursive rebuild loops.
                if (_isRebuilding) return;

#if UNITY_EDITOR
                if (!IsSafeToBuildAvatarInEditor(avatar))
                    return;
#endif

                _isRebuilding = true;

#if UNITY_EDITOR
                var originalRecreateAnimatorOnRaceChange = avatar.RecreateAnimatorOnRaceChange;
#endif

                try
                {
                    // In edit mode, avoid UMA's animator recreation path that can destroy Animator
                    // components in unsafe contexts during SetAnimatorController.
#if UNITY_EDITOR
                    avatar.RecreateAnimatorOnRaceChange = false;
#endif
                    avatar.BuildCharacter();
                }
                catch (Exception exception)
                {
                    Debug.LogWarning(
                        $"[EquipmentSystem] Editor UMA rebuild failed for '{name}'. " +
                        "BuildCharacter can fail in SetAnimatorController when editor-time animator recreation runs on asset contexts. " +
                        $"Details: {exception.Message}",
                        this);
                }
                finally
                {
#if UNITY_EDITOR
                    avatar.RecreateAnimatorOnRaceChange = originalRecreateAnimatorOnRaceChange;
#endif
                    _isRebuilding = false;
                }

                return;
            }

            avatar.BuildCharacter();
        }

#if UNITY_EDITOR
        private static bool IsSafeToBuildAvatarInEditor(DynamicCharacterAvatar avatar)
        {
            if (avatar == null) return false;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return false;

            var avatarObject = avatar.gameObject;
            if (avatarObject == null) return false;

            if (!avatarObject.scene.IsValid() || !avatarObject.scene.isLoaded) return false;

            // Never run editor rebuilds on persistent assets/prefab assets where UMA may attempt destructive animator mutations.
            if (EditorUtility.IsPersistent(avatarObject) || PrefabUtility.IsPartOfPrefabAsset(avatarObject))
                return false;

            return true;
        }
#endif

        // The EquipmentSlot -> UMA wardrobe slot mapping now lives in UmaWardrobeSlotMap so the runtime and
        // the editor authoring tools cannot drift apart again. The previous private copy here mapped
        // EquipmentSlot.Belt to "Belt", which is not a wardrobe slot on either playable race ("Waist" is),
        // so every belt item equipped into a slot that does not exist.
    }
}
