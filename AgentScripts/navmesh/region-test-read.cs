// Region rebake runtime test, step 2 (run after ~5 s; re-run it after each "phase N ..." reply). Reads the state written
// by region-test-start.cs and walks the test forward:
//   phase 1 -> request 1 Succeeded, centre NOT walkable (Not Walkable area), a point 10 m away still walkable, then the
//              temporary box is destroyed and the same bounds are requested again.
//   phase 2 -> request 2 Succeeded and the centre is walkable again; then a region patch touching the x = 10000 tile
//              edge is requested (seam re-plan path).
//   phase 3 -> request 3 Succeeded and a cross-seam CalculatePath is still PathComplete.
// Every step appends to artifacts/navmesh-fix/region-test-results.txt; the final line is FINAL|PASS or FINAL|FAIL.
var resultsPath = System.IO.Path.Combine("artifacts", "navmesh-fix", "region-test-results.txt");
var statePath = System.IO.Path.Combine("artifacts", "navmesh-fix", "region-test-state.txt");
if (!System.IO.File.Exists(statePath)) return "run region-test-start.cs first";
if (!System.IO.File.Exists(resultsPath)) return "no results file; re-run region-test-start.cs";

var state = new System.Collections.Generic.Dictionary<string, string>();
foreach (var line in System.IO.File.ReadAllLines(statePath))
{
    var split = line.Split(new[] { '=' }, 2);
    if (split.Length == 2) state[split[0]] = split[1];
}

var services = UnityEngine.Object.FindObjectsByType<Zombera.World.StreamingNavMeshTileService>(
    UnityEngine.FindObjectsInactive.Include, UnityEngine.FindObjectsSortMode.None);
Zombera.World.StreamingNavMeshTileService svc = null;
for (var i = 0; i < services.Length; i++)
    if (services[i] != null && services[i].IsDrivingRuntimeNavMesh) { svc = services[i]; break; }
if (svc == null) return "no driving StreamingNavMeshTileService";

var phase = int.Parse(state["phase"]);
var requestId = int.Parse(state["requestId"]);
var cx = float.Parse(state["cx"], System.Globalization.CultureInfo.InvariantCulture);
var cy = float.Parse(state["cy"], System.Globalization.CultureInfo.InvariantCulture);
var cz = float.Parse(state["cz"], System.Globalization.CultureInfo.InvariantCulture);
var minTriangles = int.Parse(state["minTriangles"]);
var seamBaseline = state.ContainsKey("seamBaseline") ? state["seamBaseline"] : "?";

if (phase >= 4) return "already finished; see " + resultsPath;

// The status of the request this phase is waiting for. The observer in region-test-start.cs appends it.
string status = null, promoted = "?", failure = "";
foreach (var line in System.IO.File.ReadAllLines(resultsPath))
{
    if (!line.StartsWith("result|" + requestId + "|")) continue;
    var parts = line.Split('|');
    if (parts.Length < 6) continue;
    status = parts[2];
    promoted = parts[3];
    failure = parts[5];
}

if (status == null)
    return "phase " + phase + " waiting for request " + requestId + " (pending=" + svc.IsRegionRebakePending(requestId) + ")";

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
var farBefore = state.ContainsKey("farBefore") ? int.Parse(state["farBefore"]) : -1;
var farNow = farCoverage();
var farOk = farBefore > 0 && farNow >= farBefore - 1;
var centre = new UnityEngine.Vector3(cx, cy, cz);
UnityEngine.AI.NavMeshHit centreHit;
// 0.5 m, not 3 m: a 4 m box cuts a hole only ~2.35 m from centre to edge (half-extent + agent radius 0.35), so a
// 3 m sample finds the hole's rim and reads "walkable" even when the box IS excluded. Measured in update-semantics.
var centreWalkable = UnityEngine.AI.NavMesh.SamplePosition(centre, out centreHit, 0.5f, filter);
UnityEngine.AI.NavMeshHit anyHit;
var anyFound = UnityEngine.AI.NavMesh.SamplePosition(centre, out anyHit, 3f, UnityEngine.AI.NavMesh.AllAreas);
var centreNotWalkableArea = anyFound && ((anyHit.mask & 2) != 0);
var triangles = UnityEngine.AI.NavMesh.CalculateTriangulation().indices.Length / 3;
if (triangles < minTriangles) minTriangles = triangles;

if (phase == 1)
{
    UnityEngine.AI.NavMeshHit awayHit;
    var away = new UnityEngine.Vector3(cx + 10f, cy, cz);
    var awayWalkable = UnityEngine.AI.NavMesh.SamplePosition(away, out awayHit, 3f, filter);
    // An area-1 (Not Walkable) blocker generates NO polygons, so there is no "not walkable" hit to require; the
    // exclusion shows as the centre being off-mesh. centreNotWalkableArea stays in the line as a diagnostic only.
    var ok = status == "Succeeded" && !centreWalkable && awayWalkable && triangles > 0 && farOk;

    System.IO.File.AppendAllText(resultsPath,
        "phase1|status=" + status + "|promoted=" + promoted + "|centreWalkable=" + centreWalkable +
        "|centreNotWalkableArea=" + centreNotWalkableArea + "|anyMask=" + (anyFound ? anyHit.mask.ToString() : "none") +
        "|awayWalkable=" + awayWalkable + "|triangles=" + triangles + "|far=" + farNow + "/" + farBefore + "|ok=" + ok + "\n");
    if (!ok) System.IO.File.AppendAllText(resultsPath, "FINAL|FAIL|phase1 request1=" + status + " failure=" + failure + "\n");

    var boxGo = UnityEngine.GameObject.Find("~RegionRebakeTestBox");
    if (boxGo != null) UnityEngine.Object.Destroy(boxGo);

    var boxBounds = new UnityEngine.Bounds(new UnityEngine.Vector3(cx, cy + 1f, cz), new UnityEngine.Vector3(4f, 2f, 4f));
    var removalId = svc.RequestRegionRebake(boxBounds, Zombera.NavMeshRegions.NavMeshRegionReason.Structure);

    System.IO.File.WriteAllText(statePath,
        "phase=2\nrequestId=" + removalId + "\ncx=" + cx.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\ncy=" + cy.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
        "cz=" + cz.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\nminTriangles=" + minTriangles + "\nseamBaseline=" + seamBaseline + "\nfarBefore=" + farBefore +
        "\np1ok=" + ok + "\n");
    return "phase1 ok=" + ok + " (request1=" + status + ", centreWalkable=" + centreWalkable +
           ", notWalkableArea=" + centreNotWalkableArea + ", awayWalkable=" + awayWalkable + ", triangles=" + triangles + ", far=" + farNow + "/" + farBefore +
           "); box destroyed, removal request=" + removalId;
}

