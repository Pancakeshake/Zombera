#if UNITY_EDITOR
// UmaPipelinePresetLibrary.cs
// Where the presets live, and how the default set is created.
//
// The default set is GENERATED FROM THE REGISTRY'S OWN VOCABULARY rather than hand-listed, so a race
// that gains a wardrobe slot or a new weapon category cannot leave the preset list behind. That is the
// same reason the window reads its stage order from DescribePipeline instead of hard-coding it.

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Editor
{
    /// <summary>Loads the authorable presets and can create the default set from the registry.</summary>
    public static class UmaPipelinePresetLibrary
    {
        /// <summary>
        ///     Presets are authoring config, not shipped content. They sit beside the other project
        ///     ScriptableObjects so they are findable, and nothing references them at runtime, so the
        ///     build does not carry them.
        /// </summary>
        public const string PresetFolder = "Assets/02_Shared/ScriptableObjects/UmaContentPresets";

        /// <summary>Every preset asset, ordered by display name. Never null.</summary>
        public static List<UmaPipelinePreset> LoadAll()
        {
            var results = new List<UmaPipelinePreset>();
            if (!AssetDatabase.IsValidFolder(PresetFolder))
                return results;

            var guids = AssetDatabase.FindAssets("t:UmaPipelinePreset", new[] { PresetFolder });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var preset = AssetDatabase.LoadAssetAtPath<UmaPipelinePreset>(path);
                if (preset != null)
                    results.Add(preset);
            }

            results.Sort((a, b) => string.CompareOrdinal(a.DisplayName, b.DisplayName));
            return results;
        }

        /// <summary>
        ///     Creates one preset per usable wardrobe slot and per weapon category, skipping any that
        ///     already exist by asset path. Idempotent: running it twice creates nothing the second time.
        /// </summary>
        public static string CreateDefaults()
        {
            UmaFolderUtility.EnsureFolder(PresetFolder);

            var created = new List<string>();
            var existing = 0;

            for (var i = 0; i < UmaWardrobeSlotMap.KnownWardrobeSlots.Count; i++)
            {
                var slot = UmaWardrobeSlotMap.KnownWardrobeSlots[i];
                if (!UmaWardrobeSlotMap.IsUsableWardrobeSlot(slot))
                    continue;

                var name = "Clothing_" + slot;
                if (CreateIfAbsent(name, slot, UmaContentKind.Clothing, slot, string.Empty))
                    created.Add(name);
                else
                    existing++;
            }

            var categories = UmaContentPipelineRegistry.WeaponCategories;
            for (var i = 0; i < categories.Count; i++)
            {
                var category = categories[i];
                var name = "Weapon_" + category;
                if (CreateIfAbsent(name, category, UmaContentKind.Weapon, string.Empty, category))
                    created.Add(name);
                else
                    existing++;
            }

            // CreateIfAbsent writes each new preset with CreateAsset; there is no in-memory object to flush.
            AssetDatabase.Refresh();

            return "presets: created=" + created.Count + " alreadyPresent=" + existing
                   + (created.Count > 0 ? " (" + string.Join(", ", created) + ")" : string.Empty);
        }

        private static bool CreateIfAbsent(string assetName, string displayName, UmaContentKind kind,
            string wardrobeSlot, string weaponCategory)
        {
            var path = PresetFolder + "/" + Sanitize(assetName) + ".asset";
            if (AssetDatabase.LoadAssetAtPath<UmaPipelinePreset>(path) != null)
                return false;

            var preset = ScriptableObject.CreateInstance<UmaPipelinePreset>();
            preset.Configure(displayName, kind, wardrobeSlot, weaponCategory);
            AssetDatabase.CreateAsset(preset, path);
            return true;
        }

        /// <summary>Wardrobe slot names are plain, but a weapon category could carry a path character.</summary>
        private static string Sanitize(string value)
        {
            var invalid = new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' };
            var result = value;
            for (var i = 0; i < invalid.Length; i++)
                result = result.Replace(invalid[i], '_');
            return result;
        }
    }
}
#endif
