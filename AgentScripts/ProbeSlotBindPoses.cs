// ProbeSlotBindPoses.cs
// Compares the shipped slot's bind poses against the race skeleton's, bone by bone.
//
// WHY. The slot's vertices are proven identical to the fitted mesh (worst 0.00000 m) and the equipped software render
// looks right, yet the item renders as if most of the shirt is INSIDE the body. Those two facts can both hold only if
// the SKINNING moves the vertices - which is what a wrong bind pose does. The Clothing branch has an AlignBindPoses
// stage for exactly this reason; the FittedGarment branch does not, on the assumption that CreateSlotData keeps the
// bind poses it was handed. That assumption is what this measures, with UMA's own 1e-4 tolerance as the bar.
using System;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;

public static class ProbeSlotBindPoses
{
    private const string JobName = "probe-slot-bindposes";
    private const string ReportRelative = "artifacts/uma-fit/slot-bindposes.txt";

    private const string SlotPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/UMA_Meshy_Test_TShirt/" +
        "Meshy_Test_TShirt_slot.asset";

    private const string Race = "HumanMale";

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error)) return "refused: " + error;
        return "queued: " + JobName;
    }

    private static EditorJobResult Run()
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(SlotPath);
        if (slot?.meshData == null) return EditorJobResult.Failure("no slot at " + SlotPath);

        if (!UmaRaceSkeleton.TryLoad(Race, out var skeleton, out var skeletonReason))
            return EditorJobResult.Failure("skeleton: " + skeletonReason);

        if (!UmaRaceBonePose.TryLoad(Race, out var pose, out var poseReason))
            return EditorJobResult.Failure("pose: " + poseReason);

        var data = slot.meshData;
        var sb = new StringBuilder();
        sb.AppendLine("slot=" + slot.slotName + " rootBone='" + data.RootBoneName + "'");
        sb.AppendLine("boneNameHashes=" + (data.boneNameHashes?.Length ?? 0) +
                      " bindPoses=" + (data.bindPoses?.Length ?? 0) +
                      " umaBones=" + (data.umaBones?.Length ?? 0) +
                      " verts=" + data.vertexCount);

        if (data.boneNameHashes == null || data.bindPoses == null ||
            data.bindPoses.Length != data.boneNameHashes.Length)
        {
            sb.AppendLine("MISMATCH: boneNameHashes and bindPoses do not correspond.");
            Write(sb);
            return EditorJobResult.Failure("bone hash / bind pose length mismatch.");
        }

        var overTolerance = 0;
        var missing = 0;
        var worst = 0f;
        var worstName = string.Empty;
        var noRacePose = 0;

        for (var i = 0; i < data.boneNameHashes.Length; i++)
        {
            var hash = data.boneNameHashes[i];
            var name = pose.TryGetName(hash, out var resolved) ? resolved : ("#" + hash);

            if (!skeleton.BindPosesByBoneHash.TryGetValue(hash, out var raceBind))
            {
                missing++;
                noRacePose++;
                continue;
            }

            var delta = UmaRaceSkeleton.MaxElementDelta(data.bindPoses[i], raceBind);
            if (delta > worst)
            {
                worst = delta;
                worstName = name;
            }

            if (delta > UmaRaceSkeleton.BindPoseTolerance) overTolerance++;
        }

        sb.AppendLine();
        sb.AppendLine("=== BIND POSES vs THE RACE ===");
        sb.AppendLine("  bones with no race bind pose      = " + missing);
        sb.AppendLine("  bones over UMA tolerance (" + UmaRaceSkeleton.BindPoseTolerance + ") = " +
                      overTolerance + " of " + data.boneNameHashes.Length);
        sb.AppendLine("  worst element delta               = " + worst.ToString("F6") + "  (" + worstName + ")");
        sb.AppendLine();

        if (overTolerance == 0)
            sb.AppendLine("  VERDICT: bind poses match the race. CreateSlotData kept what it was given, and the " +
                          "shirt's placement defect is NOT a bind-pose problem.");
        else
            sb.AppendLine("  VERDICT: " + overTolerance + " of " + data.boneNameHashes.Length + " bind poses do " +
                          "NOT match the race. UMA skins with these, so the garment is deformed away from where it " +
                          "was fitted - this is why it renders inside the body, and AlignBindPoses is the cure.");

        Write(sb);
        return EditorJobResult.Success(sb.ToString());
    }

    private static void Write(StringBuilder sb)
    {
        var path = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
