// ShowFullOutfit.cs
// Put ONE avatar in Clothes Fitting wearing everything built so far - the shirt AND the trousers.
//
// WHY THIS NEEDS A NEW ENTRY POINT. Every other preview in this project dresses an avatar with a single
// recipe, because the item pipeline verifies one item at a time and an icon shows one item. Wearing two
// garments at once is a different question: it is the first time the Chest and Legs items are composed,
// so it is the first chance to see whether they collide at the waist, whether the two hide rules
// (Chest hides nothing, Legs hides MaleLegs) leave a seam, and whether both overlays survive together.
// UMA keys its wardrobe by SLOT, so two recipes in different slots compose cleanly - that is the property
// being exercised, not assumed.
//
// Run:
//   unity command run_script --file AgentScripts/ShowFullOutfit.cs --entry ShowFullOutfit.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ShowFullOutfit
{
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";
    private const string RootName = "~FullOutfit";
    private const string Race = "HumanMale";

    /// <summary>Every garment built so far, one per wardrobe slot.</summary>
    private static readonly string[] Recipes =
    {
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset",
        "Assets/01_Game/03_Characters/Clothing/Legs/Pants_Shell/UMA_Pants_Shell/Pants_Shell_Recipe.asset",
        "Assets/01_Game/03_Characters/Clothing/Feet/Boots/UMA_Boots/Boots_Recipe.asset",
        "Assets/01_Game/03_Characters/Clothing/Helmet/Camo_Hat/UMA_Camo_Hat/Camo_Hat_Recipe.asset",
        "Assets/01_Game/03_Characters/Clothing/Cape/Backpack/UMA_Backpack/Backpack_Recipe.asset",
        // The pack and its harness are TWO objects in the master, so they are two items in TWO slots.
        // UMA keys its wardrobe by slot, so two recipes both claiming Cape would silently fight.
        "Assets/01_Game/03_Characters/Clothing/Shoulders/Straps/UMA_Straps/Straps_Recipe.asset",
    };

    /// <summary>
    ///     Build AND capture in one call. The generated avatar does not survive between separate CLI
    ///     invocations - measured: a build reported one renderer and the very next framing call found
    ///     "no renderers" on the same root - so anything that reads the avatar after the call returns is
    ///     racing a cleanup that removes the generated mesh. Capturing inside the call removes the race.
    /// </summary>
    public static string RunAndCapture()
    {
        var report = Run();
        var root = GameObject.Find(RootName);
        if (root == null)
            return report + "\ncapture skipped: '" + RootName + "' gone immediately after the build";

        var view = SceneView.lastActiveSceneView;
        if (view == null)
            return report + "\ncapture skipped: no active Scene View";

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return report + "\ncapture skipped: no renderers even inside the same call";

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        // FRAME A FIXED FIGURE, NOT THE RENDERER BOUNDS. The bounds fit took its centre from whatever
        // renderers UMA had produced, and the measured result was a frame whose top edge sat at chest
        // height with the head and hat outside it. A UMA avatar is ~2 m tall and stands on y=0, so a fixed
        // 1.15 m half-height centred at y=1.0 always contains the whole figure, hat included.
        var centre = new Vector3(bounds.center.x, 1.0f, bounds.center.z);
        var size = 1.15f;
        view.orthographic = true;
        view.pivot = bounds.center;
        view.rotation = Quaternion.Euler(4f, 180f, 0f);
        view.size = size;

        const int width = 760;
        const int height = 1000;

        // A DEDICATED CAMERA, NOT THE SCENE VIEW'S. Setting SceneView.pivot/size does not reach
        // `view.camera` until the view itself applies on its next update, so rendering straight after
        // produced a frame of the OLD framing - measured, the capture came back as the whole eight-avatar
        // lineup at thumbnail size. A throwaway camera is deterministic.
        var cameraObject = new GameObject("~FullOutfitCapture");
        var camera = cameraObject.AddComponent<Camera>();
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        var previousActive = RenderTexture.active;
        try
        {
            camera.orthographic = true;
            camera.orthographicSize = size;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.10f, 0.11f, 1f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 40f;
            camera.transform.position = centre + new Vector3(0f, 0f, 6f);
            camera.transform.rotation = Quaternion.Euler(4f, 180f, 0f);

            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;

            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
            texture.Apply();

            var projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath);
            var absolute = System.IO.Path.Combine(projectRoot ?? ".",
                "artifacts/uma-export/full-outfit-scene.png".Replace('/',
                    System.IO.Path.DirectorySeparatorChar));
            var directory = System.IO.Path.GetDirectoryName(absolute);
            if (!string.IsNullOrEmpty(directory))
                System.IO.Directory.CreateDirectory(directory);

            System.IO.File.WriteAllBytes(absolute, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            return report + "\ncaptured " + absolute + " (" + width + "x" + height + ")"
                   + " centre=" + centre.ToString("F2")
                   + " orthoSize=" + size.ToString("F2");
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraObject);
        }
    }

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before full outfit preview");

        if (SceneManager.GetActiveScene().name != SceneName)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in " + SceneName;

        var existing = GameObject.Find(RootName);
        if (existing != null)
            Object.DestroyImmediate(existing);

        var root = new GameObject(RootName);
        root.transform.position = new Vector3(40f, 0f, 0f);

        var recipes = new List<UMAWardrobeRecipe>();
        var log = new StringBuilder();
        for (var i = 0; i < Recipes.Length; i++)
        {
            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(Recipes[i]);
            if (recipe == null)
            {
                log.AppendLine("MISSING recipe: " + Recipes[i]);
                continue;
            }

            recipes.Add(recipe);
            log.AppendLine("wearing " + recipe.name + "  slot=" + recipe.wardrobeSlot);
        }

        if (recipes.Count == 0)
            return log.AppendLine("refused: no recipes loaded").ToString();

        var avatar = UmaDressedAvatar.BuildOutfit(root.transform, "FullOutfit", Race, recipes, generator);
        if (avatar == null)
            return log.AppendLine("FAILED to build the dressed avatar").ToString();

        avatar.transform.localPosition = Vector3.zero;
        EditorSceneManager.MarkSceneDirty(root.scene);

        log.AppendLine();
        log.AppendLine("root '" + RootName + "' at " + root.transform.position + ", avatar=" + avatar.name);
        log.AppendLine("scene marked dirty but NOT saved");
        return log.ToString();
    }
}
