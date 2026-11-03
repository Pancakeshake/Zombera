#if UNITY_EDITOR
// UmaFinalStages.cs
// IconCapture -> Register. The last two stages before Verify.
//
// IconCapture REUSES InventoryIconRenderPipelineTool rather than reimplementing a render rig: that tool
// already has the camera, the preview root and the sprite import settings (TextureImporterType.Sprite,
// SpriteImportMode.Single, npotScale.None). The only thing this stage changes is WHERE the PNG lands -
// in the item's own folder rather than the flat Generated/ dump - and that it always overwrites.
//
// Register is the step everyone forgets. UMAAssetIndexer is an EXPLICIT index: it loads from
// Resources/AssetIndexer.asset and its automatic project scan is commented out entirely. EvilAddAsset
// updates the in-memory dictionaries, so assets resolve for the rest of THIS session and then vanish on
// the next domain reload unless ForceSave persists them. ItemSaveRegistry matters for the same class of
// reason - the save system resolves items by itemId, and an unregistered item loads as null.

using System;
using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Editor
{
    // ------------------------------------------------------------------ IconCapture

    /// <summary>Renders the item's inventory icon into the item folder and assigns it.</summary>
    public sealed class UmaIconCaptureStage : IUmaContentStage
    {
        /// <summary>
        ///     How tightly a weapon icon is framed.
        /// </summary>
        /// <remarks>
        ///     THE FRAME IS AN ORTHOGRAPHIC SQUARE, so a long thin object only fits when its DIAGONAL does:
        ///     <c>orthographicSize = bounds.extents.magnitude * FramingPadding / zoom</c>, and the default
        ///     padding is 2. At zoom 2 the two cancel and the object is framed at exactly ZERO margin against
        ///     its own bounding diagonal, which clips the ends of a katana or a sledgehammer into the cell
        ///     corners. MEASURED at zoom 2, object fill ran 0.83-0.87 for the longest weapons and the katana
        ///     was visibly cut off at the top of its cell.
        ///
        ///     At 1.3 the effective padding is ~1.54, which leaves each weapon a real margin while still
        ///     filling the cell: the same measurements come to roughly 0.48-0.69. Do not raise this back
        ///     toward 2 to "fill the cell" - filling the cell is what clipped it.
        ///
        ///     THE THREE VALUES ARE NOT A DRIFT TO COLLAPSE. The clothing path uses 1f because it frames a
        ///     garment-relative box (the slot's own bones, padded) rather than whole-object bounds, so 1 is
        ///     already the tight value there; the legacy weapons batch uses 2f on whole-prefab bounds; this 1.3
        ///     is the measured value for the canonical weapon path. Changing any of them reframes icons that
        ///     are already correct, so unify only behind a rendered comparison - the subject-fill assertion in
        ///     InventoryIconRenderPipelineTool now catches the result if one goes wrong.
        /// </remarks>
        private const float WeaponIconZoomInMultiplier = 1.3f;

        public UmaContentStageId Id => UmaContentStageId.IconCapture;

        public void Execute(UmaContentContext context)
        {
            context.Section("IconCapture");

            var item = context.Item;
            if (item == null)
            {
                context.Fail("no ItemDefinition to attach an icon to.");
                return;
            }

            WarnIfWrongScene(context);

            var iconPath = context.ItemFolder + "/Icons/" + context.ItemName + ".png";
            UmaFolderUtility.EnsureFolder(context.ItemFolder + "/Icons");

            // RENDER THE GARMENT AS WORN, not the imported model.
            //
            // The model at Model/*.fbx carries the FBX's OWN material. A garment's real appearance lives in
            // its UMA slot and overlay, which exist only once an avatar has been dressed and generated.
            // Measured: the icon rendered from Model/T-shirt.fbx is a WHITE shirt while the worn garment is
            // red with the overlay applied -- so the icon showed neither the overlay textures NOR, once
            // colour variants exist, which colour the item is. Every variant would have produced the same
            // white icon.
            var captureSource = "dressed avatar";

            if (!CaptureDressedIcon(context, iconPath, out var dressedError))
            {
                // DEGRADE, do not fail. A weapon is a static mesh with no recipe and no UMA slot, and a scene
                // with no UMAGeneratorBuiltin cannot build an avatar at all; in those cases the prefab path is
                // still the right answer.
                var prefab = ResolveVisualPrefab(context);
                if (prefab == null)
                {
                    context.Fail("no icon source: dressed avatar failed (" + dressedError +
                                 ") and no prefab to fall back to.");
                    return;
                }

                if (!InventoryIconRenderPipelineTool.CapturePrefabIconToPath(
                        prefab, iconPath, WeaponIconZoomInMultiplier,
                        InventoryIconRenderPipelineTool.IconBackgroundFor(context.Category),
                        out var prefabError))
                {
                    context.Fail("icon capture failed: dressed (" + dressedError +
                                 "), prefab (" + prefabError + ").");
                    return;
                }

                captureSource = "prefab " + AssetDatabase.GetAssetPath(prefab) +
                                "  [dressed path unavailable: " + dressedError + "]";
            }

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(iconPath);
            if (sprite == null)
            {
                context.Fail("icon was written but did not import as a Sprite: " + iconPath);
                return;
            }

            item.inventoryIcon = sprite;
            EditorUtility.SetDirty(item);

            // Save the ONE asset this stage changed, not every dirty asset in the project. A bare
            // SaveAssets() here is a project-wide flush per item on top of the other per-stage flushes, and
            // this stage's own persistence is exactly the item - the sprite is already imported by the
            // capture, and Register (which runs BEFORE this stage) saved the index and registry.
            AssetDatabase.SaveAssetIfDirty(item);

            context.Line("icon=" + iconPath + " (" + sprite.texture.width + "x" + sprite.texture.height + ")");
            context.Line("source=" + captureSource);
        }

        /// <summary>
        ///     Renders the item WORN and returns what it rendered, or falls back to the imported prefab.
        ///     <para>
        ///     The fallback matters: a weapon is a static mesh with no recipe and no UMA slot, and a scene with
        ///     no <c>UMAGeneratorBuiltin</c> cannot build an avatar at all. In those cases the old prefab path
        ///     is still the right answer, so this degrades rather than fails.
        ///     </para>
        /// </summary>
        private static bool CaptureDressedIcon(UmaContentContext context, string iconPath, out string error)
        {
            // THE RECIPE MUST BE INDEXED BEFORE THE AVATAR IS DRESSED. UMA resolves SetSlot(wardrobeSlot,
            // recipeName) through UMAAssetIndexer, which in this project is an EXPLICIT index - a recipe that
            // exists on disk but was never added is invisible to it. Measured: IconCapture runs BEFORE Register
            // (the stage that indexes), and the render produced "Unable to find slot or recipe for Slotname Chest
            // Recipename Meshy_Test_TShirt_Recipe" and drew a BARE avatar - a 512x512 icon of two naked bodies and
            // no shirt, from a pipeline that reported ok=true.
            EnsureIndexed(context);

            return UmaDressedAvatar.CaptureIcon(
                context.Recipe, context.SourceRace, context.Slot, context.Category, iconPath, out error);
        }

        /// <summary>
        ///     Makes the three assets findable by name for the rest of this session. Register still owns persisting
        ///     the index. EvilAddAsset is NOT idempotent - measured in the re-pilot, boots grew from 6 to 8
        ///     entries per type - so an asset already indexed at the same path is skipped here. This stops new
        ///     duplicates only; the existing ones wait for the compaction job.
        /// </summary>
        private static void EnsureIndexed(UmaContentContext context)
        {
            var indexer = UMAAssetIndexer.Instance;
            if (indexer == null) return;

            AddIfNotIndexed(indexer, context.Slot, typeof(SlotDataAsset));
            AddIfNotIndexed(indexer, context.Overlay, typeof(OverlayDataAsset));
            AddIfNotIndexed(indexer, context.Recipe, typeof(UMAWardrobeRecipe));
        }

        /// <summary>
        ///     EvilAddAsset always appends, so calling it twice for the same asset leaves two index entries.
        ///     An entry counts as the same asset only when its indexed PATH matches; a same-named asset at a
        ///     different path is a real duplicate the caller still has to see.
        /// </summary>
        internal static void AddIfNotIndexed(UMAAssetIndexer indexer, UnityEngine.Object asset, Type type)
        {
            if (asset == null) return;

            var path = AssetDatabase.GetAssetPath(asset);
            var existing = indexer.GetAssetItem(type, AssetItem.GetEvilName(asset));
            if (existing != null && string.Equals(existing._Path, path, StringComparison.Ordinal))
                return;

            indexer.EvilAddAsset(type, asset);
        }

        private static GameObject ResolveVisualPrefab(UmaContentContext context)
        {
            var rootPrefab = context.ItemFolder + "/" + context.ItemName + ".prefab";
            var loaded = AssetDatabase.LoadAssetAtPath<GameObject>(rootPrefab);
            if (loaded != null)
                return loaded;

            return AssetDatabase.LoadAssetAtPath<GameObject>(context.ModelAssetPath);
        }

        /// <summary>
        ///     The icon rig renders against whatever scene is ACTIVE. In a world scene that means the terrain
        ///     ends up behind the item, which is not what the project's other icons look like - they are clean
        ///     renders from the dedicated icon scene.
        ///     <para>
        ///     This only WARNS. Fixing it automatically would mean opening
        ///     <c>InventoryIconRender.unity</c>, and the tool's own open-or-create path calls
        ///     <c>SaveCurrentModifiedScenesIfUserWantsTo</c>, which PROMPTS - unacceptable from a job, and it
        ///     would also unload the user's scene. Better to produce the icon and say plainly that it was
        ///     rendered against the wrong backdrop.
        ///     </para>
        /// </summary>
        private static void WarnIfWrongScene(UmaContentContext context)
        {
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
            if (string.Equals(active, InventoryIconRenderPipelineTool.IconRenderSceneAssetPath,
                    System.StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            context.Line("WARNING icon rendered against the ACTIVE scene ('" + active + "'), not the dedicated " +
                         "icon render scene. Expect the scene backdrop behind the item. Open " +
                         "Tools > Items > Inventory Icons > Open Or Create Icon Render Scene for a clean icon.");
        }
    }

    // ------------------------------------------------------------------ Register

    /// <summary>Registers the created assets so they resolve now, after a reload, and in a build.</summary>
    public sealed class UmaRegisterStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.Register;

        public void Execute(UmaContentContext context)
        {
            context.Section("Register");

            var indexer = UMAAssetIndexer.Instance;
            if (indexer == null)
            {
                context.Fail("UMAAssetIndexer.Instance is null.");
                return;
            }

            if (context.Slot != null)
            {
                UmaIconCaptureStage.AddIfNotIndexed(indexer, context.Slot, typeof(SlotDataAsset));
                context.Line("indexed slot '" + context.Slot.slotName + "'");
            }

            if (context.Overlay != null)
            {
                UmaIconCaptureStage.AddIfNotIndexed(indexer, context.Overlay, typeof(OverlayDataAsset));
                context.Line("indexed overlay '" + context.Overlay.overlayName + "'");
            }

            if (context.Recipe != null)
            {
                // Also populates raceRecipes for this session, which is what makes SetSlot-by-name resolve.
                UmaIconCaptureStage.AddIfNotIndexed(indexer, context.Recipe, typeof(UMAWardrobeRecipe));
                context.Line("indexed recipe '" + context.Recipe.name + "'");
            }

            // Persist. Without this the assets resolve for one editor session and are absent from a build -
            // the editor-only self-heal in GetAsset<T> does not exist in a player.
            indexer.ForceSave();

            if (context.Item != null)
                RegisterItem(context);

            UmaScopedSave.Save(context, indexer);
            context.Line("shared save: AssetIndexer " + AssetDatabase.GetAssetPath(indexer));
        }

        /// <summary>
        ///     Adds the item to <c>ItemSaveRegistry</c>, which the save system resolves <c>itemId</c> through.
        ///     A missing entry does not error - the item simply loads back as null.
        /// </summary>
        private static void RegisterItem(UmaContentContext context)
        {
            var registryGuids = AssetDatabase.FindAssets("t:ItemSaveRegistry");
            if (registryGuids == null || registryGuids.Length == 0)
            {
                context.Line("NOTE no ItemSaveRegistry asset in the project; item is not registered for saves.");
                return;
            }

            for (var g = 0; g < registryGuids.Length; g++)
            {
                var path = AssetDatabase.GUIDToAssetPath(registryGuids[g]);
                var registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(path);
                if (registry == null) continue;

                registry.items ??= new List<ItemDefinition>();

                var existing = registry.items.Find(i => i != null && i.itemId == context.Item.itemId);
                if (existing != null && existing != context.Item)
                {
                    // Two assets claiming one id is a content bug: Initialize() keeps the first and only
                    // warns. Surface it rather than letting the pipeline quietly add a third.
                    context.Line("WARNING itemId '" + context.Item.itemId + "' is already held by '" +
                                 existing.name + "' (" + AssetDatabase.GetAssetPath(existing) + ").");
                }

                if (existing == null)
                {
                    registry.items.Add(context.Item);
                    EditorUtility.SetDirty(registry);
                    UmaScopedSave.Save(context, registry);
                    context.Line("shared save: ItemSaveRegistry " + path);
                    context.Line("registered in ItemSaveRegistry (" + path + "), entries=" + registry.items.Count);
                }

                return;
            }
        }
    }
}
#endif
