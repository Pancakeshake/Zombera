// ProbeJawFixClean.cs
// Does correcting the JAW close the mouth? Run cleanly this time, isolated from the origin.
//
// WHY THE EARLIER ANSWER WAS WRONG. The first attempt set the jaw to the male value, regenerated, and got a
// BYTE-IDENTICAL render - which read as "the jaw does not matter". But that build sat at the world origin,
// where `~JawProbe_HumanMale`, `~JawProbe_HumanFemale` and an `InventoryIconRenderRig` avatar were stacked;
// the capture framed a pile of bodies, not the avatar under test. Every origin capture in this investigation
// is void for the same reason.
//
// THE MECHANISM IT TESTS. The head slot is not skinned to the jaw, so the LIPS are static and closed. The
// INNER MOUTH is a separate slot and it is skinned to `Mandible`, which on a female sits 10.3 degrees further
// open than on a male (310.65 vs 300.37 - the value every race T-pose stores). Rotating that jaw swings the
// teeth forward out through the closed lips, which is exactly the white ring the renders show.
//
// So: build at x=100, capture, correct the jaw, regenerate, capture again.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeJawFixClean.cs --entry ProbeJawFixClean.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeJawFixClean
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before clean jaw test");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin";

        var log = new StringBuilder("=== clean jaw correction at x=100 ===\n");

        var root = new GameObject("~JawFixClean");
        root.transform.position = new Vector3(100f, 0f, 0f);

        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, "jawFix", "HumanFemale",
                new List<UMAWardrobeRecipe>(), generator, null, false);
            if (avatar == null)
                return log.AppendLine("build failed").ToString();

            var dca = avatar.GetComponent<DynamicCharacterAvatar>();
            if (dca == null || dca.umaData == null)
                return log.AppendLine("no uma data").ToString();

            var head = Find(avatar, "Head");
            var jaw = Find(avatar, "Mandible");
            if (head == null || jaw == null)
                return log.AppendLine("missing head or jaw").ToString();

            // A hair's breadth above the origin is not enough - x=100 keeps this clear of every other root.
            var focus = head.position + new Vector3(0f, 0.06f, 0.04f);

            log.AppendLine("as built   jaw=" + jaw.localRotation.eulerAngles.ToString("F3"));
            Capture(focus, 0.16f, "jawfixclean-before.png");

            // Set it to the value every race T-pose stores, then REBUILD the mesh so the bake picks it up.
            jaw.localRotation = Quaternion.Euler(0f, 300.37f, 180f);
            generator.GenerateSingleUMA(dca.umaData, false);

            var jawAfter = Find(avatar, "Mandible");
            log.AppendLine("regenerated jaw=" + (jawAfter != null
                ? jawAfter.localRotation.eulerAngles.ToString("F3")
                : "(gone)"));

            Capture(focus, 0.16f, "jawfixclean-after.png");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }

        SceneDirtiness.ClearForTests("after clean jaw test");
        return log.ToString();
    }

    private static Transform Find(GameObject avatar, string name)
    {
        var transforms = avatar.GetComponentsInChildren<Transform>(true);
        for (var i = 0; i < transforms.Length; i++)
            if (transforms[i].name == name)
                return transforms[i];
        return null;
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName)
    {
        var cameraObject = new GameObject("~JawFixCleanCam");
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
