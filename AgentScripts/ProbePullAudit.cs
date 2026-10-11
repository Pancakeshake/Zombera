using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     For every interior piece in every residential prefab, reports the offset between the piece and
///     the seam it sits on. The rule says that offset should be exactly +/-0.05 on the THICKNESS axis.
///     Anything at 0 (no pull applied) or +/-0.1 (double pull) is a defect.
/// </summary>
/// <remarks>
///     Tests the reading that the fix is "shift by 0.05 in X": if Z-running walls are landing on their
///     seam unpulled, their X offset will be 0 rather than +/-0.05, and they will show up here.
/// </remarks>
public static class ProbePullAudit
{
    private const float Cell = 3f;
    private const float Expected = 0.05f;
    private const float Tol = 0.002f;

    private static readonly StringBuilder Sb = new StringBuilder();
    private static int _files;
    private static int _pieces;
    private static int _unpulled;
    private static int _double;

    public static void Run()
    {
        Sb.Clear();
        _files = _pieces = _unpulled = _double = 0;

        var root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";
        var files = new List<string>();
        foreach (var f in Directory.GetFiles(root, "*.prefab", SearchOption.AllDirectories))
        {
            var p = f.Replace('\\', '/');
            if (!p.Contains("Proxy")) files.Add(p);
        }

        files.Sort();
        foreach (var p in files) Audit(p);

        Sb.AppendLine();
        Sb.AppendLine("TOTALS files=" + _files + " pieces=" + _pieces +
                      " unpulled(offset 0)=" + _unpulled + " doublePull(offset 0.1)=" + _double);
        File.WriteAllText("artifacts/probe-pullaudit.txt", Sb.ToString());
        Debug.Log("ProbePullAudit pieces=" + _pieces + " unpulled=" + _unpulled + " double=" + _double);
    }

    private static void Audit(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null) return;

        var local = new StringBuilder();
        var count = 0;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;

            var pos = go.transform.InverseTransformPoint(t.position);
            var runsX = r.bounds.size.x >= r.bounds.size.z;
            var across = runsX ? pos.z : pos.x;
            var axis = runsX ? "Z" : "X";
            var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;
            var offset = across - seam;

            count++;
            _pieces++;

            if (Mathf.Abs(Mathf.Abs(offset) - Expected) <= Tol) continue;

            if (Mathf.Abs(offset) <= Tol) _unpulled++;
            else if (Mathf.Abs(Mathf.Abs(offset) - 2f * Expected) <= Tol) _double++;
            else
            {
                local.AppendLine("  ODD " + t.name + "  run=" + (runsX ? "X" : "Z") +
                                 "  thicknessAxis=" + axis + "  across=" + F(across) +
                                 "  seam=" + F(seam) + "  offset=" + F(offset));
                continue;
            }

            local.AppendLine("  " + (Mathf.Abs(offset) <= Tol ? "UNPULLED" : "DOUBLED") + " " + t.name +
                             "  run=" + (runsX ? "X" : "Z") + "  thicknessAxis=" + axis +
                             "  across=" + F(across) + "  seam=" + F(seam) + "  offset=" + F(offset));
        }

        if (count == 0) return;
        _files++;
        if (local.Length == 0) return;

        Sb.AppendLine("---- " + Path.GetFileNameWithoutExtension(path) + " ----");
        Sb.Append(local);
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
}
