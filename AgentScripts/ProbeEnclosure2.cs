using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reports a building's room grid and, for every room of interest, each of its cell edges with the piece
///     standing on it.
/// </summary>
/// <remarks>
///     <para>
///     Written to answer "the bedroom is not enclosed" directly. Earlier attempts to map pieces to boundaries
///     by formula were wrong three times over, because seams sit at <c>3n - 0.05</c> while cell centres sit at
///     <c>3(n+1) - 1.5</c> — different residues, so no single translation aligns them, and the prefab's own
///     origin is a further 1.5 off the room grid.
///     </para>
///     <para>
///     This version takes the frame from the exterior walls, which must lie on the grid's outer boundary, and
///     reports the RAW DISTANCE to each candidate seam so a mismatch is visible as a number rather than
///     silently reported as "no piece".
///     </para>
/// </remarks>
public static class ProbeEnclosure2
{
    private const float Cell = 3f;
    private const float Frame = 1.5f;

    private static readonly string Prefab =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x6/Residential_1_Bedroom_5x6.prefab";

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        var go = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        Sb.AppendLine(Prefab);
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

        // Interior pieces by run axis, in the prefab's own space.
        var pieces = new List<(string name, Vector3 p, bool alongX, bool isArch, bool isDoor)>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal);
            if (!isArch && !isWall) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var y = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y));
            pieces.Add((n, t.localPosition, y <= 45f || y >= 135f, isArch,
                n.IndexOf("Door", System.StringComparison.Ordinal) >= 0));
        }

        Sb.AppendLine();
        Sb.AppendLine("interiorPieces=" + pieces.Count
                      + " walls=" + Count(pieces, false, false) + " doors=" + Count(pieces, false, true)
                      + " arches=" + Count(pieces, true, false));

        // Which rooms exist, and for each, every outward cell edge.
        var rooms = RoomNames(grid, w, d);
        Sb.AppendLine();
        Sb.AppendLine("rooms: " + string.Join(", ", rooms.ToArray()));

        foreach (var room in rooms)
        {
            Sb.AppendLine();
            Sb.AppendLine("=== " + room + " ===");

            var bare = 0;

            for (var ix = 0; ix < w; ix++)
            for (var iz = 0; iz < d; iz++)
            {
                if (grid[ix, iz] != room) continue;

                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var nx = ix + dx;
                    var nz = iz + dz;

                    if (nx < 0 || nx >= w || nz < 0 || nz >= d)
                    {
                        Sb.AppendLine("  (" + ix + "," + iz + ") outer wall          EXTERIOR");
                        continue;
                    }

                    if (grid[nx, nz] == room) continue;

                    var alongX = dz != 0;

                    // Cell (ix,iz) spans grid x[3ix..3ix+3]; the prefab is that minus Frame.
                    var seam = alongX ? 3f * Mathf.Max(iz, nz) - Frame : 3f * Mathf.Max(ix, nx) - Frame;
                    var centre = alongX ? 3f * ix + 1.5f - Frame : 3f * iz + 1.5f - Frame;
                    if (alongX) centre += 0f; else centre += 0f;

                    // For a NEGATIVE direction the neighbour's cell is the one to use for the centre.
                    var cx = dx < 0 ? nx : ix;
                    var cz = dz < 0 ? nz : iz;
                    centre = alongX ? 3f * cx + 1.5f - Frame : 3f * cz + 1.5f - Frame;

                    string best = null;
                    var bestDist = float.MaxValue;

                    foreach (var (name, p, pieceAlongX, isArch, isDoor) in pieces)
                    {
                        if (pieceAlongX != alongX) continue;

                        var thick = alongX ? Mathf.Abs(p.z - seam) : Mathf.Abs(p.x - seam);
                        var run = alongX ? Mathf.Abs(p.x - centre) : Mathf.Abs(p.z - centre);
                        var d2 = thick + run;
                        if (d2 >= bestDist) continue;

                        bestDist = d2;
                        best = name + (isArch ? " [arch]" : isDoor ? " [door]" : " [wall]");
                    }

                    var verdict = best == null
                        ? "NO PIECE AT ALL"
                        : bestDist <= 0.6f ? "ok" : "NEAREST IS " + bestDist.ToString("0.00") + " AWAY";

                    if (best == null || bestDist > 0.6f) bare++;

                    Sb.AppendLine("  (" + ix + "," + iz + ")-(" + nx + "," + nz + ")"
                                  + "  " + (alongX ? "alongX seam z=" + seam.ToString("0.00") + " centre x=" + centre.ToString("0.00")
                                                : "alongZ seam x=" + seam.ToString("0.00") + " centre z=" + centre.ToString("0.00"))
                                  + "  -> " + (best ?? "(none)")
                                  + "   " + verdict);
                }
            }

            Sb.AppendLine("  edges with no piece or a poor match: " + bare);
        }

        Write();
    }

    private static int Count(List<(string name, Vector3 p, bool alongX, bool isArch, bool isDoor)> pieces,
        bool arch, bool door)
    {
        var n = 0;
        foreach (var (_, _, _, a, dd) in pieces)
        {
            if (arch && a) n++;
            else if (door && dd) n++;
            else if (!arch && !door && !a && !dd) n++;
        }

        return n;
    }

    private static List<string> RoomNames(string[,] grid, int w, int d)
    {
        var names = new List<string>();
        for (var ix = 0; ix < w; ix++)
        for (var iz = 0; iz < d; iz++)
        {
            var r = grid[ix, iz];
            if (!string.IsNullOrEmpty(r) && !names.Contains(r)) names.Add(r);
        }

        return names;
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
        File.WriteAllText("artifacts/probe-enclosure2.txt", Sb.ToString());
        Debug.Log("ProbeEnclosure2 wrote artifacts/probe-enclosure2.txt");
    }
}
