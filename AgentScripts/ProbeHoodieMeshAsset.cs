// ProbeHoodieMeshAsset.cs
// Identify the asset that owns the hoodie's skinned mesh, so its modified state can be reverted precisely.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeHoodieMeshAsset.cs --entry ProbeHoodieMeshAsset.Run --project-path A:\Zombera

using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeHoodieMeshAsset
{
    private const string PrefabPath =
        "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Skinned.prefab";

    public static string Run()
    {
        var report = new StringBuilder();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
            return "missing " + PrefabPath;

        var renderer = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (renderer == null || renderer.sharedMesh == null)
            return "no skinned mesh";

        var mesh = renderer.sharedMesh;
        var path = AssetDatabase.GetAssetPath(mesh);
        report.AppendLine("mesh name        = " + mesh.name);
        report.AppendLine("mesh asset path  = " + (string.IsNullOrEmpty(path) ? "(none - built in memory)" : path));
        report.AppendLine("renderer bones   = " + (renderer.bones == null ? 0 : renderer.bones.Length));
        report.AppendLine("mesh bindposes   = " + mesh.bindposes.Length);
        report.AppendLine("mesh vertexCount = " + mesh.vertexCount);
        report.AppendLine("mesh isReadable  = " + mesh.isReadable);

        if (!string.IsNullOrEmpty(path))
        {
            var dirty = EditorUtility.IsDirty(mesh);
            report.AppendLine("mesh isDirty     = " + dirty + "   (true means the running Editor changed it and" +
                                                             " disk still holds the original)");
        }

        // Also report the UMA slot, whose bindposes are what the pipeline actually consumes.
        const string slotPath =
            "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Slot.asset";
        var slot = AssetDatabase.LoadAssetAtPath<UMA.SlotDataAsset>(slotPath);
        if (slot != null && slot.meshData != null)
        {
            report.AppendLine("slot umaBones    = " + (slot.meshData.umaBones == null ? 0 : slot.meshData.umaBones.Length));
            report.AppendLine("slot bindposes   = " + (slot.meshData.bindPoses == null ? 0 : slot.meshData.bindPoses.Length));
            report.AppendLine("slot vertexCount = " + slot.meshData.vertexCount);
        }

        return report.ToString();
    }
}
