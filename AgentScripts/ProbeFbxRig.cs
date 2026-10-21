// ProbeFbxRig.cs
// Lists the bone names inside a garment FBX, and checks them against the bones UMA requires.
//
// WHY. The new T-Shirttest export fails validation with "rig is missing 1 required UMA bone(s): Hips" while
// carrying 153 bones - so it has a skeleton, just not one UMA recognises. A bone COUNT cannot show whether a name
// is absent, misspelled, or sitting under a restructured root, so this prints the actual names and the required
// ones side by side. That turns "missing Hips" into a specific fix in the export settings.
//
// Runs as an EditorJobQueue job (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class ProbeFbxRig
{
    private const string JobName = "probe-fbx-rig";
    private const string ReportRelative = "artifacts/uma-fit/fbx-rig.txt";

    private static readonly string[] Models =
    {
        "Assets/00_Inbox/Models/T-Shirttest/T-Shirttest.fbx",
        "Assets/00_Inbox/Models/T-shirt/T-shirt.fbx"
    };

    // The names UMA's HumanMale race requires on any slot that claims it (UmaClothingStages.ValidateRig).
    private static readonly string[] Required =
    {
        "Hips", "Spine", "Spine1", "Neck", "Head",
        "LeftShoulder", "LeftArm", "LeftUpLeg", "RightShoulder", "RightArm", "RightUpLeg"
    };

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
            return "refused: " + error;

        return "queued: " + JobName + " (report: " + ReportRelative + ")";
    }

    private static EditorJobResult Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";

        try
        {
            for (var m = 0; m < Models.Length; m++)
                Describe(sb, Models[m]);

            Write(projectRoot, sb);
            return EditorJobResult.Success(sb.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(projectRoot, sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
    }

    private static void Describe(StringBuilder sb, string path)
    {
        sb.AppendLine("=== " + path + " ===");

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            sb.AppendLine("  NOT FOUND or not importable");
            return;
        }

        var renderer = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (renderer == null || renderer.sharedMesh == null)
        {
            sb.AppendLine("  no SkinnedMeshRenderer");
            return;
        }

        var bones = renderer.bones;
        sb.AppendLine("  mesh=" + renderer.sharedMesh.name + " verts=" + renderer.sharedMesh.vertexCount +
                      " bones=" + (bones != null ? bones.Length : 0));

        var names = new HashSet<string>(StringComparer.Ordinal);
        if (bones != null)
            for (var i = 0; i < bones.Length; i++)
                if (bones[i] != null && !string.IsNullOrEmpty(bones[i].name)) names.Add(bones[i].name);

        // Every distinct transform under the root, because a bone the renderer does NOT bind may still exist in
        // the file - and that distinction is exactly what separates "wrong rig" from "wrong skin bind".
        var allTransforms = new HashSet<string>(StringComparer.Ordinal);
        var transforms = prefab.GetComponentsInChildren<Transform>(true);
        for (var i = 0; i < transforms.Length; i++)
            if (!string.IsNullOrEmpty(transforms[i].name)) allTransforms.Add(transforms[i].name);

        sb.AppendLine("  distinct bound bone names=" + names.Count +
                      "  distinct transforms in file=" + allTransforms.Count);

        var missing = new List<string>();
        for (var i = 0; i < Required.Length; i++)
            if (!names.Contains(Required[i])) missing.Add(Required[i]);

        sb.AppendLine("  required-by-UMA present: " + (Required.Length - missing.Count) + "/" + Required.Length);
        if (missing.Count > 0)
            sb.AppendLine("  MISSING FROM SKIN: " + string.Join(", ", missing));

        // A name that exists in the file but not in the skin is a different problem from a name that is absent.
        var inFileButNotBound = new List<string>();
        for (var i = 0; i < missing.Count; i++)
            if (allTransforms.Contains(missing[i])) inFileButNotBound.Add(missing[i]);

        if (inFileButNotBound.Count > 0)
            sb.AppendLine("  present in file but NOT bound by the skin: " + string.Join(", ", inFileButNotBound));

        sb.AppendLine("  root object(s):");
        for (var i = 0; i < prefab.transform.childCount; i++)
        {
            var child = prefab.transform.GetChild(i);
            sb.AppendLine("    " + child.name + "  type=" +
                          (child.GetComponent<SkinnedMeshRenderer>() != null ? "SkinnedMeshRenderer" : "other"));
        }

        var bound = new List<string>(names);
        bound.Sort(StringComparer.Ordinal);
        sb.AppendLine("  bound bone names (" + bound.Count + "):");
        sb.AppendLine("    " + string.Join(", ", bound));
        sb.AppendLine();
    }

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, ReportRelative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
