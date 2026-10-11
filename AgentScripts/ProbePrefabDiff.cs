using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Diffs a hand-corrected building prefab against the generated one, piece by piece.
/// </summary>
/// <remarks>
///     The corrected prefab is the specification: it encodes the exact position and rotation of every piece
///     the generator got wrong. Keyed by piece name AND cell pair, because a MOVED wall keeps its name while
///     sitting somewhere new, so a name-only comparison would report one add and one remove instead of one
///     move. The room grid and each piece's parent group are printed too, so the diff says which rooms are
///     affected rather than only how many pieces changed.
/// </remarks>
public static class ProbePrefabDiff
{
    private const float Cell = 3f;

    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly (string label, string path)[] Files =
    {
        ("WRONG", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5_3.prefab"),
        ("RIGHT", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5_3 1.prefab")
    };

    public static void Run()
    {
        Sb.Clear();

        var sets = new Dictionary<string, Dictionary<string, string>>();
        foreach (var (label, path) in Files)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Sb.AppendLine(label + " = " + Path.GetFileName(path) + "  loaded=" + (go != null));
            if (go == null) continue;

            Sb.AppendLine("  room grid:");
            DumpGrid(go);

            sets[label] = Describe(go);
            Sb.AppendLine("  pieces=" + sets[label].Count);
            Sb.AppendLine();
        }

        if (!sets.ContainsKey("WRONG") || !sets.ContainsKey("RIGHT"))
        {
            Sb.AppendLine("cannot diff: one of the prefabs did not load");
            Write();
            return;
        }

        var wrong = sets["WRONG"];
        var right = sets["RIGHT"];

        Sb.AppendLine("--- ONLY IN THE CORRECTED PREFAB ---");
        var added = 0;
        foreach (var kv in right)
            if (!wrong.ContainsKey(kv.Key))
            {
                Sb.AppendLine("  + " + kv.Value);
                added++;
            }

        if (added == 0) Sb.AppendLine("  (none)");

        Sb.AppendLine();
        Sb.AppendLine("--- ONLY IN THE GENERATED PREFAB ---");
        var removed = 0;
        foreach (var kv in wrong)
            if (!right.ContainsKey(kv.Key))
            {
                Sb.AppendLine("  - " + kv.Value);
                removed++;
            }

        if (removed == 0) Sb.AppendLine("  (none)");

        Sb.AppendLine();
        Sb.AppendLine("summary added=" + added + " removed=" + removed);

        Write();
    }

    /// <summary>
    ///     One entry per interior piece, keyed by name + the cell pair it sits between so a moved piece keys
    ///     distinctly, with the parent path so a wall group and an arch group are told apart.
    /// </summary>
    private static Dictionary<string, string> Describe(GameObject go)
    {
        var map = new Dictionary<string, string>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal) ||
                         n.StartsWith("ArchHeader_", System.StringComparison.Ordinal);
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal) ||
                         n.StartsWith("Wall_L0_", System.StringComparison.Ordinal);
            if (!isArch && !isWall) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var p = t.localPosition;
            var yaw = t.localEulerAngles.y;
            var alongX = Mathf.Abs(Mathf.DeltaAngle(0f, yaw)) <= 45f;

            // The cell pair the piece sits between. For an alongX piece the run is X (so it is a cell
            // CENTRE there) and the seam is in Z; an alongZ piece is the mirror.
            int aX, aZ, bX, bZ;
            if (alongX)
            {
                aX = bX = Mathf.RoundToInt(p.x / Cell - 0.5f);
                aZ = Mathf.RoundToInt(p.z / Cell);
                bZ = aZ + 1;
            }
            else
            {
                aZ = bZ = Mathf.RoundToInt(p.z / Cell - 0.5f);
                aX = Mathf.RoundToInt(p.x / Cell);
                bX = aX + 1;
            }

            var where = "(" + aX + "," + aZ + ")-(" + bX + "," + bZ + ")";
            var parent = ParentPath(t);
            var kind = isArch ? "ARCH" : n.IndexOf("Door", System.StringComparison.Ordinal) >= 0 ? "DOOR" : "wall";

            var key = n + "@" + where + "|" + parent;
            var detail = kind.PadRight(5) + " " + n.PadRight(30)
                         + where.PadRight(16)
                         + " pos=(" + F(p.x) + "," + F(p.y) + "," + F(p.z) + ")"
                         + " yaw=" + F(yaw)
                         + "  under " + parent;

            if (!map.ContainsKey(key)) map[key] = detail;
        }

        return map;
    }

    /// <summary>
    ///     The piece's group path BELOW the prefab root.
    /// </summary>
    /// <remarks>
    ///     Relative, not absolute. The root object is named after the prefab file, so including it put
    ///     "Residential_1_Bedroom_6x5_3" in one key and "Residential_1_Bedroom_6x5_3 1" in the other and
    ///     every single piece compared as changed — a diff that reported 44 additions and 43 removals for a
    ///     two-piece edit.
    /// </remarks>
    private static string ParentPath(Transform t)
    {
        var parts = new List<string>();
        var p = t.parent;
        while (p != null && p.parent != null)
        {
            parts.Insert(0, p.name);
            p = p.parent;
        }

        return string.Join("/", parts);
    }

    private static void DumpGrid(GameObject go)
    {
        var cells = new List<(int ix, int iz, string room)>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Ceiling_", System.StringComparison.Ordinal)) continue;

            var parts = t.name.Split('_');
            if (parts.Length < 5) continue;
            if (!int.TryParse(parts[parts.Length - 2], out var ix)) continue;
            if (!int.TryParse(parts[parts.Length - 1], out var iz)) continue;

            cells.Add((ix, iz, parts[1]));
        }

        if (cells.Count == 0)
        {
            Sb.AppendLine("    (no per-cell ceilings)");
            return;
        }

        cells.Sort((a, b) => a.iz != b.iz ? a.iz.CompareTo(b.iz) : a.ix.CompareTo(b.ix));

        var row = -1;
        var line = new StringBuilder("    ");
        foreach (var (ix, iz, room) in cells)
        {
            if (iz != row)
            {
                if (row >= 0) Sb.AppendLine(line.ToString());
                line.Clear();
                line.Append("    iz").Append(iz).Append(": ");
                row = iz;
            }

            line.Append("(").Append(ix).Append(',').Append(iz).Append(")=").Append(room.PadRight(11)).Append(' ');
        }

        Sb.AppendLine(line.ToString());
    }

    private static void Write()
    {
        File.WriteAllText("artifacts/probe-prefabdiff.txt", Sb.ToString());
        Debug.Log("ProbePrefabDiff wrote artifacts/probe-prefabdiff.txt");
    }

    private static string F(float v) => v.ToString("0.###");
}
