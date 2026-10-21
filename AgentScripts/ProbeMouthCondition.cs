// ProbeMouthCondition.cs
// Why does the SAME dressed female render with a closed mouth at the world origin and an open one at x=42?
//
// WHAT IS ALREADY EXCLUDED, so this does not re-test it:
//   * the assets - `F_High poly head` has a 2.16 mm lip seam (narrower than the male head's 3.26 mm) and
//     `FemaleFace` is closed too; only the standalone `FemaleHead_Mouth` piece is authored open, and it is not
//     in the recipe;
//   * any pose - the built skeleton does not contain the lip bones at all;
//   * DNA, race T-pose, skeleton modifiers, bone-pose starting weight;
//   * build order in the BARE case - female-alone and female-after-live-male are byte-identical.
//
// So it comes down to the conditions of the build, and there are exactly two candidates: WORLD POSITION, or a
// second avatar still alive when the female is generated. This builds the dressed female four ways in ONE
// call, captures the head identically each time, and compares hashes - so the answer is data, not reasoning.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeMouthCondition.cs --entry ProbeMouthCondition.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeMouthCondition
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    private static readonly string[,] Outfit =
    {
        { "Chest", "White_Shirt_F" },
        { "Legs", "Camo_Pants_F" },
        { "Feet", "Camo_Boots_F" },
        { "Helmet", "Camo_Hat_F" },
        { "Cape", "Backpack_F" }
    };

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before mouth condition");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var log = new StringBuilder("=== dressed female, four conditions ===\n");

        log.AppendLine("A origin, alone        -> " + Case("A-origin-alone", new Vector3(0f, 0f, 0f), false, log));
        log.AppendLine("B x=42, alone          -> " + Case("B-x42-alone", new Vector3(42f, 0f, 0f), false, log));
        log.AppendLine("C x=42, live male x=40 -> " + Case("C-x42-with-male", new Vector3(42f, 0f, 0f), true, log));
        log.AppendLine("D origin, live male    -> " + Case("D-origin-with-male", new Vector3(0f, 0f, 0f), true, log));

        SceneDirtiness.ClearForTests("after mouth condition");
        return log.ToString();
    }

    private static string Case(string label, Vector3 position, bool withLiveMale, StringBuilder log)
    {
        var container = new GameObject("~Cond_" + label);
        var femaleRoot = new GameObject("~Female_" + label);
        femaleRoot.transform.SetParent(container.transform, false);
        femaleRoot.transform.position = position;

        GameObject male = null;
        var report = "";

        try
        {
            if (withLiveMale)
            {
                var maleRoot = new GameObject("~Male_" + label);
                maleRoot.transform.SetParent(container.transform, false);
                maleRoot.transform.position = new Vector3(40f, 0f, 0f);
                male = UmaDressedAvatar.BuildOutfit(maleRoot.transform, label + "_male", "HumanMale",
                    new List<UMAWardrobeRecipe>(), Generator(), null, false);
            }

            var worn = new List<UMAWardrobeRecipe>();
            for (var i = 0; i < Outfit.GetLength(0); i++)
            {
                var folder = "Assets/01_Game/03_Characters/Clothing/" + Outfit[i, 0] + "/" + Outfit[i, 1];
                var guids = AssetDatabase.FindAssets("t:UMAWardrobeRecipe", new[] { folder });
                if (guids.Length > 0)
                    worn.Add(AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(
                        AssetDatabase.GUIDToAssetPath(guids[0])));
            }

            var avatar = UmaDressedAvatar.BuildOutfit(femaleRoot.transform, label, "HumanFemale", worn,
                Generator(), null, false);
            if (avatar == null)
                return "build failed";

            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            Transform head = null;
            for (var i = 0; i < transforms.Length; i++)
                if (transforms[i].name == "Head") { head = transforms[i]; break; }

            if (head == null)
                return "no head bone";

            var slots = "";
            var dca = avatar.GetComponent<DynamicCharacterAvatar>();
            if (dca != null && dca.umaData != null && dca.umaData.umaRecipe != null
                && dca.umaData.umaRecipe.slotDataList != null)
            {
                var list = new List<string>();
                var all = dca.umaData.umaRecipe.slotDataList;
                for (var i = 0; i < all.Length; i++)
                    if (all[i] != null && all[i].asset != null) list.Add(all[i].asset.slotName);
                slots = string.Join("|", list.ToArray());
            }

            Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, "mouthcond-" + label + ".png");
            report = "captured, slots=" + slots;
        }
        finally
        {
            if (male != null) Object.DestroyImmediate(male);
            Object.DestroyImmediate(container);
        }

        return report;
    }

    private static UMAGeneratorBuiltin Generator()
    {
        return Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include) as UMAGeneratorBuiltin;
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName)
    {
        var cameraObject = new GameObject("~CondCam");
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
