#if UNITY_EDITOR
// UmaItemConsolidation.cs
// Finds an item's scattered assets and moves them into its canonical folder.
//
// DESTRUCTIVE, so it is DRY-RUN BY DEFAULT. Report() classifies and says what it WOULD do; only
// QueueConsolidate(apply: true) moves anything. Nothing here guesses silently - every asset it cannot
// confidently place is listed as UNCLASSIFIED rather than dumped somewhere plausible.
//
// Moves go through AssetDatabase.MoveAsset, which PRESERVES GUIDs, so existing references keep resolving.
// File.Move must never be used inside Assets/ - it reimports the asset with a new GUID and silently
// breaks every reference to it.
//
// Legacy locations come from artifacts/uma-content/path-audit.md: a past migration moved
// Assets/{Systems,ScriptableObjects,Art,Prefabs} under Assets/02_Shared/ and the tool constants were
// never updated, so an item's parts can sit in five different trees.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Inventory;

namespace Zombera.Editor
{
    /// <summary>Discovers and (optionally) consolidates one item's assets into its canonical folder.</summary>
    public static class UmaItemConsolidation
    {
        /// <summary>Every tree an item's parts have historically been scattered across.</summary>
        private static readonly string[] LegacyRoots =
        {
            "Assets/01_Game/05_Combat/Weapons",
            "Assets/01_Game/03_Characters/Clothing",
            "Assets/02_Shared/ScriptableObjects/Items",
            "Assets/02_Shared/ScriptableObjects/Weapons",
            "Assets/02_Shared/Prefabs/Systems/Weapons",
            "Assets/02_Shared/Art/InventoryIcons/Generated",
            "Assets/Art/InventoryIcons/Generated",
            "Assets/Systems/Weapons",
            "Assets/Systems/Clothing"
        };

        private sealed class Found
        {
            public string Path;
            public string TargetSubfolder; // empty = item folder root; null = unclassified
            public string Note;

            /// <summary>
            ///     File name the asset should carry in its target folder. Usually the source name, but Data
            ///     assets are named by TYPE so a WeaponData and an ItemDefinition for the same item cannot
            ///     collide on one filename.
            /// </summary>
            public string TargetFileName;
        }

        // ------------------------------------------------------------------ entry points

        /// <summary>MCP/console entry point: reports what consolidation would do. Changes nothing.</summary>
        public static string Report(string itemName, string category) => Run(itemName, category, apply: false);

