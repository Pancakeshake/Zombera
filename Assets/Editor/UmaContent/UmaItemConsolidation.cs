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
            UmaContentPipelineRegistry.WeaponsRoot,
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
                ? EditorJobResult.Failure(OutcomeHeadline(report), report)
                : EditorJobResult.Success(report);
        }

        /// <summary>
        ///     The outcome line must describe what <c>ApplyMoves</c> actually did. It moves each asset
        ///     independently, so a run that moved seven and failed one leaves the tree HALF-MIGRATED.
        ///     Reporting "nothing was moved" for that is false, and it made a partial move indistinguishable
        ///     from the collision refusal, where nothing really did move.
        /// </summary>
        private static string OutcomeHeadline(string report)
        {
            var counts = System.Text.RegularExpressions.Regex.Match(report, @"moved=(\d+) failed=(\d+)");
            if (!counts.Success || counts.Groups[1].Value == "0")
                return "consolidation refused or failed; nothing was moved.";

            return "consolidation PARTIALLY applied: moved=" + counts.Groups[1].Value +
                   " failed=" + counts.Groups[2].Value +
                   " - the item is split between its old and canonical locations; review the report " +
                   "before re-running.";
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

            // The collision test runs over CLAIMANTS, which include assets already at their canonical path.
            // Dropping those first hid an occupied destination: the movable asset aimed at it looked like the
            // only claimant, so no collision was reported and MoveAsset was aimed at an occupied path.
            var claimants = new List<Found>();

            for (var i = 0; i < found.Count; i++)
            {
                var f = found[i];
                if (f.TargetSubfolder == null)
                {
                    unclassified.Add(f);
                    builder.AppendLine("  UNCLASSIFIED  " + f.Path + "   (" + f.Note + ")");
                    continue;
                }

                claimants.Add(f);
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
            var collisions = FindCollisions(claimants, itemFolder);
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
                // WHERE A TEXTURE ALREADY LIVES BEATS WHAT IT IS CALLED. Variant icons are named
                // <Item>_<Variant>.png inside <Item>/Icons/ (UmaVariantFactory.cs:102-104), so the exact-name
                // test below classified every one as a material texture and moved it out of Icons/ into
                // Material/ - where UmaItemPrune.Sweep(".../Icons") can no longer see it. A file in an Icons/
                // folder is an icon whatever its name; the name test still decides for textures found
                // elsewhere.
                var containingFolder =
                    System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path) ?? string.Empty);
                if (string.Equals(containingFolder, "Icons", System.StringComparison.OrdinalIgnoreCase))
                    return new Found { Path = path, TargetSubfolder = "Icons", Note = "icon (in Icons/)" };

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
        ///     <para>
        ///     <paramref name="error" /> is null on success and names the problem when the CATEGORY cannot be
        ///     trusted for this item: an unknown category, or a resolved folder the item's files demonstrably
        ///     do not use. Callers must not read an empty list as "no duplicates" without checking it - that
        ///     conflation let a worklist entry with a wrong category report "already de-duplicated".
        ///     </para>
        /// </summary>
        public static List<KeyValuePair<string, List<string>>> GetCollisions(
            string itemName, string category, out string error)
        {
            var results = new List<KeyValuePair<string, List<string>>>();
            error = null;

            var itemFolder = ResolveItemFolder(itemName, category, new StringBuilder());
            if (itemFolder == null)
            {
                error = "'" + category + "' is neither a WeaponCategory nor a wardrobe slot on every " +
                        "playable race, so no canonical folder resolved for '" + itemName + "'.";
                return results;
            }

            var otherCategoryFolder = FindFolderOwnedByAnotherCategory(itemName, category, itemFolder);
            if (otherCategoryFolder != null)
            {
                error = "'" + category + "' resolves to '" + itemFolder + "', which does not exist, while the " +
                        "item's assets live under '" + otherCategoryFolder + "'. The category contradicts " +
                        "the tree; correct the category or consolidate deliberately.";
                return results;
            }

            var movable = CollectMovable(Discover(itemName, new StringBuilder()), itemFolder, includeInPlace: true);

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

        /// <summary>
        ///     The item folder another category already owns, when the resolved one does not exist.
        ///     <para>
        ///     50_Cal is the live case: its worklist category is Melee (from weaponCategory 3) while its item
        ///     folder is <c>Weapons/Rifle/50_Cal</c>. The query returned no collision, which the migration read
        ///     as "already de-duplicated", so a contradicting category produced a green no-op. A
        ///     never-consolidated item also has no canonical folder yet, which is why this only fires when the
        ///     item IS already consolidated - just under a different category.
        ///     </para>
        /// </summary>
        private static string FindFolderOwnedByAnotherCategory(string itemName, string category, string itemFolder)
        {
            if (AssetDatabase.IsValidFolder(itemFolder))
                return null;

            if (UmaContentPipelineRegistry.IsWeaponCategory(category, out _))
            {
                var categories = UmaContentPipelineRegistry.WeaponCategories;
                for (var i = 0; i < categories.Count; i++)
                {
                    if (string.Equals(categories[i], category, System.StringComparison.Ordinal))
                        continue;

                    var other = UmaContentPipelineRegistry.WeaponItemFolder(categories[i], itemName);
                    if (AssetDatabase.IsValidFolder(other))
                        return other;
                }
            }

            if (UmaContentPipelineRegistry.IsWardrobeSlotOnAllRaces(category, out _))
            {
                var slots = UmaWardrobeSlotMap.KnownWardrobeSlots;
                for (var i = 0; i < slots.Count; i++)
                {
                    if (string.Equals(slots[i], category, System.StringComparison.Ordinal))
                        continue;

                    var other = UmaContentPipelineRegistry.ClothingItemFolder(slots[i], itemName);
                    if (AssetDatabase.IsValidFolder(other))
                        return other;
                }
            }

            return null;
        }

        /// <summary>
        ///     Assets that would move. <paramref name="includeInPlace" /> also keeps the ones already at their
        ///     canonical path, which the collision test needs: a destination that is already occupied must
        ///     still count as claimed, or the movable asset aimed at it looks like the only claimant.
        /// </summary>
        private static List<Found> CollectMovable(List<Found> found, string itemFolder, bool includeInPlace)
        {
            var movable = new List<Found>();
            for (var i = 0; i < found.Count; i++)
            {
                var f = found[i];
                if (f.TargetSubfolder == null)
                    continue;

                if (!includeInPlace &&
                    string.Equals(f.Path, BuildTargetPath(itemFolder, f), System.StringComparison.OrdinalIgnoreCase))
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
        ///     Target paths claimed by more than one source asset, INCLUDING an asset already sitting at its
        ///     canonical path - that is what makes the destination occupied. Case-insensitive, because Windows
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

                // The collision pass only sees assets Discover could classify; anything else sitting on the
                // destination is invisible to it, so assert the path is free immediately before the move.
                if (AssetDatabase.LoadAssetAtPath<Object>(target) != null)
                {
                    failed++;
                    builder.AppendLine("  FAILED " + f.Path + " -> " + target +
                                       " : destination is already occupied by another asset");
                    continue;
                }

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
