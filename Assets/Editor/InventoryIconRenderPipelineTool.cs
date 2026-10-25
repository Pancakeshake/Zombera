#region

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

#endregion

namespace Zombera.Editor
{
    /// <summary>
    ///     Repeatable workflow for rendering inventory item icons from prefabs.
    ///     Menu:
    ///     - Tools/Items/Inventory Icons/Open Or Create Icon Render Scene
    ///     - Tools/Items/Inventory Icons/Setup Render Rig In Active Scene
    ///     - Tools/Items/Inventory Icons/Capture Icon For Selected Prefab
    ///     - Tools/Items/Inventory Icons/Batch Capture Icons (Selected Folder)
    ///     - Tools/Items/Inventory Icons/Batch Capture Icons (Weapons Root Folder)
    ///     - Tools/Items/Inventory Icons/Batch Recapture Weapon Icons (Overwrite Existing)
    /// </summary>
    public static class InventoryIconRenderPipelineTool
    {
        /// <summary>
        ///     The dedicated icon render scene, in the project's tooling-scene folder alongside
        ///     <c>Icons.unity</c> and <c>Meshyimportscene.unity</c>.
        ///     <para>
        ///     This was <c>Assets/Scenes/Tools/InventoryIconRender.unity</c>, and neither
        ///     <c>Assets/Scenes</c> nor that path exists on disk. Every consumer that COMPARES against it -
        ///     notably <c>UmaIconCaptureStage</c> - therefore never matched, so icons rendered against
        ///     whatever scene happened to be open, terrain backdrop and all. And
        ///     <see cref="OpenOrCreateIconRenderScene" /> would have manufactured an empty scene at the dead
        ///     path and saved it there. One stale constant, two defects.
        ///     </para>
        /// </summary>
        private const string IconRenderScenePath = "Assets/00_Scenes/03_Tooling Scenes/InventoryIconRender.unity";

        /// <summary>
        ///     Path of the dedicated icon render scene, which carries the transparent background and the
        ///     key/fill lights the rig expects. Exposed so callers can CHECK they are in it - capturing from
        ///     a world scene renders the terrain behind the item, which is not what the project's icons look
        ///     like. Note that <see cref="OpenOrCreateIconRenderScene" /> cannot be used to fix that from an
        ///     automated caller, because it calls <c>SaveCurrentModifiedScenesIfUserWantsTo</c> and prompts.
        /// </summary>
        public const string IconRenderSceneAssetPath = IconRenderScenePath;
        private const string RenderTextureAssetPath = "Assets/02_Shared/Art/InventoryIcons/IconCaptureRT.renderTexture";
        private const string IconOutputFolderPath = "Assets/02_Shared/Art/InventoryIcons/Generated";
        private const string WeaponsPrefabRootFolderPath = "Assets/01_Game/05_Combat/Weapons";

        private const string RigRootName = "InventoryIconRenderRig";
        private const string PreviewRootName = "PreviewRoot";
        private const string CameraNodeName = "IconRenderCamera";
        private const string KeyLightNodeName = "KeyLight";
        private const string FillLightNodeName = "FillLight";

        /// <summary>
        ///     Icons are captured at 512, not 1024, and the number is DERIVED rather than picked.
        ///     <para>
        ///     The largest place an inventory icon is drawn is the inventory grid cell -
        ///     <c>InventoryTabController.grid.cellSize = (100, 100)</c> - with 78x78 in
        ///     <c>InventoryPanelVisualFactory</c>, 72x72 for the squad drag ghost and 40x40 for jobs. Those are
        ///     REFERENCE pixels, and the canvases use <c>ScaleWithScreenSize</c> at 1920x1080, so the real
        ///     pixel size is the reference size times the scale factor.
        ///     </para>
        ///     <para>
        ///     The accessibility text-size setting (<c>GameSettings.ApplyTextScale</c>, 0.85 to 1.4) lowers the
        ///     reference resolution, which RAISES that factor. Worst case, 4K with the largest text:
        ///     <c>3840 / (1920 / 1.4) = 2.80x</c>, so a 100 px cell is drawn at <b>280 real pixels</b>. 256
        ///     would therefore be upscaled; 512 covers it with 1.8x headroom.
        ///     </para>
        ///     <para>
        ///     The saving is the point: an icon is DXT5 in memory, so 1024x1024 costs 1.00 MB of VRAM and
        ///     512x512 costs 256 KB - a 4x cut on EVERY item in the game, and it is the dominant per-item cost
        ///     (measured: 87% of a garment, against ~0.15 MB for its mesh).
        ///     </para>
        ///     <para>
        ///     Changing this only affects NEW captures. Existing icons keep their size until they are
        ///     re-captured, so reclaiming the saving on shipped content is a re-capture pass.
        ///     </para>
        /// </summary>
        private const int RenderResolution = 512;

        /// <summary>
        ///     The layer the icon camera renders and nothing else. Isolating by LAYER rather than by clearing to
        ///     a solid colour is what actually removes the scene: a clear colour only fills pixels no geometry
        ///     drew, and the terrain is geometry sitting between the camera and the subject.
        /// </summary>
        private const string PreviewLayerName = "CharacterPreview";
        private const float CameraPitch = 30f;
        private const float CameraYaw = 35f;
        private const float FramingPadding = 1.12f;

