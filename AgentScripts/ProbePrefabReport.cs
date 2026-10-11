using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reads ONE already-generated building prefab and reports what is wrong with it: the room grid, the
///     exterior doors, every interior piece, per-room wall counts, and — the question that actually matters —
///     whether every room is REACHABLE from the front door.
/// </summary>
/// <remarks>
///     <para>
///     NO GENERATION. This reads whatever prefab is on disk, so it costs milliseconds, never trips the
///     pipeline server's 30-second main-thread cap, and can be pointed at any building in the project.
///     </para>
///     <para>
///     WHY REACHABILITY AND NOT "DOES IT HAVE WALLS". A boundary with no wall is NOT a defect — an arch is a
///     wall deliberately removed to make an open-plan span, and measured on a generated 4x3 the LivingRoom's
///     two boundaries both carried arches (<c>archBuilt pair=LivingRoom|Hallway</c>, <c>|Kitchen</c>).
///     Counting those as faults is what made earlier reports disagree with the building. A room with no wall
///     but a door is fine; a room with no wall and no way in is not. Only reachability separates them.
///     </para>
///     <para>
///     A CONTENT HASH is printed per prefab because two consecutive runs of an earlier version of this
///     reader reported different geometry for the same file, and the file's timestamp moved between reads.
///     The hash makes "did this prefab change between reads?" answerable instead of arguable.
///     </para>
/// </remarks>
public static class ProbePrefabReport
{
    private const float Cell = 3f;

