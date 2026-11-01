// Read-only, play mode: for every held tile, how much GENTLE terrain (smoothed steepness <= agent slope, not a terrain hole, above sea level)
// is off the NavMesh on a 50 m grid? And what are tile ( 10, 8)'s non-blocker bake sources, through the service's own source path?
// Writes artifacts/navmesh-fix/c5-sources-10-8.txt.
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

public static class C5GentleScan
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static string Run()
    {
        var service = Object.FindObjectsByType<StreamingNavMeshTileService>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .First(s => s != null && s.IsDrivingRuntimeNavMesh);
        var tiles = (IDictionary)typeof(StreamingNavMeshTileService).GetField("_tiles", Any).GetValue(service);
        var sb = new StringBuilder();
        var worst = new List<string>();
        foreach (DictionaryEntry kv in tiles)
        {
            var m = Regex.Matches(kv.Key.ToString(), @"-?\d+");
            int tx = int.Parse(m[0].Value), tz = int.Parse(m[1].Value);
            Scan(tx, tz, sb, worst);
        }

        sb.Insert(0, "gentle=smoothed<=45, solid, y>0. offList is world x,z,slope,y of off-mesh gentle points, capped\n");
        sb.AppendLine("--- sources (10,8)");
        DumpSources(service, sb,  10, 8);
        var root = Directory.GetParent(Application.dataPath).FullName;
        File.WriteAllText(Path.Combine(root, "artifacts", "navmesh-fix", "c5-sources-10-8.txt"), sb.ToString());
        return "ok";
    }

    private static void Scan(int tx, int tz, StringBuilder sb, List<string> worst)
    {
        int pts = 0, gentle = 0, on = 0, holes = 0, sea = 0;
        var off = new List<string>();
        for (var ix = 0; ix < 20; ix++)
        for (var iz = 0; iz < 20; iz++)
        {
            var x = tx * 1000f + 25f + ix * 50f; var z = tz * 1000f + 25f + iz * 50f;
            var t = Find(x, z);
            if (t == null) continue;
            pts++;
            var d = t.terrainData; var p = t.transform.position; var s = d.size;
            var y = t.SampleHeight(new Vector3(x, 0f, z)) + p.y;
            if (y <= 0f) { sea++; continue; }
            var hx = Mathf.Clamp(Mathf.RoundToInt((x - p.x) / s.x * (d.holesResolution - 1)), 0, d.holesResolution - 1);
            var hz = Mathf.Clamp(Mathf.RoundToInt((z - p.z) / s.z * (d.holesResolution - 1)), 0, d.holesResolution - 1);
            if (d.IsHole(hx, hz)) { holes++; continue; }
            var slope = d.GetSteepness((x - p.x) / s.x, (z - p.z) / s.z);
            if (slope > 45f) continue;
            gentle++;
            if (NavMesh.SamplePosition(new Vector3(x, y, z), out _, 2f, NavMesh.AllAreas)) { on++; continue; }
            if (off.Count < 12) off.Add(x + "," + z + "," + slope.ToString("F0") + "," + y.ToString("F0"));
        }

        sb.AppendLine("tile=(" + tx + "," + tz + ") pts=" + pts + " sea=" + sea + " holes=" + holes + " gentle=" + gentle + " gentleOn=" + on +
                      " gentleOff=" + (gentle - on) + " off=" + string.Join(" ", off));
    }

    private static void DumpSources(StreamingNavMeshTileService service, StringBuilder sb, int tx, int tz)
    {
        WorldTileCoordFor(service, tx, tz, out var coord);
        var method = typeof(StreamingNavMeshTileService).GetMethods(Any).FirstOrDefault(i => i.Name == "BuildNavMeshSources" && i.GetParameters().Length == 3);
        var terrain = Find(tx * 1000f + 500f, tz * 1000f + 500f);
        if (method == null || terrain == null || coord == null) { sb.AppendLine("cannot resolve sources"); return; }
        var p = terrain.transform.position; var sz = terrain.terrainData.size;
        var bounds = new Bounds(new Vector3(tx * 1000f + 500f, p.y + sz.y * 0.5f, tz * 1000f + 500f), new Vector3(1032f, 1608f, 1032f));
        var sources = method.Invoke(service, new[] { terrain, (object)bounds, coord }) as List<NavMeshBuildSource>;
        sb.AppendLine("count=" + (sources?.Count ?? -1));
        if (sources == null) return;
        foreach (var s in sources)
            sb.AppendLine("shape=" + s.shape + " area=" + s.area + " object=" + (s.sourceObject != null ? s.sourceObject.name : "none") +
                          " pos=" + (Vector3)s.transform.GetColumn(3) + " size=" + s.size +
                          (s.sourceObject is Mesh mesh ? " meshBounds=" + mesh.bounds + " verts=" + mesh.vertexCount : ""));
    }

    private static void WorldTileCoordFor(StreamingNavMeshTileService service, int tx, int tz, out object coord)
    {
        coord = null;
        var tiles = (IDictionary)typeof(StreamingNavMeshTileService).GetField("_tiles", Any).GetValue(service);
        foreach (DictionaryEntry kv in tiles)
        {
            var m = Regex.Matches(kv.Key.ToString(), @"-?\d+");
            if (int.Parse(m[0].Value) == tx && int.Parse(m[1].Value) == tz) coord = kv.Key;
        }
    }

    private static Terrain Find(float x, float z)
    {
        foreach (var t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null) continue;
            var p = t.transform.position; var s = t.terrainData.size;
            if (x >= p.x && z >= p.z && x < p.x + s.x && z < p.z + s.z) return t;
        }

        return null;
    }
}