        /// <summary>
        ///     How tightly the LEGACY weapons batch frames a whole prefab's renderable bounds.
        ///     <para>
        ///     Do not read this as the project's icon framing target. The canonical item path
        ///     (<c>UmaFinalStages</c>) uses 1.3 because it was MEASURED: at zoom 2 the longest weapons ran
        ///     0.83-0.87 fill and the katana was visibly cut off in its cell, while 1.3 leaves a real margin at
        ///     0.48-0.69. This value is the older batch default and is kept because that batch writes the
        ///     legacy flat <c>Generated/</c> folder and re-framing shipped icons is a content change, not a
        ///     framing fix. The measured repair path is what canonical icons use.
        ///     </para>
        /// </summary>
        private const float WeaponsBatchZoomInMultiplier = 2f;

        private static readonly Color TransparentBackground = new(0f, 0f, 0f, 0f);

        // An inventory icon has to read at a glance in a grid, so the backdrop carries the CATEGORY. These are
        // deliberately muted and LOW-SATURATION: the item is the subject, and a saturated backdrop competes
        // with it as well as tinting every edge by bounce.
        //
        // THEY ALSO HAVE TO CONTRAST WITH THE ITEM, and a garment can be WHITE. Measured: the clothing
        // backdrop was #E5E2DD, which against a white shirt is about a 7% luminance difference - the icon read
        // as a blank white square in the inventory, which looks like a broken icon and is not. A white garment
        // needs a backdrop far enough down the range to be visible behind it, so the light end of these is
        // bounded by that rather than by taste.
        private static readonly Color ClothingBackground = new(0.62f, 0.61f, 0.59f, 1f); // warm grey
        private static readonly Color ConsumableBackground = new(0.60f, 0.68f, 0.58f, 1f); // sage
        private static readonly Color MedicalBackground = new(0.60f, 0.68f, 0.66f, 1f); // muted teal

        /// <summary>
        ///     Weapons get a muted LIGHT RED rather than the steel grey they were originally given.
        /// </summary>
        /// <remarks>
        ///     The grey was chosen to suit a mid-tone metal object, and it fails against exactly the weapons this
        ///     project has: every gun in it is a dark near-black silhouette, so a grey backdrop sat within a few
        ///     percent of the object and the icon read as a flat smudge. Red separates a dark weapon from the
        ///     backdrop while staying inside the same low-saturation family as the other categories - a
        ///     saturated red would compete with the item and tint every edge by bounce, which is the trap the
        ///     notes above already record for clothing.
        /// </remarks>
        private static readonly Color WeaponBackground = new(0.84f, 0.64f, 0.62f, 1f); // light red

        private static readonly Color BuildingBackground = new(0.64f, 0.61f, 0.56f, 1f); // sand grey
        private static readonly Color NeutralBackground = new(0.60f, 0.60f, 0.60f, 1f); // mid grey

        /// <summary>
        ///     The backdrop for a category. Unknown categories get a neutral grey rather than a guess, so a new
        ///     item type is visibly unstyled instead of silently borrowing the wrong colour.
        ///     <para>
        ///     Matched on the category NAME because that is what every caller already has - a UMA wardrobe slot
        ///     ("Chest"), a weapon category ("Rifle"), or a future inventory category. Adding a type is one
        ///     case label here, not a new asset.
        ///     </para>
        /// </summary>
        public static Color IconBackgroundFor(string category)
        {
            switch ((category ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "chest":
                case "legs":
                case "feet":
                case "hands":
                case "helmet":
                case "shoulders":
                case "waist":
                case "cape":
                case "underwear":
                case "back":
                case "fulloutfit":
                    return ClothingBackground;

                case "food":
                case "drink":
                case "consumable":
                    return ConsumableBackground;

                case "healing":
                case "medical":
                case "medicine":
                    return MedicalBackground;

                case "pistol":
                case "rifle":
                case "shotgun":
                case "melee":
                case "bow":
                case "throwable":
                case "ammo":
                    return WeaponBackground;

                case "building":
                case "structure":
                case "prop":
                    return BuildingBackground;

                default:
                    return NeutralBackground;
            }
        }

        [MenuItem("Tools/Items/Inventory Icons/Open Or Create Icon Render Scene", priority = -500)]
        public static void OpenOrCreateIconRenderScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            EnsureFolderRecursive(Path.GetDirectoryName(IconRenderScenePath)?.Replace("\\", "/"));

            var existingScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(IconRenderScenePath);
            if (existingScene == null)
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EnsureRenderRigInActiveScene();
                EditorSceneManager.SaveScene(scene, IconRenderScenePath);
                AssetDatabase.Refresh();

                Debug.Log($"[InventoryIconRenderPipelineTool] Created icon render scene at '{IconRenderScenePath}'.");
                return;
            }

            EditorSceneManager.OpenScene(IconRenderScenePath, OpenSceneMode.Single);
            EnsureRenderRigInActiveScene();
            Debug.Log($"[InventoryIconRenderPipelineTool] Opened icon render scene '{IconRenderScenePath}'.");
        }

        [MenuItem("Tools/Items/Inventory Icons/Setup Render Rig In Active Scene", priority = -500)]
        public static void SetupRenderRigInActiveScene()
        {
            EnsureRenderRigInActiveScene();
        }

