// DressedPlayerBoard.cs
// Dresses a male UMA avatar and renders it from the Clothes Fitting scene's cameras - CONFIG BY CONFIG, so one
// broken item cannot contaminate the reading of another.
//
// WHY CONFIGS AND NOT "EQUIP EVERYTHING". The first version equipped all five items at once and the result was
// unreadable: a distorted backpack and a collapsed shirt overlapping at the chest, so it was impossible to say
// which item was at fault - or whether the harness was. Every config here is built on a FRESH avatar and
// rendered from the same cameras, and the "bare" config is the control: if bare looks wrong, the harness is
// wrong; if bare looks right and shirt does not, the item is wrong.
//
// WHY SetSlot(UMATextRecipe). The name-based overload, SetSlot(wearableSlot, recipeName), resolves by name and
// fails SILENTLY when a recipe is not indexed - that is what produced bare-avatar icons earlier. This overload
// takes the asset and RETURNS FALSE when the recipe is incompatible with the active race
// (DynamicCharacterAvatar.cs:1834), so a refusal is reportable instead of invisible.
//
// WHERE THE RECIPES LIVE: <Item>/UMA_<Item>/<Item>_Recipe.asset - NOT <Item>/Data/. Data holds the
// ItemDefinition and ArmorData; loading those as a UMAWardrobeRecipe yields null for every item.
//
// Runs as an EditorJobQueue job (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;
using Zombera.Editor;

public static class DressedPlayerBoard
{
    private const string Race = "HumanMale";
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    private const string ReportRelative = "artifacts/uma-fit/dressed-player.txt";
    private const string ImageRelativeDir = "artifacts/uma-fit";
    private const string JobName = "dressed-player-board";

    private const int Width = 1024;
    private const int Height = 1024;

    private const string ShirtRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_Recipe.asset";

    /// <summary>
    ///     One row per render. "bare" is the CONTROL: same avatar, same cameras, no clothing. Without it a bad
    ///     shirt and a bad harness look identical.
    ///     <para>
    ///     `BindPose` is the decisive variable. The shirt was reported as fitting correctly in a T-pose view but
    ///     spiking in the posed render, which localises the fault to SKINNING rather than geometry - and a
    ///     re-export through the same pipeline would rebuild the slot from the same weights and reproduce it. So
    ///     the same shirt is rendered twice: once posed (as before) and once with no animation controller, which
    ///     leaves the skeleton at bind.
    ///     </para>
    /// </summary>
    private static readonly (string Label, string[] Recipes, bool BindPose)[] Configs =
    {
        ("bare", new string[0], false),
        ("shirt-posed", new[] { ShirtRecipe }, false),
        ("shirt-bind", new[] { ShirtRecipe }, true)
    };

    private static readonly string[] CameraNames = { "Camera_Front", "Camera_Back" };

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
            return "refused: " + error;

