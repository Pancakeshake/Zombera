using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

/// <summary>
///     Checks the rule that every room is reachable: no room may be sealed off from the rest of the building.
/// </summary>
/// <remarks>
///     MEASURED DEFECT THIS EXISTS FOR. A generated 5x3 shipped a Bathroom sealed on all four sides — Kitchen
///     to the west and Dining to the north, both carrying a solid wall, with the other two sides exterior. The
///     planner's own repair pass, EnsureEveryRoomIsReachable, did not catch it because FindBoundaryToReopen
///     tested `if (blocked.Contains(edge)) continue;` — skipping exactly the impassable edges it needed to open
///     — so it returned -1 and the ledger still reported `req3=OK`.
///
///     Reachability is computed from the SHIPPED geometry, not from the planner's intent, so this cannot agree
///     with the defect by sharing its assumption: a room is reachable when a neighbouring room's cell can be
///     entered through a seam that carries no solid wall. Doorway pieces, missing walls (an opening) and arches
///     all leave a seam passable; only a plain wall piece closes one.
/// </remarks>
public static class ProbeRoomReachability
{
    public static void Run()
    {
        var rel = System.IO.File.ReadAllText("artifacts/_last-prefab.txt").Trim();
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(rel);
        if (root == null)
        {
            Debug.LogError("[Reach] missing prefab: " + rel);
            return;
        }

        var volumes = root.GetComponentsInChildren<RoomVolume>(true);
        if (volumes.Length == 0)
        {
            Debug.LogError("[Reach] no room volumes");
            return;
        }

        // Cell index of a world point, matching cell(ix,iz) centre = ix*Cell - Cell/2.
        const float cell = 3f;
        int CellIndex(float v) => Mathf.RoundToInt((v + cell * 0.5f) / cell);

        // Room name per cell.
        var byCell = new Dictionary<(int, int), string>();
        foreach (var v in volumes)
        {
            var ix0 = CellIndex(v.boundsMin.x);
            var ix1 = CellIndex(v.boundsMax.x) - 1;
            var iz0 = CellIndex(v.boundsMin.z);
            var iz1 = CellIndex(v.boundsMax.z) - 1;

            for (var ix = ix0; ix <= ix1; ix++)
                for (var iz = iz0; iz <= iz1; iz++)
                    byCell[(ix, iz)] = v.roomName;
        }

        // Seams a solid wall closes. A piece counts as solid unless it is a doorway or an arch.
        var sealedSeams = new HashSet<string>();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            var t = r.transform;
            var name = t.parent != null ? t.parent.name : t.name;
            if (!name.StartsWith("IntWall", System.StringComparison.Ordinal)) continue;
            if (name.IndexOf("Door", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;

            var p = t.position;
            // A wall piece is centre-pivoted on its seam: one axis sits on a half-cell boundary.
            var onX = Mathf.Abs(Mathf.Repeat(p.x / cell - 0.5f, 1f)) < 0.2f || Mathf.Abs(Mathf.Repeat(p.x / cell - 0.5f, 1f) - 1f) < 0.2f;
            var key = onX
                ? $"X{Mathf.RoundToInt((p.x - cell * 0.5f) / cell)}@{Mathf.RoundToInt(p.z / cell)}"
                : $"Z{Mathf.RoundToInt((p.z - cell * 0.5f) / cell)}@{Mathf.RoundToInt(p.x / cell)}";
            sealedSeams.Add(key);
        }

        bool Sealed((int, int) a, (int, int) b)
        {
            var (lo, hi) = a.Item1 < b.Item1 || (a.Item1 == b.Item1 && a.Item2 < b.Item2) ? (a, b) : (b, a);
            if (lo.Item1 != hi.Item1) return sealedSeams.Contains($"X{lo.Item1}@{lo.Item2}");
            return sealedSeams.Contains($"Z{lo.Item2}@{lo.Item1}");
        }

        // Flood from the room holding the building's front corner cell.
        var startIx = 0;
        var startIz = 0;
        while (!byCell.ContainsKey((startIx, startIz)) && startIx < 20) startIx++;

        var reached = new HashSet<string>();
        if (byCell.TryGetValue((startIx, startIz), out var startRoom)) reached.Add(startRoom);

        for (var pass = 0; pass < volumes.Length + 1; pass++)
            foreach (var kv in byCell)
            {
                if (!reached.Contains(kv.Value)) continue;
                var (ix, iz) = kv.Key;
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var n = (ix + dx, iz + dz);
                    if (!byCell.TryGetValue(n, out var other)) continue;
                    if (reached.Contains(other)) continue;
                    if (Sealed(kv.Key, n)) continue;
                    reached.Add(other);
                }
            }

        var sb = new StringBuilder();
        sb.AppendLine("[Reach] prefab=" + rel + " rooms=" + volumes.Length);

        var sealedRooms = 0;
        var seen = new HashSet<string>();
        foreach (var v in volumes)
        {
            if (!seen.Add(v.roomName)) continue;
            if (reached.Contains(v.roomName)) continue;
            sealedRooms++;
            sb.AppendLine("[Reach] SEALED " + v.roomName);
        }

        sb.AppendLine("[Reach] roomsReached=" + reached.Count + " sealed=" + sealedRooms);
        sb.AppendLine("[Reach] RESULT " + (sealedRooms == 0 ? "PASS - every room reachable" : "FAIL"));
        Debug.Log(sb.ToString());
    }
}
