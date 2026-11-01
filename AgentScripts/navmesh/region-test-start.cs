// Region rebake runtime test, step 1 (play mode, world already streaming). At open ground (9500, 7500) this creates a
// temporary layer-7 BoxCollider 4 x 2 x 4 m, records the NavMesh triangle count and a SamplePosition at its centre,
// subscribes once to StreamingNavMeshTileService.RegionRebakeCompleted (results are appended to the results file), and
// requests a Structure region rebake over the box bounds. Read with region-test-read.cs after ~5 s.
var resultsPath = System.IO.Path.Combine("artifacts", "navmesh-fix", "region-test-results.txt");
var statePath = System.IO.Path.Combine("artifacts", "navmesh-fix", "region-test-state.txt");
System.IO.Directory.CreateDirectory(System.IO.Path.Combine("artifacts", "navmesh-fix"));

var services = UnityEngine.Object.FindObjectsByType<Zombera.World.StreamingNavMeshTileService>(
    UnityEngine.FindObjectsInactive.Include, UnityEngine.FindObjectsSortMode.None);
Zombera.World.StreamingNavMeshTileService svc = null;
for (var i = 0; i < services.Length; i++)
    if (services[i] != null && services[i].IsDrivingRuntimeNavMesh) { svc = services[i]; break; }
if (svc == null) return "no StreamingNavMeshTileService is driving the runtime NavMesh";
if (!UnityEngine.Application.isPlaying) return "not in play mode";

// One observer for the whole test. Appended per completed id, so the read steps can prove Succeeded rather than infer it.
svc.RegionRebakeCompleted += r => System.IO.File.AppendAllText(resultsPath,
    "result|" + r.RequestId + "|" + r.Status + "|" + r.PromotedToFullTile + "|" + r.ElapsedMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "|" +
    (r.FailureReason ?? "") + "\n");

var existing = UnityEngine.GameObject.Find("~RegionRebakeTestBox");
if (existing != null) UnityEngine.Object.DestroyImmediate(existing);

UnityEngine.AI.NavMeshHit ground;
if (!UnityEngine.AI.NavMesh.SamplePosition(new UnityEngine.Vector3(9500f, 200f, 7500f), out ground, 400f,
        UnityEngine.AI.NavMesh.AllAreas)) return "no NavMesh near (9500, 7500)";

var box = new UnityEngine.GameObject("~RegionRebakeTestBox");
box.layer = Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer;
box.transform.position = new UnityEngine.Vector3(9500f, ground.position.y, 7500f);
var collider = box.AddComponent<UnityEngine.BoxCollider>();
collider.center = new UnityEngine.Vector3(0f, 1f, 0f);
collider.size = new UnityEngine.Vector3(4f, 2f, 4f);
UnityEngine.Physics.SyncTransforms();

var centre = new UnityEngine.Vector3(9500f, ground.position.y + 0.1f, 7500f);
var filter = new UnityEngine.AI.NavMeshQueryFilter { agentTypeID = svc.PrimaryAgentTypeId, areaMask = 1 };
// Far-tile coverage: 36 points across tile 9_7 (x 9000-10000, z 7000-8000), none near the box. A region update
// that drops the rest of the tile (the slot-3 failure) shows here as a falling count.
System.Func<int> farCoverage = () =>
{
    UnityEngine.Terrain farTerrain = null;
    foreach (var t in UnityEngine.Terrain.activeTerrains)
    {
        var tp = t.transform.position; var ts = t.terrainData.size;
        if (9500f >= tp.x && 9500f < tp.x + ts.x && 7500f >= tp.z && 7500f < tp.z + ts.z) { farTerrain = t; break; }
    }
    if (farTerrain == null) return -1;
    var n = 0;
    for (var xi = 0; xi < 6; xi++)
    for (var zi = 0; zi < 6; zi++)
    {
        var fx = 9080f + xi * 165f; var fz = 7080f + zi * 165f;
        var fy = farTerrain.SampleHeight(new UnityEngine.Vector3(fx, 0f, fz)) + farTerrain.transform.position.y;
        UnityEngine.AI.NavMeshHit farHit;
        if (UnityEngine.AI.NavMesh.SamplePosition(new UnityEngine.Vector3(fx, fy, fz), out farHit, 1.0f, filter)) n++;
    }
    return n;
};
var farBefore = farCoverage();
UnityEngine.AI.NavMeshHit walkableBefore;
var onMeshBefore = UnityEngine.AI.NavMesh.SamplePosition(centre, out walkableBefore, 3f, filter);
var trianglesBefore = UnityEngine.AI.NavMesh.CalculateTriangulation().indices.Length / 3;

// Cross-seam baseline: a region patch touching x = 10000 must not break this path (the seam links bridge it).
var seamStart = new UnityEngine.Vector3(9985f, ground.position.y + 0.1f, 7500f);
var seamEnd = new UnityEngine.Vector3(10015f, ground.position.y + 0.1f, 7500f);
var seamPath = new UnityEngine.AI.NavMeshPath();
var seamCalculated = UnityEngine.AI.NavMesh.CalculatePath(seamStart, seamEnd, filter, seamPath);
var seamBaseline = seamCalculated ? seamPath.status.ToString() : "NotCalculated";

// Explicit bounds, not collider.bounds: a collider's world bounds are not refreshed until the next physics sync.
var boxBounds = new UnityEngine.Bounds(
    new UnityEngine.Vector3(9500f, ground.position.y + 1f, 7500f),
    new UnityEngine.Vector3(4f, 2f, 4f));
var requestId = svc.RequestRegionRebake(boxBounds, Zombera.NavMeshRegions.NavMeshRegionReason.Structure);

var state = "phase=1\n" +
            "requestId=" + requestId + "\n" +
            "cx=" + centre.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
            "cy=" + centre.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
            "cz=" + centre.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
            "trianglesBefore=" + trianglesBefore + "\n" +
            "minTriangles=" + trianglesBefore + "\n" +
            "seamBaseline=" + seamBaseline + "\n" +
            "farBefore=" + farBefore + "\n";
System.IO.File.WriteAllText(statePath, state);
System.IO.File.AppendAllText(resultsPath,
    "start|centre=" + centre + "|onMeshBefore=" + onMeshBefore + "|triangles=" + trianglesBefore +
    "|seamBaseline=" + seamBaseline + "|farBefore=" + farBefore + "|requestId=" + requestId + "\n");

return "phase1 requestId=" + requestId + " centre=" + centre + " onMeshBefore=" + onMeshBefore +
       " triangles=" + trianglesBefore + " seamBaseline=" + seamBaseline + " farBefore=" + farBefore +
       (requestId < 0 ? " REQUEST REFUSED" : "");

