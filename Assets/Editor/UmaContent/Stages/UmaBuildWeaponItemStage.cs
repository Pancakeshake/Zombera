#if UNITY_EDITOR
// UmaBuildWeaponItemStage.cs
// Builds the ItemDefinition + WeaponData for a weapon, and the equip prefab they point at.
//
// WEAPONS GET NO UMA ASSETS. That is not an omission. EquipmentSystem.Sockets resolves a weapon's socket
// through the humanoid Avatar (Animator.GetBoneTransform) or a named transform, and RebuildEquippedVisuals
// deliberately SKIPS the hand slots because WeaponSystem owns holster/hand placement. So the wardrobe
// path - slot, overlay, recipe - is the wrong mechanism for a weapon; a socket prefab plus WeaponData is
// the right one.
//
// The equip prefab is a NESTED PREFAB INSTANCE of the imported model, which is the "Wrapper" shape the
// project already uses (Wrapper_T-Shirt1.prefab, Katana_Wrapper.prefab). Nesting rather than copying keeps
// the model the single source of geometry: re-importing the FBX updates every equip prefab.

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Combat;
using Zombera.Data;
using Zombera.Inventory;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>Builds the item-side assets for a weapon. Creates no UMA content.</summary>
    public sealed class UmaBuildWeaponItemStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.BuildWeaponItem;

        public void Execute(UmaContentContext context)
        {
            context.Section("BuildWeaponItem");

            if (!UmaContentPipelineRegistry.IsWeaponCategory(context.Category, out var reason))
            {
                context.Fail("weapon category '" + context.Category + "' " + reason);
                return;
            }

            var category = (WeaponCategory)System.Enum.Parse(typeof(WeaponCategory), context.Category);

            var dataFolder = context.ItemFolder + "/Data";
            UmaFolderUtility.EnsureFolder(dataFolder);

            var equipPrefab = EnsureEquipPrefab(context);
            var weapon = EnsureWeaponData(dataFolder, context, category);
            var item = EnsureItemDefinition(dataFolder, context, weapon, equipPrefab);

            UmaScopedSave.Save(context, weapon, item);

            context.Item = item;

            context.Line("item=" + AssetDatabase.GetAssetPath(item) + " itemId=" + item.itemId);
            context.Line("weaponData=" + AssetDatabase.GetAssetPath(weapon) +
                         " category=" + weapon.weaponCategory);
            context.Line("equipPrefab=" + (equipPrefab != null ? AssetDatabase.GetAssetPath(equipPrefab) : "(none)"));
        }

        /// <summary>
        ///     Saves a prefab at the item root that nests the imported model. This is what
        ///     <c>ItemDefinition.equippedVisualPrefab</c> points at, and what EquipmentSystem instantiates at
        ///     the resolved socket.
        /// </summary>
        private static GameObject EnsureEquipPrefab(UmaContentContext context)
        {
            var prefabPath = context.ItemFolder + "/" + context.ItemName + ".prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(context.ModelAssetPath);
            if (model == null)
            {
                if (existing != null)
                    return existing;

                context.Line("WARNING model prefab missing; equip prefab not created.");
                return null;
            }

            if (existing != null)
            {
                var nested = NestedModelPaths(prefabPath);
                if (ContainsPath(nested, context.ModelAssetPath))
                    return existing;

                if (nested.Count == 0)
                {
                    // NOT A WRAPPER THIS STAGE BUILT. The shipped Katana prefab is hand-authored, with its own
                    // children and no nested model, so nothing here can tell what it draws. Left for a person
                    // rather than overwritten - and Verify reports that it does not follow this run's model.
                    context.Line("equip prefab nests no model; left as authored (Verify reports the mismatch).");
                    return existing;
                }

                // A NESTED INSTANCE FOLLOWS ITS MODEL BY GUID, not by path. When the artist re-ingests under a
                // new name (Katana_v2.fbx) the old prefab keeps drawing the OLD geometry while the path, the
                // prefab and the item's reference all still look right. Overwrite it at the SAME path - not
                // delete-then-create - so the prefab keeps its GUID.
                context.Line("equip prefab nests '" + nested[0] + "', not this run's model '" +
                             context.ModelAssetPath + "' - replacing it");
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            instance.name = context.ItemName;
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            try
            {
                var saved = PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
                context.Line("created equip prefab (nested model instance)");
                return saved;
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        /// <summary>
        ///     The model/prefab assets an equip prefab pulls in, as project paths. A nested prefab instance
        ///     references its source asset, so this is how a re-ingest that renamed the FBX becomes visible:
        ///     the prefab still lists the OLD model. Empty for a hand-authored prefab, which nests nothing.
        /// </summary>
        internal static List<string> NestedModelPaths(string prefabPath)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(prefabPath))
                return found;

            var dependencies = AssetDatabase.GetDependencies(prefabPath, false);
            for (var i = 0; i < dependencies.Length; i++)
            {
                var path = dependencies[i];
                if (string.IsNullOrEmpty(path) ||
                    string.Equals(path, prefabPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                var type = AssetDatabase.GetMainAssetTypeAtPath(path);
                if (type != null && typeof(GameObject).IsAssignableFrom(type))
                    found.Add(path);
            }

            return found;
        }

        /// <summary>True when <paramref name="paths" /> contains <paramref name="path" />, ignoring case.</summary>
        internal static bool ContainsPath(IReadOnlyList<string> paths, string path)
        {
            if (paths == null || string.IsNullOrEmpty(path))
                return false;

            for (var i = 0; i < paths.Count; i++)
            {
                if (string.Equals(paths[i], path, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static WeaponData EnsureWeaponData(
            string dataFolder,
            UmaContentContext context,
            WeaponCategory category)
        {
            var path = dataFolder + "/" + context.ItemName + "_WeaponData.asset";
            var weapon = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
            if (weapon == null)
            {
                weapon = ScriptableObject.CreateInstance<WeaponData>();
                AssetDatabase.CreateAsset(weapon, path);
            }

            weapon.weaponId = UmaContentPipelineRegistry.BuildWeaponDataId(context.ItemName);
            weapon.displayName = context.ItemName;
            weapon.weaponCategory = category;

            // Damage, range, rate, magazine and reload keep their serialized defaults. The pipeline wires
            // assets; it does not invent balance numbers.
            EditorUtility.SetDirty(weapon);
            return weapon;
        }

        private static ItemDefinition EnsureItemDefinition(
            string dataFolder,
            UmaContentContext context,
            WeaponData weapon,
            GameObject equipPrefab)
        {
            var path = dataFolder + "/" + context.ItemName + ".asset";
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
            var created = false;
            if (item == null)
            {
                item = ScriptableObject.CreateInstance<ItemDefinition>();
                AssetDatabase.CreateAsset(item, path);
                created = true;
            }

            item.itemId = UmaContentPipelineRegistry.BuildWeaponItemId(context.ItemName);
            item.displayName = context.ItemName;
            item.itemType = ItemType.Weapon;
            item.weight = 1f;
            item.stackable = false;
            item.maxStack = 1;
            // New items only: a rebuild must keep a price someone has set.
            if (created) item.economyValue = ItemDefinition.DefaultEconomyValue;

            item.equippedWeaponData = weapon;
            item.equippedVisualPrefab = equipPrefab;

            // THE ACTIVE WEAPON HAND IS RightHand. This said PrimaryWeapon, which is an ALIAS OF LeftHand
            // (both are enum value 0), so every weapon the pipeline built equipped into the off hand while
            // every consumer - ResolveDefaultEquipSlot, WeaponSystem's hand socket, the hand the muzzle and
            // the firearm animations assume - looked in RightHand and found nothing.
            //
            // enforceSpecificEquipSlot stays FALSE. True rewrites any requested slot to the forced one, which
            // makes holstering impossible by construction; the item still DEFAULTS to the right hand without
            // it, because ResolveDefaultEquipSlot falls through to RightHand for anything weapon-shaped.
            item.enforceSpecificEquipSlot = false;
            item.forcedEquipSlot = EquipmentSlot.RightHand;

            // No wardrobe link: a weapon is not a wardrobe recipe. Clearing these keeps a re-purposed
            // clothing asset from carrying a stale recipe reference.
            item.appearanceWardrobeRecipe = null;
            item.appearanceWardrobeRecipeName = string.Empty;
            item.appearanceWardrobeSlotOverride = string.Empty;

            // slotOffsets is deliberately left alone. The shipped weapon ItemDefinitions all carry an EMPTY
            // array, so seeding identity entries here would invent a convention the project does not use.
            EditorUtility.SetDirty(item);
            return item;
        }
    }
}
#endif
