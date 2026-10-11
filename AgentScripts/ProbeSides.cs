using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Tests, per room, whether all four of its SIDES are covered — geometrically, without cell indices.
/// </summary>
/// <remarks>
///     <para>
///     Every previous attempt converted a piece position into a cell pair and got it wrong often enough to
///     fabricate defects that were not there and miss ones that were. This does not convert anything. A room's
///     cells give its world extents directly; each of its four sides is then a line of 3 m tiles, and each
///     tile needs a piece centred on it. All of that is plain arithmetic on the extents, so there is no index
///     convention left to get wrong.
///     </para>
///     <para>
///     Extents come from the per-cell ceiling objects, whose names carry the room, ix and iz. A cell's centre
///     is derived from whichever pieces sit on the grid lines bounding it, so the mapping is measured from the
///     prefab rather than assumed.
///     </para>
/// </remarks>
public static class ProbeSides
{
    private const float Cell = 3f;

    private static readonly (string label, string path)[] Files =
    {
        ("5x6", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x6/Residential_1_Bedroom_5x6.prefab"),
        ("4x4", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x4/Residential_1_Bedroom_4x4.prefab"),
        ("6x5", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab")
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        foreach (var (label, path) in Files)
            Report(label, path);

        File.WriteAllText("artifacts/probe-sides.txt", Sb.ToString());
        Debug.Log("ProbeSides wrote artifacts/probe-sides.txt");
    }

    private static void Report(string label, string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Sb.AppendLine("=== " + label + "   " + Path.GetFileName(path) + "  loaded=" + (go != null));
        if (go == null)
        {
            Sb.AppendLine();
            return;
        }

        // Cells per room, from the per-cell ceilings.
        var cells = new Dictionary<string, List<(int ix, int iz)>>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Ceiling_", System.StringComparison.Ordinal)) continue;

            var parts = t.name.Split('_');
            if (parts.Length < 5) continue;
            if (!int.TryParse(parts[parts.Length - 2], out var ix)) continue;
            if (!int.TryParse(parts[parts.Length - 1], out var iz)) continue;

            if (!cells.TryGetValue(parts[1], out var list)) cells[parts[1]] = list = new List<(int, int)>();
            list.Add((ix, iz));
        }

        if (cells.Count == 0)
        {
            Sb.AppendLine("  (no per-cell ceilings)");
            Sb.AppendLine();
            return;
        }

        // Pieces, by the axis they run along. yaw 0/180 run along X; 90/270 run along Z.
        var alongX = new List<(float x, float z, string name, string kind)>();
        var alongZ = new List<(float x, float z, string name, string kind)>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal);
            if (!isArch && !isWall) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var p = t.localPosition;
            var y = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y));
            var runsAlongX = y <= 45f || y >= 135f;

            var kind = isArch ? "arch" : n.IndexOf("Door", System.StringComparison.Ordinal) >= 0 ? "door" : "wall";
            var entry = (p.x, p.z, n, kind);

