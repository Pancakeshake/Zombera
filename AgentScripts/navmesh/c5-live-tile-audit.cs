// Read-only: bins the LIVE NavMesh triangulation by 1 km tile (triangle centroid) and compares with each tile file's own
// count from artifacts/navmesh-fix/c2-tri-audit.txt (run c2-tri-audit.cs first). Answers: after a fresh pipeline pass the
// aggregate reads lower than the files - which tiles are short? Centroids in the 16 m padding land in the neighbour, so
// small per-tile differences are expected; a tile with a large deficit is the finding.
// Writes artifacts/navmesh-fix/c5-live-tile-audit.txt.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.AI;

public static class C5LiveTileAudit
{
    private const float TileSize = 1000f;

    public static string Run()
    {
        var root = Directory.GetParent(Application.dataPath).FullName;
        var audit = File.ReadAllLines(Path.Combine(root, "artifacts", "navmesh-fix", "c2-tri-audit.txt"));
        var fileTris = new Dictionary<(int, int), int>();
        var pattern = new Regex(@"^tile_(-?\d+)_(-?\d+)_a\d+_[0-9a-f]+\.asset tris=(\d+)");
        foreach (var line in audit)
        {
            var m = pattern.Match(line);
            if (m.Success) fileTris[(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))] = int.Parse(m.Groups[3].Value);
        }

        var tri = NavMesh.CalculateTriangulation();
        var live = new Dictionary<(int, int), int>();
        for (var i = 0; i + 2 < tri.indices.Length; i += 3)
        {
            var c = (tri.vertices[tri.indices[i]] + tri.vertices[tri.indices[i + 1]] + tri.vertices[tri.indices[i + 2]]) / 3f;
            var key = (Mathf.FloorToInt(c.x / TileSize), Mathf.FloorToInt(c.z / TileSize));
            live.TryGetValue(key, out var n);
            live[key] = n + 1;
        }

        var rows = fileTris.Select(kv =>
        {
            live.TryGetValue(kv.Key, out var l);
            return (kv.Key, file: kv.Value, live: l, deficit: kv.Value - l);
        }).OrderByDescending(r => r.deficit).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("liveTotal=" + tri.indices.Length / 3 + " fileTotal=" + fileTris.Values.Sum() + " vertices=" + tri.vertices.Length);
        foreach (var r in rows) sb.AppendLine("tile=" + r.Key + " file=" + r.file + " live=" + r.live + " deficit=" + r.deficit);
        File.WriteAllText(Path.Combine(root, "artifacts", "navmesh-fix", "c5-live-tile-audit.txt"), sb.ToString());

        var top = string.Join(" ", rows.Take(6).Select(r => r.Key + ":" + r.file + "->" + r.live));
        return "liveTotal=" + tri.indices.Length / 3 + " fileTotal=" + fileTris.Values.Sum() + " zeroLiveTiles=" + rows.Count(r => r.live == 0 && r.file > 0) + " top: " + top;
    }
}
