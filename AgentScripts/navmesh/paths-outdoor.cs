// Tiny bounded path check (24 CalculatePath calls, a few ms): from open ground inside one tile, 8 directions x 32/64/128 m,
// plus 4 explicit cross-seam pairs. Isolates "tiles are not connected" from "the spawn is inside a closed house".
// Passed to scripts\Run-UnityJob.ps1 -EvalFile while in play mode.
var sb = new System.Text.StringBuilder();
var filter = new UnityEngine.AI.NavMeshQueryFilter { areaMask = UnityEngine.AI.NavMesh.AllAreas, agentTypeID = 0 };
var path = new UnityEngine.AI.NavMeshPath();
var corners = new UnityEngine.Vector3[64];
System.Func<UnityEngine.Vector3, UnityEngine.Vector3, string> test = (a, b) =>
{
    UnityEngine.AI.NavMeshHit ha, hb;
    if (!UnityEngine.AI.NavMesh.SamplePosition(a + UnityEngine.Vector3.up * 2f, out ha, 15f, filter)) return "noStart";
    if (!UnityEngine.AI.NavMesh.SamplePosition(b + UnityEngine.Vector3.up * 2f, out hb, 15f, filter)) return "noEnd";
    UnityEngine.AI.NavMesh.CalculatePath(ha.position, hb.position, filter, path);
    var n = path.GetCornersNonAlloc(corners);
    var len = 0f; for (var i = 1; i < n; i++) len += UnityEngine.Vector3.Distance(corners[i - 1], corners[i]);
    var end = n > 0 ? corners[n - 1] : ha.position;
    return path.status + " len=" + len.ToString("F1") + " straight=" + UnityEngine.Vector3.Distance(ha.position, hb.position).ToString("F1") + " c=" + n + " end=(" + end.x.ToString("F1") + "," + end.z.ToString("F1") + ")";
};
System.Func<float, float, UnityEngine.Vector3> ground = (x, z) =>
{
    foreach (var t in UnityEngine.Terrain.activeTerrains)
    {
        var p = t.transform.position; var s = t.terrainData.size;
        if (x >= p.x && x < p.x + s.x && z >= p.z && z < p.z + s.z) return new UnityEngine.Vector3(x, t.SampleHeight(new UnityEngine.Vector3(x, 0, z)) + p.y, z);
    }
    return new UnityEngine.Vector3(x, 0, z);
};
var origin = ground(9500f, 7500f);
sb.Append("origin=" + origin + "\n");
for (var d = 0; d < 8; d++)
foreach (var r in new[] { 32f, 64f, 128f })
{
    var ang = d * 45f * UnityEngine.Mathf.Deg2Rad;
    var b = ground(origin.x + UnityEngine.Mathf.Sin(ang) * r, origin.z + UnityEngine.Mathf.Cos(ang) * r);
    sb.Append("ring " + (d * 45) + " " + r + ": " + test(origin, b) + "\n");
}
sb.Append("seam x=10000 z=7500: " + test(ground(9990f, 7500f), ground(10010f, 7500f)) + "\n");
sb.Append("seam x=9000 z=7500: " + test(ground(8990f, 7500f), ground(9010f, 7500f)) + "\n");
sb.Append("seam z=8000 x=9500: " + test(ground(9500f, 7990f), ground(9500f, 8010f)) + "\n");
sb.Append("seam z=7000 x=9500: " + test(ground(9500f, 6990f), ground(9500f, 7010f)) + "\n");
return sb.ToString();
