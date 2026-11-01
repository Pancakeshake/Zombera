// Read-only, play mode from Boot: is every tile the service says it holds really in the live NavMesh?
// For each entry in the service's _tiles: is its native instance valid, how many live triangles have a centroid in that
// tile against the file's own count (artifacts/navmesh-fix/worldbuild-tri-audit.txt), and what fraction of a 5x5 grid of
// terrain points reaches the NavMesh within 2 m, which is what a player feels.
// A tile that is valid with a large deficit means the engine lost it; invalid means something removed it.
// Writes artifacts/navmesh-fix/c5-play-tile-audit.txt.
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World;

public static class C5PlayTileAudit
{
    private const float TileSize = 1000f;
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static string Run()
    {
        var root = Directory.GetParent(Application.dataPath).FullName;
        var fileTris = ReadFileTriangles(Path.Combine(root, "artifacts", "navmesh-fix", "worldbuild-tri-audit.txt"));
        var live = BinLiveTriangles(out var liveTotal);

        var service = Object.FindObjectsByType<StreamingNavMeshTileService>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .FirstOrDefault(s => s != null && s.IsDrivingRuntimeNavMesh);
        if (service == null) return "no driving StreamingNavMeshTileService; playing=" + Application.isPlaying;

        var tiles = (IDictionary)typeof(StreamingNavMeshTileService).GetField("_tiles", Any).GetValue(service);
        var sb = new StringBuilder();
        int lost = 0, invalid = 0, held = 0;
        foreach (DictionaryEntry kv in tiles)
        {
            var coord = ParseCoord(kv.Key.ToString());
            held++;
            var instances = (IEnumerable)kv.Value.GetType().GetField("Instances", Any).GetValue(kv.Value);
            var total = 0; var valid = 0;
            foreach (var instance in instances)
            {
                total++;
                if ((bool)instance.GetType().GetProperty("valid").GetValue(instance)) valid++;
            }

            live.TryGetValue(coord, out var liveCount);
            var hasFile = fileTris.TryGetValue(coord, out var fileCount);
            var isLost = hasFile && fileCount > 0 && fileCount - liveCount > fileCount * 0.5f;
            if (isLost) lost++;
            if (valid < total) invalid++;
            sb.AppendLine("tile=" + coord + " file=" + (hasFile ? fileCount.ToString() : "none") + " live=" + liveCount +
                          " instances=" + valid + "/" + total + " walkable5x5=" + WalkableFraction(coord) + (isLost ? " LOST" : ""));
        }

        var head = "playing=" + Application.isPlaying + " heldTiles=" + held + " lost=" + lost + " invalidInstanceTiles=" + invalid + " liveTotal=" + liveTotal;
        sb.Insert(0, head + "\n");
        File.WriteAllText(Path.Combine(root, "artifacts", "navmesh-fix", "c5-play-tile-audit.txt"), sb.ToString());
        return head;
    }

    private static Dictionary<(int, int), int> ReadFileTriangles(string path)
    {
        var result = new Dictionary<(int, int), int>();
        var pattern = new Regex(@"^tile_(-?\d+)_(-?\d+)_a\d+_[0-9a-f]+\.asset tris=(\d+)");
        foreach (var line in File.ReadAllLines(path))
        {
            var m = pattern.Match(line);
            if (m.Success) result[(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))] = int.Parse(m.Groups[3].Value);
        }

        return result;
    }

    private static Dictionary<(int, int), int> BinLiveTriangles(out int total)
    {
        var tri = NavMesh.CalculateTriangulation();
        var live = new Dictionary<(int, int), int>();
        for (var i = 0; i + 2 < tri.indices.Length; i += 3)
        {
            var c = (tri.vertices[tri.indices[i]] + tri.vertices[tri.indices[i + 1]] + tri.vertices[tri.indices[i + 2]]) / 3f;
            var key = (Mathf.FloorToInt(c.x / TileSize), Mathf.FloorToInt(c.z / TileSize));
            live.TryGetValue(key, out var n);
            live[key] = n + 1;
        }

        total = tri.indices.Length / 3;
        return live;
    }

    private static string WalkableFraction((int x, int z) coord)
    {
        var hits = 0; var tested = 0;
        for (var ix = 0; ix < 5; ix++)
        for (var iz = 0; iz < 5; iz++)
        {
            var x = (coord.x + (ix + 0.5f) / 5f) * TileSize;
            var z = (coord.z + (iz + 0.5f) / 5f) * TileSize;
            if (!TryTerrainHeight(x, z, out var y)) continue;
            tested++;
            if (NavMesh.SamplePosition(new Vector3(x, y, z), out _, 2f, NavMesh.AllAreas)) hits++;
        }

        return hits + "/" + tested;
    }

    private static bool TryTerrainHeight(float x, float z, out float y)
    {
        y = 0f;
        foreach (var terrain in Terrain.activeTerrains)
        {
            if (terrain == null || terrain.terrainData == null) continue;
            var p = terrain.transform.position; var s = terrain.terrainData.size;
            if (x < p.x || z < p.z || x >= p.x + s.x || z >= p.z + s.z) continue;
            y = terrain.SampleHeight(new Vector3(x, 0f, z)) + p.y;
            return true;
        }

        return false;
    }

    private static (int, int) ParseCoord(string text)
    {
        var m = Regex.Matches(text, @"-?\d+");
        return (int.Parse(m[0].Value), int.Parse(m[1].Value));
    }
}
