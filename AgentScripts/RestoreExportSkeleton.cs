// RestoreExportSkeleton.cs
// A/B TEST: puts the EXPORTER's own skeleton back into the slot's `umaBones`, undoing the T-pose rewrite that
// UmaAlignBindPosesStage applies - and changes nothing else.
//
// THE EVIDENCE THIS TESTS. Diffing the two slots showed that the working T-Shirt and the exploding Shirt_White have
// IDENTICAL bind poses (worst element delta 0.000000) and near-identical bone lists, but their `umaBones` local
// positions differ by up to 1.047 m on 29 of 33 shared bones. The working T-Shirt was built before the rewrite
// existed and still carries the exporter's values; Shirt_White's were overwritten by the stage.
//
// WHY THIS IS A CLEAN A/B. Bind poses are held constant (they already match the race, and they matched T-Shirt
// too), the mesh is untouched, and the weights are untouched. `umaBones` is UMA's own copy of the skeleton that
// the slot contributes when it is merged, so it is the single variable.
//
// Mapping is by bone NAME from the FBX's own transform hierarchy, so a renamed or restructured rig cannot silently
// match the wrong bone.
//
// Runs as an EditorJobQueue job - it writes and reimports an asset (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class RestoreExportSkeleton
{
    private const string JobName = "restore-export-skeleton";
    private const string ReportRelative = "artifacts/uma-fit/restore-skeleton.txt";

    private const string SlotPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_slot.asset";
    private const string ModelPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/Model/Shirt_White.fbx";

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
            var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(SlotPath);
            if (slot == null || slot.meshData == null)
                return Fail(projectRoot, sb, "no SlotDataAsset at " + SlotPath);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (prefab == null)
                return Fail(projectRoot, sb, "no FBX prefab at " + ModelPath);

            // Every transform in the file, by name. The FBX keeps the full skeleton in its hierarchy even when the
            // skin does not bind every bone, so this is the exporter's authoritative local TRS for each bone.
            var byName = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var all = prefab.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < all.Length; i++)
                if (!string.IsNullOrEmpty(all[i].name))
                    byName[all[i].name] = all[i];

            var data = slot.meshData;
            if (data.umaBones == null || data.umaBones.Length == 0)
                return Fail(projectRoot, sb, "slot has no umaBones");

            var restored = 0;
            var missing = 0;
            var worst = 0f;
            var worstName = "";

            var copy = new UMATransform[data.umaBones.Length];
            for (var i = 0; i < data.umaBones.Length; i++)
            {
                var bone = data.umaBones[i];
                if (bone == null)
                {
                    copy[i] = bone;
                    continue;
                }

                if (string.IsNullOrEmpty(bone.name) || !byName.TryGetValue(bone.name, out var transform))
                {
                    missing++;
                    copy[i] = bone;
                    sb.AppendLine("  bone '" + bone.name + "': not found in FBX; left as aligned");
                    continue;
                }

                var delta = (transform.localPosition - bone.position).magnitude;
                if (delta > worst)
                {
                    worst = delta;
                    worstName = bone.name;
                }

                // UMA stores the bone's own local TRS (UMATransform has position/rotation/scale), and the FBX
                // transform is in the same parent-relative sense, so this is a direct copy rather than a solve.
                var replacement = new UMATransform
                {
                    name = bone.name,
                    hash = bone.hash,
                    parent = bone.parent,
                    position = transform.localPosition,
                    rotation = transform.localRotation,
                    scale = transform.localScale
                };

                copy[i] = replacement;
                restored++;
            }

            data.umaBones = copy;
            EditorUtility.SetDirty(slot);
            AssetDatabase.SaveAssets();

            sb.AppendLine("slot=" + SlotPath);
            sb.AppendLine("umaBones restored from the exporter: " + restored +
                          "  not found=" + missing + "  of " + data.umaBones.Length);
            sb.AppendLine("worst local-position change = " + worst.ToString("F6") + " m" +
                          (worstName.Length > 0 ? "  (" + worstName + ")" : ""));
            sb.AppendLine("bindPoses left UNTOUCHED - they already match the race and the working T-Shirt.");
            sb.AppendLine();
            sb.AppendLine("If the worn render now fits, the umaBones T-pose rewrite in AlignBindPosesStage is the");
            sb.AppendLine("cause. If it still explodes, the rewrite is exonerated and umaBones is not read the way");
            sb.AppendLine("this hypothesis assumes.");

            Write(projectRoot, sb);
            return EditorJobResult.Success("restored " + restored + " bone(s), worst change " + worst.ToString("F4") + " m");
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(projectRoot, sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
    }

    private static EditorJobResult Fail(string projectRoot, StringBuilder sb, string error)
    {
        sb.AppendLine("FAILED: " + error);
        Write(projectRoot, sb);
        return EditorJobResult.Failure(error, sb.ToString());
    }

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, ReportRelative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
