// MergedWeightReport.cs
// Do the garment's 6,192 vertices still carry real skin weights once UMA has MERGED them into the avatar?
//
// WHY THIS IS THE DECISIVE CHECK. The slot assets all carry weights (ManagedBoneWeights: 19,240 / 22,291 /
// 10,710), and the garment's vertices were measured to sit correctly on the torso (median +21 mm, bounds
// z 0.971..1.756 on a 2.0 m body). What has never been checked is the MERGED mesh - the thing actually
// rendered. If the merge drops the garment's weights, the garment draws rigidly at its bind position while
// the body is posed, which is precisely the "shirt is in the wrong place / half missing" symptom.
//
// The BARE avatar is the control: it has no garment, so its numbers are what a healthy body looks like.
// The HOODIE is the second control: it is UMA-authored and renders correctly.
//
// Run:
//   unity command run_script --file AgentScripts/MergedWeightReport.cs --entry MergedWeightReport.Run --project-path A:\Zombera

using System.Text;
using UnityEngine;

public static class MergedWeightReport
{
    /// <summary>Avatar roots built by ShowShirtsInScene / UmaDressedAvatar ("Dressed_" + label).</summary>
    private static readonly string[] Avatars =
    {
        "Bare",
        "Shirt_Shell_Recipe",
        "Shirt_White_Recipe",
        "MaleHoodie_Recipe",
    };

    public static string Run()
    {
        var report = new StringBuilder();
        var found = 0;

        for (var i = 0; i < Avatars.Length; i++)
        {
            var go = FindByName("Dressed_" + Avatars[i]);
            if (go == null)
            {
                report.AppendLine("MISSING avatar 'Dressed_" + Avatars[i] + "' (run ShowShirtsInScene first)");
                continue;
            }

            found++;
            Describe(report, go);
        }

        if (found == 0)
            report.AppendLine("no dressed avatars in the open scene - run ShowShirtsInScene.Run first");

        return report.ToString();
    }

    private static GameObject FindByName(string name)
    {
        var all = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (var i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].name == name)
                return all[i].gameObject;
        }
        return null;
    }

    private static void Describe(StringBuilder report, GameObject avatar)
    {
        var renderer = avatar.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (renderer == null)
        {
            report.AppendLine(avatar.name + ": no SkinnedMeshRenderer");
            return;
        }

        var mesh = renderer.sharedMesh;
        if (mesh == null)
        {
            report.AppendLine(avatar.name + ": no sharedMesh");
            return;
        }

        report.AppendLine("=== " + avatar.name + " ===");
        report.AppendLine("  mesh=" + mesh.name + " verts=" + mesh.vertexCount +
                          " rendererBones=" + (renderer.bones == null ? 0 : renderer.bones.Length) +
                          " bindposes=" + mesh.bindposes.Length +
                          " readable=" + mesh.isReadable);

        if (!mesh.isReadable)
        {
            report.AppendLine("  mesh not readable - cannot inspect weights");
            return;
        }

        BoneWeight[] weights;
        try
        {
            weights = mesh.boneWeights;
        }
        catch (System.Exception exception)
        {
            report.AppendLine("  reading boneWeights failed: " + exception.Message);
            return;
        }

        if (weights == null || weights.Length == 0)
        {
            report.AppendLine("  NO boneWeights on the merged mesh");
            return;
        }

        var unweighted = 0;
        var single = 0;
        var histogram = new int[5];
        var boneUsed = new System.Collections.Generic.HashSet<int>();

        for (var v = 0; v < weights.Length; v++)
        {
            var bw = weights[v];
            var sum = bw.weight0 + bw.weight1 + bw.weight2 + bw.weight3;
            if (sum <= 0f)
            {
                unweighted++;
                continue;
            }

            var influences = 0;
            if (bw.weight0 > 0f) { influences++; boneUsed.Add(bw.boneIndex0); }
            if (bw.weight1 > 0f) { influences++; boneUsed.Add(bw.boneIndex1); }
            if (bw.weight2 > 0f) { influences++; boneUsed.Add(bw.boneIndex2); }
            if (bw.weight3 > 0f) { influences++; boneUsed.Add(bw.boneIndex3); }

            if (influences > 4) influences = 4;
            histogram[influences]++;

            if (bw.weight0 >= 1f)
                single++;
        }

        report.AppendLine("  weightedVerts=" + (weights.Length - unweighted) + "/" + weights.Length +
                          "  unweighted=" + unweighted +
                          "  singleBoneAtFullWeight=" + single +
                          "  distinctBonesUsed=" + boneUsed.Count);
        report.AppendLine("  influences/vertex: 0=" + unweighted +
                          " 1=" + histogram[1] + " 2=" + histogram[2] +
                          " 3=" + histogram[3] + " 4=" + histogram[4]);
    }
}
