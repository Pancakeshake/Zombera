// TryCloseFemaleMouth.cs
// Turn OFF the female bone-pose starting weight and see whether the jaw closes and the mouth shuts.
//
// WHY THIS IS THE RIGHT LEVER, AFTER EVERYTHING ELSE WAS MEASURED:
//   * the head MESH has its lips closed (rendered alone, it is a seam - no teeth, no cavity);
//   * the inner mouth is INSIDE the head (parallel-ray containment: every vertex is enclosed, which reads as
//     distance 0.0 mm from `Collider.ClosestPoint` because that method returns the INPUT POINT for any point
//     inside the collider - an easy result to misread backwards);
//   * DNA values, race T-pose and skeleton modifiers are all identical between the races;
//   * and the one per-race asymmetry that remains is the bone pose: HumanFemale applies
//     `HumanFemaleDynamicDNAStartingPose` at startingPoseWeight = 1.0, while HumanMale applies all three of its
//     poses at 0.0.
//
// The earlier attempt to test the jaw by correcting the bone after the build proved nothing: setting the head
// slot to five different assets and regenerating produced the SAME 6,429 vertices every time, so that
// regeneration path does not rebuild the mesh. A bone change made after generation is therefore invisible,
// which is not the same as "the jaw does not matter".
//
// This changes the setting the BUILD reads, so it cannot be bypassed. The asset is backed up first and
// `Restore` puts it back, because the pose also carries female body proportions and the goal is to learn
// whether the JAW moves - not to ship a deflated figure.
//
// Run:
//   unity command run_script --file AgentScripts/TryCloseFemaleMouth.cs --entry TryCloseFemaleMouth.Apply  --project-path A:\Zombera
//   unity command run_script --file AgentScripts/TryCloseFemaleMouth.cs --entry TryCloseFemaleMouth.Restore --project-path A:\Zombera

using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class TryCloseFemaleMouth
{
    private const string ControllerPath =
        "Assets/UMA/Content/Core/HumanFemale/DNA/HumanFemaleDNAConverterController.asset";

    private const string BackupPath =
        "Assets/UMA/Content/Core/HumanFemale/DNA/HumanFemaleDNAConverterController.asset.mouthbak";

    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    public static string Apply()
    {
        var log = new StringBuilder("=== female bone pose weight -> 0 ===\n");

        if (!File.Exists(BackupPath))
        {
            File.Copy(ControllerPath, BackupPath, false);
            AssetDatabase.Refresh();
            log.AppendLine("backed up -> " + BackupPath);
        }

        var controller = AssetDatabase.LoadAssetAtPath<DynamicDNAConverterController>(ControllerPath);
        if (controller == null)
            return log.AppendLine("controller not found").ToString();

        var changed = 0;
        var plugins = controller.GetPlugins();
        for (var p = 0; p < plugins.Count; p++)
        {
            var bonePose = plugins[p] as BonePoseDNAConverterPlugin;
            if (bonePose == null || bonePose.poseDNAConverters == null)
                continue;

            for (var i = 0; i < bonePose.poseDNAConverters.Count; i++)
            {
                var entry = bonePose.poseDNAConverters[i];
                if (entry == null)
                    continue;

                log.AppendLine("  pose='" + (entry.poseToApply != null ? entry.poseToApply.name : "(null)")
                               + "' was " + entry.startingPoseWeight.ToString("F3"));
                entry.startingPoseWeight = 0f;
                changed++;
            }
        }

        if (changed == 0)
            return log.AppendLine("no bone pose entries to change").ToString();

        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        log.AppendLine("changed " + changed + " entry(ies)");
        log.AppendLine();

        return log.Append(Build()).ToString();
    }

    public static string Restore()
    {
        if (!File.Exists(BackupPath))
            return "no backup to restore";

        File.Copy(BackupPath, ControllerPath, true);
        File.Delete(BackupPath);
        AssetDatabase.Refresh();
        return "restored " + ControllerPath;
    }

    private static string Build()
    {
        SceneDirtiness.ClearForTests("before mouth closure test");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin\n";

        var report = new StringBuilder();
        var root = new GameObject("~MouthTest");
        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, "mouthTest", "HumanFemale",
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

            report.AppendLine("jaw=" + (jaw != null ? jaw.localRotation.eulerAngles.ToString("F3") : "(none)")
                              + "   (male reads 300.365)");

            if (head != null)
                Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, "mouth-after-weight0.png");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }

        SceneDirtiness.ClearForTests("after mouth closure test");
        return report.ToString();
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName)
    {
        var cameraObject = new GameObject("~MouthCam");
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
