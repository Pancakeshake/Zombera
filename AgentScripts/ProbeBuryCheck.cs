using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Measures the exact bands of the two pieces involved in the 6x5 nudge, in both files, so the
///     intended end position relative to the perpendicular wall's faces is a number rather than a guess.
/// </summary>
public static class ProbeBuryCheck
{
    private const string Wrong =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab";

    private const string Correct =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5 1.prefab";

    private static readonly string[] Watch =
    {
        "IntWall_2_3_04", "IntWall_2_3_05", "IntWall_2_3_00", "IntWall_2_3_01", "IntWall_2_3_03"
    };

    public static void Run()
    {
        var sb = new StringBuilder();
        Append(sb, "WRONG  ", Wrong);
        Append(sb, "CORRECT", Correct);
        File.WriteAllText("artifacts/probe-burycheck.txt", sb.ToString());
        Debug.Log("ProbeBuryCheck wrote artifacts/probe-burycheck.txt");
    }

    private static void Append(StringBuilder sb, string label, string path)
    {
        sb.AppendLine("==== " + label + "  " + Path.GetFileNameWithoutExtension(path) + " ====");
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null)
        {
            sb.AppendLine("MISSING");
            return;
        }

        sb.AppendLine("  name | run | x-band | z-band | pos");

        // Collect everything, then print the watched pieces plus any piece whose Z band touches 4.5.
        var all = new List<Row>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;
            var c = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            all.Add(new Row
            {
                Name = t.name,
                RunsX = e.x >= e.z,
                X0 = c.x - e.x,
                X1 = c.x + e.x,
                Z0 = c.z - e.z,
                Z1 = c.z + e.z,
                Pos = go.transform.InverseTransformPoint(t.position)
            });
        }

        foreach (var row in all)
        {
            var watched = System.Array.IndexOf(Watch, row.Name) >= 0;
            var touches45 = row.Z0 < 4.65f && row.Z1 > 4.35f;
            if (!watched && !touches45) continue;
            sb.AppendLine("  " + row.Name + " | " + (row.RunsX ? "X" : "Z") +
                          " | " + F(row.X0) + ".." + F(row.X1) +
                          " | " + F(row.Z0) + ".." + F(row.Z1) +
                          " | (" + F(row.Pos.x) + "," + F(row.Pos.z) + ")");
        }

        sb.AppendLine();
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private struct Row
    {
        public string Name;
        public bool RunsX;
        public float X0;
        public float X1;
        public float Z0;
        public float Z1;
        public Vector3 Pos;
    }
}
