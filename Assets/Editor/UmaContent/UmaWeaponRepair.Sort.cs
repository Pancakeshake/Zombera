#if UNITY_EDITOR
// UmaWeaponRepair.Sort.cs
// The flat-folder classifier and the .meta hand-off.
//
// THE NAME GUARD LIVES HERE, and it is the single most important safety rule in the tool. A file moves
// only when its own name says it belongs to THIS item, or when it is one of the texture names the
// project's generated weapon materials share and it is sitting in THIS item's own flat folder.
//
// WHY IT IS SO STRICT: a previous migration renamed 50_Cal_Wrapper.asset - a DIFFERENT item, itemId
// weapon_50_cal_wrapper, which merely shared a folder - onto Data/50_Cal.asset, where it collided with
// the real 50_Cal and was destroyed. A classifier that trusts "it is in my folder, so it is mine" is
// what did that. Everything ambiguous is therefore LEFT IN PLACE and reported.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;

namespace Zombera.Editor
{
    public static partial class UmaWeaponRepair
    {
        private static readonly string[] ModelExtensions = { ".fbx", ".obj" };
        private static readonly string[] PrefabExtensions = { ".prefab" };
        private static readonly string[] MaterialExtensions = { ".mat" };
        private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".tga", ".psd", ".exr" };

        /// <summary>
        ///     Suffixes that mark a file as this item's even though the base name does not end exactly at
        ///     the item name. Both .mat spellings are real: most guns ship <c>&lt;Item&gt;.mat</c>,
        ///     <c>Rocket_Propelled_Rifl</c> ships <c>_material.mat</c> and <c>50_Cal</c> ships
        ///     <c>50_Cal_material.mat</c>.
        /// </summary>
        private static readonly string[] ItemSuffixes = { "_Wrapper", "_material", "_Gun", "_Melee" };

        /// <summary>
        ///     Shared texture names produced by the project's weapon material generation. These never carry
        ///     the item's name, so the suffix rule cannot see them - membership in THIS item's flat folder
        ///     is the whole of their claim. The audit allow-list is exactly this set.
        /// </summary>
        private static readonly string[] AllowedSharedTextureNames =
        {
            "Base_Map", "Emission_Map", "Metallic_Map", "normal", "Image_2"
        };

        private static readonly HashSet<string> AllowedSharedNames =
            new(AllowedSharedTextureNames, StringComparer.OrdinalIgnoreCase);

        // ------------------------------------------------------------------ planning

        /// <summary>
        ///     Plans the moves that sort the flat folder into <c>Model/</c>, <c>Material/</c> and
        ///     <c>Wrappers/</c>.
        ///     <para>
        ///     The <c>ItemDefinition</c> is deliberately excluded here even while it is still sitting in the
        ///     flat folder (<c>50_Cal/50_Cal.asset</c>): it is a Data asset, not debris, and it is relocated
        ///     by its own <c>MoveItemDefinition</c> action. Sorting it as a loose <c>.asset</c> would place
        ///     it by extension rather than by role.
        ///     </para>
        /// </summary>
        private static void AddSortActions(WeaponRepairPlan plan)
        {
            if (!WeaponRepairAssets.FolderExists(plan.FlatFolder))
            {
                plan.LeftBehind.Add(WeaponRepairLeftBehind.Because(
                    plan.FlatFolder,
                    "INFO the flat folder does not exist, so there is nothing to sort."));
                return;
            }

            if (string.Equals(plan.FlatFolder, plan.TargetRoot, StringComparison.OrdinalIgnoreCase))
                return;

            var files = EnumerateFlatFolderFiles(plan.FlatFolder);
            for (var i = 0; i < files.Count; i++)
                AddSortAction(plan, files[i]);
        }

