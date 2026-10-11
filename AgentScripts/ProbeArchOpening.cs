using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reports where each arch kit piece has geometry at leg height versus header height, in the piece's own
///     local X, so its opening span is known rather than assumed.
/// </summary>
/// <remarks>
///     A mesh-bounds read only ever returned "3 x 3 x 0.1" for every arch piece, which says nothing about
///     where the OPENING is. Splitting the vertices by height does: geometry below the header is the legs,
///     and the gap between the legs is the opening. That gap is what decides which tile an arch covers and
///     therefore which tiles still need a wall.
/// </remarks>
public static class ProbeArchOpening
{
    private const string Kit = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";
    private const float HeaderLift = 2.5f;

    private static readonly string[] Pieces =
    {
        "Arch_Kit_Standard_3m", "Arch_Kit_Left", "Arch_Kit_Right", "Arch_Kit_Middle", "Arch_Kit_Top_3m",
        "Arch_Kit_Garage_Fill", "Wall", "Half_Wall"
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        Sb.AppendLine("Geometry split by height. Legs = vertices below y=" + HeaderLift +
                      "; header = at or above it.");
        Sb.AppendLine("All X in the piece's own local space.");
        Sb.AppendLine();

        foreach (var name in Pieces)
            Report(name);

        File.WriteAllText("artifacts/probe-archopening.txt", Sb.ToString());
        Debug.Log("ProbeArchOpening wrote artifacts/probe-archopening.txt");
    }

    private static void Report(string pieceName)
    {
        var prefab = Find(pieceName);
        if (prefab == null)
        {
            Sb.AppendLine(pieceName + ": NOT FOUND");
            return;
        }

        var verts = new List<(float x, float y, float z)>();

        foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;

            // Fold each vertex into the PREFAB's local space, so a child transform cannot hide geometry.
            var toPrefab = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices)
            {
                var p = toPrefab.MultiplyPoint3x4(v);
                verts.Add((p.x, p.y, p.z));
            }
        }

        if (verts.Count == 0)
        {
            Sb.AppendLine(pieceName + ": no geometry");
            return;
        }

        Sb.AppendLine(pieceName + "  (vertices=" + verts.Count + ")");
        Sb.AppendLine("  at y=0.10 : " + Slice(verts, 0.10f));
        Sb.AppendLine("  at y=1.00 : " + Slice(verts, 1.00f));
        Sb.AppendLine("  at y=2.00 : " + Slice(verts, 2.00f));
        Sb.AppendLine("  at y=2.75 : " + Slice(verts, 2.75f));

        // The widest empty span at leg height is the opening a doorway passes through.
        var legs = Occupied(SliceFloats(verts, 0.10f));
        if (legs.Count >= 2)
        {
            var from = legs[0].end;
            var to = legs[1].start;
            for (var i = 1; i < legs.Count - 1; i++)
                if (legs[i + 1].start - legs[i].end > to - from)
                {
                    from = legs[i].end;
                    to = legs[i + 1].start;
                }

            Sb.AppendLine("  OPENING at leg height: x " + F(from) + " .. " + F(to)
                          + "   width=" + F(to - from));
        }
        else
        {
            Sb.AppendLine("  OPENING at leg height: none");
        }

        Sb.AppendLine();
    }

    /// <summary>
    ///     The X coordinates of vertices sitting at a given height, as runs.
    /// </summary>
    /// <remarks>
    ///     Sliced by a height PLANE, not by splitting all vertices into above/below buckets. The kit's meshes
    ///     are bare box corners, so a leg at x=0 owns vertices at y=0 AND y=3; bucketing by y therefore puts
    ///     a single leg in both the "legs" and "header" sets and reports the leg as two zero-width slivers.
    /// </remarks>
    private static string Slice(List<(float x, float y, float z)> verts, float atY)
    {
        var xs = SliceFloats(verts, atY);
        if (xs.Count == 0) return "(nothing at this height)";

        var runs = Occupied(xs);
        var sb = new StringBuilder();
        foreach (var (start, end) in runs)
            sb.Append('[').Append(F(start)).Append("..").Append(F(end))
              .Append(" w=").Append(F(end - start)).Append("] ");
        return sb.ToString();
    }

    private static List<float> SliceFloats(List<(float x, float y, float z)> verts, float atY)
    {
        const float band = 0.06f;

        var xs = new List<float>();
        foreach (var (x, y, z) in verts)
        {
            _ = z;
            if (Mathf.Abs(y - atY) <= band) xs.Add(x);
        }

        xs.Sort();
        return xs;
    }

    private static List<(float start, float end)> Occupied(List<float> sorted)
    {
        const float merge = 0.12f;

        var runs = new List<(float start, float end)>();
        if (sorted.Count == 0) return runs;

        var start = sorted[0];
        var end = sorted[0];
        for (var i = 1; i < sorted.Count; i++)
        {
            if (sorted[i] - end <= merge)
            {
                end = sorted[i];
                continue;
            }

            runs.Add((start, end));
            start = sorted[i];
            end = sorted[i];
        }

        runs.Add((start, end));
        return runs;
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
