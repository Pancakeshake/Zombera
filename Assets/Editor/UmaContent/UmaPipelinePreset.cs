#if UNITY_EDITOR
// UmaPipelinePreset.cs
// One authorable routing choice for the Item Pipeline.
//
// WHY THIS EXISTS: the pipeline used to infer a build's category from the inbox FOLDER NAME and refuse
// anything it could not classify with certainty. That made the folder layout load-bearing - renaming a
// folder silently changed which branch of the stage DAG ran - and it meant the operator's actual intent
// was encoded in a path rather than stated anywhere. A preset moves that decision into an explicit,
// named object chosen per item, so the inbox can be flat and the choice is visible in the window.
//
// A PRESET CARRIES ROUTING ONLY: which family (clothing or weapon) and which category within it. Source
// race and target stage stay RUN-level in the window, because one run builds against one race and stops
// at one stage; putting them here would advertise a per-item variation the runner does not support.
//
// The category is validated against the SAME authorities the old folder-name rule used -
// UmaWardrobeSlotMap for clothing, UmaContentPipelineRegistry.WeaponCategories for weapons - so a preset
// cannot name a slot the race does not have. That was the one good property of the old design and it is
// kept, just moved from a folder name to an asset field.

using System;
using UnityEditor;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Editor
{
    /// <summary>
    ///     A named routing choice: which family an export belongs to and which category within it.
    ///     Selected per item in the Item Pipeline window instead of being read from the inbox layout.
    /// </summary>
    [CreateAssetMenu(fileName = "NewPreset", menuName = "Zombera/UMA Content/Pipeline Preset", order = 200)]
    public sealed class UmaPipelinePreset : ScriptableObject
    {
        [Tooltip("Shown in the window. Falls back to the asset name when empty.")]
        [SerializeField] private string _displayName = string.Empty;

        [Tooltip("Clothing builds a UMA slot + overlay + recipe. Weapon builds an equip prefab + WeaponData.")]
        [SerializeField] private UmaContentKind _kind = UmaContentKind.Clothing;

        [Tooltip("Clothing only. MUST be a wardrobe slot the race actually declares - 'Belt' is not one; " +
                 "the real name is 'Waist'.")]
        [SerializeField] private string _wardrobeSlot = "Chest";

        [Tooltip("Weapons only. Must be one of UmaContentPipelineRegistry.WeaponCategories.")]
        [SerializeField] private string _weaponCategory = string.Empty;

        public UmaContentKind Kind => _kind;

        public string WardrobeSlot => _wardrobeSlot;

        public string WeaponCategory => _weaponCategory;

        /// <summary>What the window shows for this preset.</summary>
        public string DisplayName => string.IsNullOrWhiteSpace(_displayName) ? name : _displayName;

        /// <summary>
        ///     The category a run is keyed on: a wardrobe slot for a garment (clothing or fitted), a weapon
        ///     category for a weapon. This is what the inbox folder name used to supply.
        /// </summary>
        public string Category => _kind == UmaContentKind.Weapon ? _weaponCategory : _wardrobeSlot;

        /// <summary>
        ///     True when the preset can actually route a build. A preset that names a slot the race does
        ///     not declare would produce a recipe that never equips, which is the exact failure the old
        ///     folder-name rule existed to prevent - so it is refused here too, and says why.
        /// </summary>
        public bool IsValid(out string reason)
        {
            // FittedGarment is the same family as Clothing, not a weapon: UmaEnsureFolderLayoutStage builds
            // Clothing/<slot>/<Item> for every Kind != Weapon, and the fitted run's Category is its wardrobe
            // slot. Validating it against the weapon categories is how a fitted preset became unroutable.
            if (_kind != UmaContentKind.Weapon)
            {
                if (UmaWardrobeSlotMap.IsUsableWardrobeSlot(_wardrobeSlot))
                {
                    reason = null;
                    return true;
                }

                reason = "'" + _wardrobeSlot + "' is not a usable wardrobe slot. Known slots are: "
                         + string.Join(", ", UmaWardrobeSlotMap.KnownWardrobeSlots)
                         + " ('" + UmaWardrobeSlotMap.NoneSlot + "' excluded - a recipe there never equips).";
                return false;
            }

            if (string.IsNullOrWhiteSpace(_weaponCategory))
            {
                reason = "no weapon category set.";
                return false;
            }

            var categories = UmaContentPipelineRegistry.WeaponCategories;
            for (var i = 0; i < categories.Count; i++)
            {
                if (string.Equals(categories[i], _weaponCategory, StringComparison.Ordinal))
                {
                    reason = null;
                    return true;
                }
            }

            reason = "'" + _weaponCategory + "' is not a weapon category. Known categories are: "
                     + string.Join(", ", categories) + ".";
            return false;
        }

#if UNITY_EDITOR
        /// <summary>Editor-only setter used by the preset creator. Keeps the fields private.</summary>
        public void Configure(string displayName, UmaContentKind kind, string wardrobeSlot,
            string weaponCategory)
        {
            _displayName = displayName ?? string.Empty;
            _kind = kind;
            _wardrobeSlot = wardrobeSlot ?? string.Empty;
            _weaponCategory = weaponCategory ?? string.Empty;
        }
#endif
    }
}
#endif
