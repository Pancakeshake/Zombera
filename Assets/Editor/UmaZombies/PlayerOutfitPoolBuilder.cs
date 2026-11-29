#if UNITY_EDITOR
// PlayerOutfitPoolBuilder.cs
// Bakes the player's random-outfit pool from ModularCharacterCatalog.

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.AI;
using Zombera.Characters.Modular;

namespace Zombera.Editor
{
    /// <summary>Builds <see cref="PlayerOutfitPool" /> from shipped modular garments.</summary>
    public static class PlayerOutfitPoolBuilder
    {
        public const string PoolFolder = "Assets/01_Game/03_Characters/Resources";
        public const string PoolPath = PoolFolder + "/PlayerOutfitPool.asset";

        [MenuItem("Zombera/Zombies/Rebuild Player Outfit Pool")]
        public static void RebuildFromMenu()
        {
            var entries = Rebuild();
            Debug.Log("[PlayerOutfitPoolBuilder] menu rebuild wrote " + entries.Count + " entries.");
        }

        public static List<PlayerOutfitPoolEntry> Rebuild()
        {
            var entries = new List<PlayerOutfitPoolEntry>();
            var catalog = ModularCharacterCatalog.LoadDefault();
            if (catalog == null)
            {
                Debug.LogWarning("[PlayerOutfitPoolBuilder] ModularCharacterCatalog not found; pool not rebuilt.");
                return entries;
            }

            var garments = catalog.Garments;
            for (var i = 0; i < garments.Count; i++)
                TryAddGarment(garments[i], entries);

            entries.Sort((left, right) => string.CompareOrdinal(left.recipeName, right.recipeName));
            WritePool(entries);
            return entries;
        }

        private static void TryAddGarment(ModularGarmentDefinition def, List<PlayerOutfitPoolEntry> entries)
        {
            if (def == null) return;
            if (def.Slot == ModularWardrobeSlot.Hair || def.Slot == ModularWardrobeSlot.Beard) return;
            if (WardrobeRecipeRules.IsDenied(def.GarmentId)) return;

            var races = BuildRaceList(def);
            if (races.Length == 0) return;

            entries.Add(new PlayerOutfitPoolEntry
            {
                recipeName = def.GarmentId,
                wardrobeSlot = ModularRigRules.ToLegacySlotName(def.Slot),
                races = races,
                hidesTorso = (def.HideBodyZones & BodyHideZone.Torso) != 0
            });
        }

        private static string[] BuildRaceList(ModularGarmentDefinition def)
        {
            var hasMale = def.MalePrefab != null;
            var hasFemale = def.FemalePrefab != null;
            if (hasMale && hasFemale) return new[] { "HumanMale", "HumanFemale" };
            if (hasMale) return new[] { "HumanMale" };
            if (hasFemale) return new[] { "HumanFemale" };
            return Array.Empty<string>();
        }

        private static void WritePool(List<PlayerOutfitPoolEntry> entries)
        {
            if (entries.Count == 0)
            {
                Debug.LogWarning("[PlayerOutfitPoolBuilder] no resolvable garments found; " + PoolPath + " left untouched.");
                return;
            }

            EnsurePoolFolder();

            var pool = AssetDatabase.LoadAssetAtPath<PlayerOutfitPool>(PoolPath);
            if (pool == null)
            {
                pool = ScriptableObject.CreateInstance<PlayerOutfitPool>();
                AssetDatabase.CreateAsset(pool, PoolPath);
            }

            pool.SetEntries(entries);
            EditorUtility.SetDirty(pool);
            AssetDatabase.SaveAssetIfDirty(pool);
        }

        private static void EnsurePoolFolder()
        {
            if (AssetDatabase.IsValidFolder(PoolFolder)) return;

            var parent = PoolFolder.Substring(0, PoolFolder.LastIndexOf('/'));
            var leaf = PoolFolder.Substring(PoolFolder.LastIndexOf('/') + 1);
            if (!AssetDatabase.IsValidFolder(parent))
            {
                AssetDatabase.CreateFolder(
                    parent.Substring(0, parent.LastIndexOf('/')),
                    parent.Substring(parent.LastIndexOf('/') + 1));
            }

            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
#endif
