// Read-only, play mode: on tiles with low walkable fractions, what is each 5x5 terrain point: height, slope, on mesh, how far
// to the nearest mesh, what is overhead? Writes artifacts/navmesh-fix/c5-offmesh-points.txt.
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.AI;

public static class C5OffMeshPoints
{
    private static readonly (int x, int z)[] Tiles = { (7, 6), (7, 7), (7, 5), (8, 6), (9, 5), (11, 10) };

    public static string Run()
    {
        var sb = new StringBuilder();
        var slopeLimit = NavMesh.GetSettingsByIndex(0).agentSlope;
        sb.AppendLine("agentSlope=" + slopeLimit + " agentClimb=" + NavMesh.GetSettingsByIndex(0).agentClimb);
        foreach (var tile in Tiles)
            for (var ix = 0; ix < 5; ix++)
            for (var iz = 0; iz < 5; iz++)
            {
                var x = (tile.x + (ix + 0.5f) / 5f) * 1000f;
                var z = (tile.z + (iz + 0.5f) / 5f) * 1000f;
                var terrain = FindTerrain(x, z);
                if (terrain == null) { sb.AppendLine(tile + " no terrain at " + x + "," + z); continue; }
                var y = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
                var p = terrain.transform.position; var s = terrain.terrainData.size;
                var slope = terrain.terrainData.GetSteepness((x - p.x) / s.x, (z - p.z) / s.z);
                var on = NavMesh.SamplePosition(new Vector3(x, y, z), out _, 2f, NavMesh.AllAreas);
                var near = NavMesh.SamplePosition(new Vector3(x, y, z), out var hit, 60f, NavMesh.AllAreas);
                var layer = Physics.Raycast(new Vector3(x, y + 200f, z), Vector3.down, out var ray, 400f) ? ray.collider.name + "@" + ray.point.y.ToString("F1") : "none";
                sb.AppendLine(tile + " pt=" + x + "," + z + " y=" + y.ToString("F1") + " slope=" + slope.ToString("F0") + " on=" + on +
                              " nearest=" + (near ? Vector3.Distance(hit.position, new Vector3(x, y, z)).ToString("F1") : ">60") + " top=" + layer);
            }

        var root = Directory.GetParent(Application.dataPath).FullName;
        File.WriteAllText(Path.Combine(root, "artifacts", "navmesh-fix", "c5-offmesh-points.txt"), sb.ToString());
        return "ok";
    }

    private static Terrain FindTerrain(float x, float z)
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
