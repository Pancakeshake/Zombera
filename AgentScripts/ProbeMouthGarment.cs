// ProbeMouthGarment.cs
// With the scene contamination understood, which build actually opens the mouth - and is it a GARMENT?
//
// WHAT WENT WRONG BEFORE. Four dressed females with identical slots and jaw rendered closed at the world
// origin and open at x=42. That looked like geometry depending on position, which is impossible. The cause was
// scene contamination: `~JawProbe_HumanMale`, `~JawProbe_HumanFemale` and an `InventoryIconRenderRig` avatar
// were all standing at (0,0,0), so a capture framed on "the Head bone" at the origin photographed a pile of
// overlapping bodies - and the closed-mouth face in those images is the MALE one in the stack. Every clean
// capture (x=42) shows the female open-mouthed.
//
// So the open mouth is real, and the question is what opens it. The head slot's own mesh has a closed 2.16 mm
// lip seam, and the built skeleton has no lip bones - but the head IS weighted to the face `*Adjust` bones,
// and `Camo_Hat_F` is weighted to 20 of those same bones. A garment whose bindposes disagree with the race
// skeleton drags every slot bound to those bones, the head included.
//
// This builds four isolated avatars, far apart, each with a different wardrobe, and captures the head:
//   bare          - if this is OPEN, no garment is involved
//   shirt only    - a garment with no face bones, as a control
//   hat only      - the garment weighted to 20 face bones
//   all five      - the full outfit
//
// Run:
//   unity command run_script --file AgentScripts/ProbeMouthGarment.cs --entry ProbeMouthGarment.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeMouthGarment
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before mouth garment test");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        // Remove the leftovers FIRST - they are what made four clean captures look contradictory.
        var removed = CleanStraynets();

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin";

        var log = new StringBuilder("=== which build opens the mouth ===\n");
        log.AppendLine("removed " + removed + " stray '~' root(s)");

        var shirt = Load("Chest", "White_Shirt_F");
        var hat = Load("Helmet", "Camo_Hat_F");
        var pants = Load("Legs", "Camo_Pants_F");
        var boots = Load("Feet", "Camo_Boots_F");
        var pack = Load("Cape", "Backpack_F");

        // Far apart, and far from the origin and from ~OutfitMale/~OutfitFemale at 40/42.
        Build(generator, "bare", new UMAWardrobeRecipe[0], 60f, log);
        Build(generator, "shirt-only", new[] { shirt }, 64f, log);
        Build(generator, "hat-only", new[] { hat }, 68f, log);
        Build(generator, "all-five", new[] { shirt, pants, boots, hat, pack }, 72f, log);

        SceneDirtiness.ClearForTests("after mouth garment test");
        return log.ToString();
    }

    private static int CleanStraynets()
    {
        var removed = 0;
        var scene = SceneManager.GetActiveScene();
        var roots = scene.GetRootGameObjects();
        var doomed = new List<GameObject>();
        for (var i = 0; i < roots.Length; i++)
        {
            // Only probe leftovers. The genuine rigs (UMA_GLIB, FittingRig, InventoryIconRenderRig) are scene
            // infrastructure and are left alone; the ~Outfit pair is rebuilt by ShowBothOutfits.
            if (roots[i].name.StartsWith("~JawProbe") || roots[i].name.StartsWith("~DnaProbe")
                || roots[i].name.StartsWith("~FaceInspect") || roots[i].name.StartsWith("~JawRender")
                || roots[i].name.StartsWith("~LipGap") || roots[i].name.StartsWith("~MouthTest")
                || roots[i].name.StartsWith("~InnerMouthCheck") || roots[i].name.StartsWith("~SlotProbe")
                || roots[i].name.StartsWith("~HeadSwap") || roots[i].name.StartsWith("~MouthComposite")
                || roots[i].name.StartsWith("~Cond_") || roots[i].name.StartsWith("~HeadMesh"))
            {
                doomed.Add(roots[i]);
            }
        }

        for (var i = 0; i < doomed.Count; i++)
        {
            Object.DestroyImmediate(doomed[i]);
            removed++;
        }

        return removed;
    }

    private static UMAWardrobeRecipe Load(string slot, string item)
    {
        var folder = "Assets/01_Game/03_Characters/Clothing/" + slot + "/" + item;
        var guids = AssetDatabase.FindAssets("t:UMAWardrobeRecipe", new[] { folder });
        return guids.Length == 0
            ? null
            : AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(AssetDatabase.GUIDToAssetPath(guids[0]));
    }

    private static void Build(UMAGeneratorBuiltin generator, string label, UMAWardrobeRecipe[] recipes,
        float x, StringBuilder log)
    {
        var worn = new List<UMAWardrobeRecipe>();
        for (var i = 0; i < recipes.Length; i++)
            if (recipes[i] != null) worn.Add(recipes[i]);

        var root = new GameObject("~MouthGarment");
        root.transform.position = new Vector3(x, 0f, 0f);

        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, label, "HumanFemale", worn,
                generator, null, false);
            if (avatar == null)
            {
                log.AppendLine(label + ": build failed");
                return;
            }

            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            Transform head = null;
            for (var i = 0; i < transforms.Length; i++)
                if (transforms[i].name == "Head") { head = transforms[i]; break; }

            if (head == null)
            {
                log.AppendLine(label + ": no Head bone");
                return;
            }

            log.AppendLine(label.PadRight(12) + " worn=" + worn.Count + " x=" + x);
            Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, "mouthgarment-" + label + ".png");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName)
    {
        var cameraObject = new GameObject("~MouthGarmentCam");
        var target = new RenderTexture(600, 600, 24, RenderTextureFormat.ARGB32);
        var previousActive = RenderTexture.active;
        try
        {
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = orthoSize;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.13f, 0.13f, 0.14f, 1f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 60f;

            var rotation = Quaternion.Euler(2f, 180f, 0f);
            camera.transform.rotation = rotation;
            camera.transform.position = centre - rotation * Vector3.forward * 6f;

            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;

            var texture = new Texture2D(600, 600, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0f, 0f, 600, 600), 0, 0);
            texture.Apply();

            var projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath);
            var absolute = System.IO.Path.Combine(projectRoot ?? ".",
                ("artifacts/uma-export/" + fileName).Replace('/', System.IO.Path.DirectorySeparatorChar));
            System.IO.File.WriteAllBytes(absolute, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
        }
        finally
        {
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraObject);
        }
    }
}
