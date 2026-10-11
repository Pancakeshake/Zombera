using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reports each arch kit prefab's local X range and Y range, straight from its mesh vertices.
/// </summary>
/// <remarks>
///     The pivot convention decides where a piece must be placed to cover a tile, and the kit mixes
///     conventions: a wall panel and an arch may not share one. Guessing produced a span that hung outside
///     the building and a wall that landed on top of an arch, so the ranges are measured here instead.
/// </remarks>
public static class ProbeKitRanges
{
    private const string Kit = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";

    private static readonly string[] Pieces =
    {
        "Wall", "Half_Wall", "Doorway",
        "Arch_Kit_Standard_3m", "Arch_Kit_Left", "Arch_Kit_Right", "Arch_Kit_Middle", "Arch_Kit_Top_3m",
        "Arch_Kit_Garage_Fill"
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        Sb.AppendLine("Local-space extents of each kit piece, folded from every child mesh.");
        Sb.AppendLine("'pivot' reads the X range: starts at 0 => LEFT EDGE, symmetric about 0 => CENTRE.");
        Sb.AppendLine();

        foreach (var name in Pieces)
        {
            var prefab = Find(name);
            if (prefab == null)
            {
                Sb.AppendLine(name.PadRight(26) + " NOT FOUND");
                continue;
            }

            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minY = float.MaxValue;
            var maxY = float.MinValue;
            var count = 0;

            foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;

                var toPrefab = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                foreach (var v in mf.sharedMesh.vertices)
                {
                    var p = toPrefab.MultiplyPoint3x4(v);
                    minX = Mathf.Min(minX, p.x);
                    maxX = Mathf.Max(maxX, p.x);
                    minY = Mathf.Min(minY, p.y);
                    maxY = Mathf.Max(maxY, p.y);
                    count++;
                }
            }

            if (count == 0)
            {
                Sb.AppendLine(name.PadRight(26) + " no mesh vertices");
                continue;
            }

            var pivot = Mathf.Abs(minX) < 0.01f
                ? "LEFT EDGE"
                : Mathf.Abs(minX + maxX) < 0.01f
                    ? "CENTRE"
                    : "offset(" + F(minX) + ".." + F(maxX) + ")";

            Sb.AppendLine(name.PadRight(26)
                          + " x[" + F(minX).PadLeft(7) + ".." + F(maxX).PadLeft(6) + "]"
                          + "  y[" + F(minY).PadLeft(6) + ".." + F(maxY).PadLeft(5) + "]"
                          + "  verts=" + count.ToString().PadLeft(4)
                          + "  " + pivot);
        }

        File.WriteAllText("artifacts/probe-kitranges.txt", Sb.ToString());
        Debug.Log("ProbeKitRanges wrote artifacts/probe-kitranges.txt");
    }

    private static GameObject Find(string pieceName)
    {
        foreach (var guid in AssetDatabase.FindAssets(pieceName + " t:Prefab", new[] { Kit }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == pieceName)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        return null;
    }

    private static string F(float v) => v.ToString("0.###");
}
