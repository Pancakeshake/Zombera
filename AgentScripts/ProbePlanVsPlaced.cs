using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Walks every interior cell edge of a generated house exactly ONCE and reports what is physically
///     placed on it, grouped by the two rooms that share it.
/// </summary>
/// <remarks>
///     <para>
///     This replaces an earlier version that counted edges from two angles and matched pieces to cell pairs
///     by dividing positions by the cell size. Three things were wrong with it and each produced a false
///     conclusion before it was caught: a doorway records the cells on BOTH sides of its seam, so one door
///     could be counted twice; an arch piece sits INSIDE a cell rather than on a seam, so dividing its
///     position by the cell size names a boundary no span covers; and proximity along the thickness axis
///     cannot tell two collinear walls apart.
///     </para>
///     <para>
///     Walls and doors are therefore keyed by their EXACT seam, and an edge computes that same key from its
///     own cell pair — both through <see cref="SeamKey" />, so the two can never disagree about where a
///     seam is. Arches are reported as coverage of a PAIR, because a span is a run of tiles rather than one
///     piece per seam.
///     </para>
///     <para>
///     The number that matters is <c>OPEN</c>: an edge between two different rooms carrying no piece and
///     covered by no arch. That is the two rooms joined by a hole.
///     </para>
/// </remarks>
public static class ProbePlanVsPlaced
{
    private const float Cell = 3f;
    private const string Ledger = "artifacts/house-plan-ledger.txt";

