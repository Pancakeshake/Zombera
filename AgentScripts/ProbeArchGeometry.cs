using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Dumps the VERTEX extents of each arch kit piece, bucketed per 1 m of width, so the shape of a piece
///     is visible instead of inferred from its bounding box.
/// </summary>
/// <remarks>
///     A bounding box cannot answer the question that matters here. Measured, <c>Arch_Kit_Left</c>,
///     <c>Arch_Kit_Right</c> and <c>Arch_Kit_Standard_3m</c> ALL report a 3 x 3 x 0.1 box, so from bounds
///     alone a left cap, a right cap and a complete arch are indistinguishable — and they are the pieces the
///     generator assembles across a multi-tile opening. What separates them is where inside that box the
///     geometry actually is: a cap is solid at one end, a complete arch springs at both ends.
/// </remarks>
public static class ProbeArchGeometry
{
    private const string KitFolder = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";

    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly string[] Pieces =
    {
        "Arch_Kit_Standard_3m", "Arch_Kit_Left", "Arch_Kit_Middle", "Arch_Kit_Right", "Arch_Kit_Top_3m"
    };

    public static void Run()
    {
        Sb.Clear();

        foreach (var piece in Pieces)
        {
            var go = FindPrefab(piece);
            if (go == null)
            {
                Sb.AppendLine("== " + piece + " == NOT FOUND");
                continue;
            }

            Sb.AppendLine("== " + piece + " ==");
            var verts = CollectVertices(go);
            if (verts.Count == 0)
            {
                Sb.AppendLine("   (no mesh vertices)");
                continue;
            }

            var minX = float.MaxValue; var maxX = float.MinValue;
            var minY = float.MaxValue; var maxY = float.MinValue;
            foreach (var v in verts)
            {
                minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x);
                minY = Mathf.Min(minY, v.y); maxY = Mathf.Max(maxY, v.y);
            }

            Sb.AppendLine("   vertices=" + verts.Count + "   x[" + F(minX) + ".." + F(maxX) +
                          "]  y[" + F(minY) + ".." + F(maxY) + "]");

            // Occupancy and height per 0.5 m slice across the width, so a cap reads as "solid at one end
            // only" and a full arch as "solid at both ends".
            const float slice = 0.5f;
            var count = Mathf.Max(1, Mathf.CeilToInt((maxX - minX) / slice));
            for (var i = 0; i < count; i++)
            {
                var lo = minX + i * slice;
                var hi = lo + slice;

                var n = 0;
                var sMinY = float.MaxValue;
                var sMaxY = float.MinValue;

                foreach (var v in verts)
                {
                    if (v.x < lo || v.x > hi) continue;
                    n++;
                    sMinY = Mathf.Min(sMinY, v.y);
                    sMaxY = Mathf.Max(sMaxY, v.y);
                }

                Sb.Append("   x[").Append(F(lo)).Append("..").Append(F(hi)).Append("]  verts=")
                  .Append(n.ToString().PadLeft(4))
                  .Append(n == 0 ? "   (empty)" : "   y[" + F(sMinY) + ".." + F(sMaxY) + "]")
                  .AppendLine();
            }

            Sb.AppendLine();
        }

        File.WriteAllText("artifacts/probe-archgeometry.txt", Sb.ToString());
        Debug.Log("ProbeArchGeometry wrote artifacts/probe-archgeometry.txt");
    }

    private static List<Vector3> CollectVertices(GameObject go)
    {
        var result = new List<Vector3>();
        foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            foreach (var v in mf.sharedMesh.vertices)
                result.Add(mf.transform.TransformPoint(v));
        }
        return result;
    }

    private static GameObject FindPrefab(string pieceName)
    {
        var guids = AssetDatabase.FindAssets(pieceName + " t:Prefab", new[] { KitFolder });
        foreach (var g in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(g);
            if (Path.GetFileNameWithoutExtension(path) == pieceName)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }
        return null;
    }

    private static string F(float v) => v.ToString("0.###");
}
