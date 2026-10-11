using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Prints a corrected prefab as the thing that actually matters: the room grid, the boundary each piece
///     sits on, and the run of pieces along each boundary.
/// </summary>
/// <remarks>
///     A flat list of piece names and positions does not say which rooms a piece separates, and every wrong
///     conclusion this session came from reading positions without them. Grouping the pieces by the boundary
///     they sit on, beside the room grid, is what makes an edit legible as "this opening moved one tile".
/// </remarks>
public static class ProbeCorrected
{
    private const float Cell = 3f;

    private static readonly string Path =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5_3 1.prefab";

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        var go = AssetDatabase.LoadAssetAtPath<GameObject>(Path);
        Sb.AppendLine(Path);
        Sb.AppendLine("loaded=" + (go != null));
        if (go == null)
        {
            Write();
            return;
        }

        var grid = BuildGrid(go);
        if (grid == null)
        {
            Sb.AppendLine("(no per-cell ceilings)");
            Write();
            return;
        }

        var w = grid.GetLength(0);
        var d = grid.GetLength(1);

        Sb.AppendLine();
        Sb.AppendLine("room grid (" + w + "x" + d + "):");
        for (var iz = 0; iz < d; iz++)
        {
            var line = new StringBuilder("  iz" + iz + ": ");
            for (var ix = 0; ix < w; ix++)
                line.Append('(').Append(ix).Append(',').Append(iz).Append(")=")
                    .Append((grid[ix, iz] ?? "?").PadRight(11));
            Sb.AppendLine(line.ToString());
        }

        // Every interior piece, bucketed by the boundary it sits on.
        var byBoundary = new Dictionary<(int aX, int aZ, int bX, int bZ), List<string>>();
        var loose = new List<string>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal);
            if (!isArch && !isWall) continue;

            // The kit meshes parented under an arch piece are its geometry, not a placement of their own.
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var p = t.localPosition;
            var yaw = t.localEulerAngles.y;
            var alongX = Mathf.Abs(Mathf.DeltaAngle(0f, yaw)) <= 45f;

            var pair = CellsOf(p, yaw, grid, w, d);
            var label = (isArch ? "ARCH " : n.IndexOf("Door", System.StringComparison.Ordinal) >= 0 ? "DOOR " : "wall ")
                        + n.PadRight(30)
                        + " pos=(" + F(p.x) + "," + F(p.z) + ") yaw=" + F(yaw)
                        + "  " + (alongX ? "alongX" : "alongZ");

            if (pair == null)
            {
                loose.Add(label + "   [off-grid]");
                continue;
            }

            if (!byBoundary.TryGetValue(pair.Value, out var list))
            {
                list = new List<string>();
                byBoundary[pair.Value] = list;
            }

            var (aX, aZ, bX, bZ) = pair.Value;
            list.Add(label + "   between " + Name(grid, aX, aZ) + "(" + aX + "," + aZ + ") and "
                        + Name(grid, bX, bZ) + "(" + bX + "," + bZ + ")");
        }

        Sb.AppendLine();
        Sb.AppendLine("pieces grouped by the two CELLS they separate:");
        var keys = new List<(int, int, int, int)>(byBoundary.Keys);
        keys.Sort();
        foreach (var k in keys)
        {
            Sb.AppendLine();
            Sb.AppendLine("  --- " + Name(grid, k.Item1, k.Item2) + "(" + k.Item1 + "," + k.Item2 + ")"
                          + "  |  " + Name(grid, k.Item3, k.Item4) + "(" + k.Item3 + "," + k.Item4 + ") ---");
            foreach (var r in byBoundary[k]) Sb.AppendLine("    " + r);
        }

        if (loose.Count > 0)
        {
            Sb.AppendLine();
            Sb.AppendLine("pieces that map to no cell pair:");
            foreach (var r in loose) Sb.AppendLine("    " + r);
        }

        Write();
    }

    /// <summary>
    ///     The two cells a piece separates, found by SEARCHING for the cell pair whose boundary the piece
    ///     actually lies on rather than by assuming an index convention.
    /// </summary>
    /// <remarks>
    ///     Three attempts to write the convention down all reported every piece as off-grid, which reads as a
    ///     broken prefab when it is a broken formula. The pieces carry a 0.05 thickness pull and the
    ///     prefab's own origin does not line up with the room grid, so a closed-form conversion keeps being
    ///     one sign or half a cell out. Searching is slower and cannot be wrong: a piece belongs to a
    ///     boundary when it is at a cell CENTRE along its run axis and within tolerance of the SEAM between
    ///     two different rooms on its thickness axis.
    /// </remarks>
    private static (int, int, int, int)? CellsOf(Vector3 p, float yaw, string[,] grid, int w, int d)
    {
        var y = Mathf.Abs(Mathf.DeltaAngle(0f, yaw));
        var alongX = y <= 45f || y >= 135f;
        const float tol = 3f;

        for (var ix = 0; ix < w; ix++)
        for (var iz = 0; iz < d; iz++)
        {
            foreach (var (dx, dz) in new[] { (1, 0), (0, 1) })
            {
                var nx = ix + dx;
                var nz = iz + dz;
                if (nx >= w || nz >= d) continue;
                if (string.IsNullOrEmpty(grid[ix, iz]) || string.IsNullOrEmpty(grid[nx, nz])) continue;
                if (grid[ix, iz] == grid[nx, nz]) continue;

                // An alongX piece runs along X, so X is its run axis (a cell CENTRE) and Z is its thickness
                // (the SEAM). An alongZ piece is the mirror.
                float seamPos, centrePos, seamTarget, centreTarget;
                if (alongX)
                {
                    seamPos = p.z;
                    centrePos = p.x;
                    seamTarget = (iz + 1) * Cell;
                    centreTarget = ix * Cell + Cell * 0.5f;
                }
                else
                {
                    seamPos = p.x;
                    centrePos = p.z;
                    seamTarget = (ix + 1) * Cell;
                    centreTarget = iz * Cell + Cell * 0.5f;
                }

                if (Mathf.Abs(seamPos - seamTarget) > tol) continue;
                if (Mathf.Abs(centrePos - centreTarget) > tol) continue;

                return (ix, iz, nx, nz);
            }
        }

        return null;
    }

    private static string Name(string[,] grid, int ix, int iz)
    {
        if (ix < 0 || iz < 0 || ix >= grid.GetLength(0) || iz >= grid.GetLength(1)) return "?";
        return grid[ix, iz] ?? "?";
    }

    private static string[,] BuildGrid(GameObject go)
    {
        var w = 0;
        var d = 0;
        var found = new List<(int, int, string)>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Ceiling_", System.StringComparison.Ordinal)) continue;

            var parts = t.name.Split('_');
            if (parts.Length < 5) continue;
            if (!int.TryParse(parts[parts.Length - 2], out var ix)) continue;
            if (!int.TryParse(parts[parts.Length - 1], out var iz)) continue;

            found.Add((ix, iz, parts[1]));
            if (ix + 1 > w) w = ix + 1;
            if (iz + 1 > d) d = iz + 1;
        }

        if (found.Count == 0) return null;

        var grid = new string[w, d];
        foreach (var (ix, iz, room) in found)
            if (string.IsNullOrEmpty(grid[ix, iz])) grid[ix, iz] = room;

        return grid;
    }

    private static void Write()
    {
        File.WriteAllText("artifacts/probe-corrected.txt", Sb.ToString());
        Debug.Log("ProbeCorrected wrote artifacts/probe-corrected.txt");
    }

    private static string F(float v) => v.ToString("0.###");
}
