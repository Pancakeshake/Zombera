using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Prints the X coordinate of every distinct vertex of a kit piece, with its Y and Z, so the shape can be
///     read off the numbers.
/// </summary>
/// <remarks>
///     Every earlier attempt summarised the geometry — bounding boxes, height buckets, occupancy runs — and
///     each summary discarded the one detail that mattered. The kit pieces are made of a handful of boxes, so
///     the raw vertex list is short and leaves nothing to interpretation: if a piece has vertices at x=0,
///     2.75 and 3, it is two boxes, and where they sit IS the opening.
/// </remarks>
public static class ProbeKitVertices
{
    private const string Kit = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";

    private static readonly string[] Pieces =
    {
        "Arch_Kit_Left", "Arch_Kit_Right", "Arch_Kit_Middle", "Arch_Kit_Standard_3m", "Wall"
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        foreach (var name in Pieces)
            Dump(name);

        File.WriteAllText("artifacts/probe-kitvertices.txt", Sb.ToString());
        Debug.Log("ProbeKitVertices wrote artifacts/probe-kitvertices.txt");
    }

    private static void Dump(string pieceName)
    {
        var prefab = Find(pieceName);
        if (prefab == null)
        {
            Sb.AppendLine(pieceName + ": NOT FOUND");
            Sb.AppendLine();
            return;
        }

        // Distinct (x,y,z) triples, rounded, so duplicate corners collapse.
        var seen = new SortedSet<string>();
        foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;

            var toPrefab = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices)
            {
                var p = toPrefab.MultiplyPoint3x4(v);
                seen.Add(p.x.ToString("0.###") + "|" + p.y.ToString("0.###") + "|" + p.z.ToString("0.###"));
            }
        }

        Sb.AppendLine("=== " + pieceName + "   distinct vertices=" + seen.Count);

        // Group by X so the runs of the piece are obvious.
        var byX = new SortedDictionary<float, List<string>>();
        foreach (var s in seen)
        {
            var parts = s.Split('|');
            var x = float.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
            if (!byX.TryGetValue(x, out var list)) byX[x] = list = new List<string>();
            list.Add("y" + parts[1] + " z" + parts[2]);
        }

        foreach (var kv in byX)
        {
            kv.Value.Sort();
            Sb.AppendLine("  x=" + kv.Key.ToString("0.###").PadLeft(7) + "  (" + kv.Value.Count + ")  "
                          + string.Join("  ", kv.Value.ToArray()));
        }

        Sb.AppendLine();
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
}
