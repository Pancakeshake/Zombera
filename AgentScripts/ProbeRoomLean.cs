using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reads the room of every cell from the ceiling piece names (Ceiling_Room_L0_ix_iz) and, for each
///     interior wall, reports the two rooms it separates, their sizes, and whether the wall's offset
///     leans into the smaller one.
/// </summary>
/// <remarks>
///     This is the decisive test of the "exception = lean into the smaller adjacent room" idea: it can
///     be checked against files the user labelled correct, and against pieces the user left alone.
/// </remarks>
public static class ProbeRoomLean
{
    private const float Cell = 3f;
    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly string[] Files =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6_2.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x5/Residential_1_Bedroom_4x5_2.prefab"
    };

    public static void Run()
    {
        Sb.Clear();
        foreach (var f in Files) Dump(f);
        File.WriteAllText("artifacts/probe-roomlean.txt", Sb.ToString());
        Debug.Log("ProbeRoomLean wrote artifacts/probe-roomlean.txt");
    }

    private static void Dump(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Sb.AppendLine("==================================================");
        Sb.AppendLine(Path.GetFileNameWithoutExtension(path));
        if (go == null)
        {
            Sb.AppendLine("MISSING");
            return;
        }

        var cellRoom = new Dictionary<string, string>();
        var size = new Dictionary<string, int>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var parts = t.name.Split('_');
            if (parts.Length != 5 || parts[0] != "Ceiling" || parts[2] != "L0") continue;
            if (!int.TryParse(parts[3], out var ix)) continue;
            if (!int.TryParse(parts[4], out var iz)) continue;

            cellRoom[ix + "," + iz] = parts[1];
            if (!size.ContainsKey(parts[1])) size[parts[1]] = 0;
            size[parts[1]]++;
        }

        Sb.AppendLine("  cells mapped = " + cellRoom.Count);
        foreach (var kv in size) Sb.AppendLine("    " + kv.Key + "  cells=" + kv.Value);

        // Intended rectangle (RoomVis) vs cells actually owned (ceiling pieces). A room whose
        // rectangle is much larger than its cell count has been overwritten by a later room.
        Sb.AppendLine("  intended rectangles (RoomVis) as cell ranges:");
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("RoomVis_", System.StringComparison.Ordinal)) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;
            var c = go.transform.InverseTransformPoint(r.bounds.center);
            var e = r.bounds.extents;
            var x0 = Mathf.RoundToInt((c.x - e.x + 1.5f) / Cell);
            var x1 = Mathf.RoundToInt((c.x + e.x + 1.5f) / Cell) - 1;
            var z0 = Mathf.RoundToInt((c.z - e.z + 1.5f) / Cell);
            var z1 = Mathf.RoundToInt((c.z + e.z + 1.5f) / Cell) - 1;
            var name = t.name.Replace("RoomVis_", "").Replace("_L0", "");
            var intended = Mathf.Max(0, x1 - x0 + 1) * Mathf.Max(0, z1 - z0 + 1);
            var actual = size.ContainsKey(name) ? size[name] : 0;
            Sb.AppendLine("    " + name + "  ix" + x0 + ".." + x1 + " iz" + z0 + ".." + z1 +
                          "  intended=" + intended + " cells  actual=" + actual + " cells" +
                          (intended != actual ? "   <-- MISMATCH" : ""));
        }

        Sb.AppendLine("  run | seam | offset | below(room,cells) | above | leans-into-smaller? | name");
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_")) continue;
            var r = t.GetComponentInChildren<Renderer>();
            if (r == null) continue;

            var pos = go.transform.InverseTransformPoint(t.position);
            var runsX = r.bounds.size.x >= r.bounds.size.z;
            var across = runsX ? pos.z : pos.x;
            var seam = Mathf.Round((across - 1.5f) / Cell) * Cell + 1.5f;
            var offset = across - seam;

            // The two cells either side of the seam, at the piece's own station along the run.
            var station = Mathf.RoundToInt((runsX ? pos.x : pos.z) / Cell);
            var lowerIndex = Mathf.RoundToInt((seam - 1.5f) / Cell);

            var below = Lookup(cellRoom, runsX, station, lowerIndex);
            var above = Lookup(cellRoom, runsX, station, lowerIndex + 1);
            var belowN = below == null || !size.ContainsKey(below) ? 0 : size[below];
            var aboveN = above == null || !size.ContainsKey(above) ? 0 : size[above];

            var verdict = "?";
            if (belowN != aboveN)
            {
                // "into the smaller room" means body on the -side when the lower cell is smaller.
                var wantNegative = belowN < aboveN;
                verdict = (offset < 0f) == wantNegative ? "yes" : "NO";
            }

            Sb.AppendLine("    " + (runsX ? "X" : "Z") + " | " + F(seam) + " | " + F(offset) + " | " +
                          below + "(" + belowN + ") | " + above + "(" + aboveN + ") | " + verdict +
                          " | " + t.name);
        }

        Sb.AppendLine();
    }

    private static string Lookup(Dictionary<string, string> map, bool runsX, int station, int index)
    {
        var key = runsX ? station + "," + index : index + "," + station;
        return map.TryGetValue(key, out var room) ? room : null;
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
}
