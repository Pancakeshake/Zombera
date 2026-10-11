using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Lists every X-running piece on the seam at z=4.5 in each labelled pair, with the rooms of the
///     building, to find what distinguishes the one piece the user moves by -0.1 from its line-mates.
/// </summary>
public static class ProbeSeam45
{
    private const float Cell = 3f;
    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly string[] Files =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/Residential_1_Bedroom_3x5_3.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x5/Residential_1_Bedroom_3x5_3 1.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6 1.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5 1.prefab"
    };

    public static void Run()
    {
        Sb.Clear();
        foreach (var path in Files) Dump(path);
        File.WriteAllText("artifacts/probe-seam45.txt", Sb.ToString());
        Debug.Log("ProbeSeam45 wrote artifacts/probe-seam45.txt");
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

        // Rooms, if the prefab carries them.
        var rooms = new List<string>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t.name.IndexOf("Room", System.StringComparison.Ordinal) < 0) continue;
            var rend = t.GetComponent<Renderer>();
            if (rend == null) continue;
            var c = go.transform.InverseTransformPoint(rend.bounds.center);
            var e = rend.bounds.extents;
            rooms.Add("    " + t.name + "  x[" + F(c.x - e.x) + "," + F(c.x + e.x) + "]  z[" +
                      F(c.z - e.z) + "," + F(c.z + e.z) + "]");
        }

        Sb.AppendLine("  rooms found = " + rooms.Count);
        foreach (var r in rooms) Sb.AppendLine(r);

        Sb.AppendLine("  X-run pieces on seam 4.5   (span along X, then offset off the seam)");
        var rows = new List<Row>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;
            var size = r.bounds.size;
            if (size.x < size.z) continue;                       // Z-running, not this line

            var pos = go.transform.InverseTransformPoint(t.position);
            var seam = Mathf.Round((pos.z - 1.5f) / Cell) * Cell + 1.5f;
            if (Mathf.Abs(seam - 4.5f) > 0.001f) continue;

            var bc = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            rows.Add(new Row
            {
                Name = t.name,
                Rooms = RoomPair(t.name),
                X0 = bc.x - e.x,
                X1 = bc.x + e.x,
                Across = pos.z
            });
        }

        rows.Sort((a, b) => a.X0.CompareTo(b.X0));
        foreach (var row in rows)
            Sb.AppendLine("    " + F(row.X0) + ".." + F(row.X1) + "  across=" + F(row.Across) +
                          "  rooms=" + row.Rooms + "  " + row.Name);

        Sb.AppendLine();
    }

    /// <summary>Rooms from the name: IntWall_DoorFrame_2_3 -> "2|3".</summary>
    private static string RoomPair(string name)
    {
        var parts = name.Split('_');
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (!int.TryParse(parts[i], out var a)) continue;
            if (!int.TryParse(parts[i + 1], out var b)) continue;
            return a + "|" + b;
        }

        return "?";
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private struct Row
    {
        public string Name;
        public string Rooms;
        public float X0;
        public float X1;
        public float Across;
    }
}
