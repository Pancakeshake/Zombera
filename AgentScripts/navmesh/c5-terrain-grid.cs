// Read-only: dump every terrain's height and steepness on a 50 m grid (x,z,y,slope), so old and new tile files can be compared offline with the
// ground in the open scene. Writes artifacts/navmesh-fix/terrain-grid-<scene>.csv.
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class C5TerrainGrid
{
    public static string Run()
    {
        var sb = new StringBuilder("x,z,y,slope\n");
        var terrains = 0; var points = 0;
        foreach (var t in Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (t == null || t.terrainData == null) continue;
            terrains++;
            var d = t.terrainData; var p = t.transform.position; var s = d.size;
            for (var x = Mathf.Ceil((p.x - 25f) / 50f) * 50f + 25f; x < p.x + s.x; x += 50f)
            for (var z = Mathf.Ceil((p.z - 25f) / 50f) * 50f + 25f; z < p.z + s.z; z += 50f)
            {
                var y = d.GetInterpolatedHeight((x - p.x) / s.x, (z - p.z) / s.z) + p.y;
                var slope = d.GetSteepness((x - p.x) / s.x, (z - p.z) / s.z);
                sb.Append(x).Append(',').Append(z).Append(',').Append(y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(slope.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                points++;
            }
        }

        var root = Directory.GetParent(Application.dataPath).FullName;
        var name = SceneManager.GetActiveScene().name;
        File.WriteAllText(Path.Combine(root, "artifacts", "navmesh-fix", "terrain-grid-" + name + ".csv"), sb.ToString());
        return "scene=" + name + " terrains=" + terrains + " points=" + points;
    }
}
