using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reports the LOCAL bounds of the arch kit prefabs, which is what decides where a piece must be
///     positioned to cover the tile it belongs to.
/// </summary>
/// <remarks>
///     Written because the placement code assumes an edge-pivoted kit — the origin at the arch's LEFT edge,
///     half a tile back from a centre-pivoted wall's origin — and positions pieces accordingly. If the kit
///     is actually centre-pivoted, that assumption puts every arch half a tile off its boundary. The mesh
///     geometry settles it and nothing else does.
/// </remarks>
public static class ProbeArchPivot
{
    private static readonly string[] Prefabs =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Kit/Arch_Kit_Standard_3m.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Kit/Wall.prefab"
    };

    public static void Run()
    {
        var sb = new StringBuilder();

        // Search the kit folder for arch pieces, so a renamed or moved prefab still reports.
        var guids = AssetDatabase.FindAssets("t:Prefab",
            new[] { "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts" });

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);
            if (name.IndexOf("Arch", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                name.IndexOf("Wall", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) continue;

            var renderers = go.GetComponentsInChildren<MeshRenderer>(true);
            if (renderers.Length == 0) continue;

            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            foreach (var r in renderers)
            {
                var filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;

                var b = filter.sharedMesh.bounds;
                // The mesh bounds are in the mesh's own space; fold them through the child's local transform.
                var c = go.transform.worldToLocalMatrix * r.transform.localToWorldMatrix;
                var local = b.center;
                var ext = b.extents;

                foreach (var sx in new[] { -1f, 1f })
                foreach (var sy in new[] { -1f, 1f })
                foreach (var sz in new[] { -1f, 1f })
                {
                    var corner = c.MultiplyPoint3x4(local + new Vector3(ext.x * sx, ext.y * sy, ext.z * sz));
                    min = Vector3.Min(min, corner);
                    max = Vector3.Max(max, corner);
                }
            }

            sb.Append(name.PadRight(34))
                .Append(" x[")
                .Append(min.x.ToString("0.000")).Append(" .. ").Append(max.x.ToString("0.000"))
                .Append("]  y[").Append(min.y.ToString("0.000")).Append(" .. ").Append(max.y.ToString("0.000"))
                .Append("]  z[").Append(min.z.ToString("0.000")).Append(" .. ").Append(max.z.ToString("0.000"))
                .Append("]   pivotX=")
                .Append(Mathf.Abs(min.x) < 0.05f ? "LEFT EDGE" : Mathf.Abs(max.x + min.x) < 0.05f ? "CENTRE" : "offset")
                .AppendLine();
        }

        File.WriteAllText("artifacts/probe-archpivot.txt", sb.ToString());
        Debug.Log("ProbeArchPivot wrote artifacts/probe-archpivot.txt");
    }
}