if (phase == 2)
{
    var p1ok = state.ContainsKey("p1ok") && state["p1ok"] == "True";
    var ok = status == "Succeeded" && centreWalkable && triangles > 0 && farOk;

    // A patch that comes within the seam distance of the x = 10000 tile edge: its completion must re-plan that edge.
    var seamBounds = new UnityEngine.Bounds(new UnityEngine.Vector3(9995f, cy + 1f, 7500f), new UnityEngine.Vector3(8f, 4f, 8f));
    var pathBefore = new UnityEngine.AI.NavMeshPath();
    var seamStart = new UnityEngine.Vector3(9985f, cy, 7500f);
    var seamEnd = new UnityEngine.Vector3(10015f, cy, 7500f);
    var beforeCalculated = UnityEngine.AI.NavMesh.CalculatePath(seamStart, seamEnd, filter, pathBefore);
    var seamBefore = beforeCalculated ? pathBefore.status.ToString() : "NotCalculated";
    var seamId = svc.RequestRegionRebake(seamBounds, Zombera.NavMeshRegions.NavMeshRegionReason.Other);

    System.IO.File.AppendAllText(resultsPath,
        "phase2|status=" + status + "|centreWalkable=" + centreWalkable + "|triangles=" + triangles + "|far=" + farNow + "/" + farBefore +
        "|seamBefore=" + seamBefore + "|seamRequest=" + seamId + "|ok=" + ok + "\n");
    if (!ok) System.IO.File.AppendAllText(resultsPath, "FINAL|FAIL|phase2 request2=" + status + " centreWalkable=" + centreWalkable + "\n");

    System.IO.File.WriteAllText(statePath,
        "phase=3\nrequestId=" + seamId + "\ncx=" + cx.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\ncy=" + cy.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
        "cz=" + cz.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\nminTriangles=" + minTriangles + "\nseamBaseline=" + seamBaseline + "\nfarBefore=" + farBefore +
        "\np1ok=" + p1ok + "\np2ok=" + ok + "\nseamBefore=" + seamBefore + "\n");
    return "phase2 ok=" + ok + " (request2=" + status + ", centreWalkable=" + centreWalkable +
           ", triangles=" + triangles + ", seamBefore=" + seamBefore + "); seam request=" + seamId;
}

// phase 3: the seam patch has completed.
var p1 = state.ContainsKey("p1ok") && state["p1ok"] == "True";
var p2 = state.ContainsKey("p2ok") && state["p2ok"] == "True";
var seamBeforeRecorded = state.ContainsKey("seamBefore") ? state["seamBefore"] : "?";
var pathAfter = new UnityEngine.AI.NavMeshPath();
var seamStartAfter = new UnityEngine.Vector3(9985f, cy, 7500f);
var seamEndAfter = new UnityEngine.Vector3(10015f, cy, 7500f);
var afterCalculated = UnityEngine.AI.NavMesh.CalculatePath(seamStartAfter, seamEndAfter, filter, pathAfter);
var seamAfter = afterCalculated ? pathAfter.status.ToString() : "NotCalculated";
var seamOk = seamAfter == "PathComplete";
var pass = p1 && p2 && status == "Succeeded" && seamOk && minTriangles > 0 && farOk;

System.IO.File.AppendAllText(resultsPath,
    "phase3|status=" + status + "|seamBefore=" + seamBeforeRecorded + "|seamAfter=" + seamAfter +
    "|minTriangles=" + minTriangles + "|far=" + farNow + "/" + farBefore + "|p1=" + p1 + "|p2=" + p2 + "|pass=" + pass + "\n");
System.IO.File.AppendAllText(resultsPath,
    (pass ? "FINAL|PASS" : "FINAL|FAIL") + "|phase1=" + p1 + "|removal=" + p2 + "|seamRequest=" + status +
    "|seamAfter=" + seamAfter + "|minTriangles=" + minTriangles + "\n");

System.IO.File.WriteAllText(statePath,
    "phase=4\nrequestId=" + requestId + "\ncx=" + cx.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\ncy=" + cy.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n" +
    "cz=" + cz.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\nminTriangles=" + minTriangles + "\nseamBaseline=" + seamBaseline + "\nfarBefore=" + farBefore +
    "\np1ok=" + p1 + "\np2ok=" + p2 + "\nseamBefore=" + seamBeforeRecorded + "\nseamAfter=" + seamAfter + "\n");
return "phase3 " + (pass ? "PASS" : "FAIL") + " (seamBefore=" + seamBeforeRecorded + ", seamAfter=" + seamAfter +
       ", minTriangles=" + minTriangles + ", far=" + farNow + "/" + farBefore + "); results=" + resultsPath;