        /// <summary>MCP/console entry point: queues the move.</summary>
        public static string QueueConsolidate(string itemName, string category, bool apply = true)
        {
            if (!apply)
                return Report(itemName, category);

            return EditorJobQueue.TryBegin(
                "uma-consolidate-" + itemName,
                () => RunJob(itemName, category),
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static EditorJobResult RunJob(string itemName, string category)
        {
            var report = Run(itemName, category, apply: true);
            var failed = report.Contains("FAILED") || report.Contains("REFUSING");
            return failed
                ? EditorJobResult.Failure("consolidation refused or failed; nothing was moved.", report)
                : EditorJobResult.Success(report);
        }

        // ------------------------------------------------------------------ discovery

        /// <summary>
        ///     Callable from inside an already-queued job, so a migration can consolidate several items in one
        ///     run. <c>EditorJobQueue</c> refuses a second job while one is running.
        /// </summary>
        internal static string RunNow(string itemName, string category, bool apply) =>
            Run(itemName, category, apply);

        private static string Run(string itemName, string category, bool apply)
        {
            var builder = new StringBuilder();
            builder.AppendLine("item=" + itemName);
            builder.AppendLine("category=" + category);
            builder.AppendLine("mode=" + (apply ? "APPLY (moving assets)" : "DRY RUN (nothing will change)"));
            builder.AppendLine();

            var itemFolder = ResolveItemFolder(itemName, category, builder);
            if (itemFolder == null)
                return builder.ToString();

            var found = Discover(itemName, builder);
            if (found.Count == 0)
            {
                builder.AppendLine("No assets found for '" + itemName + "' outside the canonical folder.");
                return builder.ToString();
            }

            builder.AppendLine("canonical folder: " + itemFolder);
            builder.AppendLine();
            builder.AppendLine("--- classification ---");

            var movable = new List<Found>();
            var unclassified = new List<Found>();

            for (var i = 0; i < found.Count; i++)
            {
                var f = found[i];
                if (f.TargetSubfolder == null)
                {
                    unclassified.Add(f);
                    builder.AppendLine("  UNCLASSIFIED  " + f.Path + "   (" + f.Note + ")");
                    continue;
                }

                var target = BuildTargetPath(itemFolder, f);
                if (string.Equals(f.Path, target, System.StringComparison.OrdinalIgnoreCase))
                {
                    builder.AppendLine("  already there " + f.Path);
                    continue;
                }

                movable.Add(f);
                builder.AppendLine("  " + f.Path);
                builder.AppendLine("      -> " + target + "   (" + f.Note + ")");
            }
            builder.AppendLine();
            builder.AppendLine("movable=" + movable.Count + " unclassified=" + unclassified.Count);

            // COLLISION CHECK, AND IT IS FATAL. The first dry run of this tool found THREE ItemDefinitions
            // named Katana.asset, all resolving to the same canonical path. Moving them would have had each
            // overwrite the last, silently losing two assets and every reference held by whichever survived
            // last. A duplicate asset is a CONTENT decision - which one is real, and what points at the
            // others - so it is reported for a human, never resolved by the tool.
            var collisions = FindCollisions(movable, itemFolder);
            if (collisions.Count > 0)
            {
                builder.AppendLine();
                builder.AppendLine("REFUSING TO MOVE - " + collisions.Count +
                                   " target path(s) claimed by more than one asset:");
                for (var i = 0; i < collisions.Count; i++)
                    builder.AppendLine("  " + collisions[i]);

                builder.AppendLine();
                builder.AppendLine("These are duplicate assets for one item. Decide which is canonical and what " +
                                   "references the others, then remove the duplicates and re-run. Nothing was moved.");
                return builder.ToString();
            }

            if (!apply)
            {
                builder.AppendLine();
                builder.AppendLine("DRY RUN: nothing moved. Re-run with apply=true to perform the moves.");
                return builder.ToString();
            }

            if (itemFolder == null)
            {
                builder.AppendLine("FAILED: canonical folder could not be resolved; nothing moved.");
                return builder.ToString();
            }

            return ApplyMoves(itemFolder, movable, builder);
        }
        private static List<Found> Discover(string itemName, StringBuilder builder)
        {
            var results = new List<Found>();
            var seen = new HashSet<string>();

            for (var r = 0; r < LegacyRoots.Length; r++)
            {
                var root = LegacyRoots[r];
                if (!AssetDatabase.IsValidFolder(root))
                    continue;

                // (a) The item's OWN folder, taken WHOLESALE. Anything inside <root>/<Item>/ belongs to the
                // item even when it does not carry its name - which is exactly the case for material
                // textures: Katana's Base_Map.jpg, normal.png, Metallic_Map.png and Emission_Map.jpg all sit
                // in Katana/ and none of them mentions "Katana". A name filter alone left them orphaned while
                // their material moved to Material/.
                var ownFolder = root + "/" + itemName;
                if (AssetDatabase.IsValidFolder(ownFolder))
                    AddAll(ownFolder, itemName, results, seen);

                // (b) Name-matching assets anywhere else under the root (flat locations, wrong folders).
                var guids = AssetDatabase.FindAssets(itemName, new[] { root });
                for (var g = 0; g < guids.Length; g++)
                {
                    var path = AssetDatabase.GUIDToAssetPath(guids[g]);
                    if (string.IsNullOrEmpty(path) || !seen.Add(path))
                        continue;

                    var fileName = System.IO.Path.GetFileNameWithoutExtension(path);
                    if (fileName.IndexOf(itemName, System.StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    results.Add(Classify(path, itemName));
                }
            }

            return results;
        }

        private static void AddAll(string folder, string itemName, List<Found> results, HashSet<string> seen)
        {
            var guids = AssetDatabase.FindAssets(string.Empty, new[] { folder });
            for (var g = 0; g < guids.Length; g++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[g]);
                if (string.IsNullOrEmpty(path) || !seen.Add(path))
                    continue;

                results.Add(Classify(path, itemName));
            }
        }

        /// <summary>
        ///     Decides where an asset belongs. Returns null in <c>TargetSubfolder</c> when the type or name is
        ///     not one this tool is confident about - an unclassified asset is REPORTED, never moved.
        /// </summary>
        private static Found Classify(string path, string itemName)
        {
            var fileName = System.IO.Path.GetFileNameWithoutExtension(path);

            // EXTENSION BEFORE TYPE. AssetDatabase.GetMainAssetTypeAtPath reports a GameObject for an .fbx
            // AND for a .prefab, so testing the type first classified the model FBX as an "equip prefab" and
            // sent it to the item folder ROOT instead of Model/. Checked first, the two are distinguishable.
            if (path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".obj", System.StringComparison.OrdinalIgnoreCase))
            {
                return new Found { Path = path, TargetSubfolder = "Model", Note = "model" };
            }

            var type = AssetDatabase.GetMainAssetTypeAtPath(path);

            // DATA ASSETS ARE RENAMED BY TYPE, BUT ONLY IF THEY ARE THIS ITEM'S. A WeaponData and an
            // ItemDefinition for the same item both want Data/<Item>.asset, so the pipeline's own naming
            // (<Item>_WeaponData.asset, <Item>_Armor.asset) is used instead.
            //
            // THE NAME GUARD IS NOT OPTIONAL. Without it, an asset that merely SHARES A FOLDER is forced onto
            // this item's target name. Measured: 50_Cal_Wrapper.asset - a SEPARATE item, itemId
            // weapon_50_cal_wrapper, living in Items/50_Cal/ - was renamed onto Data/50_Cal.asset, collided
            // with the real 50_Cal, and was then deleted as a "duplicate". It had to be restored from git.
            if (type == typeof(ItemDefinition))
            {
                return string.Equals(fileName, itemName, System.StringComparison.OrdinalIgnoreCase)
                    ? Data(path, itemName + ".asset", "ItemDefinition")
                    : DifferentItem(path, fileName, "ItemDefinition");
            }

            if (type == typeof(ArmorData))
            {
                var armorName = itemName + "_Armor";
                return string.Equals(fileName, armorName, System.StringComparison.OrdinalIgnoreCase)
                    ? Data(path, armorName + ".asset", "ArmorData")
                    : DifferentItem(path, fileName, "ArmorData");
            }

            if (type == typeof(WeaponData))
            {
                var dataName = itemName + "_WeaponData";
                // The bare item name is accepted too: that is the PRE-migration name, which is still what
                // every unconsolidated weapon uses.
                var isOurs = string.Equals(fileName, dataName, System.StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(fileName, itemName, System.StringComparison.OrdinalIgnoreCase);

                return isOurs
                    ? Data(path, dataName + ".asset", "WeaponData")
                    : DifferentItem(path, fileName, "WeaponData");
            }

            if (type == typeof(Material))
                return new Found { Path = path, TargetSubfolder = "Material", Note = "Material" };

            if (type == typeof(Texture2D))
            {
                // A texture named after the item is the inventory icon; every other texture in an item's
                // folders is a MATERIAL INPUT and belongs beside its material in Material/.
                //
                // The first version left material inputs alone "rather than misfiling them as icons", which
                // was right about icons and wrong about the consequence: measured on Katana, Base_Map.jpg,
                // Emission_Map.jpg, Metallic_Map.png and normal.png were orphaned in the old folder while
                // Katana_material.mat moved to Material/. A material separated from its textures is worse
                // than a file in an unexpected folder.
                return string.Equals(fileName, itemName, System.StringComparison.OrdinalIgnoreCase)
                    ? new Found { Path = path, TargetSubfolder = "Icons", Note = "icon (named after the item)" }
                    : new Found { Path = path, TargetSubfolder = "Material", Note = "material texture" };
            }

            if (type == typeof(GameObject))
            {
                if (fileName.IndexOf("Wrapper", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return new Found { Path = path, TargetSubfolder = "Wrappers", Note = "wrapper prefab" };

                // The bare item name is the equip prefab (EquipmentSystem instantiates it); anything else
                // named <Item>_<Category> is the model prefab.
                if (string.Equals(fileName, itemName, System.StringComparison.OrdinalIgnoreCase))
                    return new Found { Path = path, TargetSubfolder = string.Empty, Note = "equip prefab" };

                return new Found { Path = path, TargetSubfolder = "Model", Note = "model prefab" };
            }

            if (type == typeof(UMA.SlotDataAsset) || type == typeof(UMA.OverlayDataAsset) ||
                type == typeof(UMA.CharacterSystem.UMAWardrobeRecipe))
            {
                return new Found
                {
                    Path = path,
                    TargetSubfolder = UmaContentPipelineRegistry.UmaSubfolderName(itemName),
                    Note = "UMA asset"
                };
            }

            // Folders come back from FindAssets as DefaultAsset. Returning null marks them UNCLASSIFIED so
            // they are reported and skipped rather than treated as something to move.
            return new Found { Path = path, TargetSubfolder = null, Note = "not a movable asset (" + type + ")" };
        }

        /// <summary>Shorthand for a Data-folder asset with an explicit target file name.</summary>
        private static Found Data(string path, string targetFileName, string note) =>
            new() { Path = path, TargetSubfolder = "Data", TargetFileName = targetFileName, Note = note };

        /// <summary>
        ///     An asset of a type this tool handles that belongs to a DIFFERENT item, found only because it
        ///     shares a folder. Reported, never touched.
        /// </summary>
        private static Found DifferentItem(string path, string fileName, string typeName) =>
            new()
            {
                Path = path,
                TargetSubfolder = null,
                Note = typeName + " belonging to a different item ('" + fileName + "') - left alone"
            };

        /// <summary>
        ///     The canonical folder for the item. The CATEGORY is an explicit input rather than something
        ///     inferred: a dry run of the first version could not resolve it for Katana, because an item that
        ///     has never been consolidated has no canonical <c>Data/</c> folder to read it from, and guessing
        ///     would have created a second home for an item that was already partly in place.
        /// </summary>
        private static string ResolveItemFolder(string itemName, string category, StringBuilder builder)
        {
            if (UmaContentPipelineRegistry.IsWeaponCategory(category, out _))
                return UmaContentPipelineRegistry.WeaponItemFolder(category, itemName);

            if (UmaContentPipelineRegistry.IsWardrobeSlotOnAllRaces(category, out _))
                return UmaContentPipelineRegistry.ClothingItemFolder(category, itemName);

            builder.AppendLine("FAILED: '" + category + "' is neither a WeaponCategory nor a wardrobe slot " +
                               "on every playable race, so the canonical folder cannot be determined.");
            return null;
        }

        /// <summary>
        ///     Target paths claimed by more than one asset, with their sources.
        ///     <para>
        ///     Exposed so the reference scan can ask the same question the move path REFUSES on, rather than
        ///     reimplementing discovery. Returns empty when nothing collides, which is the normal case.
        ///     </para>
        /// </summary>
        public static List<KeyValuePair<string, List<string>>> GetCollisions(string itemName, string category)
        {
            var results = new List<KeyValuePair<string, List<string>>>();

            var itemFolder = ResolveItemFolder(itemName, category, new StringBuilder());
            if (itemFolder == null)
                return results;

            var movable = CollectMovable(Discover(itemName, new StringBuilder()), itemFolder);

            var byTarget = new Dictionary<string, List<string>>(System.StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < movable.Count; i++)
            {
                var target = BuildTargetPath(itemFolder, movable[i]);
                if (!byTarget.TryGetValue(target, out var sources))
                {
                    sources = new List<string>();
                    byTarget[target] = sources;
                }

                sources.Add(movable[i].Path);
            }

            foreach (var pair in byTarget)
            {
                if (pair.Value.Count > 1)
                    results.Add(new KeyValuePair<string, List<string>>(pair.Key, pair.Value));
            }

            return results;
        }

        /// <summary>Assets that would move, excluding anything already in its canonical place.</summary>
        private static List<Found> CollectMovable(List<Found> found, string itemFolder)
        {
            var movable = new List<Found>();
            for (var i = 0; i < found.Count; i++)
            {
                var f = found[i];
                if (f.TargetSubfolder == null)
                    continue;

                if (string.Equals(f.Path, BuildTargetPath(itemFolder, f), System.StringComparison.OrdinalIgnoreCase))
                    continue;

                movable.Add(f);
            }

            return movable;
        }

        private static string BuildTargetPath(string itemFolder, Found found)
        {
            var fileName = string.IsNullOrEmpty(found.TargetFileName)
                ? System.IO.Path.GetFileName(found.Path)
                : found.TargetFileName;

            return string.IsNullOrEmpty(found.TargetSubfolder)
                ? itemFolder + "/" + fileName
                : itemFolder + "/" + found.TargetSubfolder + "/" + fileName;
        }

        /// <summary>
        ///     Target paths claimed by more than one source asset. Case-insensitive, because Windows
        ///     filesystems and Unity's asset paths both treat <c>Katana.asset</c> and <c>katana.asset</c> as
        ///     the same file.
        /// </summary>
        private static List<string> FindCollisions(List<Found> movable, string itemFolder)
        {
            var collisions = new List<string>();
            if (string.IsNullOrEmpty(itemFolder))
                return collisions;

            var byTarget = new Dictionary<string, List<string>>(System.StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < movable.Count; i++)
            {
                var target = BuildTargetPath(itemFolder, movable[i]);
                if (!byTarget.TryGetValue(target, out var sources))
                {
                    sources = new List<string>();
                    byTarget[target] = sources;
                }

                sources.Add(movable[i].Path);
            }

            foreach (var pair in byTarget)
            {
                if (pair.Value.Count > 1)
                    collisions.Add(pair.Key + "  <-  " + string.Join("  |  ", pair.Value));
            }

            return collisions;
        }

        // ------------------------------------------------------------------ apply

        private static string ApplyMoves(string itemFolder, List<Found> movable, StringBuilder builder)
        {
            builder.AppendLine();
            builder.AppendLine("--- moving ---");

            var moved = 0;
            var failed = 0;

            for (var i = 0; i < movable.Count; i++)
            {
                var f = movable[i];
                var target = BuildTargetPath(itemFolder, f);

                var targetFolder = System.IO.Path.GetDirectoryName(target)?.Replace('\\', '/');
                UmaFolderUtility.EnsureFolder(targetFolder);

                // Recorded so the reference check below can prove the GUID survived.
                var guidBefore = AssetDatabase.AssetPathToGUID(f.Path);

                var error = AssetDatabase.MoveAsset(f.Path, target);
                if (!string.IsNullOrEmpty(error))
                {
                    failed++;
                    builder.AppendLine("  FAILED " + f.Path + " -> " + target + " : " + error);
                    continue;
                }

                var guidAfter = AssetDatabase.AssetPathToGUID(target);
                if (guidBefore != guidAfter)
                {
                    // Cannot happen with MoveAsset. If it ever does, every reference to this asset is now
                    // dangling, so say so loudly instead of counting it as a success.
                    failed++;
                    builder.AppendLine("  FAILED GUID CHANGED " + f.Path + " : " + guidBefore + " -> " + guidAfter);
                    continue;
                }

                moved++;
                builder.AppendLine("  moved " + f.Path + " -> " + target);
            }

            AssetDatabase.Refresh();

            builder.AppendLine();
            builder.AppendLine("moved=" + moved + " failed=" + failed);

            if (failed > 0)
                builder.AppendLine("FAILED: " + failed + " move(s) did not complete.");

            return builder.ToString();
        }
    }
}
#endif
