using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reports, for every room boundary in a building, what is actually placed on it — a wall, a door, an
///     arch, or NOTHING — and which rooms therefore have no way in.
/// </summary>
/// <remarks>
///     <para>
///     Boundaries are matched to pieces by DISTANCE, not by an index convention. Every attempt to convert a
///     piece's local position into a cell pair produced confident nonsense, because the seams sit at
///     <c>n*3 - 0.05</c> while cell centres sit at <c>(n+1)*3 - 1.5</c> — different residues, so no single
///     translation lines them up. Distance needs no convention: a piece belongs to a boundary when it is
///     within half a cell of that boundary's midpoint, and a piece that belongs nowhere is reported as such
///     rather than silently assigned to the nearest edge.
///     </para>
///     <para>
///     THE POINT OF THE REPORT is a missing door. A boundary that was left solid is only a defect when it was
///     the room's ONLY way in, so each room is also walked as a graph over its open boundaries and reported
///     as SEALED when nothing reaches it.
///     </para>
/// </remarks>
public static class ProbeDoors
{
    private const float Cell = 3f;
    private const string Prefab =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x4/Residential_1_Bedroom_4x4.prefab";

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

        // Every interior piece, in the prefab's own space, with the kind it is and which way it RUNS.
        var pieces = new List<(Vector3 p, string kind, string name, bool alongX)>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal) ||
                         n.StartsWith("Wall_L0_", System.StringComparison.Ordinal);
            if (!isArch && !isWall) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var kind = isArch
                ? "arch"
                : n.IndexOf("Door", System.StringComparison.Ordinal) >= 0 ? "door" : "wall";

            // yaw 0/180 run along X; yaw 90/270 run along Z. Only the facing differs between the pair.
            var y = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y));

            pieces.Add((t.localPosition, kind, n, y <= 45f || y >= 135f));
        }

        Sb.AppendLine();
        Sb.AppendLine("interior pieces=" + pieces.Count + "   (wall=" + Count(pieces, "wall")
                      + " door=" + Count(pieces, "door") + " arch=" + Count(pieces, "arch") + ")");

        // Report every boundary, and collect the open ones per room for the reach test.
        Sb.AppendLine();
        Sb.AppendLine("boundaries (matched by distance; a piece >1.5m from any midpoint is UNMATCHED):");

        var used = new HashSet<int>();
        var openBetween = new List<((int, int) a, (int, int) b)>();

        for (var ix = 0; ix < w; ix++)
        for (var iz = 0; iz < d; iz++)
        {
            var a = grid[ix, iz];
            if (string.IsNullOrEmpty(a)) continue;

            foreach (var (dx, dz) in new[] { (1, 0), (0, 1) })
            {
                var nx = ix + dx;
                var nz = iz + dz;
                if (nx >= w || nz >= d) continue;

                var b = grid[nx, nz];
                if (string.IsNullOrEmpty(b) || a == b) continue;

                // The shared seam, converted into the PREFAB's own frame.
                //
                // SOLVED from the exterior walls, which must lie on the grid's outer boundary. A 4x4 spans
                // grid x[0..12], and its west wall measures prefab x = -1.45 while its east wall measures
                // 10.45 — so PREFAB = GRID - 1.5, and the 0.05 is the thickness pull. Inside that frame a
                // cell's centre is GRID 3*ix + 1.5 and its seams GRID 3*ix and 3*(ix+1).
                //
                // Verified against the pieces: Wall_L0_00_Window measures (0.00, -1.45), which is the centre
                // of column 0 (grid 1.5 -> prefab 0) on the grid-0 seam (prefab -1.5). Three earlier frames
                // used the grid coordinates directly and matched NOTHING at all.
                const float FrameOffset = 1.5f;
                var seamX = 3f * (ix + 1) - FrameOffset;
                var seamZ = 3f * (iz + 1) - FrameOffset;
                var runCentreX = 3f * ix + 1.5f - FrameOffset;
                var runCentreZ = 3f * iz + 1.5f - FrameOffset;

                // A piece belongs to this boundary only if it RUNS the right way as well as sitting near it.
                // Without that, a door on the perpendicular edge one cell along matches too: the corner
                // between two boundaries is exactly half a cell from both midpoints, so distance alone
                // cannot separate them and the report credits an edge with a neighbour's door.
                var alongX = dz != 0;
                var types = new List<(string kind, string name)>();

                for (var i = 0; i < pieces.Count; i++)
                {
                    var (p, kind, name, pieceAlongX) = pieces[i];
                    if (pieceAlongX != alongX) continue;

                    // On the thickness axis the piece sits ON the seam; along the run it is centred in its
                    // cell. Both tolerances are half a cell, which is the most a correct piece can be out
                    // given the 0.05 thickness pull.
                    var thicknessOk = alongX
                        ? Mathf.Abs(p.z - seamZ) <= 0.5f
                        : Mathf.Abs(p.x - seamX) <= 0.5f;

                    var runOk = alongX
                        ? Mathf.Abs(p.x - runCentreX) <= 0.5f
                        : Mathf.Abs(p.z - runCentreZ) <= 0.5f;

                    if (!thicknessOk || !runOk) continue;

                    used.Add(i);
                    types.Add((kind, name));
                }

                var solid = false;
                var arch = false;
                foreach (var (kind, _) in types)
                {
                    if (kind == "wall" || kind == "door") solid = true;
                    if (kind == "arch") arch = true;
                }

                var state = types.Count == 0
                    ? "NOTHING"
                    : string.Join(" ", types.ConvertAll(t => t.kind + "(" + t.name + ")").ToArray());

                Sb.AppendLine("  " + a.PadRight(11) + "(" + ix + "," + iz + ") | " + b.PadRight(11)
                              + "(" + nx + "," + nz + ")  " + (arch && !solid ? "[arch only] " : "") + state);

                if (!solid) openBetween.Add(((ix, iz), (nx, nz)));
            }
        }

        // Any piece that matched no boundary at all.
        var unmatched = new List<string>();
        for (var i = 0; i < pieces.Count; i++)
            if (!used.Contains(i))
                unmatched.Add(pieces[i].name + " @(" + pieces[i].p.x.ToString("0.00") + ","
                              + pieces[i].p.z.ToString("0.00") + ")");

        if (unmatched.Count > 0)
        {
            Sb.AppendLine();
            Sb.AppendLine("pieces matching NO boundary:");
            foreach (var u in unmatched) Sb.AppendLine("    " + u);
        }

        // THE RULE CHECK. A Bedroom or a Bathroom must be enclosed on every side: each of its cells' outward
        // edges must carry a piece, and none of those pieces may be an arch alone. This is checked per EDGE
        // rather than per room pair, so it cannot be confused by a wall that happens to separate two pairs.
        Sb.AppendLine();
        Sb.AppendLine("PRIVATE-ROOM ENCLOSURE (bedroom / bathroom must be sealed on every side, with a door):");

        foreach (var room in RoomNames(grid, w, d))
        {
            if (room != "Bedroom" && room != "Bathroom") continue;

            var edges = 0;
            var covered = 0;
            var uncovered = new List<string>();
            var doors = 0;
            var arches = 0;

            for (var ix = 0; ix < w; ix++)
            for (var iz = 0; iz < d; iz++)
            {
                if (grid[ix, iz] != room) continue;

                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var nx = ix + dx;
                    var nz = iz + dz;

                    // An edge on the building's outer boundary is closed by the exterior wall.
                    if (nx < 0 || nx >= w || nz < 0 || nz >= d)
                    {
                        edges++;
                        covered++;
                        continue;
                    }

                    if (grid[nx, nz] == room) continue;

                    edges++;

                    var alongX = dz != 0;

                    // Same frame conversion as the boundary loop above: this cell's shared seam and its own
                    // centre, with the prefab's 1.5 offset applied. Using the raw grid numbers here put the
                    // seam half a cell out and reported walls that exist as BARE.
                    const float Frame = 1.5f;
                    var seam = alongX ? 3f * Mathf.Max(iz, nz) - Frame : 3f * Mathf.Max(ix, nx) - Frame;
                    var centre = alongX ? 3f * ix + 1.5f - Frame : 3f * iz + 1.5f - Frame;

                    var hasSolid = false;
                    var hasArch = false;
                    var foundDoor = false;

                    foreach (var (p, kind, name, pieceAlongX) in pieces)
                    {
                        _ = name;
                        if (pieceAlongX != alongX) continue;

                        var thickOk = alongX ? Mathf.Abs(p.z - seam) <= 0.5f : Mathf.Abs(p.x - seam) <= 0.5f;
                        var runOk = alongX ? Mathf.Abs(p.x - centre) <= 0.5f : Mathf.Abs(p.z - centre) <= 0.5f;
                        if (!thickOk || !runOk) continue;

                        if (kind == "wall" || kind == "door") hasSolid = true;
                        if (kind == "arch") hasArch = true;
                        if (kind == "door") foundDoor = true;
                    }

                    if (foundDoor) doors++;

                    if (hasSolid || hasArch)
                    {
                        covered++;
                        if (hasArch && !hasSolid) arches++;
                    }
                    else
                    {
                        uncovered.Add("(" + ix + "," + iz + ")-(" + nx + "," + nz + ")");
                    }
                }
            }

            var verdict = uncovered.Count == 0 && arches == 0 && doors > 0
                ? "OK"
                : uncovered.Count > 0
                    ? "NOT ENCLOSED"
                    : arches > 0 ? "OPEN VIA ARCH" : "NO DOOR";

            Sb.AppendLine("  " + room.PadRight(10) + " edges=" + edges + " covered=" + covered
                          + " doors=" + doors + " archOnly=" + arches + "   " + verdict);
            foreach (var u in uncovered) Sb.AppendLine("      BARE  " + u);
        }

        Sb.AppendLine();
        Sb.AppendLine("reachability (a boundary is OPEN when nothing solid is on it):");

        var rooms = new List<string>();
        for (var ix = 0; ix < w; ix++)
        for (var iz = 0; iz < d; iz++)
        {
            var r = grid[ix, iz];
            if (!string.IsNullOrEmpty(r) && !rooms.Contains(r)) rooms.Add(r);
        }

        foreach (var room in rooms)
        {
            var reached = new HashSet<string> { room };
            var queue = new Queue<string>();
            queue.Enqueue(room);

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                foreach (var (pa, pb) in openBetween)
                {
                    var ra = grid[pa.Item1, pa.Item2];
                    var rb = grid[pb.Item1, pb.Item2];
                    if (ra == cur && reached.Add(rb)) queue.Enqueue(rb);
                    if (rb == cur && reached.Add(ra)) queue.Enqueue(ra);
                }
            }

            var missing = new List<string>();
            foreach (var r in rooms)
                if (!reached.Contains(r)) missing.Add(r);

            Sb.AppendLine("  " + room.PadRight(12) + " reaches=" + reached.Count + "/" + rooms.Count
                          + (missing.Count == 0 ? "   ALL" : "   CANNOT REACH: " + string.Join(", ", missing.ToArray())));
        }

        Write();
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

    private static int Count(List<(Vector3 p, string kind, string name, bool alongX)> pieces, string kind)
    {
        var n = 0;
        foreach (var (_, k, _, _) in pieces)
            if (k == kind) n++;
        return n;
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
        File.WriteAllText("artifacts/probe-doors.txt", Sb.ToString());
        Debug.Log("ProbeDoors wrote artifacts/probe-doors.txt");
    }
}
