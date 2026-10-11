using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Dumps every interior piece of a generated house with its position, so a boundary can be read
///     directly instead of inferred from a classification.
/// </summary>
/// <remarks>
///     Written to settle a disagreement between the plan ledger, which said a boundary had an arch, and a
///     classifier, which said both its edges were bare. Printing the pieces themselves is the only reading
///     that cannot be an artefact of how a counter buckets things.
/// </remarks>
public static class ProbePieceDump
{
    private const float Cell = 3f;

    /// <summary>
    ///     Every residential prefab on disk, found rather than listed.
    /// </summary>
    /// <remarks>
    ///     Hardcoding a path here produced a whole round of wrong conclusions: the generator appends _2, _3
    ///     to avoid a name collision, so a hardcoded "_2" silently kept reading a prefab from an earlier
    ///     generation while the current build was written elsewhere. Reading whatever is there cannot drift
    ///     out of step with what was generated.
    /// </remarks>
    private static string[] Prefabs()
    {
        var root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";
        var found = new List<string>();
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { root }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.IndexOf("6x5", System.StringComparison.Ordinal) >= 0)
                found.Add(path);
        }

        found.Sort();
        return found.ToArray();
    }

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        foreach (var path in Prefabs())
            Dump(path);

        File.WriteAllText("artifacts/probe-piecedump.txt", Sb.ToString());
        Debug.Log("ProbePieceDump wrote artifacts/probe-piecedump.txt");
    }

    private static void Dump(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Sb.AppendLine("=== " + Path.GetFileName(path) + "  loaded=" + (go != null));
        if (go == null)
        {
            Sb.AppendLine();
            return;
        }

        Sb.AppendLine("  room grid from per-cell ceilings:");
        DumpGrid(go);

        Sb.AppendLine();
        Sb.AppendLine("  piece                                   x       z    yaw  -> cells");
        var rows = new List<(string name, Vector3 p, float yaw)>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal);
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
            if (!isWall && !isArch) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            rows.Add((n, t.localPosition, t.localEulerAngles.y));
        }

        rows.Sort((a, b) =>
        {
            var c = a.p.z.CompareTo(b.p.z);
            return c != 0 ? c : a.p.x.CompareTo(b.p.x);
        });

        foreach (var (name, p, yaw) in rows)
        {
            var alongX = Mathf.Abs(Mathf.DeltaAngle(0f, yaw)) <= 45f;

            // A piece must lie ON a seam along its thickness axis and at a CELL CENTRE along its run,
            // because both kits are three metres long and a cell is three metres. Testing that directly is
            // what separates "the position formula is wrong" from "the counter is wrong".
            var seamCoord = alongX ? p.z : p.x;
            var centreCoord = alongX ? p.x : p.z;
            var seamResidual = seamCoord - Mathf.Round(seamCoord / Cell) * Cell;
            var centreResidual = centreCoord - (Mathf.Floor(centreCoord / Cell) * Cell + Cell * 0.5f);

            var verdict = Mathf.Abs(seamResidual) <= 0.11f && Mathf.Abs(centreResidual) <= 0.11f
                ? "ok"
                : "OFF seam=" + seamResidual.ToString("+0.00;-0.00") +
                  " centre=" + centreResidual.ToString("+0.00;-0.00");

            Sb.AppendLine("  " + name.PadRight(38)
                + p.x.ToString("0.00").PadLeft(7)
                + p.z.ToString("0.00").PadLeft(8)
                + yaw.ToString("0").PadLeft(6)
                + "  " + verdict);
        }

        Sb.AppendLine();
    }

    private static void DumpGrid(GameObject go)
    {
        var cells = new List<(int, int, string)>();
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
            Sb.AppendLine("    (none)");
            return;
        }

        cells.Sort((a, b) => a.Item2 != b.Item2 ? a.Item2.CompareTo(b.Item2) : a.Item1.CompareTo(b.Item1));

        var row = -1;
        var line = new StringBuilder("    ");
        foreach (var (ix, cz, room) in cells)
        {
            if (cz != row)
            {
                if (row >= 0) Sb.AppendLine(line.ToString());
                line.Clear();
                line.Append("    iz").Append(cz).Append(": ");
                row = cz;
            }

            line.Append("(").Append(ix).Append(",").Append(cz).Append(")=").Append(room.PadRight(11)).Append(' ');
        }

        Sb.AppendLine(line.ToString());
    }
}
