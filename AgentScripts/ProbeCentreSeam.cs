using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     For every surviving hand-touched residential prefab, report each interior wall piece's
///     run axis, the seam it sits on, and whether that seam coincides with the footprint centre
///     on the same axis. Written to settle one question: at a centre seam, which side does the
///     corrected file put the piece on?
/// </summary>
public static class ProbeCentreSeam
{
    private const float Cell = 3f;
    private const float Eps = 1e-3f;

    private static readonly string[] Paths =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/Residential_1_Bedroom_4x3.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x4/Residential_1_Bedroom_4x4.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x4/Residential_1_Bedroom_6x4.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x6/Residential_1_Bedroom_6x6.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x6/Residential_1_Bedroom_6x6_2.prefab"
    };

    public static void Run()
    {
        var sb = new StringBuilder();
        foreach (var path in Paths)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (root == null)
            {
                sb.AppendLine("MISSING " + path);
                continue;
            }

            sb.AppendLine("==== " + Path.GetFileNameWithoutExtension(path) + " ====");
            AppendBuilding(sb, root, path);
            sb.AppendLine();
        }

        File.WriteAllText("artifacts/probe-centreseam.txt", sb.ToString());
        Debug.Log("ProbeCentreSeam wrote artifacts/probe-centreseam.txt");
    }

    private static void AppendBuilding(StringBuilder sb, GameObject root, string path)
    {
        var w = 0;
        var d = 0;
        GetSize(path, ref w, ref d);
        var centreX = (w - 1) * Cell * 0.5f;
        var centreZ = (d - 1) * Cell * 0.5f;
        sb.AppendLine("footprint " + w + "x" + d + "   centreX=" + centreX.ToString("0.####") +
                      "   centreZ=" + centreZ.ToString("0.####"));

        var pieces = new List<Transform>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.StartsWith("IntWall_")) pieces.Add(t);
        }

        sb.AppendLine("interior pieces = " + pieces.Count);
        sb.AppendLine("name | pos(x,y,z) | eulerY | run | across | seam | acrossCentre | TIE | side");
        foreach (var t in pieces) AppendPiece(sb, root.transform, t);
    }

    private static void AppendPiece(StringBuilder sb, Transform root, Transform t)
    {
        var r = t.GetComponentInChildren<Renderer>();
        if (r == null)
        {
            sb.AppendLine(t.name + "  NO RENDERER");
            return;
        }

        var lp = root.InverseTransformPoint(t.position);
        var size = r.bounds.size;
        var runAlongX = size.x >= size.z;
        var across = runAlongX ? lp.z : lp.x;
        var centre = runAlongX ? CentreZ : CentreX;
        var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;
        var isTie = Mathf.Abs(seam - centre) < Eps;

        sb.AppendLine(t.name +
                      " | (" + lp.x.ToString("0.####") + "," + lp.y.ToString("0.####") + "," + lp.z.ToString("0.####") + ")" +
                      " | " + t.localEulerAngles.y.ToString("0.#") +
                      " | " + (runAlongX ? "X" : "Z") +
                      " | " + across.ToString("0.####") +
                      " | " + seam.ToString("0.####") +
                      " | " + (across - centre).ToString("+0.####;-0.####;0") +
                      " | " + (isTie ? "TIE" : "-") +
                      " | " + (across - seam > 0f ? "+" : "-"));
    }

    private static float CentreX;
    private static float CentreZ;

    private static void GetSize(string path, ref int w, ref int d)
    {
        foreach (var token in Path.GetFileNameWithoutExtension(path).Split('_'))
        {
            var parts = token.Split('x');
            if (parts.Length != 2) continue;
            if (!int.TryParse(parts[0], out var a)) continue;
            if (!int.TryParse(parts[1], out var b)) continue;
            w = a;
            d = b;
            CentreX = (w - 1) * Cell * 0.5f;
            CentreZ = (d - 1) * Cell * 0.5f;
            return;
        }
    }
}
