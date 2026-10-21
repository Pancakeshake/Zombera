// RestoreExportBindPoses.cs
// EXPERIMENT: puts the exporter's OWN bind poses back into the Shirt_White slot, undoing UmaAlignBindPosesStage
// for this one item, then leaves it ready to render.
//
// THE QUESTION. In Blender the shirt is deformed by a CONSISTENT PAIR - its own bind pose plus its own weights -
// and it looks perfect. The pipeline discards that pair: AlignBindPosesStage replaces the garment's bind poses
// with the race's, and it reported `worstBindPoseDelta before=3.113153 after=0.000000`. Three metres is not a
// slightly different T-pose; it is a different bind. If the vertices are NOT already in the race's bind space,
// that substitution attaches them to bones through matrices that were never theirs, and the garment tears while
// Blender still looks right.
//
// WHY THIS IS A REAL A/B AND NOT A HACK. `UmaBuildSlotStage.CreatesSlotData` copies `sharedMesh.bindposes`
// verbatim, so the bind poses on the exported FBX ARE what the slot held before the alignment ran. Restoring them
// reproduces the exporter's own pair exactly, on the same slot, with nothing else changed.
//
// Mapping is by bone NAME: the slot holds 21 bones in `boneNameHashes` order, the FBX SkinnedMeshRenderer holds
// 158 with its own `bindposes` parallel to its `bones`, so each slot bone's original bind pose is found by name.
//
// Runs as an EditorJobQueue job - it writes and reimports an asset (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class RestoreExportBindPoses
{
    private const string JobName = "restore-export-bindposes";
    private const string ReportRelative = "artifacts/uma-fit/restore-bindposes.txt";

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
            var renderer = prefab != null ? prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            var mesh = renderer != null ? renderer.sharedMesh : null;
            if (mesh == null)
                return Fail(projectRoot, sb, "no skinned mesh at " + ModelPath);

            var bones = renderer.bones;
            var poses = mesh.bindposes;
            if (bones == null || poses == null || bones.Length != poses.Length)
                return Fail(projectRoot, sb, "FBX bones/bindposes are null or mismatched (" +
                                             (bones != null ? bones.Length : -1) + " vs " +
                                             (poses != null ? poses.Length : -1) + ")");

            var byName = new Dictionary<string, Matrix4x4>(bones.Length, StringComparer.Ordinal);
            for (var i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null || string.IsNullOrEmpty(bones[i].name))
                    continue;
                byName[bones[i].name] = poses[i];
            }

            var data = slot.meshData;
            if (data.boneNameHashes == null || data.bindPoses == null ||
                data.boneNameHashes.Length != data.bindPoses.Length)
                return Fail(projectRoot, sb, "slot boneNameHashes/bindPoses mismatch");

            var nameByHash = new Dictionary<int, string>();
            if (data.umaBones != null)
            {
                for (var i = 0; i < data.umaBones.Length; i++)
                {
                    var bone = data.umaBones[i];
                    if (bone != null && !string.IsNullOrEmpty(bone.name))
                        nameByHash[bone.hash] = bone.name;
                }
            }

            var restored = 0;
            var unmatched = 0;
            var newPoses = new Matrix4x4[data.bindPoses.Length];

            for (var i = 0; i < data.boneNameHashes.Length; i++)
            {
                newPoses[i] = data.bindPoses[i];

                if (!nameByHash.TryGetValue(data.boneNameHashes[i], out var name) || name == null ||
                    !byName.TryGetValue(name, out var original))
                {
                    unmatched++;
                    sb.AppendLine("  bone hash " + data.boneNameHashes[i] + ": no FBX bind pose found; left aligned");
                    continue;
                }

                newPoses[i] = original;
                restored++;
            }

            var worstBefore = 0f;
            for (var i = 0; i < data.bindPoses.Length; i++)
            {
                var delta = MaxElementDelta(newPoses[i], data.bindPoses[i]);
                if (delta > worstBefore) worstBefore = delta;
            }

            data.bindPoses = newPoses;
            EditorUtility.SetDirty(slot);
            AssetDatabase.SaveAssets();

            sb.AppendLine("slot=" + SlotPath);
            sb.AppendLine("restored=" + restored + " unmatched=" + unmatched + " of " + data.bindPoses.Length);
            sb.AppendLine("worst change applied = " + worstBefore.ToString("F6") +
                          " (this is how far the alignment had moved them)");
            sb.AppendLine("The slot now uses the EXPORTER's bind poses, i.e. the pair that looks correct in Blender.");

            Write(projectRoot, sb);
            return EditorJobResult.Success("restored " + restored + " bind pose(s), worst change " +
                                           worstBefore.ToString("F4"));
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

    private static float MaxElementDelta(Matrix4x4 a, Matrix4x4 b)
    {
        var worst = 0f;
        for (var c = 0; c < 4; c++)
        for (var r = 0; r < 4; r++)
        {
            var delta = Mathf.Abs(a[r, c] - b[r, c]);
            if (delta > worst) worst = delta;
        }

        return worst;
    }

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, ReportRelative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
