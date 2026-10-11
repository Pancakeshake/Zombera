using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Checks whether every room in a generated building is ENCLOSED, and names the cell edge that leaks.
/// </summary>
/// <remarks>
///     This is the check the generation loop was missing. A room is enclosed when every cell edge on its
///     border carries a solid piece — a wall, or a door, which closes the opening even though it can be
///     walked through. An ARCH is deliberately not solid, so a boundary carrying nothing but an arch leaks
///     by design and is reported separately from a hole.
/// </remarks>
public static class ProbeEnclosure
{
    private const float Cell = 3f;

    private static readonly (string label, string path)[] Files =
    {
        ("REFERENCE", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x6/Residential_1_Bedroom_5x6.prefab"),
        ("REPORTED", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x6/Residential_1_Bedroom_5x6 1.prefab")
    };

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        foreach (var (label, path) in Files)
            Report(label, path);

        File.WriteAllText("artifacts/probe-enclosure.txt", Sb.ToString());
        Debug.Log("ProbeEnclosure wrote artifacts/probe-enclosure.txt");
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

        var grid = BuildGrid(go);
        if (grid == null)
        {
            Sb.AppendLine("  (no per-cell ceilings; cannot resolve rooms)");
            Sb.AppendLine();
            return;
        }

        var w = grid.GetLength(0);
        var d = grid.GetLength(1);

        // The prefab's local origin does NOT line up with the room grid, and three attempts to write that
        // conversion down by hand all reported every piece as off-grid. So the offset is FOUND: score every
        // candidate shift by how many pieces land on a usable cell centre and seam, and keep the best.
        var raw = new List<(Vector3 p, bool alongX, bool isArch, string name)>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal) ||
                         n.StartsWith("Wall_L0_", System.StringComparison.Ordinal);
            if (!isArch && !isWall) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var yaw = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y));
            raw.Add((t.localPosition, yaw <= 45f || yaw >= 135f, isArch, n));
        }

        var (offX, offZ, score) = FindOffset(raw);
        Sb.AppendLine("  grid " + w + "x" + d + "  interiorPieces=" + raw.Count
                      + "  fittedOriginOffset=(" + F(offX) + "," + F(offZ) + ") score=" + score);

        var solid = new HashSet<(int, int, bool)>();
        var arches = new HashSet<(int, int, bool)>();
        foreach (var (p, alongX, isArch, name) in raw)
        {
            _ = name;
            var key = KeyOf(p, alongX, offX, offZ);
            if (isArch) arches.Add(key);
            else solid.Add(key);
        }

        Sb.AppendLine("  room grid:");
        for (var iz = 0; iz < d; iz++)
        {
            var line = new StringBuilder("    iz" + iz + ": ");
            for (var ix = 0; ix < w; ix++)
                line.Append('(').Append(ix).Append(',').Append(iz).Append(")=")
                    .Append((grid[ix, iz] ?? "?").PadRight(11));
            Sb.AppendLine(line.ToString());
        }

        Sb.AppendLine();
        Sb.AppendLine("  enclosure per room (an edge is CLOSED by a wall or door, LEAKS if bare, ARCHED if only an arch):");

        var anyLeak = false;
        for (var ix = 0; ix < w; ix++)
        for (var iz = 0; iz < d; iz++)
        {
            var room = grid[ix, iz];
            if (string.IsNullOrEmpty(room)) continue;

            // Only report a room once, at its first cell.
            var first = true;
            for (var ax = 0; ax < w && first; ax++)
            for (var az = 0; az < d && first; az++)
                if (grid[ax, az] == room && (ax < ix || (ax == ix && az < iz)))
                    first = false;

            if (!first) continue;

            var closed = 0;
            var leaks = new List<string>();
            var arched = new List<string>();

            for (var cx = 0; cx < w; cx++)
            for (var cz = 0; cz < d; cz++)
            {
                if (grid[cx, cz] != room) continue;

                foreach (var (dx, dz) in new[] { (1, 0), (0, 1) })
                {
                    var nx = cx + dx;
                    var nz = cz + dz;
                    if (nx >= w || nz >= d) continue;

                    var other = grid[nx, nz];
                    if (string.IsNullOrEmpty(other) || other == room) continue;

                    var alongX = dz != 0;
                    var key = alongX ? (cx, cz + 1, true) : (cx + 1, cz, false);

                    var where = "(" + cx + "," + cz + ")-(" + nx + "," + nz + ")"
                                + (alongX ? " seam z=" + (cz + 1) * Cell : " seam x=" + (cx + 1) * Cell);

                    if (solid.Contains(key)) closed++;
                    else if (arches.Contains(key)) arched.Add(where + " -> " + other);
                    else leaks.Add(where + " -> " + other);
                }
            }

            var verdict = leaks.Count == 0 && arched.Count == 0
                ? "ENCLOSED"
                : leaks.Count > 0
                    ? "LEAKS (" + leaks.Count + ")"
                    : "OPEN VIA ARCH (" + arched.Count + ")";

            if (leaks.Count > 0) anyLeak = true;

            Sb.AppendLine("    " + room.PadRight(12) + " edgesClosed=" + closed
                          + "  leaks=" + leaks.Count + "  arched=" + arched.Count + "   " + verdict);

            foreach (var l in leaks) Sb.AppendLine("        LEAK  " + l);
            foreach (var a in arched) Sb.AppendLine("        arch  " + a);
        }

        Sb.AppendLine();
        Sb.AppendLine("  RESULT: " + (anyLeak ? "at least one room is NOT enclosed" : "every room is enclosed or arch-connected"));
        Sb.AppendLine();
    }

    /// <summary>
    ///     Searches for the translation that makes the most pieces sit cleanly on a cell centre and a seam.
    /// </summary>
    /// <remarks>
    ///     Scored in HALF cells, which is the grid pieces actually live on: a piece is at a cell centre along
    ///     its run and on a seam along its thickness, and both are multiples of 1.5 m once the prefab's own
    ///     origin offset is removed. A correct offset makes every piece land on a half-cell multiple; a wrong
    ///     one leaves a 0.5 or 0.75 residue on most of them, so the score separates them cleanly.
    /// </remarks>
    private static (float offX, float offZ, int score) FindOffset(
        List<(Vector3 p, bool alongX, bool isArch, string name)> raw)
    {
        var best = (offX: 0f, offZ: 0f, score: -1);

        for (var ix = -4; ix <= 4; ix++)
        for (var iz = -4; iz <= 4; iz++)
        {
            var ox = ix * 0.5f;
            var oz = iz * 0.5f;
            var score = 0;

            foreach (var (p, _, _, _) in raw)
            {
                var hx = (p.x - ox) / (Cell * 0.5f);
                var hz = (p.z - oz) / (Cell * 0.5f);
                if (Mathf.Abs(hx - Mathf.Round(hx)) < 0.02f && Mathf.Abs(hz - Mathf.Round(hz)) < 0.02f)
                    score++;
            }

            if (score > best.score) best = (ox, oz, score);
        }

        return best;
    }

    /// <summary>A piece's seam key in CELL units, once the fitted origin offset is removed.</summary>
    private static (int, int, bool) KeyOf(Vector3 p, bool alongX, float offX, float offZ)
    {
        var hx = Mathf.RoundToInt((p.x - offX) / (Cell * 0.5f));
        var hz = Mathf.RoundToInt((p.z - offZ) / (Cell * 0.5f));

        // Half-cell indices: even = a cell line, odd = a cell centre. An alongX piece is centred in x
        // (odd) and on a seam in z (even); an alongZ piece is the reverse.
        return alongX ? (hx / 2, hz / 2 + 1, true) : (hx / 2 + 1, hz / 2, false);
    }

    private static string F(float v) => v.ToString("0.##");

    /// <summary>
    ///     The seam key for an interior edge, matching <see cref="KeyOf" /> exactly.
    /// </summary>
    /// <remarks>
    ///     A north boundary between <c>(cx,cz)</c> and <c>(cx,cz+1)</c> is an alongX piece centred in cell cx
    ///     on the seam at <c>z = cz + 1</c>. An east boundary mirrors it. The two functions must agree or the
    ///     check reports every edge as a leak, which reads as a demolished building rather than a bug.
    /// </remarks>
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
}
