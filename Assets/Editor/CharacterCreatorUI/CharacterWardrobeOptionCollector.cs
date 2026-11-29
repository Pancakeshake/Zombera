#region

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Characters.Modular;
using Zombera.UI.Menus.CharacterCreation;

#endregion

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Populates <see cref="CharacterAppearanceCatalog" /> Hair and Beard options from
    ///     <see cref="ModularCharacterCatalog" />.
    /// </summary>
    public static class CharacterWardrobeOptionCollector
    {
        private const string CatalogPath = "Assets/02_Shared/ScriptableObjects/CharacterAppearanceCatalog.asset";
        private const string ResourcesCatalogPath = "Assets/Resources/CharacterAppearanceCatalog.asset";

        [MenuItem("Tools/Zombera/Modular Rig/Refresh Character Creator Hair Options")]
        public static void Collect()
        {
            var full = Path.GetFullPath(CatalogPath);
            var catalog = AssetDatabase.LoadAssetAtPath<CharacterAppearanceCatalog>(CatalogPath);
            if (catalog == null)
                throw new FileNotFoundException("No appearance catalog at '" + full + "'.", full);

            var modularCatalog = ModularCharacterCatalog.LoadDefault();
            if (modularCatalog == null)
            {
                Debug.LogWarning("[CharacterWardrobeOptionCollector] ModularCharacterCatalog not found in Resources.");
                return;
            }

            var options = new List<CharacterWardrobeOption>();
            AppendSlotOptions(modularCatalog, ModularWardrobeSlot.Hair, "Hair", options);
            AppendSlotOptions(modularCatalog, ModularWardrobeSlot.Beard, "Beard", options);

            if (options.Count == 0)
            {
                Debug.LogWarning("[CharacterWardrobeOptionCollector] No Hair/Beard modular garments found; catalog left unchanged.");
                return;
            }

            options.Sort(Compare);
            catalog.wardrobeOptions = options;
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssetIfDirty(catalog);

            var resCatalog = AssetDatabase.LoadAssetAtPath<CharacterAppearanceCatalog>(ResourcesCatalogPath);
            if (resCatalog != null && resCatalog != catalog)
            {
                resCatalog.wardrobeOptions = new List<CharacterWardrobeOption>(options);
                EditorUtility.SetDirty(resCatalog);
                AssetDatabase.SaveAssetIfDirty(resCatalog);
            }

            Debug.Log($"[CharacterWardrobeOptionCollector] Wrote {options.Count} modular Hair/Beard option(s).");
        }

        private static void AppendSlotOptions(
            ModularCharacterCatalog modularCatalog,
            ModularWardrobeSlot slot,
            string slotName,
            List<CharacterWardrobeOption> destination)
        {
            var defs = new List<ModularGarmentDefinition>(16);
            modularCatalog.GetGarmentsForSlot(slot, defs);

            for (var i = 0; i < defs.Count; i++)
            {
                var def = defs[i];
                if (def == null) continue;

                var displayName = def.GarmentId.Replace("_", " ");
                if (def.MalePrefab != null)
                {
                    destination.Add(new CharacterWardrobeOption
                    {
                        recipeName = def.GarmentId,
                        displayName = displayName,
                        slotName = slotName,
                        raceTag = "HumanMale"
                    });
                }

                if (def.FemalePrefab != null)
                {
                    destination.Add(new CharacterWardrobeOption
                    {
                        recipeName = def.GarmentId,
                        displayName = displayName,
                        slotName = slotName,
                        raceTag = "HumanFemale"
                    });
                }
            }
        }

        private static int Compare(CharacterWardrobeOption a, CharacterWardrobeOption b)
        {
            var bySlot = string.Compare(a.slotName, b.slotName, StringComparison.OrdinalIgnoreCase);
            if (bySlot != 0) return bySlot;
            var byRace = string.Compare(a.raceTag, b.raceTag, StringComparison.OrdinalIgnoreCase);
            if (byRace != 0) return byRace;
            return string.Compare(a.displayName, b.displayName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
