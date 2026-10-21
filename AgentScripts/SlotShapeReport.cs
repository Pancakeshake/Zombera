// SlotShapeReport.cs
// Does a slot's bone list MATCH its bindpose list? A mismatch leaves vertices weighted to a bone with no
// bindpose, which deforms them against garbage - and it would be present in every garment built from the
// master while being absent from stock UMA content, which is exactly the pattern observed.
//
// The hoodie is included because it RENDERS CORRECTLY. If its counts match and ours do not, that is the
// differentiator; if all three mismatch, this is not it and the lead is dead.
//
// Run:
//   unity command run_script --file AgentScripts/SlotShapeReport.cs --entry SlotShapeReport.Run --project-path A:\Zombera

using System.Text;
using UMA;
using UnityEditor;

public static class SlotShapeReport
{
    private static readonly string[] Slots =
    {
        "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_slot.asset",
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_slot.asset",
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_slot.asset",
    };

    public static string Run()
    {
        var report = new StringBuilder();

        for (var i = 0; i < Slots.Length; i++)
        {
            var path = Slots[i];
            var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
            if (slot == null)
            {
                report.AppendLine("MISSING  " + path);
                continue;
            }

            var data = slot.meshData;
            var boneCount = data.umaBones == null ? 0 : data.umaBones.Length;
            var bindCount = data.bindPoses == null ? 0 : data.bindPoses.Length;
            var weightCount = data.boneWeights == null ? 0 : data.boneWeights.Length;

            // Highest bone index actually referenced by a vertex weight - the real requirement.
            var highestUsed = -1;
            if (data.boneWeights != null)
            {
                for (var w = 0; w < data.boneWeights.Length; w++)
                {
                    var bw = data.boneWeights[w];
                    if (bw.weight0 > 0f && bw.boneIndex0 > highestUsed) highestUsed = bw.boneIndex0;
                    if (bw.weight1 > 0f && bw.boneIndex1 > highestUsed) highestUsed = bw.boneIndex1;
                    if (bw.weight2 > 0f && bw.boneIndex2 > highestUsed) highestUsed = bw.boneIndex2;
                    if (bw.weight3 > 0f && bw.boneIndex3 > highestUsed) highestUsed = bw.boneIndex3;
                }
            }

            report.AppendLine("=== " + slot.name + " ===");
            report.AppendLine("  verts=" + data.vertexCount +
                              "  umaBones=" + boneCount +
                              "  bindposes=" + bindCount +
                              "  weights=" + weightCount +
                              "  highestWeightedBoneIndex=" + highestUsed);

            var matches = boneCount == bindCount;
            report.AppendLine("  bone/bindpose counts " + (matches ? "MATCH" : "MISMATCH") +
                              (matches ? string.Empty : "  <-- " + (boneCount - bindCount) + " bone(s) have no bindpose"));

            if (highestUsed >= bindCount)
                report.AppendLine("  FATAL: a weighted bone index (" + highestUsed +
                                  ") is outside the bindpose array (" + bindCount + ")");
        }

        return report.ToString();
    }
}
