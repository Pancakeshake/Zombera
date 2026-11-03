#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Editor
{
    /// <summary>
    ///     Re-renders the inventory icons of the items already built in a folder - the shape and every colour
    ///     variant of it - without rebuilding any content.
    ///     <para>
    ///     Icons are the one asset here that depends on something OUTSIDE the pipeline: the render rig, the
    ///     backdrop palette and the dressing path. When any of those change, the existing PNGs are stale while
    ///     every recipe, slot and item is still perfectly good, and re-running the pipeline to fix a picture
    ///     would rebuild meshes and re-align bindposes for no reason.
    ///     </para>
    ///     <para>
    ///     Each icon is rendered from ITS OWN recipe, so a variant shows its own colour. That is the whole
    ///     reason this walks items rather than recipes: the colour lives in the recipe's shared colours, and
    ///     only the item knows which recipe is its.
    ///     </para>
    /// </summary>
    public static class UmaIconRegenerator
    {
        public sealed class Result
        {
            public int Regenerated;
            public int Skipped;

            /// <summary>
            ///     Items this folder was asked to regenerate and could not. A skip is deliberate - the walk
            ///     admits every ItemDefinition and one that is not UMA clothing is not an error - so a batch
            ///     may only report success when nothing failed.
            /// </summary>
            public int Failed;

            public readonly List<string> Lines = new List<string>();
        }

        /// <summary>Regenerates every clothing icon under <paramref name="itemFolder" />.</summary>
        public static Result RegenerateAll(string itemFolder)
        {
            var result = new Result();
            var changed = new List<ItemDefinition>();

            var dataFolder = itemFolder + "/Data";
            if (!AssetDatabase.IsValidFolder(dataFolder))
            {
                result.Lines.Add("no Data folder at " + dataFolder);
                result.Failed++;
                return result;
            }

            var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
                as UMAGeneratorBuiltin;
            if (generator == null)
            {
                result.Lines.Add("no UMAGeneratorBuiltin in the open scene; icons need one to dress an avatar.");
                result.Failed++;
                return result;
            }

            var guids = AssetDatabase.FindAssets("t:ItemDefinition", new[] { dataFolder });
            var iconsFolder = itemFolder + "/Icons";
            UmaFolderUtility.EnsureFolder(iconsFolder);

            for (var i = 0; i < guids.Length; i++)
            {
                var itemPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(itemPath);
                if (item == null)
                {
                    result.Failed++;
                    result.Lines.Add("  FAILED " + itemPath + ": listed as an ItemDefinition but it does not load");
                    continue;
                }

                var recipe = item.appearanceWardrobeRecipe as UMAWardrobeRecipe;
                if (recipe == null)
                {
                    RecordUnresolvedRecipe(item, result);
                    continue;
                }

                var slot = ResolveSlot(recipe);
                if (slot == null)
                {
                    result.Skipped++;
                    result.Lines.Add("  skip " + item.name + ": its recipe resolves no slot");
                    continue;
                }

                // The category decides the BACKDROP, and the item is the authority on its own category.
                var category = !string.IsNullOrEmpty(item.appearanceWardrobeSlotOverride)
                    ? item.appearanceWardrobeSlotOverride
                    : recipe.wardrobeSlot;

                var iconPath = iconsFolder + "/" + item.name + ".png";

                if (!UmaDressedAvatar.CaptureIcon(recipe, ResolveRace(recipe), slot, category, iconPath,
                        out var error))
                {
                    result.Failed++;
                    result.Lines.Add("  FAILED " + item.name + ": " + error);
                    continue;
                }

                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(iconPath);
                if (sprite == null)
                {
                    result.Failed++;
                    result.Lines.Add("  FAILED " + item.name + ": wrote " + iconPath + " but it is not a Sprite");
                    continue;
                }

                item.inventoryIcon = sprite;
                EditorUtility.SetDirty(item);
                changed.Add(item);

                result.Regenerated++;
                result.Lines.Add("  " + item.name + "  <- " + recipe.name + "  (" + category + ", " +
                                 sprite.texture.width + "px)");
            }

            UmaScopedSave.Save(changed.ToArray());
            return result;
        }

        /// <summary>
        ///     Records what an item with no loadable wardrobe recipe means. The pipeline writes the reference
        ///     and the name together, and the runtime falls back to the name when the reference is gone
        ///     (EquipmentSystem.TryApplyWardrobeRecipeName), so a name with no loadable recipe is clothing whose
        ///     recipe asset is missing - a failure. Both empty is an item that is not UMA clothing at all, which
        ///     is a deliberate skip.
        /// </summary>
        private static void RecordUnresolvedRecipe(ItemDefinition item, Result result)
        {
            if (!string.IsNullOrEmpty(item.appearanceWardrobeRecipeName))
            {
                result.Failed++;
                result.Lines.Add("  FAILED " + item.name + ": recipe '" + item.appearanceWardrobeRecipeName +
                                 "' is not a loadable UMAWardrobeRecipe");
                return;
            }

            result.Skipped++;
            result.Lines.Add("  skip " + item.name + ": no wardrobe recipe (not UMA clothing)");
        }

        /// <summary>The slot a recipe actually loads, which is the one its mesh comes from.</summary>
        private static SlotDataAsset ResolveSlot(UMAWardrobeRecipe recipe)
        {
            try
            {
                var loaded = new UMAData.UMARecipe();
                recipe.Load(loaded, UMAContextBase.Instance);
                if (loaded.slotDataList == null || loaded.slotDataList.Length == 0) return null;
                var first = loaded.slotDataList[0];
                return first != null ? first.asset : null;
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        /// <summary>
        ///     The race the icon is dressed against - the first the recipe claims. A garment is aligned to one
        ///     race's skeleton (docs §11), so the first claim IS the body it was fitted to.
        /// </summary>
        private static string ResolveRace(UMAWardrobeRecipe recipe)
        {
            if (recipe.compatibleRaces != null && recipe.compatibleRaces.Count > 0)
                return recipe.compatibleRaces[0];

            return UmaContentPipelineRegistry.PlayableRaces[0];
        }

        /// <summary>
        ///     MCP entry point. QUEUED, not inline: every icon dresses an avatar and runs a full UMA generation
        ///     plus a render, which is far too much work to do inside an MCP request (AGENTS.md section 9).
        ///     Returns "queued" or "refused: ..." so the caller can report which happened.
        /// </summary>
        public static string QueueAllClothingIcons()
        {
            return EditorJobQueue.TryBegin(
                "uma-regenerate-icons",
                RegenerateEverything,
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        /// <summary>
        ///     Regenerates the icons of every clothing folder under the characters root. The batch entry point,
        ///     so a rig or palette change can be applied to the whole project in one run.
        /// </summary>
        [MenuItem("Tools/Items/Inventory Icons/Regenerate UMA Clothing Icons", priority = -490)]
        public static void RegenerateAllClothingIcons()
        {
            var result = RegenerateEverything();
            if (result.Ok)
                Debug.Log(result.Details);
            else
                Debug.LogError(result.Error + "\n" + result.Details);
        }

        /// <summary>
        ///     Walks every clothing folder that holds an ItemDefinition and re-renders its icons. Returns the
        ///     result rather than logging it, so the menu item and the queued job share one path: the job queue
        ///     takes the EditorJobResult straight to its status file, and the menu logs its details. A run that
        ///     failed anywhere is a failing result, so a missing root or a broken rig cannot look like a clean
        ///     one.
        /// </summary>
        private static EditorJobResult RegenerateEverything()
        {
            const string root = "Assets/01_Game/03_Characters/Clothing";
            if (!AssetDatabase.IsValidFolder(root))
                return EditorJobResult.Failure("[UmaIconRegenerator] no clothing root at " + root);

            var folders = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:ItemDefinition", new[] { root }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var directory = Path.GetDirectoryName(path);
                if (directory == null) continue;

                var folder = directory.Replace('\\', '/');
                if (folder.EndsWith("/Data")) folder = folder.Substring(0, folder.Length - "/Data".Length);
                if (!folders.Contains(folder)) folders.Add(folder);
            }

            var report = new System.Text.StringBuilder();
            var regenerated = 0;
            var skipped = 0;
            var failed = 0;

            for (var i = 0; i < folders.Count; i++)
            {
                var result = RegenerateAll(folders[i]);
                regenerated += result.Regenerated;
                skipped += result.Skipped;
                failed += result.Failed;

                var folderLine = folders[i] + " -> " + result.Regenerated + " regenerated, " +
                                 result.Skipped + " skipped";
                if (result.Failed > 0) folderLine += ", " + result.Failed + " failed";
                report.AppendLine(folderLine);
                for (var l = 0; l < result.Lines.Count; l++)
                    report.AppendLine(result.Lines[l]);
            }

            // The success text is byte-identical when nothing failed; a failing run adds its count here and
            // names every individual failure in the lines above.
            report.AppendLine("done: " + regenerated + " icon(s) regenerated across " +
                              folders.Count + " folder(s), " + skipped + " skipped" +
                              (failed > 0 ? ", " + failed + " failed" : "") + ".");

            var details = report.ToString();
            return failed == 0
                ? EditorJobResult.Success(details)
                : EditorJobResult.Failure(
                    failed + " failure(s) during icon regeneration; the report names each one.", details);
        }
    }
}
#endif
