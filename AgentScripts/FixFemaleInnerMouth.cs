// FixFemaleInnerMouth.cs
// Close the female mouth by pushing the INNER MOUTH back behind the lip seam, and verify by rendering.
//
// THE TWO NUMBERS THAT MOTIVATE IT, both measured on the assets:
//   * the female head's mouth opening is 50.40 x 2.16 mm at y = 89.5 mm - a 2 mm lip seam, NARROWER than the
//     male head's 3.26 mm, so the geometry is authored shut;
//   * the female inner mouth's frontmost vertex is at y = 94.9 mm, which is 5.4 mm IN FRONT of the lip rim.
//
// Teeth sitting level with, or ahead of, the lip line are visible through a 2 mm seam as a white band between
// the lips - which is exactly what reads as "open mouth with teeth". Moving the inner mouth backwards puts it
// behind the lips, so the lips occlude it and the mouth reads shut.
//
// WHY THIS AND NOT A POSE. Every pose route was measured and excluded: DNA values, race T-pose, skeleton
// modifiers are identical between the races; the built skeleton does not even CONTAIN `LipsSuperior` or
// `LipsInferior` (UMA prunes bones no slot weights), so nothing can part the lips; and zeroing the female
// bone-pose starting weight left the jaw at 310.651.
//
// The male inner mouth is a SEPARATE asset, so this cannot affect male characters. Backed up, and `Restore`
// puts it back.
//
// Run:
//   unity command run_script --file AgentScripts/FixFemaleInnerMouth.cs --entry FixFemaleInnerMouth.Apply  --project-path A:\Zombera
//   unity command run_script --file AgentScripts/FixFemaleInnerMouth.cs --entry FixFemaleInnerMouth.Restore --project-path A:\Zombera

using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class FixFemaleInnerMouth
{
    private const string SlotPath =
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_InnerMouth_Slot.asset";

    private const string BackupPath =
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_InnerMouth_Slot.asset.recessbak";

    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    /// <summary>How far back to move it, in metres. The teeth were 5.4 mm proud; 6 mm puts them clearly behind.</summary>
    private const float Recess = 0.025f;

    public static string Apply()
    {
        var log = new StringBuilder("=== recess the female inner mouth ===\n");

        if (!File.Exists(BackupPath))
        {
            File.Copy(SlotPath, BackupPath, false);
            AssetDatabase.Refresh();
            log.AppendLine("backed up -> " + BackupPath);
        }

        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(SlotPath);
        if (slot == null || slot.meshData == null || slot.meshData.vertices == null)
            return log.AppendLine("slot not found").ToString();

        var vertices = slot.meshData.vertices;
        var before = Frontmost(vertices);

        // +Y is the FACE direction in this slot space (the head's frontmost vertex is its nose at +118 mm and
        // the lip rim sits at +89.5 mm), so moving the teeth back means SUBTRACTING from Y.
        for (var i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            v.y -= Recess;
            vertices[i] = v;
        }

        EditorUtility.SetDirty(slot);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        var after = Frontmost(slot.meshData.vertices);
        log.AppendLine("recessed " + vertices.Length + " verts by " + (Recess * 1000f).ToString("F1") + " mm");
        log.AppendLine("frontmost Y: " + (before * 1000f).ToString("F1") + " mm -> "
                       + (after * 1000f).ToString("F1") + " mm   (lip rim is at 89.5 mm)");
        log.AppendLine();
        return log.Append(Build()).ToString();
    }

    public static string Restore()
    {
        if (!File.Exists(BackupPath))
            return "no backup to restore";

        File.Copy(BackupPath, SlotPath, true);
        File.Delete(BackupPath);
        AssetDatabase.Refresh();
        return "restored " + SlotPath;
    }

    private static float Frontmost(Vector3[] vertices)
    {
        var high = float.MinValue;
        for (var i = 0; i < vertices.Length; i++)
            if (vertices[i].y > high) high = vertices[i].y;
        return high;
    }

    private static string Build()
    {
        SceneDirtiness.ClearForTests("before inner mouth check");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin\n";

        var report = new StringBuilder();
        var root = new GameObject("~InnerMouthCheck");
        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, "innerMouthCheck", "HumanFemale",
                new System.Collections.Generic.List<UMAWardrobeRecipe>(), generator, null, false);
            if (avatar == null)
                return report.AppendLine("build failed").ToString();

            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            Transform head = null;
            for (var i = 0; i < transforms.Length; i++)
                if (transforms[i].name == "Head") { head = transforms[i]; break; }

            if (head == null)
                return report.AppendLine("no Head bone").ToString();

            Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, "mouth-recessed.png");
            report.AppendLine("captured mouth-recessed.png");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }

        SceneDirtiness.ClearForTests("after inner mouth check");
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


