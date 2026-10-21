// FixFemaleJawTPose.cs
// Close the female jaw by correcting it in the RACE T-POSE, which is the one thing the build reads before it
// bakes the mesh.
//
// WHY NOT AFTER GENERATION. Setting `Mandible.localRotation` on a built avatar and calling
// `GenerateSingleUMA` does nothing visible - measured twice, including from an isolated position, with the
// render byte-identical while the log confirmed the bone moved. UMA does not rebuild the baked mesh from a
// posted bone, so the correction has to be in place BEFORE the bake.
//
// WHY THE T-POSE. The race T-pose stores the jaw at euler Y 300.37 and the male builds at exactly that, while
// the female builds at 310.65 - 10.28 degrees further open. The head slot binds `MandibleAdjust`, a child of
// `Mandible`, so that 10.28 degrees rotates the lower lip and chin down and opens the mouth at render time.
// Every other candidate was measured equal between the races: DNA values, skeleton modifiers, the bone-pose
// starting weight, and the slots' own bind rotations (328.76 for both).
//
// So the jaw is pre-closed by the observed discrepancy: storing 10.28 degrees LESS in the T-pose should land
// the built female on 300.37, the value the male uses and the value that renders shut.
//
// `UmaTPose` is `[PreferBinarySerialization]` with `[NonSerialized]` bone data, so the edit goes through its
// own DeSerialize/Serialize pair - that is the supported path and the only way to change `serializedChunk`.
// Backed up; `Restore` puts it back.
//
// Run:
//   unity command run_script --file AgentScripts/FixFemaleJawTPose.cs --entry FixFemaleJawTPose.Apply  --project-path A:\Zombera
//   unity command run_script --file AgentScripts/FixFemaleJawTPose.cs --entry FixFemaleJawTPose.Restore --project-path A:\Zombera

using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class FixFemaleJawTPose
{
    private const string TPosePath =
        "Assets/UMA/Content/Core/HumanFemale/TPoses/Female_Unified_TPose_Mecanim_Tight.asset";

    private const string BackupPath =
        "Assets/UMA/Content/Core/HumanFemale/TPoses/Female_Unified_TPose_Mecanim_Tight.asset.jawbak";

    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    /// <summary>Measured: the female builds 10.28 degrees past the value its own T-pose stores.</summary>
    private const float Correction = -10.28f;

    public static string Apply()
    {
        var log = new StringBuilder("=== close the female jaw in the T-pose ===\n");

        if (!File.Exists(BackupPath))
        {
            File.Copy(TPosePath, BackupPath, false);
            AssetDatabase.Refresh();
            log.AppendLine("backed up -> " + BackupPath);
        }

        var tpose = AssetDatabase.LoadAssetAtPath<UmaTPose>(TPosePath);
        if (tpose == null)
            return log.AppendLine("T-pose not found").ToString();

        tpose.DeSerialize();
        if (tpose.boneInfo == null)
            return log.AppendLine("T-pose has no bone data").ToString();

        var changed = false;
        for (var i = 0; i < tpose.boneInfo.Length; i++)
        {
            if (tpose.boneInfo[i].name != "Mandible")
                continue;

            var before = tpose.boneInfo[i].rotation;
            // Pre-multiplying about the local Y axis matches the axis the 10.28 degrees appears on.
            tpose.boneInfo[i].rotation = Quaternion.Euler(0f, Correction, 0f) * before;
            changed = true;
            log.AppendLine("Mandible rotation: eulerY " + before.eulerAngles.y.ToString("F2")
                           + " -> " + tpose.boneInfo[i].rotation.eulerAngles.y.ToString("F2"));
            break;
        }

        if (!changed)
            return log.AppendLine("no Mandible entry in the T-pose").ToString();

        tpose.Serialize();
        EditorUtility.SetDirty(tpose);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        log.AppendLine("re-serialised " + (tpose.serializedChunk != null ? tpose.serializedChunk.Length : 0)
                       + " bytes");
        log.AppendLine();

        return log.Append(Build()).ToString();
    }

    public static string Restore()
    {
        if (!File.Exists(BackupPath))
            return "no backup to restore";

        File.Copy(BackupPath, TPosePath, true);
        File.Delete(BackupPath);
        AssetDatabase.Refresh();
        return "restored " + TPosePath;
    }

    private static string Build()
    {
        SceneDirtiness.ClearForTests("before jaw tpose check");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin\n";

        var report = new StringBuilder();
        var root = new GameObject("~JawTPoseCheck");
        // Isolated: the origin is where three other avatars stand.
        root.transform.position = new Vector3(100f, 0f, 0f);

        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, "jawTPose", "HumanFemale",
                new System.Collections.Generic.List<UMAWardrobeRecipe>(), generator, null, false);
            if (avatar == null)
                return report.AppendLine("build failed").ToString();

            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            Transform head = null;
            Transform jaw = null;
            for (var i = 0; i < transforms.Length; i++)
            {
                if (transforms[i].name == "Head") head = transforms[i];
                if (transforms[i].name == "Mandible") jaw = transforms[i];
            }

            report.AppendLine("built jaw=" + (jaw != null ? jaw.localRotation.eulerAngles.ToString("F3") : "(none)")
                              + "   (target 300.365, was 310.651)");

            if (head == null)
                return report.ToString();

            Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, "jawsfix-after.png");
            report.AppendLine("captured jawsfix-after.png");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }

        SceneDirtiness.ClearForTests("after jaw tpose check");
        return report.ToString();
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName)
    {
        var cameraObject = new GameObject("~JawTPoseCam");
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