        [MenuItem("Tools/Items/Inventory Icons/Capture Icon For Selected Prefab", priority = -500)]
        public static void CaptureIconForSelectedPrefab()
        {
            var selectedPrefabs = GetSelectedPrefabAssets();
            if (selectedPrefabs.Count == 0)
            {
                EditorUtility.DisplayDialog(
                    "Capture Inventory Icon",
                    "Select a Prefab asset in the Project window first.",
                    "OK");
                return;
            }

            var rig = EnsureRenderRigInActiveScene();
            EnsureFolderRecursive(IconOutputFolderPath);

            var prefab = selectedPrefabs[0];
            var outputPath = BuildOutputPath(prefab.name);
            var success = CapturePrefabIcon(prefab, outputPath, rig, 1f, null, true, out var error);

            if (!success)
            {
                EditorUtility.DisplayDialog(
                    "Capture Inventory Icon",
                    $"Failed to render icon for '{prefab.name}'.\n\n{error}",
                    "OK");
                return;
            }

            var iconSprite = AssetDatabase.LoadAssetAtPath<Sprite>(outputPath);
            if (iconSprite != null)
            {
                Selection.activeObject = iconSprite;
                EditorGUIUtility.PingObject(iconSprite);
            }

            Debug.Log($"[InventoryIconRenderPipelineTool] Captured icon for '{prefab.name}' -> {outputPath}");
        }

        /// <summary>
        ///     Renders an inventory icon for <paramref name="prefab" /> to an EXPLICIT path.
        ///     <para>
        ///     The existing entry points all write to the single flat <c>IconOutputFolderPath</c>, which is
        ///     what the UMA content pipeline is moving away from: an item's icon belongs in that item's own
        ///     folder. This exposes the rig and the sprite-import configuration that already work rather than
        ///     reimplementing them - the only thing that differs is where the PNG lands and that it is always
        ///     overwritten (the batch path deliberately skips existing files, which would leave a stale icon
        ///     after a mesh change).
        ///     </para>
        ///     <para>
        ///     Requires an open scene, because the rig instantiates the preview into one. Call it from an
        ///     editor job, never inline in an MCP request.
        ///     </para>
        /// </summary>
        public static bool CapturePrefabIconToPath(
            GameObject prefab,
            string outputPath,
            float zoomInMultiplier,
            out string error)
        {
            return CapturePrefabIconToPath(prefab, outputPath, zoomInMultiplier, null, out error);
        }

        /// <summary>
        ///     As above, with an explicit backdrop for the icon. <paramref name="background" /> null means the
        ///     neutral default; see <see cref="IconBackgroundFor" /> for the per-category colours.
        /// </summary>
        /// <remarks>
        ///     WHY THIS OVERLOAD EXISTS. The dressed-avatar path already passed a per-category backdrop, but the
        ///     PREFAB path had no way to - so every weapon, which is the path weapons actually take (a weapon is
        ///     a static mesh with no recipe and no slot), rendered onto <see cref="NeutralBackground"/>. The
        ///     <see cref="WeaponBackground"/> colour was defined and reachable through
        ///     <see cref="IconBackgroundFor" /> the whole time and simply never reached a weapon icon.
        /// </remarks>
        public static bool CapturePrefabIconToPath(
            GameObject prefab,
            string outputPath,
            float zoomInMultiplier,
            Color? background,
            out string error)
        {
            return CapturePrefabIconToPath(prefab, outputPath, zoomInMultiplier, background, true, out error);
        }

        /// <summary>
        ///     Renders a DIAGNOSTIC frame and writes it WITHOUT the subject-fill assertion.
        ///     <para>
        ///     A probe deliberately renders a frame that may be too small - the Glock measures 0.18 fill at the
        ///     repair path's seed zoom of 2, and the framing loop's entire job is to enlarge a low-fill probe -
        ///     so asserting here would abort the measurement instead of a bad icon. Only this entry point is
        ///     exempt; every path that produces an ICON goes through the asserted overloads above, and probe
        ///     files land outside <c>Assets/</c> under <c>artifacts/icon-probe</c>.
        ///     </para>
        /// </summary>
        internal static bool CaptureProbeIconToPath(
            GameObject prefab,
            string outputPath,
            float zoomInMultiplier,
            Color? background,
            out string error)
        {
            return CapturePrefabIconToPath(prefab, outputPath, zoomInMultiplier, background, false, out error);
        }

