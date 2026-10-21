// ProbeFemaleFace.cs
// Two questions in one run, both reads:
//
//   A. IS THE FACE BUILD-STATE DEPENDENT? A female built alone renders a broad-jawed, closed-mouth head;
//      the same female built after a LIVE male renders a softer, open-mouthed one. Same race, same items,
//      same jaw numbers. This builds both orders in ONE call and diffs what actually differs - the resolved
//      head slot, the DNA values, and the jaw.
//
//   B. WHY IS THE JAW 10.3 DEGREES OPEN? Every race T-pose stores 300.37 for `Mandible`, and the male still
//      has 300.37 at runtime - but the female has 310.65. The remaining place a bone transform can come from
//      is the SLOT: `UMAMeshData.bindPoses` is a per-bone inverse bind matrix, and UMA builds its skeleton
//      partly from slot data. So this decomposes the `Mandible` bindpose out of both races' head slots and
//      compares it against the T-pose. A bindpose that disagrees with the T-pose IS a bone in the wrong
//      place, which is exactly what an open mouth at rest looks like.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeFemaleFace.cs --entry ProbeFemaleFace.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeFemaleFace
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    /// <summary>The two heads, and the male one as the control.</summary>
    private static readonly string[] HeadSlots =
    {
        "Assets/UMA/Content/Core/HumanFemale/Slots/Female_High_Face_Slot.asset",
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_Face_Slot.asset",
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_Head_Head_Slot.asset",
        "Assets/UMA/Content/Core/HumanMale/Slots/Body/UMA_Human_Male_Face_Slot.asset"
    };

    public static string Run()
    {
        var log = new StringBuilder("=== A. build order ===\n");
        log.Append(BuildOrderTest());

        log.AppendLine();
        log.AppendLine("=== B. Mandible bindpose per head slot ===");
        log.Append(BindPoseTest());

        return log.ToString();
    }

    // ------------------------------------------------------------------ A. order

    private static string BuildOrderTest()
    {
        SceneDirtiness.ClearForTests("before face order test");

        var log = new StringBuilder();
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in the open scene\n";

        // (1) female ALONE.
        var alone = Inspect(generator, "female alone", "female-alone.png", log);
        log.Append(alone);

        // (2) male first and LEFT ALIVE, then female - the ShowBothOutfits order.
        var container = new GameObject("~FaceOrder");
        var maleRoot = new GameObject("~OrderMaleRoot");
        maleRoot.transform.SetParent(container.transform, false);
        var male = UmaDressedAvatar.BuildOutfit(maleRoot.transform, "orderMale", "HumanMale",
            new List<UMAWardrobeRecipe>(), generator, null, false);
        if (male != null)
            male.transform.localPosition = new Vector3(40f, 0f, 0f);

        var afterMale = Inspect(generator, "female after live male", "female-after-male.png", log);
        log.Append(afterMale);

        if (container != null) Object.DestroyImmediate(container);

        log.AppendLine();
        log.AppendLine("identical head slot: "
                       + (HeadOf(alone) == HeadOf(afterMale) ? "YES" : "NO (" + HeadOf(alone) + " vs "
                           + HeadOf(afterMale) + ")"));

        SceneDirtiness.ClearForTests("after face order test");
        return log.ToString();
    }

    /// <summary>Pulls the `head=` field back out of the log line, so the two builds can be compared.</summary>
    private static string HeadOf(StringBuilder report)
    {
        var text = report.ToString();
        var marker = "head=";
        var at = text.IndexOf(marker);
        if (at < 0)
            return "(unknown)";
        var end = text.IndexOf(' ', at + marker.Length);
        return end < 0 ? text.Substring(at + marker.Length) : text.Substring(at + marker.Length, end - at - marker.Length);
    }

    private static StringBuilder Inspect(UMAGeneratorBuiltin generator, string label, string fileName,
        StringBuilder log)
    {
        var report = new StringBuilder();
        var root = new GameObject("~FaceInspect");

        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, fileName, "HumanFemale",
                new List<UMAWardrobeRecipe>(), generator, null, false);
            if (avatar == null)
                return report.AppendLine(label + ": build failed");

            var dca = avatar.GetComponent<DynamicCharacterAvatar>();
            var slots = dca != null && dca.umaData != null && dca.umaData.umaRecipe != null
                ? dca.umaData.umaRecipe.slotDataList
                : null;

            var head = "(none)";
            for (var i = 0; slots != null && i < slots.Length; i++)
            {
                if (slots[i] == null || slots[i].asset == null)
                    continue;
                var name = slots[i].asset.slotName;
                if (name.IndexOf("head", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("face", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    head = name;
                    break;
                }
            }

            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            Transform headBone = null;
            Transform jaw = null;
            for (var i = 0; i < transforms.Length; i++)
            {
                if (transforms[i].name == "Head") headBone = transforms[i];
                if (transforms[i].name == "Mandible") jaw = transforms[i];
            }

            var dna = dca != null ? dca.GetDNAValues() : null;
            report.Append(label.PadRight(26)).Append(" head=").Append(head);
            report.Append(" jaw=").Append(jaw != null ? jaw.localRotation.eulerAngles.ToString("F2") : "(none)");
            report.Append(" dna=").Append(dna != null ? dna.Count.ToString(CultureInfo.InvariantCulture) : "0");
            report.Append(" face:");
            AppendDna(report, dna, "headSize");
            AppendDna(report, dna, "jawsSize");
            AppendDna(report, dna, "jawsPosition");
            AppendDna(report, dna, "lipsSize");
            AppendDna(report, dna, "mouthSize");
            AppendDna(report, dna, "bodyFitness");
            report.AppendLine();

            if (headBone != null)
                Capture(headBone.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, fileName);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }

        return report;
    }

    private static void AppendDna(StringBuilder report, Dictionary<string, float> dna, string name)
    {
        if (dna == null || !dna.TryGetValue(name, out var value))
            return;
        report.Append(' ').Append(name).Append('=').Append(value.ToString("F4"));
    }

    // ------------------------------------------------------------------ B. bindpose

    private static string BindPoseTest()
    {
        var log = new StringBuilder();
        var mandibleHash = UMAUtils.StringToHash("Mandible");
        var headHash = UMAUtils.StringToHash("Head");
        log.AppendLine("  Mandible hash=" + mandibleHash + "  Head hash=" + headHash);

        for (var s = 0; s < HeadSlots.Length; s++)
        {
            var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(HeadSlots[s]);
            if (slot == null || slot.meshData == null)
            {
                log.AppendLine("  " + System.IO.Path.GetFileNameWithoutExtension(HeadSlots[s]) + ": not found");
                continue;
            }

            var data = slot.meshData;
            log.AppendLine("  " + slot.slotName + "  bones="
                           + (data.boneNameHashes != null ? data.boneNameHashes.Length : 0)
                           + "  bindPoses=" + (data.bindPoses != null ? data.bindPoses.Length : 0)
                           + "  root=" + data.RootBoneName);

            Describe(log, data, mandibleHash, "Mandible");
            Describe(log, data, headHash, "Head");
        }

        return log.ToString();
    }

    private static void Describe(StringBuilder log, UMAMeshData data, int hash, string label)
    {
        if (data.boneNameHashes == null || data.bindPoses == null)
            return;

        for (var i = 0; i < data.boneNameHashes.Length; i++)
        {
            if (data.boneNameHashes[i] != hash || i >= data.bindPoses.Length)
                continue;

            // A bindpose is the INVERSE of the bone's world matrix at bind time, so the bone's rotation is
            // the inverse of its rotation. Comparing raw eulers across slots is meaningless; comparing each
            // slot against its own race T-pose is the question being asked.
            var matrix = data.bindPoses[i].inverse;
            var rotation = matrix.rotation;

            log.AppendLine("      " + label.PadRight(9) + " bone[" + i + "]  bindRotEuler="
                           + rotation.eulerAngles.ToString("F2")
                           + "  angleFromIdentity=" + Quaternion.Angle(rotation, Quaternion.identity).ToString("F2"));
            return;
        }

        log.AppendLine("      " + label + ": not a bone in this slot");
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName)
    {
        var cameraObject = new GameObject("~FaceCam");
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
