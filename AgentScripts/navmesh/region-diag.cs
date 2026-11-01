// Bounded diagnostic (~2,500 SamplePosition calls, a few ms): where is NavMesh missing around the region-test box at (9500, 7500)?
// Prints a 50 x 50 grid at 4 m (±100 m) as rows of '#' (on-mesh within 1 m vertically of the terrain), '.' (no mesh), 'X' (box).
var filter = new UnityEngine.AI.NavMeshQueryFilter { areaMask = UnityEngine.AI.NavMesh.AllAreas, agentTypeID = 0 };
UnityEngine.Terrain terrain = null;
foreach (var t in UnityEngine.Terrain.activeTerrains)
{
    var p = t.transform.position; var s = t.terrainData.size;
    if (9500f >= p.x && 9500f < p.x + s.x && 7500f >= p.z && 7500f < p.z + s.z) { terrain = t; break; }
}
if (terrain == null) return "no terrain at 9500,7500";
var sb = new System.Text.StringBuilder();
var missing = 0;
for (var zi = 24; zi >= -25; zi--)
{
    for (var xi = -25; xi < 25; xi++)
    {
        var x = 9500f + xi * 4f; var z = 7500f + zi * 4f;
        var y = terrain.SampleHeight(new UnityEngine.Vector3(x, 0f, z)) + terrain.transform.position.y;
        UnityEngine.AI.NavMeshHit hit;
        var on = UnityEngine.AI.NavMesh.SamplePosition(new UnityEngine.Vector3(x, y, z), out hit, 1.0f, filter);
        if (System.Math.Abs(xi) == 0 && System.Math.Abs(zi) == 0) sb.Append('X');
        else sb.Append(on ? '#' : '.');
        if (!on) missing++;
    }
    sb.Append('\n');
}
var outPath = System.IO.Path.Combine("artifacts", "navmesh-fix", "region-diag.txt");
System.IO.File.WriteAllText(outPath, sb.ToString());
return "missing=" + missing + "/2500 written " + outPath;
