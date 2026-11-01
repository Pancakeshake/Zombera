// Read-only, play mode: at gentle off-mesh points, is the nearest NavMesh straight above/below (terrain differs from the bake) or off to the side
// (ground truly has no mesh)? Writes artifacts/navmesh-fix/c5-gentle-delta.txt.
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.AI;

public static class C5GentleDelta
{
    public static string Run()
    {
        var sb = new StringBuilder();
        foreach (var c in new[] { new Vector2Int(7, 7), new Vector2Int(8, 8), new Vector2Int(7, 6), new Vector2Int(7, 8), new Vector2Int(9, 8), new Vector2Int(9, 9) })
            Scan(c.x, c.y, sb);
        var root = Directory.GetParent(Application.dataPath).FullName;
        File.WriteAllText(Path.Combine(root, "artifacts", "navmesh-fix", "c5-gentle-delta.txt"), sb.ToString());
        return "ok";
    }

    private static void Scan(int tx, int tz, StringBuilder sb)
    {
        int off = 0, none = 0, vertical = 0, side = 0, shown = 0;
        var d2 = new StringBuilder();
        for (var ix = 0; ix < 20; ix++)
        for (var iz = 0; iz < 20; iz++)
        {
            var x = tx * 1000f + 25f + ix * 50f; var z = tz * 1000f + 25f + iz * 50f;
            var t = Find(x, z);
            if (t == null) continue;
            var d = t.terrainData; var p = t.transform.position; var s = d.size;
            var y = t.SampleHeight(new Vector3(x, 0f, z)) + p.y;
            if (y <= 0f || d.GetSteepness((x - p.x) / s.x, (z - p.z) / s.z) > 45f) continue;
            var q = new Vector3(x, y, z);
            if (NavMesh.SamplePosition(q, out _, 2f, NavMesh.AllAreas)) continue;
            off++;
            if (!NavMesh.SamplePosition(q, out var hit, 200f, NavMesh.AllAreas)) { none++; continue; }
            var dy = hit.position.y - y;
            var dxz = new Vector2(hit.position.x - x, hit.position.z - z).magnitude;
            if (dxz < 3f) vertical++; else side++;
            if (shown++ < 10) d2.Append(" [" + x + "," + z + " dy=" + dy.ToString("F1") + " dxz=" + dxz.ToString("F1") + "]");
        }

        sb.AppendLine("tile=(" + tx + "," + tz + ") off=" + off + " noneIn200=" + none + " verticalOnly=" + vertical + " sideways=" + side + d2);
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
