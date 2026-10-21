// ShowShirtsInScene.cs
// Put the chest garments side by side IN the Clothes Fitting scene so they can be inspected in 3D.
//
// WHY A LINEUP AND NOT A RENDER. UmaWornPreviewJob renders one garment per frame to a PNG, which answers
// "does it deform" but not "is it the same shirt as that other one". Every previous comparison in this
// project was a sheet of separate renders - the user asked to see them in scene, where they can orbit,
// select and measure them.
//
// The bare body is included as the size reference and UMA's own MaleHoodie as the control: if the hoodie
// is wrong too then the scene is at fault rather than our slot.
//
// Positions are spaced along X on a grid that clears the scene's own content, and every avatar is built
// through UmaDressedAvatar - the same path the pipeline's icon capture uses - so what is shown is what
// the pipeline actually produces.
//
// Run:
//   unity command run_script --file AgentScripts/ShowShirtsInScene.cs --entry ShowShirtsInScene.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ShowShirtsInScene
{
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";
    private const string RootName = "~GarmentLineup";
    private const string Race = "HumanMale";

    /// <summary>
    ///     Left to right, in the order worth reading: the bare reference is added separately, then one avatar
    ///     per item, one item per wardrobe slot.
    ///     <para>
    ///     The `_Uma` variants and `Shirt_White` were REMOVED on request. They were early exports built on a
    ///     reconstructed slot-space rig, kept as comparison candidates while the transform was still being
    ///     solved; now that the frame solve is measured and the item is correct, they are clutter that makes
    ///     every screenshot ambiguous about which shirt is which.
    ///     </para>
    /// </summary>
    private static readonly string[] Recipes =
    {
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset",
        "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Recipe.asset",
        // Legs slot - trousers hide MaleLegs, so this avatar must NOT look like the shirt ones.
        "Assets/01_Game/03_Characters/Clothing/Legs/Pants_Shell/UMA_Pants_Shell/Pants_Shell_Recipe.asset",
        // Shoulders slot - the backpack HARNESS on its own, with no pack behind it.
        "Assets/01_Game/03_Characters/Clothing/Shoulders/Straps/UMA_Straps/Straps_Recipe.asset",
        // Cape slot - the pack BODY on its own, with no harness around it.
        "Assets/01_Game/03_Characters/Clothing/Cape/Backpack/UMA_Backpack/Backpack_Recipe.asset",
    };

    private const float Spacing = 1.4f;

    public static string Run()
    {
        if (!EnsureScene(out var sceneError))
            return sceneError;

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in " + SceneName;

        // Idempotent: a second run replaces the lineup instead of stacking a second one.
        var existing = GameObject.Find(RootName);
        if (existing != null)
            Object.DestroyImmediate(existing);

        // Clear of the scene's own content. The Clothes Fitting scene already holds its own avatars and
        // props around the origin, so the group is parked well past them - overlapping figures make a
        // screenshot ambiguous about which shirt is which.
        var root = new GameObject(RootName);
        var origin = new Vector3(20f, 0f, 0f);
        root.transform.position = origin;

        var log = new StringBuilder();
        var built = new List<GameObject>();

        // Bare body first, as the reference the others are read against.
        var bare = UmaDressedAvatar.Build(root.transform, "Bare", Race, null, generator);
        if (bare != null)
        {
            bare.transform.localPosition = Vector3.zero;
            built.Add(bare);
            log.AppendLine("Bare               at x=0.00 (reference)");
        }

        var slot = 1;
        for (var i = 0; i < Recipes.Length; i++)
        {
            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(Recipes[i]);
            if (recipe == null)
            {
                log.AppendLine("MISSING recipe: " + Recipes[i]);
                continue;
            }

            var label = recipe.name;
            var avatar = UmaDressedAvatar.Build(root.transform, label, Race, recipe, generator);
            if (avatar == null)
            {
                log.AppendLine("FAILED to build " + label);
                continue;
            }

            avatar.transform.localPosition = new Vector3(Spacing * slot, 0f, 0f);
            built.Add(avatar);
            log.AppendLine(label.PadRight(26) + " at x=" + (Spacing * slot).ToString("F2"));
            slot++;
        }

        EditorSceneManager.MarkSceneDirty(root.scene);

        log.AppendLine();
        log.AppendLine("root '" + RootName + "' at " + origin + ", " + built.Count + " avatar(s)");
        log.AppendLine("scene=" + SceneManager.GetActiveScene().name);
        log.AppendLine("NOTE: scene marked dirty but NOT saved - review, then save or discard yourself.");
        return log.ToString();
    }

    private static bool EnsureScene(out string error)
    {
        error = null;
        var active = SceneManager.GetActiveScene();
        if (active.name == SceneName)
            return true;

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (open.isLoaded && open.isDirty)
            {
                error = "refused: scene '" + open.name + "' is dirty; not opening " + SceneName +
                        " in Single mode over unsaved edits.";
                return false;
            }
        }

        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var absolute = Path.Combine(projectRoot, ScenePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(absolute))
        {
            error = "refused: missing " + ScenePath;
            return false;
        }

        active = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        if (!active.IsValid())
        {
            error = "refused: OpenScene failed for " + ScenePath;
            return false;
        }

        return true;
    }
}
