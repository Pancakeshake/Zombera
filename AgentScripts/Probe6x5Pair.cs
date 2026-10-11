using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Dumps every interior piece of both labelled 6x5 prefabs with its run axis, seam and side, to
///     find why one piece lands 0.1 m off the line the correct file puts it on.
/// </summary>
/// <remarks>
///     Questions this answers: is the wrong file's 4.45 piece alone on its line (a step against the
///     rest of the run) or has the whole run moved? And does any OTHER piece sit on the same seam at
///     the correct 4.55 in that same file?
/// </remarks>
public static class Probe6x5Pair
{
    private const float Cell = 3f;
    private const float CentreX = 7.5f;
    private const float CentreZ = 6f;

    private static readonly string[] Paths =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5 1.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab"
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        foreach (var path in Paths)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Sb.AppendLine("==== " + Path.GetFileNameWithoutExtension(path) + " ====");
            if (go == null)
            {
                Sb.AppendLine("MISSING");
                continue;
            }

            var rows = new List<Row>();
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("IntWall_")) continue;
                var r = t.GetComponentInChildren<Renderer>();
                if (r == null) continue;
                var pos = go.transform.InverseTransformPoint(t.position);
                var bc = go.transform.InverseTransformPoint(r.bounds.center);
                var e = r.bounds.extents;
                var runsX = e.x >= e.z;
                var across = runsX ? pos.z : pos.x;
                var centre = runsX ? CentreZ : CentreX;
                var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;

                rows.Add(new Row
                {
                    Name = t.name,
                    RunsX = runsX,
                    Yaw = t.localEulerAngles.y,
                    Across = across,
                    Seam = seam,
                    Side = across - seam,
                    Centre = centre,
                    Lo = runsX ? bc.x - e.x : bc.z - e.z,
                    Hi = runsX ? bc.x + e.x : bc.z + e.z
                });
            }

            rows.Sort((a, b) =>
            {
                var c = a.RunsX.CompareTo(b.RunsX);
                if (c != 0) return c;
                c = a.Seam.CompareTo(b.Seam);
                return c != 0 ? c : a.Lo.CompareTo(b.Lo);
            });

            Sb.AppendLine("run | seam | across | side | centre | towardCentre | span | yaw | name");
            foreach (var row in rows)
            {
                var ok = Mathf.Abs(row.Seam - row.Centre) < 0.001f
                         || (row.Seam < row.Centre) == (row.Side > 0f);
                Sb.AppendLine((row.RunsX ? "X" : "Z") + " | " + F(row.Seam) + " | " + F(row.Across) +
                              " | " + (row.Side > 0f ? "+" : "-") + " | " + F(row.Centre) +
                              " | " + (ok ? "ok" : "WRONG") +
                              " | " + F(row.Lo) + ".." + F(row.Hi) +
                              " | " + row.Yaw.ToString("0.#", CultureInfo.InvariantCulture) +
                              " | " + row.Name);
            }

            Sb.AppendLine();
        }

        File.WriteAllText("artifacts/probe-6x5pair.txt", Sb.ToString());
        Debug.Log("Probe6x5Pair wrote artifacts/probe-6x5pair.txt");
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private struct Row
    {
        public string Name;
        public bool RunsX;
        public float Yaw;
        public float Across;
        public float Seam;
        public float Side;
        public float Centre;
        public float Lo;
        public float Hi;
    }
}