        private static void AddSortAction(WeaponRepairPlan plan, string path)
        {
            if (IsAlreadyAccountedFor(plan, path))
                return;

            var name = Path.GetFileNameWithoutExtension(path);
            var extension = Path.GetExtension(path);

            if (!TryClassify(plan, name, extension, out var subfolder, out var note))
            {
                plan.LeftBehind.Add(WeaponRepairLeftBehind.Because(path, note));
                return;
            }

            plan.Actions.Add(WeaponRepairAction.Move(
                WeaponRepairActionKind.SortFile,
                path,
                plan.TargetRoot + "/" + subfolder + "/" + Path.GetFileName(path),
                note));
        }

        /// <summary>True when a path is the declared ItemDefinition or the pre-existing WeaponData.</summary>
        private static bool IsAlreadyAccountedFor(WeaponRepairPlan plan, string path)
        {
            return string.Equals(path, plan.ResolvedItemDefinitionPath, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, plan.Entry.ItemDefinitionPath, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, plan.Entry.ExistingWeaponDataPath, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, plan.TargetItemDefinitionPath, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, plan.TargetWeaponDataPath, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, plan.TargetIconPath, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        ///     Assigns a destination subfolder, or refuses with a reason.
        ///     <para>
        ///     EXTENSION FIRST, THEN NAME. The extension is a free string test; every name test below it
        ///     builds or walks a set. Checking the extension first also keeps the rules readable: only
        ///     models, prefabs, materials and textures are ever sorted, so the root <c>.asset</c> files
        ///     cannot be swept into a materials folder by a loose suffix match.
        ///     </para>
        /// </summary>
        private static bool TryClassify(
            WeaponRepairPlan plan,
            string name,
            string extension,
            out string subfolder,
            out string note)
        {
            subfolder = null;

            if (ContainsIgnoreCase(ImageExtensions, extension))
                return TryClassifyImage(plan, name, out subfolder, out note);

            if (ContainsIgnoreCase(MaterialExtensions, extension))
                return ClassifyNamedAsset(plan, name, "Material", "material (name matches this item)",
                    out subfolder, out note);

            if (ContainsIgnoreCase(PrefabExtensions, extension))
                return TryClassifyPrefab(plan, name, out subfolder, out note);

            if (ContainsIgnoreCase(ModelExtensions, extension))
                return ClassifyNamedAsset(plan, name, "Model", "model mesh (name matches this item)",
                    out subfolder, out note);

            note = "NOT MOVED: '" + extension + "' is not a model, prefab, material or texture, so this tool " +
                   "has no rule that places it. Left for a human.";
            return false;
        }

        /// <summary>
        ///     A texture moves as the item's material input when either the item owns its name or it is a
        ///     known shared texture name in this item's own folder.
        /// </summary>
        private static bool TryClassifyImage(
            WeaponRepairPlan plan,
            string name,
            out string subfolder,
            out string note)
        {
            if (AllowedSharedNames.Contains(name))
            {
                subfolder = "Material";
                note = "shared weapon material texture '" + name + "', found in THIS item's own flat folder";
                return true;
            }

            if (IsNameOfThisItem(plan.Entry.ItemName, name))
            {
                subfolder = "Material";
                note = "texture named after this item";
                return true;
            }

            subfolder = null;
            note = "NOT MOVED: image '" + name + "' is neither named after '" + plan.Entry.ItemName +
                   "' nor a known shared texture name (" + string.Join(", ", AllowedSharedTextureNames) +
                   "). It may belong to a DIFFERENT item that shares this folder - leaving it alone.";
            return false;
        }

        /// <summary>
        ///     A wrapper prefab goes to <c>Wrappers/</c>; any other prefab that carries the item's name is
        ///     the model prefab and goes to <c>Model/</c>. A prefab named EXACTLY after the item is the
        ///     equip prefab and stays at the item root, where equipment code looks for it.
        /// </summary>
        private static bool TryClassifyPrefab(
            WeaponRepairPlan plan,
            string name,
            out string subfolder,
            out string note)
        {
            var itemName = plan.Entry.ItemName;

            if (string.Equals(name, itemName, StringComparison.OrdinalIgnoreCase))
            {
                subfolder = null;
                note = "INFO left at the item root: '" + name + ".prefab' is the equip prefab, and " +
                       "equippedVisualPrefab / equipment code expect it there.";
                return false;
            }

            if (HasItemSuffix(itemName, name, "_Wrapper"))
            {
                subfolder = "Wrappers";
                note = "wrapper prefab (name matches this item + _Wrapper)";
                return true;
            }

            return ClassifyNamedAsset(plan, name, "Model", "prefab named after this item", out subfolder, out note);
        }

        /// <summary>Shared tail of the material / model rules: move only when the item owns the name.</summary>
        private static bool ClassifyNamedAsset(
            WeaponRepairPlan plan,
            string name,
            string destination,
            string note,
            out string subfolder,
            out string noteOut)
        {
            if (IsNameOfThisItem(plan.Entry.ItemName, name))
            {
                subfolder = destination;
                noteOut = note;
                return true;
            }

            subfolder = null;
            noteOut = "NOT MOVED: '" + name + "' does not carry the name '" + plan.Entry.ItemName +
                      "' (with or without a " + string.Join(" / ", ItemSuffixes) +
                      " suffix) and is not a known shared texture, so this tool cannot prove it belongs to " +
                      "this item. Refusing to rename or move a file that may belong to another item.";
            return false;
        }

        // ------------------------------------------------------------------ name guard

        /// <summary>
        ///     True when <paramref name="name" /> is the item's exact name or its name plus one of the
        ///     accepted suffixes. Built once per item name and cached, because the result depends only on
        ///     the item name.
        /// </summary>
        private static bool IsNameOfThisItem(string itemName, string name)
        {
            if (string.Equals(itemName, name, StringComparison.OrdinalIgnoreCase))
                return true;

            return HasItemSuffix(itemName, name, null);
        }

        /// <summary>
        ///     True when <paramref name="name" /> equals <paramref name="itemName" /> plus
        ///     <paramref name="requiredSuffix" /> (or plus any accepted suffix when that is null).
        /// </summary>
        private static bool HasItemSuffix(string itemName, string name, string requiredSuffix)
        {
            if (string.IsNullOrEmpty(itemName) || string.IsNullOrEmpty(name))
                return false;

            var prefixes = BuildAcceptedBaseNames(itemName);

            for (var i = 0; i < prefixes.Count; i++)
            {
                var candidate = prefixes[i];
                if (requiredSuffix != null &&
                    !candidate.EndsWith(requiredSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static List<string> BuildAcceptedBaseNames(string itemName)
        {
            if (AcceptedBaseNameCache.TryGetValue(itemName, out var cached))
                return cached;

            var names = new List<string>(ItemSuffixes.Length + 1) { itemName };
            for (var i = 0; i < ItemSuffixes.Length; i++)
                names.Add(itemName + ItemSuffixes[i]);

            AcceptedBaseNameCache[itemName] = names;
            return names;
        }

        /// <summary>
        ///     Cache of accepted base names per item. Jobs run on the editor update loop, single-threaded, so
        ///     this is a plain dictionary and needs no lock.
        /// </summary>
        private static readonly Dictionary<string, List<string>> AcceptedBaseNameCache =
            new(StringComparer.OrdinalIgnoreCase);

        private static bool ContainsIgnoreCase(string[] values, string candidate)
        {
            for (var i = 0; i < values.Length; i++)
            {
                if (string.Equals(values[i], candidate, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        // ------------------------------------------------------------------ enumeration

        /// <summary>
        ///     Every file directly in the flat folder, by asset path. Uses
        ///     <c>AssetDatabase.FindAssets(string.Empty, folders)</c> - the glob trick used elsewhere in this
        ///     project excludes files whose path contains a dot, which would silently skip every
        ///     <c>.prefab</c>, <c>.asset</c> and <c>.fbx</c>. <c>.meta</c> sidecars are not assets and are not
        ///     returned.
        /// </summary>
        private static List<string> EnumerateFlatFolderFiles(string folder) =>
            WeaponRepairAssets.EnumerateFilesInFolder(folder);
    }
}
#endif