    private const string BuildingsRoot =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { BuildingsRoot });
        var paths = new List<string>();
        foreach (var g in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(g);
            if (!string.IsNullOrEmpty(path)) paths.Add(path);
        }
        paths.Sort();

        Sb.AppendLine("scanned " + BuildingsRoot + "  prefabs=" + paths.Count);
        Sb.AppendLine();

        foreach (var path in paths) Report(path);

        File.WriteAllText("artifacts/prefab-report.txt", Sb.ToString());
        Debug.Log("ProbePrefabReport wrote artifacts/prefab-report.txt (" + paths.Count + " prefab(s))");
    }

    private static void Report(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        Sb.AppendLine("================ " + name + " ================");

        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null)
        {
            Sb.AppendLine("  NOT FOUND");
            Sb.AppendLine();
            return;
        }

        var (w, d) = SizeFromName(name);
        var grid = BuildRoomGrid(go, w, d);
        var cellWalls = CountWallsPerCell(go, w, d);
        var blocked = new HashSet<((int, int) a, (int, int) b)>();
        var doorCells = new HashSet<(int ix, int iz)>();

        DumpInteriorPieces(go, w, d, blocked, doorCells);
        var frontDoor = ResolveFrontDoorCell(go, w, d);

        Sb.AppendLine("  contentHash=" + Hash(go));
        Sb.AppendLine("  footprint=" + w + "x" + d + "  cells=" + (w * d));
        DumpGrid(grid, w, d);
        DumpExteriorDoors(go);
        DumpPerRoom(grid, cellWalls, w, d);
        ReportReachability(grid, blocked, w, d, frontDoor);
        Sb.AppendLine();
    }

    /// <summary>
    ///     Flood-fills the room graph from the room the front door opens into. Rooms are nodes; a shared cell
    ///     edge is an opening unless a wall PIECE with no door in it blocks that exact pair of cells.
    /// </summary>
    private static void ReportReachability(
        string[,] grid,
        HashSet<((int, int) a, (int, int) b)> blocked,
        int w, int d,
        (int ix, int iz, string room) frontDoor)
    {
        if (frontDoor.room == null)
        {
            Sb.AppendLine("  reachability: UNKNOWN - no exterior door found to start from");
            return;
        }

        var rooms = new HashSet<string>();
        for (var ix = 0; ix < w; ix++)
        for (var iz = 0; iz < d; iz++)
            if (!string.IsNullOrEmpty(grid[ix, iz])) rooms.Add(grid[ix, iz]);

        var reached = new HashSet<string> { frontDoor.room };
        var queue = new Queue<string>();
        queue.Enqueue(frontDoor.room);

        while (queue.Count > 0)
        {
            var room = queue.Dequeue();
            for (var ix = 0; ix < w; ix++)
            for (var iz = 0; iz < d; iz++)
            {
                if (grid[ix, iz] != room) continue;

                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var nx = ix + dx;
                    var nz = iz + dz;
                    if (nx < 0 || nx >= w || nz < 0 || nz >= d) continue;
                    if (IsBlocked(blocked, ix, iz, nx, nz)) continue;

                    var neighbour = grid[nx, nz];
                    if (string.IsNullOrEmpty(neighbour) || !reached.Add(neighbour)) continue;
                    queue.Enqueue(neighbour);
                }
            }
        }

        var unreachable = new List<string>();
        foreach (var room in rooms)
            if (!reached.Contains(room)) unreachable.Add(room);
        unreachable.Sort();

        Sb.AppendLine("  reachability from front door (room=" + frontDoor.room +
                      " at " + frontDoor.ix + "," + frontDoor.iz + "):");
        Sb.AppendLine("    reached=" + string.Join(", ", Sorted(reached)));

        if (unreachable.Count == 0)
        {
            Sb.AppendLine("    VERDICT every room is reachable");
            return;
        }

        Sb.AppendLine("    UNREACHABLE=" + string.Join(", ", unreachable));
        Sb.AppendLine("    VERDICT " + unreachable.Count + " room(s) cannot be entered at all");
    }

    private static bool IsBlocked(
        HashSet<((int, int) a, (int, int) b)> blocked, int ix, int iz, int nx, int nz)
    {
        var a = (ix, iz);
        var b = (nx, nz);
        var key = Less(a, b) ? (a, b) : (b, a);
        return blocked.Contains(key);
    }

    private static bool Less((int x, int z) a, (int x, int z) b) =>
        a.x != b.x ? a.x < b.x : a.z < b.z;

    /// <summary>The room cells the exterior ground door opens onto.</summary>
    private static (int ix, int iz, string room) ResolveFrontDoorCell(GameObject go, int w, int d)
    {
        var grid = BuildRoomGrid(go, w, d);

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            if (!n.StartsWith("Wall_L0_", System.StringComparison.Ordinal)) continue;
            if (n.IndexOf("DoorFrame", System.StringComparison.Ordinal) >= 0) continue;
            if (n.IndexOf("Door", System.StringComparison.Ordinal) < 0) continue;

            var p = t.localPosition;

            // The door sits ON the perimeter, so step one cell INWARD along its own facing. Perimeter walls
            // face inward, and this piece's yaw is that facing.
            var inward = t.localRotation * Vector3.forward;
            var ix = Mathf.Clamp(Mathf.RoundToInt((p.x + inward.x * Cell * 0.5f) / Cell), 0, w - 1);
            var iz = Mathf.Clamp(Mathf.RoundToInt((p.z + inward.z * Cell * 0.5f) / Cell), 0, d - 1);

            if (!string.IsNullOrEmpty(grid[ix, iz])) return (ix, iz, grid[ix, iz]);

            // Fall back to the nearest owned cell, so a door on a room boundary still resolves.
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                var cx = ix + ox;
                var cz = iz + oz;
                if (cx < 0 || cx >= w || cz < 0 || cz >= d) continue;
                if (!string.IsNullOrEmpty(grid[cx, cz])) return (cx, cz, grid[cx, cz]);
            }
        }

        return (-1, -1, null);
    }

    private static List<string> Sorted(HashSet<string> set)
    {
        var list = new List<string>(set);
        list.Sort();
        return list;
    }

    private static void DumpGrid(string[,] grid, int w, int d)
    {
        Sb.AppendLine("  rooms (from Ceiling_* names), iz ascending:");
        for (var iz = 0; iz < d; iz++)
        {
            var line = new StringBuilder("    iz" + iz + " ");
            for (var ix = 0; ix < w; ix++)
                line.Append((grid[ix, iz] ?? "-").PadRight(12));
            Sb.AppendLine(line.ToString());
        }
    }

    private static void DumpExteriorDoors(GameObject go)
    {
        Sb.AppendLine("  exterior doors:");
        var any = false;

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            if (!n.StartsWith("Wall_L0_", System.StringComparison.Ordinal)) continue;
            if (n.IndexOf("Door", System.StringComparison.Ordinal) < 0) continue;

            any = true;
            var p = t.localPosition;
            Sb.AppendLine("    " + n.PadRight(24) + " pos=(" + F(p.x) + "," + F(p.z) + ")  yaw=" +
                          F(t.localEulerAngles.y));
        }

        if (!any) Sb.AppendLine("    (none)");
    }

    /// <summary>
    ///     Every interior piece. WALL pieces are recorded as blocking the cell pair they separate; DOOR pieces
    ///     are not, because a door is the opening. An arch leaves no piece at all, so its seam stays open.
    /// </summary>
    private static void DumpInteriorPieces(
        GameObject go, int w, int d,
        HashSet<((int, int) a, (int, int) b)> blocked,
        HashSet<(int ix, int iz)> doorCells)
    {
        Sb.AppendLine("  interior pieces:");
        var rows = new List<string>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall_", System.StringComparison.Ordinal)) continue;

            var p = t.localPosition;
            var alongX = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y)) <= 45f;

            int aX, aZ, bX, bZ;
            if (alongX)
            {
                aX = bX = Mathf.RoundToInt((p.x - Cell * 0.5f) / Cell);
                aZ = Mathf.RoundToInt((p.z - Cell * 0.5f) / Cell);
                bZ = aZ + 1;
            }
            else
            {
                aZ = bZ = Mathf.RoundToInt((p.z - Cell * 0.5f) / Cell);
                aX = Mathf.RoundToInt((p.x - Cell * 0.5f) / Cell);
                bX = aX + 1;
            }

            var isDoor = t.name.IndexOf("Door", System.StringComparison.Ordinal) >= 0;
            var kind = isDoor ? "DOOR" : "wall";

            if (isDoor)
            {
                if (aX >= 0 && aX < w && aZ >= 0 && aZ < d) doorCells.Add((aX, aZ));
                if (bX >= 0 && bX < w && bZ >= 0 && bZ < d) doorCells.Add((bX, bZ));
            }
            else if (aX >= 0 && aX < w && aZ >= 0 && aZ < d && bX >= 0 && bX < w && bZ >= 0 && bZ < d)
            {
                var a = (aX, aZ);
                var b = (bX, bZ);
                blocked.Add(Less(a, b) ? (a, b) : (b, a));
            }

            rows.Add("    " + t.name.PadRight(26) + kind + "  cells=(" + aX + "," + aZ + ")-(" + bX + "," + bZ + ")");
        }

        rows.Sort();
        foreach (var r in rows) Sb.AppendLine(r);
        if (rows.Count == 0) Sb.AppendLine("    (none)");
    }

    private static void DumpPerRoom(string[,] grid, int[,] cellWalls, int w, int d)
    {
        var cells = new Dictionary<string, int>();
        var walls = new Dictionary<string, int>();

        for (var ix = 0; ix < w; ix++)
        for (var iz = 0; iz < d; iz++)
        {
            var room = grid[ix, iz];
            if (string.IsNullOrEmpty(room)) continue;
            if (!cells.ContainsKey(room)) { cells[room] = 0; walls[room] = 0; }
            cells[room]++;
            walls[room] += cellWalls[ix, iz];
        }

        var names = new List<string>(cells.Keys);
        names.Sort();

        Sb.AppendLine("  per room (walls = neighbouring cells separated by a wall piece):");
        foreach (var name in names)
            Sb.AppendLine("    " + name.PadRight(12) + " cells=" + cells[name].ToString().PadLeft(2) +
                          "  walls=" + walls[name].ToString().PadLeft(2));
    }

    private static string[,] BuildRoomGrid(GameObject go, int w, int d)
    {
        var grid = new string[w, d];
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Ceiling_", System.StringComparison.Ordinal)) continue;
            var parts = t.name.Split('_');
            if (parts.Length < 5) continue;
            if (!int.TryParse(parts[parts.Length - 2], out var ix)) continue;
            if (!int.TryParse(parts[parts.Length - 1], out var iz)) continue;
            if (ix < 0 || ix >= w || iz < 0 || iz >= d) continue;
            if (string.IsNullOrEmpty(grid[ix, iz])) grid[ix, iz] = parts[1];
        }
        return grid;
    }

    private static int[,] CountWallsPerCell(GameObject go, int w, int d)
    {
        var counts = new int[w, d];

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            if (!n.StartsWith("IntWall_", System.StringComparison.Ordinal)) continue;
            if (n.IndexOf("Door", System.StringComparison.Ordinal) >= 0) continue;

            var p = t.localPosition;
            var alongX = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y)) <= 45f;

            int aX, aZ, bX, bZ;
            if (alongX)
            {
                aX = bX = Mathf.RoundToInt((p.x - Cell * 0.5f) / Cell);
                aZ = Mathf.RoundToInt((p.z - Cell * 0.5f) / Cell);
                bZ = aZ + 1;
            }
            else
            {
                aZ = bZ = Mathf.RoundToInt((p.z - Cell * 0.5f) / Cell);
                aX = Mathf.RoundToInt((p.x - Cell * 0.5f) / Cell);
                bX = aX + 1;
            }

            if (aX >= 0 && aX < w && aZ >= 0 && aZ < d) counts[aX, aZ]++;
            if (bX >= 0 && bX < w && bZ >= 0 && bZ < d) counts[bX, bZ]++;
        }

        return counts;
    }

    /// <summary>Hash of each renderer's path plus its instance id and world position.</summary>
    /// <remarks>
    ///     Answers "did this prefab change between two reads?" and nothing else. Object names alone are not
    ///     enough: a regenerated building can reuse every name, so the positions are included.
    /// </remarks>
    private static string Hash(GameObject go)
    {
        var sb = new StringBuilder();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var p = t.position;
            sb.Append(t.name).Append('|')
              .Append(p.x.ToString("0.###")).Append(',')
              .Append(p.y.ToString("0.###")).Append(',')
              .Append(p.z.ToString("0.###")).Append(';');
        }

        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
        var hex = new StringBuilder(16);
        for (var i = 0; i < 8; i++) hex.Append(bytes[i].ToString("x2"));
        return hex.ToString();
    }

    private static (int w, int d) SizeFromName(string name)
    {
        foreach (var token in name.Split('_'))
        {
            var parts = token.Split('x');
            if (parts.Length != 2) continue;
            if (int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b))
                return (a, b);
        }
        return (4, 3);
    }

    private static string F(float v) => v.ToString("0.###");
}
