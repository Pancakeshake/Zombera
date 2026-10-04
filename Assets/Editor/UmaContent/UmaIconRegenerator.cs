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
            public readonly List<string> Lines = new List<string>();
        }

        /// <summary>Regenerates every clothing icon under <paramref name="itemFolder" />.</summary>
        public static Result RegenerateAll(string itemFolder)
        {
            var result = new Result();

            var dataFolder = itemFolder + "/Data";
            if (!AssetDatabase.IsValidFolder(dataFolder))
            {
                result.Lines.Add("no Data folder at " + dataFolder);
                return result;
            }

            var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
                as UMAGeneratorBuiltin;
            if (generator == null)
            {
                result.Lines.Add("no UMAGeneratorBuiltin in the open scene; icons need one to dress an avatar.");
                return result;
            }

            var guids = AssetDatabase.FindAssets("t:ItemDefinition", new[] { dataFolder });
            var iconsFolder = itemFolder + "/Icons";
            UmaFolderUtility.EnsureFolder(iconsFolder);

            for (var i = 0; i < guids.Length; i++)
            {
                var itemPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(itemPath);
                if (item == null) continue;

                var recipe = item.appearanceWardrobeRecipe as UMAWardrobeRecipe;
                if (recipe == null)
                {
                    result.Skipped++;
                    result.Lines.Add("  skip " + item.name + ": no wardrobe recipe (not UMA clothing)");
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
                    result.Skipped++;
                    result.Lines.Add("  FAILED " + item.name + ": " + error);
                    continue;
                }

                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(iconPath);
                if (sprite == null)
                {
                    result.Skipped++;
                    result.Lines.Add("  FAILED " + item.name + ": wrote " + iconPath + " but it is not a Sprite");
                    continue;
                }

                item.inventoryIcon = sprite;
                EditorUtility.SetDirty(item);

                result.Regenerated++;
                result.Lines.Add("  " + item.name + "  <- " + recipe.name + "  (" + category + ", " +
                                 sprite.texture.width + "px)");
            }

            AssetDatabase.SaveAssets();
            return result;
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
                () => EditorJobResult.Success(RegenerateEverything()),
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
            Debug.Log(RegenerateEverything());
        }

        /// <summary>
        ///     Walks every clothing folder that holds an ItemDefinition and re-renders its icons. Returns the
        ///     summary as a string rather than logging it, so the result and the menu item share one path and
        ///     the queued job can hand it straight to the job queue's details block.
        /// </summary>
        private static string RegenerateEverything()
        {
            const string root = "Assets/01_Game/03_Characters/Clothing";
            if (!AssetDatabase.IsValidFolder(root))
                return "[UmaIconRegenerator] no clothing root at " + root;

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

            for (var i = 0; i < folders.Count; i++)
            {
                var result = RegenerateAll(folders[i]);
                regenerated += result.Regenerated;
                skipped += result.Skipped;

                report.AppendLine(folders[i] + " -> " + result.Regenerated + " regenerated, " +
                                  result.Skipped + " skipped");
                for (var l = 0; l < result.Lines.Count; l++)
                    report.AppendLine(result.Lines[l]);
            }

            report.AppendLine("done: " + regenerated + " icon(s) regenerated across " +
                              folders.Count + " folder(s), " + skipped + " skipped.");
            return report.ToString();
        }
    }
}
#endif
