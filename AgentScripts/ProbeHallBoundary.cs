using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Dumps the rooms and every interior piece of the 4x5_2 pair, to test whether the corrected pieces
///     are the boundary of the corner room (the hall) and whether any seam-mate stayed put.
/// </summary>
public static class ProbeHallBoundary
{
    private const float Cell = 3f;
    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly string[] Files =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x5/Residential_1_Bedroom_4x5_2 1.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x5/Residential_1_Bedroom_4x5_2.prefab"
    };

    public static void Run()
    {
        Sb.Clear();
        foreach (var f in Files) Dump(f);
        File.WriteAllText("artifacts/probe-hallboundary.txt", Sb.ToString());
        Debug.Log("ProbeHallBoundary wrote artifacts/probe-hallboundary.txt");
    }

    private static void Dump(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Sb.AppendLine("==== " + Path.GetFileNameWithoutExtension(path) + " ====");
        if (go == null)
        {
            Sb.AppendLine("MISSING");
            return;
        }

        Sb.AppendLine("  rooms (renderer bounds):");
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.IndexOf("Room", System.StringComparison.Ordinal) < 0) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;
            var c = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            // Cell indices the box covers, 0-based, so the room can be compared with the seam grid.
            var x0 = Mathf.RoundToInt((c.x - e.x + 1.5f) / Cell);
            var x1 = Mathf.RoundToInt((c.x + e.x + 1.5f) / Cell) - 1;
            var z0 = Mathf.RoundToInt((c.z - e.z + 1.5f) / Cell);
            var z1 = Mathf.RoundToInt((c.z + e.z + 1.5f) / Cell) - 1;
            Sb.AppendLine("    " + t.name + "  x[" + F(c.x - e.x) + "," + F(c.x + e.x) + "] z[" +
                          F(c.z - e.z) + "," + F(c.z + e.z) + "]  cells ix" + x0 + ".." + x1 +
                          " iz" + z0 + ".." + z1);
        }

        Sb.AppendLine("  interior pieces:  run | seam | offset | name");
        var rows = new List<Row>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;
            var pos = go.transform.InverseTransformPoint(t.position);
            var runsX = r.bounds.size.x >= r.bounds.size.z;
            var across = runsX ? pos.z : pos.x;
            var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;
            rows.Add(new Row
            {
                Name = t.name,
                RunsX = runsX,
                Seam = seam,
                Offset = across - seam,
                Along = runsX ? pos.x : pos.z
            });
        }

        rows.Sort((a, b) =>
        {
            var c = a.RunsX.CompareTo(b.RunsX);
            if (c != 0) return c;
            c = a.Seam.CompareTo(b.Seam);
            return c != 0 ? c : a.Along.CompareTo(b.Along);
        });

        foreach (var row in rows)
            Sb.AppendLine("    " + (row.RunsX ? "X" : "Z") + " | " + F(row.Seam) + " | " +
                          F(row.Offset) + " | " + row.Name);

        Sb.AppendLine();
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private struct Row
    {
        public string Name;
        public bool RunsX;
        public float Seam;
        public float Offset;
        public float Along;
    }
}