    /// <summary>
    ///     Every residential prefab on disk, found rather than listed.
    /// </summary>
    /// <remarks>
    ///     Hardcoding paths here produced a round of wrong conclusions: the generator appends _2, _3 to avoid
    ///     a name collision, so a hardcoded name silently kept reading a prefab from an earlier generation
    ///     while the current build was written elsewhere.
    /// </remarks>
    private static string[] Prefabs()
    {
        var root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";
        var found = new List<string>();
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { root }))
            found.Add(AssetDatabase.GUIDToAssetPath(guid));

        found.Sort();
        return found.ToArray();
    }

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        foreach (var path in Prefabs())
            Report(path);

        if (File.Exists(Ledger))
        {
            Sb.AppendLine();
            Sb.AppendLine("--- ledger ---");
            foreach (var line in File.ReadAllLines(Ledger))
                Sb.AppendLine("  " + line.TrimEnd());
        }

        File.WriteAllText("artifacts/probe-planvsplaced.txt", Sb.ToString());
        Debug.Log("ProbePlanVsPlaced wrote artifacts/probe-planvsplaced.txt");
    }

    /// <summary>
    ///     The seam an edge sits on, keyed as a (x, z, alongX) triple in CELLS.
    /// </summary>
    /// <remarks>
    ///     Mirrors the planner's own placement: a north boundary — between <c>(ix, iz)</c> and
    ///     <c>(ix, iz + 1)</c> — is an alongX piece with its centre at <c>x = ix + 0.5</c> and its seam at
    ///     <c>z = iz + 1</c>. An east boundary is the mirror: seam at <c>x = ix + 1</c>, centre at
    ///     <c>z = iz + 0.5</c>.
    /// </remarks>
    private static (int, int, bool) SeamKey(int ix, int iz, int nx, int nz)
    {
        var alongX = nz != iz;
        return alongX ? (ix, iz + 1, true) : (ix + 1, iz, false);
    }

    private static void Report(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Sb.AppendLine("=== " + Path.GetFileName(path) + "  loaded=" + (go != null));
        if (go == null)
        {
            Sb.AppendLine();
            return;
        }

        var grid = BuildRoomGrid(go);
        if (grid == null)
        {
            Sb.AppendLine("    (no per-cell ceilings; cannot resolve rooms)");
            Sb.AppendLine();
            return;
        }

        var w = grid.GetLength(0);
        var d = grid.GetLength(1);

        var edges = new List<Edge>();
        for (var ix = 0; ix < w; ix++)
        for (var iz = 0; iz < d; iz++)
        {
            var a = grid[ix, iz];
            if (string.IsNullOrEmpty(a)) continue;

            AddEdge(edges, grid, ix, iz, ix + 1, iz, a, w, d);
            AddEdge(edges, grid, ix, iz, ix, iz + 1, a, w, d);
        }

        var wallSeams = new HashSet<(int, int, bool)>();
        var doorSeams = new HashSet<(int, int, bool)>();
        var archPairs = new HashSet<(string, string)>();

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

            var isWall = n.StartsWith("IntWall_", System.StringComparison.Ordinal);
            var isArch = n.StartsWith("Arch_", System.StringComparison.Ordinal);
            if (!isWall && !isArch) continue;

            var p = t.localPosition;
            var alongX = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y)) <= 45f;

            if (isArch)
            {
                var pair = PairAtTile(edges, p, alongX);
                if (pair.HasValue) archPairs.Add(pair.Value);
                continue;
            }

            var seam = SeamKeyOfPiece(p, alongX);
            if (n.IndexOf("Door", System.StringComparison.Ordinal) >= 0) doorSeams.Add(seam);
            else wallSeams.Add(seam);
        }

        var perPair = new Dictionary<(string, string), PairTally>();
        var openByPair = new Dictionary<(string, string), int>();

        foreach (var e in edges)
        {
            var key = e.Key;
            if (!perPair.TryGetValue(key, out var tally))
                tally = new PairTally();

            tally.Edges++;
            if (wallSeams.Contains(e.SeamKey)) tally.Walls++;
            if (doorSeams.Contains(e.SeamKey)) tally.Doors++;
            perPair[key] = tally;

            if (wallSeams.Contains(e.SeamKey) || doorSeams.Contains(e.SeamKey)) continue;

            openByPair.TryGetValue(key, out var open);
            openByPair[key] = open + 1;
        }

        var labels = new List<(string, string)>(perPair.Keys);
        labels.Sort();

        Sb.AppendLine("  pair                       edges  walls  doors  archPair  OPEN");
        var openEdges = 0;
        var pairsWithWall = 0;
        var pairsWithNothing = new List<string>();

        foreach (var key in labels)
        {
            var t = perPair[key];
            var arched = archPairs.Contains(key);

            openByPair.TryGetValue(key, out var open);
            if (arched) open = 0;

            openEdges += open;
            if (t.Walls > 0) pairsWithWall++;
            else if (!arched) pairsWithNothing.Add(key.Item1 + "|" + key.Item2);

            Sb.AppendLine("  " + (key.Item1 + "|" + key.Item2).PadRight(26)
                + t.Edges.ToString().PadLeft(5)
                + t.Walls.ToString().PadLeft(7)
                + t.Doors.ToString().PadLeft(7)
                + (arched ? "yes" : "-").PadLeft(10)
                + open.ToString().PadLeft(6)
                + (open > 0 ? "   <-- hole" : string.Empty));
        }

        Sb.AppendLine("  boundaryPairs=" + perPair.Count + " pairsWithAWall=" + pairsWithWall
            + " openEdges=" + openEdges);
        if (pairsWithNothing.Count > 0)
            Sb.AppendLine("  pairs with NO wall and NO arch: " + string.Join(", ", pairsWithNothing));

        Sb.AppendLine();
    }

    /// <summary>
    ///     A placed wall or door's own seam, derived from its position and run axis the same way an edge
    ///     derives its seam from its cell pair.
    /// </summary>
    /// <summary>
    ///     A placed wall or door's own seam, keyed the same way an edge keys its seam.
    /// </summary>
    /// <remarks>
    ///     The two formulas have to mirror the planner's exactly or the comparison reports zero matches and
    ///     looks like a building with no walls. The planner places a piece on a SEAM along its thickness axis
    ///     and at a CELL CENTRE along its run, so an alongX piece — which runs along X and separates two
    ///     cells stacked in Z — has its centre at <c>x = ix*3 + 1.5</c> and sits on the seam at
    ///     <c>z = (iz + 1)*3</c>. Its key is therefore <c>(x/3 - 0.5, z/3)</c>, not <c>(x/1.5, z/1.5)</c>:
    ///     those agree on a cell centre and disagree on a seam, which is exactly the case that matters.
    /// </remarks>
    private static (int, int, bool) SeamKeyOfPiece(Vector3 p, bool alongX)
    {
        var keyX = alongX ? p.x / Cell - 0.5f : p.x / Cell;
        var keyZ = alongX ? p.z / Cell : p.z / Cell - 0.5f;
        return (Mathf.RoundToInt(keyX), Mathf.RoundToInt(keyZ), alongX);
    }

    private static void AddEdge(List<Edge> edges, string[,] grid, int ix, int iz, int nx, int nz,
        string a, int w, int d)
    {
        if (nx < 0 || nx >= w || nz < 0 || nz >= d) return;

        var b = grid[nx, nz];
        if (string.IsNullOrEmpty(b) || a == b) return;

        var alongX = nz != iz;

        // The seam's own coordinate on the thickness axis, matching how the planner places the piece.
        var thickness = alongX ? (iz + 1) * Cell : (ix + 1) * Cell;
        edges.Add(new Edge(a, b, SeamKey(ix, iz, nx, nz), thickness, alongX));
    }

    /// <summary>
    ///     The room pair whose boundary a placed arch tile lies nearest to, compared on the thickness axis
    ///     only: that is the axis a tile and its seam share. The run coordinate is deliberately not used,
    ///     because a tile sits inside a cell rather than on a seam.
    /// </summary>
    private static (string, string)? PairAtTile(List<Edge> edges, Vector3 p, bool alongX)
    {
        (string, string)? best = null;
        var bestDistance = float.MaxValue;

        foreach (var e in edges)
        {
            if (e.AlongX != alongX) continue;

            var pieceThickness = alongX ? p.z : p.x;
            var distance = Mathf.Abs(pieceThickness - e.Thickness);
            if (distance > Cell * 0.5f || distance >= bestDistance) continue;

            bestDistance = distance;
            best = e.Key;
        }

        return best;
    }

    private sealed class Edge
    {
        public readonly string RoomA;
        public readonly string RoomB;
        public readonly (int, int, bool) SeamKey;
        public readonly float Thickness;
        public readonly bool AlongX;

        public Edge(string a, string b, (int, int, bool) seamKey, float thickness, bool alongX)
        {
            RoomA = a;
            RoomB = b;
            SeamKey = seamKey;
            Thickness = thickness;
            AlongX = alongX;
        }

        public (string, string) Key =>
            string.CompareOrdinal(RoomA, RoomB) <= 0 ? (RoomA, RoomB) : (RoomB, RoomA);
    }

    private sealed class PairTally
    {
        public int Edges;
        public int Walls;
        public int Doors;
    }

    /// <summary>
    ///     The room owning each cell, read from the generated per-cell ceiling objects, which are named
    ///     <c>Ceiling_&lt;Room&gt;_&lt;ix&gt;_&lt;iz&gt;</c>.
    /// </summary>
    private static string[,] BuildRoomGrid(GameObject go)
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
