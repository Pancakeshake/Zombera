// Confirm the placed FBX is a real imported model asset, and report what Unity sees.
//
// Run with:
//   unity command run_script --file AgentScripts/CheckNurseAsset.cs --entry CheckNurseAsset.Run --project-path A:\Zombera
//
// This exists because "I can't see the FBX" is a different claim from "it is not imported": the file is on
// disk and has a .meta, but only the AssetDatabase can say whether Unity registered it as a Model.
using System.Text;
using UnityEditor;
using UnityEngine;

internal static class CheckNurseAsset
{
    private const string FbxPath = "Assets/00_Inbox/Models/Nurse_Retopo.fbx";

    public static string Run()
    {
        var sb = new StringBuilder();
        var guid = AssetDatabase.AssetPathToGUID(FbxPath);
        sb.AppendLine("path        : " + FbxPath);
        sb.AppendLine("existsOnDisk: " + System.IO.File.Exists(FbxPath));
        sb.AppendLine("guid        : " + (string.IsNullOrEmpty(guid) ? "<NONE - not in AssetDatabase>" : guid));

        var main = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        var type = AssetDatabase.GetMainAssetTypeAtPath(FbxPath);
        sb.AppendLine("mainAsset   : " + (main == null ? "null" : main.name));
        sb.AppendLine("assetType   : " + (type == null ? "null" : type.Name));

        if (main == null)
        {
            sb.AppendLine("VERDICT: Unity has NOT registered this file as a model.");
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        // Mesh + skinning survived?
        var renderers = main.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        sb.AppendLine("skinnedRenderers: " + renderers.Length);
        foreach (var r in renderers)
        {
            var mesh = r.sharedMesh;
            sb.AppendLine("  mesh=" + (mesh == null ? "null" : mesh.name)
                          + " verts=" + (mesh == null ? 0 : mesh.vertexCount)
                          + " subMeshes=" + (mesh == null ? 0 : mesh.subMeshCount)
                          + " bones=" + r.bones.Length
                          + " uv=" + (mesh != null && mesh.uv.Length > 0));
            sb.AppendLine("  bounds(Unity Y-up)=" + (mesh == null ? "-" : mesh.bounds.size.ToString("F3")));
            foreach (var m in r.sharedMaterials)
            {
                sb.AppendLine("  material=" + (m == null ? "null" : m.name + " shader=" + m.shader.name));
            }
        }

        var animators = main.GetComponentsInChildren<Animator>(true);
        foreach (var a in animators)
        {
            sb.AppendLine("animator: avatar=" + (a.avatar == null ? "null" : a.avatar.name)
                          + " isHuman=" + (a.avatar != null && a.avatar.isHuman));
        }
        var filters = main.GetComponentsInChildren<MeshFilter>(true);
        foreach (var f in filters)
        {
            if (f.sharedMesh == null) continue;
            sb.AppendLine("meshFilter: " + f.sharedMesh.name + " verts=" + f.sharedMesh.vertexCount
                          + " uv=" + (f.sharedMesh.uv.Length > 0)
                          + " bounds=" + f.sharedMesh.bounds.size.ToString("F3"));
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