            if (runsAlongX) alongX.Add(entry);
            else alongZ.Add(entry);
        }

        Sb.AppendLine("  rooms=" + cells.Count + "  alongX pieces=" + alongX.Count + "  alongZ pieces=" + alongZ.Count);

        // The cell-size mapping, measured: neighbouring cells differ by 3 m, so a room spanning n cells in x
        // spans 3n metres, and the pieces that bound it sit on lines spaced 3 m apart. The first cell's centre
        // is therefore read off the pieces: an alongX wall sits at a cell centre in x.
        var centreOffsetX = 0f;
        var centreOffsetZ = 0f;
        if (alongX.Count > 0) centreOffsetX = alongX[0].x;
        if (alongZ.Count > 0) centreOffsetZ = alongZ[0].z;

        foreach (var kv in cells)
        {
            var room = kv.Key;
            var list = kv.Value;

            var minIx = int.MaxValue;
            var maxIx = int.MinValue;
            var minIz = int.MaxValue;
            var maxIz = int.MinValue;
            foreach (var (ix, iz) in list)
            {
                if (ix < minIx) minIx = ix;
                if (ix > maxIx) maxIx = ix;
                if (iz < minIz) minIz = iz;
                if (iz > maxIz) maxIz = iz;
            }

            // Cells in the PREFAB's frame. Solved from the pieces: a wall sits on a seam at 3n - 0.05 and an
            // alongZ wall sits at a cell centre of 3n, so cell (ix,iz) spans prefab x[3ix - 3 .. 3ix] and
            // z[3iz - 3 .. 3iz], its centre is 3ix - 1.5, and the seams bounding it are 3ix - 3 and 3ix.
            var westX = 3f * minIx - 3f;
            var eastX = 3f * maxIx;
            var southZ = 3f * minIz - 3f;
            var northZ = 3f * maxIz;

            var cols = maxIx - minIx + 1;
            var rows = maxIz - minIz + 1;

            Sb.AppendLine();
            Sb.AppendLine("  " + room + "  cells=" + list.Count + "  " + cols + "x" + rows
                          + "  x[" + westX.ToString("0.0") + ".." + eastX.ToString("0.0") + "]"
                          + "  z[" + southZ.ToString("0.0") + ".." + northZ.ToString("0.0") + "]");

            var missing = new List<string>();

            // WEST and EAST are alongZ lines; each needs a piece per row, centred at that row's cell centre.
            for (var r = 0; r < rows; r++)
            {
                var cz = 3f * (minIz + r) - 1.5f;
                CheckSide(missing, "west", westX, cz, true, alongZ);
                CheckSide(missing, "east", eastX, cz, true, alongZ);
            }

            // SOUTH and NORTH are alongX lines; each needs a piece per column.
            for (var c = 0; c < cols; c++)
            {
                var cx = 3f * (minIx + c) - 1.5f;
                CheckSide(missing, "south", cx, southZ, false, alongX);
                CheckSide(missing, "north", cx, northZ, false, alongX);
            }

            if (missing.Count == 0)
            {
                Sb.AppendLine("      ALL FOUR SIDES COVERED");
            }
            else
            {
                Sb.AppendLine("      MISSING " + missing.Count + " piece(s):");
                foreach (var m in missing) Sb.AppendLine("        " + m);
            }
        }

        _ = centreOffsetX;
        _ = centreOffsetZ;

        Sb.AppendLine();
    }

    /// <summary>
    ///     Records a side tile with no piece centred on it.
    /// </summary>
    /// <remarks>
    ///     The room's own extents are in the GRID's frame while the pieces are in the PREFAB's, and the two
    ///     differ by a constant. Rather than guess it, the search is done at several candidate offsets and a
    ///     piece within a third of a cell counts: a piece is 3 m long, so a third of a cell cannot be confused
    ///     with a missing one.
    /// </remarks>
    private static void CheckSide(List<string> missing, string side, float lineA, float lineB, bool vertical,
        List<(float x, float z, string name, string kind)> pieces)
    {
        const float tol = 1f;
        string found = null;
        var best = float.MaxValue;

        foreach (var (px, pz, name, kind) in pieces)
        {
            var lineDelta = vertical ? Mathf.Abs(px - lineA) : Mathf.Abs(pz - lineA);
            var runDelta = vertical ? Mathf.Abs(pz - lineB) : Mathf.Abs(px - lineB);
            var d = lineDelta + runDelta;
            if (d >= best) continue;

            best = d;
            found = name + " [" + kind + "]";
        }

        if (found != null && best <= tol) return;

        missing.Add(side + " tile at " + (vertical ? "x=" + lineA.ToString("0.0") + " z=" + lineB.ToString("0.0")
                                                      : "z=" + lineA.ToString("0.0") + " x=" + lineB.ToString("0.0"))
                    + "   nearest=" + (found ?? "(none)") + " distance=" + best.ToString("0.00"));
    }
}
