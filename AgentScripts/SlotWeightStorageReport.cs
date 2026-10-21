// SlotWeightStorageReport.cs
// Where do a slot's bone weights actually live? UMAMeshData carries THREE representations
// (boneWeights, ManagedBoneWeights, SerializedBoneWeights) plus a LoadedBoneweights flag, so an empty
// `boneWeights` array on its own proves nothing - it may simply use another form.
//
// Run:
//   unity command run_script --file AgentScripts/SlotWeightStorageReport.cs --entry SlotWeightStorageReport.Run --project-path A:\Zombera

using System.Text;
using UMA;
using UnityEditor;

public static class SlotWeightStorageReport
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
            var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(Slots[i]);
            if (slot == null)
            {
                report.AppendLine("MISSING  " + Slots[i]);
                continue;
            }

            var data = slot.meshData;
            var compact = data.boneWeights == null ? -1 : data.boneWeights.Length;
            var managed = data.ManagedBoneWeights == null ? -1 : data.ManagedBoneWeights.Length;

            report.AppendLine("=== " + slot.name + " ===  verts=" + data.vertexCount);
            report.AppendLine("  boneWeights        = " + compact);
            report.AppendLine("  ManagedBoneWeights = " + managed);
            report.AppendLine("  LoadedBoneweights  = " + data.LoadedBoneweights);

            var usable = compact > 0 || managed > 0;
            report.AppendLine("  => " + (usable ? "HAS weights" : "NO WEIGHTS in either form"));
        }

        return report.ToString();
    }
}
