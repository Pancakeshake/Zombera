// VerifyShirtShellFitted.cs - did the fitted path keep the mesh and the UVs we verified?
//
// The fit chain skipped decimation (budget 0), but "skipped" is a log line, not evidence. This reads the assets
// that were actually written: the persisted fitted mesh (vertex/triangle counts, UV0) and the produced slot
// (vertex count, bone count, weights per vertex), so the claim can be checked against the files on disk.

using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class VerifyShirtShellFitted
{
    private const string FittedMesh =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell_Fit/Model/Shirt_Shell_Fit_FittedAligned.asset";

    private const string Slot =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell_Fit/UMA_Shirt_Shell_Fit/Shirt_Shell_Fit_slot.asset";

    private const string ReportRelative = "artifacts/uma-export/fitted-verify.txt";

    public static string Run()
    {
        var lines = new StringBuilder();

        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(FittedMesh);
        if (mesh == null)
        {
            lines.AppendLine("MISSING fitted mesh at " + FittedMesh);
        }
        else
        {
            lines.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "fitted mesh: verts={0} tris={1} submesh={2} uv0={3} bounds size=({4:F3}, {5:F3}, {6:F3})",
                mesh.vertexCount, mesh.triangles.Length / 3, mesh.subMeshCount,
                mesh.uv == null ? -1 : mesh.uv.Length,
                mesh.bounds.size.x, mesh.bounds.size.y, mesh.bounds.size.z));
        }

        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(Slot);
        if (slot == null)
        {
            lines.AppendLine("MISSING slot at " + Slot);
        }
        else
        {
            var data = slot.meshData;
            lines.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "slot: name={0} verts={1} bones={2} submeshes={3}",
                slot.slotName, data?.vertices?.Length ?? -1,
                data?.boneNameHashes?.Length ?? -1, data?.subMeshCount ?? -1));

            var manPerVert = data?.ManagedBonesPerVertex?.Length ?? 0;
            var manWeights = data?.ManagedBoneWeights?.Length ?? 0;
            var weighted = 0;
            if (manPerVert > 0)
                for (var i = 0; i < manPerVert; i++)
                    if (data.ManagedBonesPerVertex[i] > 0) weighted++;

            lines.AppendLine("slot weights: bonesPerVertex=" + manPerVert + " weights=" + manWeights
                             + " vertices-with-weight=" + weighted);
            lines.AppendLine("slot UV0: " + (data?.uv == null ? -1 : data.uv.Length));
        }

        var root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
        var path = Path.Combine(root, ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root);
        File.WriteAllText(path, lines.ToString());
        return lines.ToString();
    }
}
