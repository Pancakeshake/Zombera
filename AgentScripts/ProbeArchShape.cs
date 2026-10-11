using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Prints an ASCII silhouette of each arch-kit mesh so the assembly rule is read off the geometry
///     instead of guessed.
/// </summary>
/// <remarks>
///     Bounds alone cannot distinguish "solid panel with a curved inner edge" from "half an arch void",
///     and those imply opposite span maths. A coarse occupancy grid of the mesh vertices shows which
///     parts of each 3x3 face are solid: '#' = vertices present, '.' = empty.
/// </remarks>
public static class ProbeArchShape
{
    private const string Dir = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts/";
    private const int Cols = 16;
    private const int Rows = 12;
    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly string[] Names =
    {
        "Arch_Kit_Standard_3m", "Arch_Kit_Left", "Arch_Kit_Middle", "Arch_Kit_Right",
        "Arch_Kit_Top_3m", "Wall"
    };

    public static void Run()
    {
        Sb.Clear();

        foreach (var n in Names)
            Silhouette(Dir + n + ".prefab");

        File.WriteAllText("artifacts/probe-archshape.txt", Sb.ToString());
        Debug.Log("ProbeArchShape wrote artifacts/probe-archshape.txt");
    }

    private static void Silhouette(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null)
        {
            Sb.AppendLine("== " + path + " -- NOT FOUND ==");
            return;
        }

        var rends = go.GetComponentsInChildren<Renderer>(true);
        if (rends.Length == 0)
        {
            Sb.AppendLine("== " + go.name + " -- no renderers ==");
            return;
        }

        var b = rends[0].bounds;
        for (var i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);

        var occ = new bool[Cols, Rows];
        var vertCount = 0;

        foreach (var r in rends)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;

            var local = r.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices)
            {
                var p = local.MultiplyPoint3x4(v);
                var fx = Mathf.InverseLerp(b.min.x, b.max.x, p.x);
                var fy = Mathf.InverseLerp(b.min.y, b.max.y, p.y);
                var cx = Mathf.Clamp((int)(fx * Cols), 0, Cols - 1);
                var cy = Mathf.Clamp((int)(fy * Rows), 0, Rows - 1);
                occ[cx, cy] = true;
                vertCount++;
            }
        }

        Sb.AppendLine("== " + go.name + "   size=" + b.size.x.ToString("0.###") + " x " +
                      b.size.y.ToString("0.###") + " x " + b.size.z.ToString("0.###") +
                      "   verts=" + vertCount + "   (rows top=Y max) ==");

        for (var cy = Rows - 1; cy >= 0; cy--)
        {
            var line = new StringBuilder("   |");
            for (var cx = 0; cx < Cols; cx++)
                line.Append(occ[cx, cy] ? '#' : '.');
            line.Append('|');
            Sb.AppendLine(line.ToString());
        }

        Sb.AppendLine();
    }
}
