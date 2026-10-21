// SlotWeightReport.cs
// Compare the Shirt_Shell slot against Shirt_White's - the garment that renders correctly through the
// SAME pipeline - so the difference is a measurement instead of a guess.
//
// WHAT WOULD EXPLAIN THE SHATTERED SILHOUETTE. A UMA slot carries its own bone list (meshData.umaBones)
// and each vertex's UMABoneWeight indexes into it. Vertices weighted to something the slot cannot resolve
// get driven by whatever index survives, which shows as spikes and wings rather than missing faces -
// exactly what Shirt_Shell does and Shirt_White does not.
//
// Run:
//   unity command run_script --file AgentScripts/SlotWeightReport.cs --entry SlotWeightReport.Run --project-path A:\Zombera

using System.Text;
using UMA;
using UnityEditor;

public static class SlotWeightReport
{
    private const string ShellSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_slot.asset";

    private const string WhiteSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_slot.asset";

    public static string Run()
    {
        var report = new StringBuilder();
        Describe(report, "Shirt_Shell", ShellSlot);
        report.AppendLine();
        Describe(report, "Shirt_White", WhiteSlot);
        return report.ToString();
    }

    private static void Describe(StringBuilder report, string label, string path)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
        if (slot == null)
        {
            report.AppendLine(label + ": MISSING " + path);
            return;
        }

        var data = slot.meshData;
        if (data == null)
        {
            report.AppendLine(label + ": no meshData");
            return;
        }

        var bones = data.umaBones;
        var weights = data.boneWeights;
        report.AppendLine("=== " + label + " ===");
        report.AppendLine("  verts=" + data.vertexCount +
                          " slotBones=" + (bones == null ? 0 : bones.Length) +
                          " weights=" + (weights == null ? 0 : weights.Length) +
                          " bindposes=" + (data.bindPoses == null ? 0 : data.bindPoses.Length));

        if (bones == null || weights == null)
            return;

        var mass = new float[bones.Length];
        var unweighted = 0;

        for (var i = 0; i < weights.Length; i++)
        {
            var bw = weights[i];
            var sum = 0f;
            sum += Accumulate(mass, bw.boneIndex0, bw.weight0);
            sum += Accumulate(mass, bw.boneIndex1, bw.weight1);
            sum += Accumulate(mass, bw.boneIndex2, bw.weight2);
            sum += Accumulate(mass, bw.boneIndex3, bw.weight3);
            if (sum <= 0f)
                unweighted++;
        }

        var used = 0;
        var total = 0f;
        for (var i = 0; i < mass.Length; i++)
        {
            if (mass[i] > 0f)
            {
                used++;
                total += mass[i];
            }
        }

        report.AppendLine("  unweightedVerts=" + unweighted +
                          "  bonesCarryingWeight=" + used + "/" + bones.Length);

        var order = new int[mass.Length];
        for (var i = 0; i < mass.Length; i++)
            order[i] = i;
        System.Array.Sort(order, (a, b) => mass[b].CompareTo(mass[a]));

        var shown = 0;
        for (var i = 0; i < order.Length && shown < 20; i++)
        {
            var index = order[i];
            if (mass[index] <= 0f)
                break;
            var name = bones[index].name;
            report.AppendLine("    " + index.ToString().PadLeft(3) + "  " +
                              (name ?? "(null)").PadRight(28) +
                              (total > 0f ? (mass[index] / total).ToString("P1") : "n/a"));
            shown++;
        }
    }

    private static float Accumulate(float[] mass, int index, float weight)
    {
        if (weight <= 0f || index < 0 || index >= mass.Length)
            return 0f;
        mass[index] += weight;
        return weight;
    }
}
