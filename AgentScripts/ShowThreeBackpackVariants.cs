// ShowThreeBackpackVariants.cs
// Three figures for an A/B/C of the backpack and its harness:
//   A  pack + harness together
//   B  pack alone
//   C  harness alone
//
// WHY THIS BUILDS AND CAPTURES IN ONE CALL. A multi-recipe avatar does not survive the CLI call - measured:
// the five-item outfit renders correctly inside the build call and has `renderers=0` one second later - so a
// "build then photograph later" flow cannot show it. Capturing inside the same call is the only reliable
// way, and it also keeps the three variants in one frame so they can be compared directly.
//
// Run:
//   unity command run_script --file AgentScripts/ShowThreeBackpackVariants.cs --entry ShowThreeBackpackVariants.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ShowThreeBackpackVariants
{
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";
    private const string RootName = "~BackpackVariants";
    private const string Race = "HumanMale";
    private const float Spacing = 2f;

    private const string BackpackRecipe =
        "Assets/01_Game/03_Characters/Clothing/Cape/Backpack/UMA_Backpack/Backpack_Recipe.asset";
    private const string ShirtRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";
    private const string StrapsRecipe =
        "Assets/01_Game/03_Characters/Clothing/Shoulders/Straps/UMA_Straps/Straps_Recipe.asset";

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before backpack variants");

        if (SceneManager.GetActiveScene().name != SceneName)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in " + SceneName;

        var shirt = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(ShirtRecipe);
        var backpack = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(BackpackRecipe);
        var straps = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(StrapsRecipe);
        if (backpack == null || straps == null)
            return "refused: missing recipe (backpack=" + (backpack != null) + " straps=" + (straps != null) + ")";

        var existing = GameObject.Find(RootName);
        if (existing != null)
            Object.DestroyImmediate(existing);

        var root = new GameObject(RootName);
        root.transform.position = new Vector3(80f, 0f, 0f);

        var report = new StringBuilder();
        var built = new List<GameObject>();

        Add(root, generator, "A_ShirtPackAndStraps", new[] { shirt, backpack, straps }, 0f, built, report);
        Add(root, generator, "B_PackOnly", new[] { backpack }, 1f, built, report);
        Add(root, generator, "C_StrapsOnly", new[] { straps }, 2f, built, report);

        if (built.Count == 0)
            return report.AppendLine("refused: nothing built").ToString();

        EditorSceneManager.MarkSceneDirty(root.scene);
        report.AppendLine("built=" + built.Count + " spacing=" + Spacing + " m");

        var capture = Capture(root, built, false) + " | " + Capture(root, built, true);
        return report.AppendLine(capture).ToString();
    }

    private static void Add(GameObject root, UMAGeneratorBuiltin generator, string label,
        UMAWardrobeRecipe[] recipes, float column, List<GameObject> built, StringBuilder report)
    {
        var avatar = UmaDressedAvatar.BuildOutfit(root.transform, label, Race,
            new List<UMAWardrobeRecipe>(recipes), generator);
        if (avatar == null)
        {
            report.AppendLine(label + ": FAILED");
            return;
        }

        avatar.transform.localPosition = new Vector3(column * Spacing, 0f, 0f);
        built.Add(avatar);

        var worn = new StringBuilder();
        for (var i = 0; i < recipes.Length; i++)
            worn.Append(i > 0 ? " + " : string.Empty).Append(recipes[i].name);
        report.AppendLine(label + " = " + worn);
    }

    /// <summary>
    ///     Wide shot of the three figures. Framed on their combined bounds with a fixed 2.2 m half-height so
    ///     the hats are not cropped, which a bounds-only fit has done twice in this session.
    /// </summary>
    private static string Capture(GameObject root, List<GameObject> built, bool fromBehind)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return "capture skipped: no renderers";

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        const int width = 1200;
        const int height = 820;

        var cameraObject = new GameObject("~VariantsCapture");
        var camera = cameraObject.AddComponent<Camera>();
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        var previousActive = RenderTexture.active;
        try
        {
            var halfWidth = bounds.extents.x + 1.2f;
            var halfHeight = 1.25f;
            var aspect = width / (float)height;
            var size = Mathf.Max(halfHeight, halfWidth / aspect);

            camera.orthographic = true;
            camera.orthographicSize = size;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.10f, 0.11f, 1f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 60f;
            camera.transform.position = new Vector3(bounds.center.x, 1.05f, bounds.center.z + (fromBehind ? -8f : 8f));
            camera.transform.rotation = Quaternion.Euler(3f, fromBehind ? 0f : 180f, 0f);

            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;

            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
            texture.Apply();

            var projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath);
            var absolute = System.IO.Path.Combine(projectRoot ?? ".",
                "artifacts/uma-export/backpack-variants" + (fromBehind ? "-back" : "-front") + ".png".Replace('/',
                    System.IO.Path.DirectorySeparatorChar));
            System.IO.File.WriteAllBytes(absolute, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            return "captured -> " + absolute + "  (" + renderers.Length + " renderer(s), orthoSize="
                   + size.ToString("F2") + ")";
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraObject);
        }
    }
}