        /// <summary>
        ///     The one prefab capture path. <paramref name="requireSubjectFill" /> is false only for the
        ///     diagnostic override above; see <see cref="IconSubjectFill.MinimumPlausibleFill" />.
        /// </summary>
        private static bool CapturePrefabIconToPath(
            GameObject prefab,
            string outputPath,
            float zoomInMultiplier,
            Color? background,
            bool requireSubjectFill,
            out string error)
        {
            error = null;

            if (prefab == null)
            {
                error = "prefab is null.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(outputPath))
            {
                error = "outputPath is empty.";
                return false;
            }

            var folder = Path.GetDirectoryName(outputPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(folder))
                EnsureFolderRecursive(folder);

            var rig = EnsureRenderRigInActiveScene();
            return CapturePrefabIcon(prefab, outputPath, rig, zoomInMultiplier, background, requireSubjectFill,
                out error);
        }

        [MenuItem("Tools/Items/Inventory Icons/Batch Capture Icons (Selected Folder)", priority = -500)]
        public static void BatchCaptureIconsFromSelectedFolder()
        {
            if (!TryGetSelectedFolderPath(out var folderPath))
            {
                EditorUtility.DisplayDialog(
                    "Batch Capture Inventory Icons",
                    "Select a folder in the Project window that contains item prefabs.",
                    "OK");
                return;
            }

            RunBatchCaptureIconsFromRootFolder(folderPath, "Batch Capturing Inventory Icons", null, 1f);
        }

        [MenuItem("Tools/Items/Inventory Icons/Batch Capture Icons (Weapons Root Folder)", priority = -500)]
        public static void BatchCaptureIconsFromWeaponsRootFolder()
        {
            RunBatchCaptureIconsFromRootFolder(WeaponsPrefabRootFolderPath,
                "Batch Capturing Inventory Icons (Weapons Root)", null, WeaponsBatchZoomInMultiplier);
        }

        /// <summary>
        ///     Re-renders every weapon icon, REPLACING any icon that already exists.
        ///     <para>
        ///     The plain batch deliberately skips an icon that is already on disk, so a badly framed icon - the
        ///     nine weapons whose icons rendered at the wrong zoom - could only be regenerated by deleting the
        ///     PNGs by hand first. This is the explicit override for exactly that repair. Every other batch
        ///     entry point keeps the skip, because re-rendering the whole library should not be a side effect
        ///     of a routine capture.
        ///     </para>
        /// </summary>
        [MenuItem("Tools/Items/Inventory Icons/Batch Recapture Weapon Icons (Overwrite Existing)", priority = -499)]
        public static void BatchRecaptureWeaponIconsOverwriteExisting()
        {
            RunBatchCaptureIconsFromRootFolder(WeaponsPrefabRootFolderPath,
                "Recapturing Inventory Icons (Weapons Root, Overwrite)",
                null, WeaponsBatchZoomInMultiplier, overwriteExisting: true);
        }

        public static void BatchCaptureIconsFromRootFolder(
            string rootFolderPath,
            string progressTitle = "Batch Capturing Inventory Icons",
            IReadOnlyList<string> excludedFolderPaths = null,
            float zoomInMultiplier = 1f)
        {
            RunBatchCaptureIconsFromRootFolder(rootFolderPath, progressTitle, excludedFolderPaths, zoomInMultiplier);
        }

        private static void RunBatchCaptureIconsFromRootFolder(
            string rootFolderPath,
            string progressTitle,
            IReadOnlyList<string> excludedFolderPaths,
            float zoomInMultiplier,
            bool overwriteExisting = false)
        {
            var normalizedRootFolderPath = rootFolderPath?.Replace("\\", "/");
            if (string.IsNullOrWhiteSpace(normalizedRootFolderPath) || !AssetDatabase.IsValidFolder(normalizedRootFolderPath))
            {
                EditorUtility.DisplayDialog(
                    "Batch Capture Inventory Icons",
                    $"Root folder is invalid or missing: '{rootFolderPath}'.",
                    "OK");
                return;
            }

            var prefabGuids = AssetDatabase.FindAssets("t:Prefab", new[] { normalizedRootFolderPath });
            if (prefabGuids == null || prefabGuids.Length == 0)
            {
                EditorUtility.DisplayDialog(
                    "Batch Capture Inventory Icons",
                    $"No prefab assets found in '{normalizedRootFolderPath}'.",
                    "OK");
                return;
            }

            Array.Sort(prefabGuids, StringComparer.Ordinal);

            var rig = EnsureRenderRigInActiveScene();
            EnsureFolderRecursive(IconOutputFolderPath);

            var successCount = 0;
            var skippedExistingCount = 0;
            var skippedExcludedCount = 0;
            var failureCount = 0;
            var failures = new List<string>();

            try
            {
                for (var i = 0; i < prefabGuids.Length; i++)
                {
                    var prefabPath = AssetDatabase.GUIDToAssetPath(prefabGuids[i]);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                    if (prefab == null)
                    {
                        failureCount++;
                        failures.Add($"(null) {prefabPath}");
                        continue;
                    }

                    EditorUtility.DisplayProgressBar(
                        progressTitle,
                        $"Rendering {prefab.name} ({i + 1}/{prefabGuids.Length})",
                        (i + 1f) / prefabGuids.Length);

                    var outputPath = BuildOutputPath(prefab.name);
                    if (IsAssetPathInExcludedFolders(prefabPath, excludedFolderPaths))
                    {
                        skippedExcludedCount++;
                        continue;
                    }

                    if (!overwriteExisting &&
                        (AssetDatabase.LoadAssetAtPath<Sprite>(outputPath) != null ||
                         File.Exists(Path.GetFullPath(outputPath))))
                    {
                        skippedExistingCount++;
                        continue;
                    }

                    var success = CapturePrefabIcon(prefab, outputPath, rig, zoomInMultiplier, null, true,
                        out var error);
                    if (success)
                    {
                        successCount++;
                    }
                    else
                    {
                        failureCount++;
                        failures.Add($"{prefab.name}: {error}");
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            var summary =
                $"Root Folder: {normalizedRootFolderPath}\nPrefabs Found: {prefabGuids.Length}\nOverwrite Existing: {overwriteExisting}\nCaptured: {successCount}\nSkipped (Already Exists): {skippedExistingCount}\nSkipped (Excluded Folder): {skippedExcludedCount}\nFailed: {failureCount}\nOutput: {IconOutputFolderPath}";
            if (failures.Count > 0) summary += "\n\nFailures:\n- " + string.Join("\n- ", failures);

            Debug.Log($"[InventoryIconRenderPipelineTool] Batch capture complete.\n{summary}");
            EditorUtility.DisplayDialog("Batch Capture Inventory Icons", summary, "OK");
        }

        private static RenderRig EnsureRenderRigInActiveScene()
        {
            var rigRoot = FindOrCreateRoot();
            var previewRoot = FindOrCreateChild(rigRoot, PreviewRootName);
            ResetLocalTransform(previewRoot, Vector3.zero, Quaternion.identity, Vector3.one);

            var cameraNode = FindOrCreateChild(rigRoot, CameraNodeName);
            var camera = cameraNode.GetComponent<Camera>();
            if (camera == null) camera = cameraNode.gameObject.AddComponent<Camera>();

            ConfigureCamera(camera);

            var keyLightNode = FindOrCreateChild(rigRoot, KeyLightNodeName);
            ConfigureDirectionalLight(keyLightNode, new Color(1f, 0.98f, 0.95f, 1f), 1.15f, new Vector3(42f, -36f, 0f));

            var fillLightNode = FindOrCreateChild(rigRoot, FillLightNodeName);
            ConfigureDirectionalLight(fillLightNode, new Color(0.75f, 0.80f, 1f, 1f), 0.35f,
                new Vector3(18f, 135f, 0f));

            var captureTexture = EnsureCaptureRenderTexture();
            camera.targetTexture = captureTexture;

            // MarkSceneDirty THROWS in play mode ("This cannot be used during play mode"), which took out the
            // whole capture rather than just the dirty flag. The flag is a convenience - it tells the editor the
            // rig was added so the scene is not silently modified - and it is not worth failing a render over.
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            return new RenderRig(rigRoot, previewRoot, camera, captureTexture);
        }

        private static bool CapturePrefabIcon(
            GameObject prefab,
            string outputPath,
            RenderRig rig,
            float zoomInMultiplier,
            Color? background,
            bool requireSubjectFill,
            out string error)
        {
            error = null;

            if (prefab == null)
            {
                error = "Selected prefab is null.";
                return false;
            }

            ClearPreviewRoot(rig.PreviewRoot);

            var instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (instance == null) instance = Object.Instantiate(prefab);

            if (instance == null)
            {
                error = "Failed to instantiate prefab.";
                return false;
            }

            try
            {
                instance.name = prefab.name + "_Preview";
                return CaptureInstance(instance, outputPath, rig, zoomInMultiplier, null, background,
                    requireSubjectFill, out error);
            }
            finally
            {
                // A prefab preview is OURS to destroy; a caller-supplied live object is not.
                if (instance != null) Object.DestroyImmediate(instance);
            }
        }

        /// <summary>
        ///     Captures an icon from a GameObject the CALLER already built, rather than from a prefab asset.
        ///     <para>
        ///     This exists because a UMA garment cannot be shown by rendering its imported model. That model
        ///     carries the FBX's own material; the garment's actual appearance comes from the UMA slot and
        ///     overlay, which only exist once an avatar has been dressed and generated. Measured: the icon
        ///     rendered from <c>Model/T-shirt.fbx</c> is a WHITE shirt while the worn garment is red, so a
        ///     colour variant would produce an icon identical to every other variant.
        ///     </para>
        ///     <para>
        ///     The caller keeps ownership: this does NOT destroy <paramref name="instance" />, and it DOES
        ///     reparent it under the rig's preview root and recentre it, so pass a temporary.
        ///     </para>
        /// </summary>
        public static bool CaptureLiveObjectIconToPath(
            GameObject instance,
            string outputPath,
            float zoomInMultiplier,
            out string error)
        {
            return CaptureLiveObjectIconToPath(instance, outputPath, null, zoomInMultiplier, out error);
        }

        /// <summary>
        ///     As above, but frames an explicit WORLD-SPACE box instead of the whole object.
        ///     <para>
        ///     A dressed avatar's renderable bounds are the entire body, so framing on them produces a
        ///     full-body photograph with the garment small in the middle - measured, a 512px icon of a t-shirt
        ///     on a naked avatar. <paramref name="framingBounds" /> lets the caller frame just the part the
        ///     icon is OF, which for a garment is the region its weighted bones occupy.
        ///     </para>
        /// </summary>
        public static bool CaptureLiveObjectIconToPath(
            GameObject instance,
            string outputPath,
            Bounds? framingBounds,
            float zoomInMultiplier,
            out string error)
        {
            return CaptureLiveObjectIconToPath(instance, outputPath, framingBounds, zoomInMultiplier, null, out error);
        }

        /// <summary>
        ///     As above, with an explicit backdrop for the icon. <paramref name="background" /> null means the
        ///     neutral default; see <see cref="IconBackgroundFor" /> for the per-category colours.
        /// </summary>
        public static bool CaptureLiveObjectIconToPath(
            GameObject instance,
            string outputPath,
            Bounds? framingBounds,
            float zoomInMultiplier,
            Color? background,
            out string error)
        {
            error = null;
            if (instance == null)
            {
                error = "Live object is null.";
                return false;
            }

            var rig = EnsureRenderRigInActiveScene();
            ClearPreviewRoot(rig.PreviewRoot);
            return CaptureInstance(instance, outputPath, rig, zoomInMultiplier, framingBounds, background, true,
                out error);
        }

        /// <summary>
        ///     The framing and render both entry points share, once the object is in the preview root.
        ///     <paramref name="requireSubjectFill" /> is false only for diagnostic probe renders; every icon
        ///     producer passes true.
        /// </summary>
        private static bool CaptureInstance(
            GameObject instance,
            string outputPath,
            RenderRig rig,
            float zoomInMultiplier,
            Bounds? framingBounds,
            Color? background,
            bool requireSubjectFill,
            out string error)
        {
            error = null;

            if (instance.transform.parent != rig.PreviewRoot)
                instance.transform.SetParent(rig.PreviewRoot, false);

            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            // ISOLATE THE SUBJECT, or the scene renders behind it. The camera was ALREADY clearing to a solid
            // colour, and the terrain still filled the frame - because the terrain is GEOMETRY inside the
            // frustum, closer to the camera than the subject, and a clear colour cannot remove geometry.
            // Putting the subject on the preview layer and pointing the camera's culling mask at only that
            // layer is what actually makes the backdrop mean anything, whatever scene happens to be open.
            ApplyPreviewLayer(instance);

            if (!TryGetRenderableBounds(instance, out var bounds))
            {
                error = "No Renderer found on the object.";
                return false;
            }

            // Center object bounds at world origin for consistent framing.
            instance.transform.position -= bounds.center;

            // An explicit box was measured BEFORE the recentre, so it has to move with the object.
            if (framingBounds.HasValue)
                bounds = Shift(framingBounds.Value, -bounds.center);
            else if (!TryGetRenderableBounds(instance, out bounds))
            {
                error = "Failed to recalculate renderer bounds.";
                return false;
            }

            FrameCameraToBounds(rig.Camera, bounds, zoomInMultiplier);

            rig.Camera.clearFlags = CameraClearFlags.SolidColor;
            rig.Camera.backgroundColor = background ?? NeutralBackground;

            // THE RIG'S AMBIENT IS SCOPED TO THE RENDER, because RenderSettings belongs to the open scene, not to the
            // rig: a flat ambient is what makes an icon independent of whatever environment the user's scene carries,
            // and leaving it behind would silently relight that scene. The sweeper removes the rig but cannot remove
            // RenderSettings, so the values being replaced are saved here and put back in the finally - including when
            // the render fails.
            var priorAmbientMode = RenderSettings.ambientMode;
            var priorAmbientLight = RenderSettings.ambientLight;
            try
            {
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.55f, 1f);
                return RenderCameraToPng(rig.Camera, rig.RenderTexture, outputPath, requireSubjectFill, out error);
            }
            finally
            {
                RenderSettings.ambientMode = priorAmbientMode;
                RenderSettings.ambientLight = priorAmbientLight;
            }
        }

        /// <summary>
        ///     Moves an object and its children onto the preview layer, creating the layer if the project has
        ///     not defined it. Without this the camera's culling mask has nothing to point at and the scene
        ///     shows through.
        /// </summary>
        private static void ApplyPreviewLayer(GameObject instance)
        {
            var layer = EnsurePreviewLayer();
            if (layer < 0) return;

            var transforms = instance.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < transforms.Length; i++)
                transforms[i].gameObject.layer = layer;
        }

        private static int _previewLayer = int.MinValue;

        private static int EnsurePreviewLayer()
        {
            if (_previewLayer != int.MinValue)
                return _previewLayer;

            _previewLayer = LayerMask.NameToLayer(PreviewLayerName);
            if (_previewLayer >= 0)
                return _previewLayer;

            // Not defined in this project: say so once rather than silently rendering the scene behind every
            // icon, which is the failure this exists to prevent.
            Debug.LogWarning("[InventoryIcon] Layer '" + PreviewLayerName + "' is not defined, so icon " +
                             "captures will render whatever scene is open behind the subject. Add it under " +
                             "Project Settings > Tags and Layers.");
            _previewLayer = -1;
            return _previewLayer;
        }

        private static Bounds Shift(Bounds bounds, Vector3 offset) =>
            new Bounds(bounds.center + offset, bounds.size);

        private static void FrameCameraToBounds(Camera camera, Bounds bounds, float zoomInMultiplier)
        {
            var viewDirection = (Quaternion.Euler(CameraPitch, CameraYaw, 0f) * Vector3.forward).normalized;
            var radius = Mathf.Max(0.08f, bounds.extents.magnitude);
            var clampedZoom = Mathf.Max(0.01f, zoomInMultiplier);

            camera.orthographic = true;
            camera.orthographicSize = radius * FramingPadding / clampedZoom;

            var distance = Mathf.Max(2f, radius * 4f);
            var target = bounds.center;

            camera.transform.position = target - viewDirection * distance;
            camera.transform.rotation = Quaternion.LookRotation(viewDirection, Vector3.up);

            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = Mathf.Max(40f, distance + radius * 8f);
        }

        private static bool RenderCameraToPng(Camera camera, RenderTexture targetTexture, string outputPath,
            bool requireSubjectFill, out string error)
        {
            error = null;

            if (camera == null)
            {
                error = "Camera is missing.";
                return false;
            }

            if (targetTexture == null)
            {
                error = "RenderTexture is missing.";
                return false;
            }

            EnsureFolderRecursive(Path.GetDirectoryName(outputPath)?.Replace("\\", "/"));

            var previousActive = RenderTexture.active;
            var previousTarget = camera.targetTexture;

            Texture2D texture = null;

            try
            {
                camera.targetTexture = targetTexture;
                camera.Render();

                RenderTexture.active = targetTexture;

                texture = new Texture2D(targetTexture.width, targetTexture.height, TextureFormat.RGBA32, false);
                texture.ReadPixels(new Rect(0, 0, targetTexture.width, targetTexture.height), 0, 0);
                texture.Apply(false, false);

                // ASSERT ON THE PIXELS, BEFORE THE PNG EXISTS. This is the one place every icon-producing path
                // converges (clothing, weapon stage, batch, repair), and a written-then-rejected icon would be
                // locked in: both the icon batch and the repair guard key on the file already being there.
                // The backdrop is the colour the camera was just cleared to, so the measurement needs no
                // assumption about which category rendered.
                if (requireSubjectFill &&
                    !TryAssertSubjectFill(texture, camera.backgroundColor, outputPath, out error))
                    return false;

                var pngBytes = texture.EncodeToPNG();
                if (pngBytes == null || pngBytes.Length == 0)
                {
                    error = "PNG encoding failed.";
                    return false;
                }

                var fullPath = Path.GetFullPath(outputPath);
                File.WriteAllBytes(fullPath, pngBytes);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                if (texture != null) Object.DestroyImmediate(texture);

                RenderTexture.active = previousActive;
                camera.targetTexture = previousTarget;
            }

            AssetDatabase.ImportAsset(outputPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            var importer = AssetImporter.GetAtPath(outputPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.isReadable = false;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.SaveAndReimport();
            }

            return true;
        }

        /// <summary>
        ///     Rejects a render whose SUBJECT covers an implausibly small part of the frame - the case that used
        ///     to reach disk as an icon indistinguishable from an empty one. Measured with the shared
        ///     <see cref="IconSubjectFill" /> primitive against the colour the camera was cleared to.
        ///     <para>
        ///     An "entirely backdrop" frame fails inside the measurement; a low-but-nonzero fill fails the floor.
        ///     A frame with NO backdrop at all passes when its fill is high, which is deliberate: a garment
        ///     framed on its own bones fills the canvas and its body overflows, and that is a legitimate icon.
        ///     </para>
        /// </summary>
        private static bool TryAssertSubjectFill(Texture2D texture, Color backdrop, string outputPath,
            out string error)
        {
            error = null;

            if (!IconSubjectFill.TryMeasure(texture.GetPixels32(), texture.width, texture.height,
                    (Color32)backdrop, out var fill, out _, out var measureError))
            {
                error = "icon not written: " + measureError + " (" + outputPath + ").";
                return false;
            }

            if (fill >= IconSubjectFill.MinimumPlausibleFill)
                return true;

            error = "icon not written: the subject fills " + fill.ToString("P0") + " of the " +
                    texture.width + "px canvas, below the " +
                    IconSubjectFill.MinimumPlausibleFill.ToString("P0") + " floor. The render is empty, the " +
                    "subject is outside the frame, or the backdrop is covering it (" + outputPath + ").";
            return false;
        }

        private static bool TryGetRenderableBounds(GameObject root, out Bounds bounds)
        {
            bounds = default;
            if (root == null) return false;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var found = false;

            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null) continue;

                if (!found)
                {
                    bounds = renderer.bounds;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            return found;
        }

        private static void ClearPreviewRoot(Transform previewRoot)
        {
            if (previewRoot == null) return;

            for (var i = previewRoot.childCount - 1; i >= 0; i--)
            {
                var child = previewRoot.GetChild(i);
                if (child != null) Object.DestroyImmediate(child.gameObject);
            }
        }

        private static Transform FindOrCreateRoot()
        {
            var existing = GameObject.Find(RigRootName);
            if (existing != null) return existing.transform;

            var created = new GameObject(RigRootName);
            Undo.RegisterCreatedObjectUndo(created, "Create Icon Render Rig");
            return created.transform;
        }

        private static Transform FindOrCreateChild(Transform parent, string childName)
        {
            var child = parent.Find(childName);
            if (child != null) return child;

            var childObject = new GameObject(childName);
            childObject.transform.SetParent(parent, false);
            Undo.RegisterCreatedObjectUndo(childObject, "Create Icon Render Rig Node");
            return childObject.transform;
        }

        private static void ConfigureCamera(Camera camera)
        {
            if (camera == null) return;

            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = TransparentBackground;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 100f;
            camera.orthographicSize = 1f;

            // SEE ONLY THE SUBJECT. The camera used to render the whole scene with a transparent clear, which
            // is why icons came back with terrain behind them; see PreviewLayerName.
            var previewLayer = EnsurePreviewLayer();
            if (previewLayer >= 0)
                camera.cullingMask = 1 << previewLayer;

            var t = camera.transform;
            t.localPosition = new Vector3(0f, 0f, -4f);
            t.localRotation = Quaternion.Euler(CameraPitch, CameraYaw, 0f);
            t.localScale = Vector3.one;
        }

        private static void ConfigureDirectionalLight(Transform lightNode, Color color, float intensity, Vector3 euler)
        {
            if (lightNode == null) return;

            var light = lightNode.GetComponent<Light>();
            if (light == null) light = lightNode.gameObject.AddComponent<Light>();

            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.shadows = LightShadows.None;

            ResetLocalTransform(lightNode, Vector3.zero, Quaternion.Euler(euler), Vector3.one);
        }

        private static void ResetLocalTransform(Transform transformToReset, Vector3 position, Quaternion rotation,
            Vector3 scale)
        {
            if (transformToReset == null) return;

            transformToReset.localPosition = position;
            transformToReset.localRotation = rotation;
            transformToReset.localScale = scale;
        }

        private static RenderTexture EnsureCaptureRenderTexture()
        {
            EnsureFolderRecursive(Path.GetDirectoryName(RenderTextureAssetPath)?.Replace("\\", "/"));

            var renderTexture = AssetDatabase.LoadAssetAtPath<RenderTexture>(RenderTextureAssetPath);
            if (renderTexture == null)
            {
                renderTexture = new RenderTexture(RenderResolution, RenderResolution, 24, RenderTextureFormat.ARGB32)
                {
                    antiAliasing = 1,
                    useMipMap = false,
                    autoGenerateMips = false,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    name = "IconCaptureRT"
                };

                AssetDatabase.CreateAsset(renderTexture, RenderTextureAssetPath);
                AssetDatabase.SaveAssets();
            }

            var changed = false;

            if (renderTexture.width != RenderResolution || renderTexture.height != RenderResolution)
            {
                renderTexture.Release();
                renderTexture.width = RenderResolution;
                renderTexture.height = RenderResolution;
                changed = true;
            }

            if (renderTexture.antiAliasing != 1)
            {
                renderTexture.antiAliasing = 1;
                changed = true;
            }

            if (renderTexture.useMipMap)
            {
                renderTexture.useMipMap = false;
                changed = true;
            }

            if (renderTexture.autoGenerateMips)
            {
                renderTexture.autoGenerateMips = false;
                changed = true;
            }

            if (changed)
            {
                EditorUtility.SetDirty(renderTexture);
                AssetDatabase.SaveAssets();
            }

            if (!renderTexture.IsCreated()) renderTexture.Create();

            return renderTexture;
        }

        private static List<GameObject> GetSelectedPrefabAssets()
        {
            var selectedAssets = Selection.GetFiltered(typeof(GameObject), SelectionMode.Assets);
            var prefabs = new List<GameObject>(selectedAssets.Length);

            for (var i = 0; i < selectedAssets.Length; i++)
            {
                var gameObject = selectedAssets[i] as GameObject;
                if (gameObject == null) continue;

                if (PrefabUtility.GetPrefabAssetType(gameObject) == PrefabAssetType.NotAPrefab) continue;

                prefabs.Add(gameObject);
            }

            return prefabs;
        }

        private static bool TryGetSelectedFolderPath(out string folderPath)
        {
            folderPath = null;

            if (Selection.activeObject == null) return false;

            var path = AssetDatabase.GetAssetPath(Selection.activeObject);
            if (string.IsNullOrWhiteSpace(path)) return false;

            path = path.Replace("\\", "/");

            if (AssetDatabase.IsValidFolder(path))
            {
                folderPath = path;
                return true;
            }

            return false;
        }

        private static bool IsAssetPathInExcludedFolders(string assetPath, IReadOnlyList<string> excludedFolderPaths)
        {
            if (string.IsNullOrWhiteSpace(assetPath) || excludedFolderPaths == null || excludedFolderPaths.Count == 0)
                return false;

            var normalizedAssetPath = assetPath.Replace("\\", "/").TrimEnd('/');

            for (var i = 0; i < excludedFolderPaths.Count; i++)
            {
                var excluded = excludedFolderPaths[i];
                if (string.IsNullOrWhiteSpace(excluded)) continue;

                var normalizedExcluded = excluded.Replace("\\", "/").TrimEnd('/');
                if (string.IsNullOrWhiteSpace(normalizedExcluded)) continue;

                if (normalizedAssetPath.Equals(normalizedExcluded, StringComparison.OrdinalIgnoreCase) ||
                    normalizedAssetPath.StartsWith(normalizedExcluded + "/", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static string BuildOutputPath(string prefabName)
        {
            var safeName = string.IsNullOrWhiteSpace(prefabName) ? "Icon" : prefabName.Trim();
            foreach (var invalidChar in Path.GetInvalidFileNameChars()) safeName = safeName.Replace(invalidChar, '_');

            return $"{IconOutputFolderPath}/{safeName}.png";
        }

        private static void EnsureFolderRecursive(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath)) return;

            folderPath = folderPath.Replace("\\", "/");
            if (AssetDatabase.IsValidFolder(folderPath)) return;

            var parts = folderPath.Split('/');
            if (parts.Length == 0 || !string.Equals(parts[0], "Assets", StringComparison.Ordinal))
                throw new InvalidOperationException($"Folder path must start with 'Assets': {folderPath}");

            var current = "Assets";
            for (var i = 1; i < parts.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(parts[i])) continue;

                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);

                current = next;
            }
        }

        private readonly struct RenderRig
        {
            public readonly Transform Root;
            public readonly Transform PreviewRoot;
            public readonly Camera Camera;
            public readonly RenderTexture RenderTexture;

            public RenderRig(Transform root, Transform previewRoot, Camera camera, RenderTexture renderTexture)
            {
                Root = root;
                PreviewRoot = previewRoot;
                Camera = camera;
                RenderTexture = renderTexture;
            }
        }
    }
}