        return "queued: " + JobName + ". Images: " + ImageRelativeDir + "/equip-*.png";
    }

    private static EditorJobResult Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";

        try
        {
            var active = EnsureFittingScene(out var sceneError);
            if (active.name != SceneName)
            {
                sb.AppendLine("FAILED: " + sceneError);
                Write(projectRoot, sb);
                return EditorJobResult.Failure(sceneError, sb.ToString());
            }

            var generator = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBase>(
                FindObjectsInactive.Include) as UMAGeneratorBuiltin;
            if (generator == null)
            {
                const string noGenerator = "no UMAGeneratorBuiltin in the open scene.";
                sb.AppendLine("FAILED: " + noGenerator);
                Write(projectRoot, sb);
                return EditorJobResult.Failure(noGenerator, sb.ToString());
            }

            sb.AppendLine("scene='" + active.name + "' generator='" + generator.name + "' race=" + Race);
            Directory.CreateDirectory(Path.Combine(projectRoot,
                ImageRelativeDir.Replace('/', Path.DirectorySeparatorChar)));

            var written = 0;

            for (var c = 0; c < Configs.Length; c++)
            {
                var label = Configs[c].Label;
                var recipes = Configs[c].Recipes;

                sb.AppendLine();
                sb.AppendLine("=== CONFIG '" + label + "' (" + recipes.Length + " item(s)) ===");

                var avatarObject = BuildAvatar(generator, sb, recipes, Configs[c].BindPose);
                try
                {
                    if (avatarObject == null)
                    {
                        sb.AppendLine("  SKIPPED: avatar did not build");
                        continue;
                    }

                    var avatarComponent = avatarObject.GetComponent<DynamicCharacterAvatar>();
                    if (TryMeasure(avatarObject, out var height, out var depth))
                        sb.AppendLine("  measured height=" + height.ToString("F3") + " m depth=" +
                                      depth.ToString("F3") + " m");

                    // Renderer count and total vertices: a garment that collapses still reports its slot, but
                    // the combined vertex count tells you whether its geometry survived into the merge.
                    var skinned = avatarObject.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    var verts = 0;
                    for (var s = 0; s < skinned.Length; s++)
                        if (skinned[s] != null && skinned[s].sharedMesh != null)
                            verts += skinned[s].sharedMesh.vertexCount;
                    sb.AppendLine("  renderers=" + skinned.Length + " combinedVerts=" + verts);

                    for (var v = 0; v < CameraNames.Length; v++)
                    {
                        var image = CaptureView(projectRoot, CameraNames[v], label, out var captureError);
                        if (image == null)
                        {
                            sb.AppendLine("  camera '" + CameraNames[v] + "' failed: " + captureError);
                            continue;
                        }

                        written++;
                        sb.AppendLine("  wrote " + image);
                    }
                }
                finally
                {
                    if (avatarObject != null)
                        UnityEngine.Object.DestroyImmediate(avatarObject);
                }
            }

            Write(projectRoot, sb);

            if (written == 0)
                return EditorJobResult.Failure("no camera produced an image", sb.ToString());

            return EditorJobResult.Success("rendered " + Configs.Length + " config(s), " + written + " image(s)");
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(projectRoot, sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
    }

    /// <summary>Builds, dresses and generates one avatar. Returns null when it cannot be generated.</summary>
    private static GameObject BuildAvatar(UMAGeneratorBuiltin generator, StringBuilder sb, string[] recipes, bool bindPose)
    {
        // At the ORIGIN: the scene's cameras are aimed at (0, 1.05, 0), so a single figure centred there is
        // framed exactly with nothing re-aimed, and every config is framed identically.
        var avatarObject = new GameObject("Dressed_" + Race);
        avatarObject.transform.position = Vector3.zero;
        avatarObject.AddComponent<Animator>();

        var avatar = avatarObject.AddComponent<DynamicCharacterAvatar>();

        // The three editor-time requirements the icon and preview paths both document.
        avatar.markNotReadable = false;
        avatar.keepAvatar = true;
        avatar.RecreateAnimatorOnRaceChange = false;

        UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
        if (!bindPose) UmaAnimationControllerUtility.EnsureAnimationController(avatar);

        avatar.ChangeRace(Race);

        // Bind pose: an Animator with no controller leaves the skeleton where the race put it.
        if (bindPose)
        {
            var noController = avatarObject.GetComponent<Animator>();
            if (noController != null) noController.enabled = false;
        }

        var applied = 0;
        for (var i = 0; i < recipes.Length; i++)
        {
            var path = recipes[i];
            var name = Path.GetFileNameWithoutExtension(path);
            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(path);

            if (recipe == null)
            {
                sb.AppendLine("  " + name + ": MISSING recipe at " + path);
                continue;
            }

            if (avatar.SetSlot(recipe))
            {
                applied++;
                sb.AppendLine("  " + name + ": EQUIPPED slot='" + recipe.wardrobeSlot + "'");
            }
            else
            {
                sb.AppendLine("  " + name + ": REFUSED  slot='" + recipe.wardrobeSlot +
                              "' compatibleRaces=[" + string.Join(", ", recipe.compatibleRaces) + "]");
            }
        }

        if (recipes.Length > 0 && applied == 0)
        {
            sb.AppendLine("  no item accepted; generating the bare body anyway so the control is still useful");
        }

        avatar.BuildCharacter();
        if (avatar.umaData == null || avatar.umaData.umaRecipe == null)
        {
            sb.AppendLine("  BuildCharacter produced no umadata/recipe");
            return null;
        }

        // fireEvents FALSE, and this is a measured correction of my own earlier change.
        //
        // I switched this to TRUE to "match UmaWornPreviewJob", and the bare control then rendered with a lump on
        // the crown and a patch across the pelvis - visibly worse than the same race rendered through
        // UmaDressedAvatar, which passes false. With events on, UMA fires Ready -> FireUpdatedEvent ->
        // DynamicDNAConverterController, and that DNA shape pass is what mangles the body here. Nothing about
        // judging a garment needs DNA applied, and UmaDressedAvatar (the icon path) already uses false.
        generator.GenerateSingleUMA(avatar.umaData, false);

        var animator = avatarObject.GetComponent<Animator>();
        if (animator != null)
            animator.enabled = false;

        var slots = avatar.umaData.umaRecipe.slotDataList;
        var slotNames = new List<string>();
        for (var s = 0; slots != null && s < slots.Length; s++)
        {
            var asset = slots[s] != null ? slots[s].asset : null;
            if (asset != null && !string.IsNullOrEmpty(asset.slotName))
                slotNames.Add(asset.slotName);
        }

        sb.AppendLine("  recipe slots=" + slotNames.Count + ": " + string.Join(", ", slotNames));
        return avatarObject;
    }

    /// <summary>
    ///     Makes the fitting scene active, opening it when safe. It REFUSES when any open scene is dirty: opening
    ///     in Single mode discards unsaved edits with no prompt, and the scene that tends to be open here - World,
    ///     at 1.8 GB - is the last thing anyone wants silently dropped.
    /// </summary>
    private static UnityEngine.SceneManagement.Scene EnsureFittingScene(out string error)
    {
        error = null;
        var active = SceneManager.GetActiveScene();
        if (active.name == SceneName)
            return active;

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (!open.isLoaded || !open.isDirty)
                continue;

            error = "scene '" + open.name + "' has unsaved changes, so the fitting scene was not opened " +
                    "(Single mode would discard them). Save or discard it first.";
            return active;
        }

        if (!File.Exists(Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".",
                ScenePath.Replace('/', Path.DirectorySeparatorChar))))
        {
            error = "fitting scene missing on disk: " + ScenePath;
            return active;
        }

        var opened = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
            ScenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);

        if (!opened.IsValid())
        {
            error = "OpenScene returned an invalid scene for " + ScenePath;
            return active;
        }

        return opened;
    }

    private static bool TryMeasure(GameObject avatar, out float height, out float depth)
    {
        height = 0f;
        depth = 0f;

        var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var has = false;
        var bounds = new Bounds();

        for (var i = 0; i < renderers.Length; i++)
        {
            var renderer = renderers[i];
            if (renderer == null || renderer.sharedMesh == null)
                continue;

            var local = renderer.bounds;
            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    local.center.x + ((corner & 1) == 0 ? -local.extents.x : local.extents.x),
                    local.center.y + ((corner & 2) == 0 ? -local.extents.y : local.extents.y),
                    local.center.z + ((corner & 4) == 0 ? -local.extents.z : local.extents.z));
                var world = renderer.transform.TransformPoint(point);
                if (!has) { bounds = new Bounds(world, Vector3.zero); has = true; }
                else bounds.Encapsulate(world);
            }
        }

        if (!has)
            return false;

        height = bounds.size.y;
        depth = bounds.size.z;
        return true;
    }

    private static string CaptureView(string projectRoot, string cameraName, string label, out string error)
    {
        error = null;

        var camera = FindCamera(cameraName);
        if (camera == null)
        {
            error = "no camera named '" + cameraName + "' in the open scene.";
            return null;
        }

        var previousActive = RenderTexture.active;
        var wasEnabled = camera.enabled;
        var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
        var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);

        try
        {
            camera.enabled = true;
            camera.targetTexture = target;
            camera.Render();

            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();

            var path = Path.Combine(projectRoot, ImageRelativeDir.Replace('/', Path.DirectorySeparatorChar),
                "equip-" + label + "-" + cameraName.Replace("Camera_", string.Empty).ToLowerInvariant() + ".png");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            return path;
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name + ": " + ex.Message;
            return null;
        }
        finally
        {
            camera.targetTexture = null;
            camera.enabled = wasEnabled;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.DestroyImmediate(texture);
        }
    }

    private static Camera FindCamera(string name)
    {
        var roots = SceneManager.GetActiveScene().GetRootGameObjects();
        for (var i = 0; i < roots.Length; i++)
        {
            var cameras = roots[i].GetComponentsInChildren<Camera>(true);
            for (var c = 0; c < cameras.Length; c++)
                if (cameras[c].name == name)
                    return cameras[c];
        }

        return null;
    }

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, ReportRelative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
