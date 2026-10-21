// ShowBothOutfits.cs
// Dress a MALE and a FEMALE avatar in the whole exported clothing set, side by side in Clothes Fitting,
// and capture them from the front and the back.
//
// WHY BOTH RACES IN ONE CALL. The male and female garments are not variants of one asset - they are two
// separate item sets built against two separate skeletons, and the only question that matters is whether
// each one lands on the body it was built for. Showing them in the same frame makes the answer visible in
// one image instead of two, and it makes a slot that silently failed to equip on ONE race obvious, because
// that figure loses a garment the other one keeps.
//
// WHY THE CAPTURE HAPPENS INSIDE THIS CALL. A generated UMA avatar does not survive between separate CLI
// invocations - measured: a build reported one renderer and the very next framing call found "no
// renderers" on the same root, because the generator cleans the mesh up as soon as nothing is holding it.
// Building and capturing in one call removes that race entirely.
//
// Run:
//   unity command run_script --file AgentScripts/ShowBothOutfits.cs --entry ShowBothOutfits.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ShowBothOutfits
{
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    private const string MaleRootName = "~OutfitMale";
    private const string FemaleRootName = "~OutfitFemale";

    /// <summary>Two figures, 2 m apart. Close enough to read as one outfit, far enough not to overlap.</summary>
    private const float Separation = 2.0f;

    private const string ClothingRoot = "Assets/01_Game/03_Characters/Clothing";

    /// <summary>
    ///     slot|item - the five wardrobe slots a full outfit occupies.
    ///     <para>
    ///     There is no Shoulders row because the pack and its harness are ONE object in the master and are
    ///     therefore ONE item. The straps used to be a second item in the Shoulders slot; equipping both now
    ///     would draw the harness twice in the same place.
    ///     </para>
    /// </summary>
    private static readonly string[,] Slots =
    {
        { "Chest", "White_Shirt" },
        { "Legs", "Camo_Pants" },
        { "Feet", "Camo_Boots" },
        { "Helmet", "Camo_Hat" },
        { "Cape", "Backpack" }
    };

    public static string RunAndCapture()
    {
        var report = Run();
        if (report.StartsWith("refused") || report.Contains("FAILED"))
            return report;

        var male = GameObject.Find(MaleRootName);
        var female = GameObject.Find(FemaleRootName);
        if (male == null || female == null)
            return report + "\ncapture skipped: one of the outfit roots is gone immediately after the build";

        var log = new StringBuilder(report);

        // PER-FIGURE FRONT AND BACK. A fixed 1.15 m half-height centred at y=1.0 always contains a ~2 m
        // UMA figure standing on y=0, which is why this does not frame the renderer bounds: that fit took
        // its centre from whatever UMA produced and cropped the head and hat off the top.
        CaptureFigure(male, "male", log);
        CaptureFigure(female, "female", log);

        // A HEAD CLOSE-UP PER FIGURE. At full-figure scale a 6-pixel mouth reads as open or shut depending
        // on the pixel grid, which is exactly the ambiguity that made this take a round of measurement.
        CaptureHead(male, "male", log);
        CaptureHead(female, "female", log);

        // AND BOTH TOGETHER, because a garment that is on the wrong body is only obvious next to the right one.
        CapturePair(male, female, log);

        SceneDirtiness.ClearForTests("after outfit capture");
        return log.ToString();
    }

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before outfit preview");

        if (SceneManager.GetActiveScene().name != SceneName)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in " + SceneName;

        var log = new StringBuilder();
        log.AppendLine("=== both outfits ===");

        var maleAnchor = BuildOne("HumanMale", MaleRootName, new Vector3(40f, 0f, 0f), generator, log);
        var femaleAnchor = BuildOne("HumanFemale", FemaleRootName,
            new Vector3(40f + Separation, 0f, 0f), generator, log);

        if (maleAnchor == null || femaleAnchor == null)
            return log.AppendLine("FAILED to build both avatars").ToString();

        log.AppendLine();
        log.AppendLine("scene marked dirty but NOT saved");
        return log.ToString();
    }

    private static GameObject BuildOne(string race, string rootName, Vector3 position,
        UMAGeneratorBuiltin generator, StringBuilder log)
    {
        log.AppendLine();
        log.AppendLine("--- " + race + " ---");

        var existing = GameObject.Find(rootName);
        if (existing != null)
            Object.DestroyImmediate(existing);

        var root = new GameObject(rootName);
        root.transform.position = position;

        var suffix = race == "HumanFemale" ? "_F" : "_M";
        var recipes = new List<UMAWardrobeRecipe>();
        for (var i = 0; i < Slots.GetLength(0); i++)
        {
            var slot = Slots[i, 0];
            var item = Slots[i, 1] + suffix;
            var recipe = LoadRecipe(slot, item);
            if (recipe == null)
            {
                log.AppendLine("  MISSING recipe for " + item + " in slot " + slot);
                continue;
            }

            recipes.Add(recipe);
            log.AppendLine("  wearing " + recipe.name.PadRight(24) + " slot=" + recipe.wardrobeSlot);
        }

        if (recipes.Count == 0)
        {
            log.AppendLine("  no recipes loaded - nothing to wear");
            return null;
        }

        var avatar = UmaDressedAvatar.BuildOutfit(root.transform, race + "Outfit", race, recipes, generator);
        if (avatar == null)
        {
            log.AppendLine("  FAILED to build the dressed avatar");
            return null;
        }

        avatar.transform.localPosition = Vector3.zero;

        var renderers = avatar.GetComponentsInChildren<Renderer>(true);
        var verts = 0;
        for (var i = 0; i < renderers.Length; i++)
            verts += MeshVertexCount(renderers[i]);

        log.AppendLine("  requested=" + recipes.Count + " renderers=" + renderers.Length + " verts=" + verts
                       + " bounds=" + DescribeBounds(renderers));
        log.AppendLine("  face: " + DescribeFace(avatar));
        EditorSceneManager.MarkSceneDirty(root.scene);
        return root;
    }

    /// <summary>
    ///     The mouth is opened by the jaw and shaped by the lip bones, so those are the numbers to compare
    ///     between two avatars. Logged because the dressed female renders with a parted mouth while a bare
    ///     female built on its own does not, and "which bone moved" is the only way to tell a pose problem
    ///     from two different head slots being selected.
    /// </summary>
    private static string DescribeFace(GameObject avatar)
    {
        var names = new[] { "Mandible", "LipsSuperior", "LipsInferior", "UpperLips", "Head" };
        var transforms = avatar.GetComponentsInChildren<Transform>(true);
        var report = new System.Text.StringBuilder();

        for (var n = 0; n < names.Length; n++)
        {
            Transform found = null;
            for (var i = 0; i < transforms.Length; i++)
            {
                if (transforms[i].name != names[n])
                    continue;
                found = transforms[i];
                break;
            }

            if (found == null)
                continue;

            if (report.Length > 0)
                report.Append("  ");
            report.Append(names[n]).Append('=').Append(found.localRotation.eulerAngles.ToString("F2"));
        }

        return report.ToString();
    }

    /// <summary>
    ///     A merged UMA avatar is a SkinnedMeshRenderer, so its mesh is NOT on a MeshFilter - the first
    ///     version of this reported `verts=0` for two fully dressed figures because it only looked there.
    /// </summary>
    private static int MeshVertexCount(Renderer renderer)
    {
        var skinned = renderer as SkinnedMeshRenderer;
        if (skinned != null && skinned.sharedMesh != null)
            return skinned.sharedMesh.vertexCount;

        var filter = renderer.GetComponent<MeshFilter>();
        return filter != null && filter.sharedMesh != null ? filter.sharedMesh.vertexCount : 0;
    }

    /// <summary>
    ///     Resolves an item's recipe through the item folder rather than a constructed path. The filename
    ///     convention is <c>&lt;Item&gt;_Recipe.asset</c>, but a name-based path fails silently the day the
    ///     builder renames it, and a missing recipe here reads as a garment that did not equip.
    /// </summary>
    private static UMAWardrobeRecipe LoadRecipe(string slot, string item)
    {
        var itemFolder = ClothingRoot + "/" + slot + "/" + item;
        var guids = AssetDatabase.FindAssets("t:UMAWardrobeRecipe", new[] { itemFolder });
        if (guids.Length == 0)
            return null;

        return AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(AssetDatabase.GUIDToAssetPath(guids[0]));
    }

    private static Bounds FiguresBounds(GameObject root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return new Bounds(root.transform.position + Vector3.up, Vector3.one);

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    private static string DescribeBounds(Renderer[] renderers)
    {
        if (renderers.Length == 0)
            return "(no renderers)";
        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        var size = bounds.size;
        return "size(" + size.x.ToString("F2") + "," + size.y.ToString("F2") + "," + size.z.ToString("F2")
               + ") centre(" + bounds.center.x.ToString("F1") + "," + bounds.center.y.ToString("F2")
               + "," + bounds.center.z.ToString("F2") + ")";
    }

    // ------------------------------------------------------------------ capture

    private static void CaptureFigure(GameObject figure, string label, StringBuilder log)
    {
        var bounds = FiguresBounds(figure);
        var centre = new Vector3(bounds.center.x, 1.0f, bounds.center.z);
        const float size = 1.15f;

        Capture(centre, size, 180f, 760, 1000, "outfits-" + label + "-front.png", log);
        Capture(centre, size, 0f, 760, 1000, "outfits-" + label + "-back.png", log);
        Capture(centre, size, 225f, 760, 1000, "outfits-" + label + "-three-quarter.png", log);
    }

    private static void CaptureHead(GameObject figure, string label, StringBuilder log)
    {
        var transforms = figure.GetComponentsInChildren<Transform>(true);
        Transform head = null;
        for (var i = 0; i < transforms.Length; i++)
        {
            if (transforms[i].name != "Head")
                continue;
            head = transforms[i];
            break;
        }

        if (head == null)
        {
            log.AppendLine("head capture skipped for " + label + ": no Head bone");
            return;
        }

        Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, 180f, 600, 600,
            "outfits-" + label + "-head.png", log);
    }

    private static void CapturePair(GameObject male, GameObject female, StringBuilder log)
    {
        var maleBounds = FiguresBounds(male);
        var femaleBounds = FiguresBounds(female);
        var centre = new Vector3((maleBounds.center.x + femaleBounds.center.x) * 0.5f, 1.0f,
            (maleBounds.center.z + femaleBounds.center.z) * 0.5f);

        // 1400x1100 gives a 1.27 aspect, so an orthoSize of 1.1 spans 2.2 m vertically and 2.8 m
        // horizontally - enough for two figures 2 m apart plus a margin.
        const float size = 1.1f;
        Capture(centre, size, 180f, 1400, 1100, "outfits-pair-front.png", log);
        Capture(centre, size, 0f, 1400, 1100, "outfits-pair-back.png", log);
    }

    /// <summary>
    ///     Renders through a THROWAWAY camera, not the Scene View. Setting <c>SceneView.pivot</c>/<c>size</c>
    ///     does not reach <c>view.camera</c> until the view applies on its next update, so rendering straight
    ///     after produced a frame of the OLD framing - measured, a capture came back as the whole lineup at
    ///     thumbnail size. A dedicated camera is deterministic.
    /// </summary>
    private static void Capture(Vector3 centre, float orthoSize, float yawDegrees, int width, int height,
        string fileName, StringBuilder log)
    {
        var cameraObject = new GameObject("~OutfitCapture");
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        var previousActive = RenderTexture.active;
        try
        {
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = orthoSize;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.10f, 0.11f, 1f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 60f;

            // A UMA avatar faces +Z, so a camera looking along -Z sees the FRONT.
            //
            // THE CAMERA IS PLACED BEHIND ITSELF, not offset along world +Z. Composing the position as
            // `centre + rotation * (0,0,6)` applies the yaw TWICE - once to the offset, once to the
            // rotation - and put both cameras 6 m behind the figures looking further away. The measured
            // result was two perfectly blank 1400x1100 frames. Offsetting along -forward cannot do that:
            // wherever the camera looks, this places it far enough back to see what it is looking at.
            var rotation = Quaternion.Euler(4f, yawDegrees, 0f);
            camera.transform.rotation = rotation;
            camera.transform.position = centre - rotation * Vector3.forward * 6f;

            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;

            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
            texture.Apply();
            WritePng(texture.EncodeToPNG(), fileName);
            Object.DestroyImmediate(texture);

            log.AppendLine("captured " + fileName + " (" + width + "x" + height + ")");
        }
        finally
        {
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraObject);
        }
    }

    private static void WritePng(byte[] bytes, string fileName)
    {
        var projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath);
        var absolute = System.IO.Path.Combine(projectRoot ?? ".",
            ("artifacts/uma-export/" + fileName).Replace('/', System.IO.Path.DirectorySeparatorChar));
        var directory = System.IO.Path.GetDirectoryName(absolute);
        if (!string.IsNullOrEmpty(directory))
            System.IO.Directory.CreateDirectory(directory);
        System.IO.File.WriteAllBytes(absolute, bytes);
    }
}
