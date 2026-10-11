using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Compares the MESH behind each interior piece, so an arch that was silently built from a plain wall
///     mesh can be told apart from a real arch. Names and bounds alone cannot do this — an arch kit piece is
///     a full-cell-sized panel with an opening cut into it, so its bounds match a wall's exactly.
/// </summary>
public static class ProbeArchMesh
{
    public static void Run()
    {
        var prefabPath = File.ReadAllText("artifacts/_last-prefab.txt").Trim().Replace('\\', '/');
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (root == null)
        {
            Debug.LogError("[ArchMesh] cannot load " + prefabPath);
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("prefab=" + prefabPath);
        var inv = CultureInfo.InvariantCulture;

        var internalT = root.transform.Find("Walls/Internal");
        if (internalT == null)
        {
            sb.AppendLine("no Walls/Internal");
        }
        else
        {
            for (var i = 0; i < internalT.childCount; i++)
            {
                var t = internalT.GetChild(i);
                if (!t.name.StartsWith("Arch", System.StringComparison.Ordinal) &&
                    !t.name.StartsWith("IntWall_1_3", System.StringComparison.Ordinal) &&
                    !t.name.StartsWith("IntWall_0_1_00", System.StringComparison.Ordinal))
                    continue;

                sb.Append("\n").Append(t.name).Append("  pos=(")
                  .Append(t.position.x.ToString("0.##")).Append(',').Append(t.position.z.ToString("0.##")).Append(')');

                foreach (var mf in t.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh;
                    if (mesh == null)
                    {
                        sb.Append("\n    MeshFilter with NO mesh");
                        continue;
                    }

                    sb.Append("\n    mesh='").Append(mesh.name).Append("' verts=").Append(mesh.vertexCount)
                      .Append(" tris=").Append(mesh.triangles.Length / 3)
                      .Append(" subMeshes=").Append(mesh.subMeshCount)
                      .Append(string.Format(inv, " localSize=({0:0.##},{1:0.##},{2:0.##})",
                          mesh.bounds.size.x, mesh.bounds.size.y, mesh.bounds.size.z))
                      .Append(" lossyScale=").Append(mf.transform.lossyScale.x.ToString("0.##"));

                    var path = AssetDatabase.GetAssetPath(mesh);
                    sb.Append(" meshAsset=").Append(string.IsNullOrEmpty(path) ? "(builtin/none)" : Path.GetFileName(path));
                }
            }
        }

        File.WriteAllText("artifacts/archmesh.txt", sb.ToString());
        Debug.Log("[ArchMesh] wrote artifacts/archmesh.txt");
    }
}
