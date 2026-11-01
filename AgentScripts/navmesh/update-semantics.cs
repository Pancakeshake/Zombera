// Engine-behaviour experiment for the region-rebake design (edit mode, synthetic sources, ~1 s, touches no scene or asset).
// Builds a 300 x 300 m floor (Box source) far from the world at (50000, 0, 50000) with the live bake settings, then asks:
//   A) UpdateNavMeshData with a SMALL localBounds: does NavMesh outside those bounds survive?
//   B) Object.Instantiate(NavMeshData): does the copy carry the geometry?
//   C) UpdateNavMeshData with the FULL bounds plus a 4 m area-1 obstacle box: far points survive, obstacle centre off-mesh?
// Every NavMeshData it registers is removed and destroyed before returning.
if (UnityEditor.EditorApplication.isPlaying) return "refused: playing";
var origin = new UnityEngine.Vector3(50000f, 0f, 50000f);
var settings = UnityEngine.AI.NavMesh.GetSettingsByID(0);
settings.overrideVoxelSize = true; settings.voxelSize = 0.35f; settings.overrideTileSize = true; settings.tileSize = 256;
settings.agentSlope = 45f; settings.agentClimb = 0.75f; settings.minRegionArea = 2f;
var floor = new UnityEngine.AI.NavMeshBuildSource { shape = UnityEngine.AI.NavMeshBuildSourceShape.Box, size = new UnityEngine.Vector3(300f, 1f, 300f),
    transform = UnityEngine.Matrix4x4.TRS(origin + new UnityEngine.Vector3(0f, -0.5f, 0f), UnityEngine.Quaternion.identity, UnityEngine.Vector3.one), area = 0 };
var obstacle = new UnityEngine.AI.NavMeshBuildSource { shape = UnityEngine.AI.NavMeshBuildSourceShape.Box, size = new UnityEngine.Vector3(4f, 2f, 4f),
    transform = UnityEngine.Matrix4x4.TRS(origin + new UnityEngine.Vector3(0f, 1f, 0f), UnityEngine.Quaternion.identity, UnityEngine.Vector3.one), area = 1 };
var floorOnly = new System.Collections.Generic.List<UnityEngine.AI.NavMeshBuildSource> { floor };
var withObstacle = new System.Collections.Generic.List<UnityEngine.AI.NavMeshBuildSource> { floor, obstacle };
var full = new UnityEngine.Bounds(origin, new UnityEngine.Vector3(320f, 40f, 320f));
var small = new UnityEngine.Bounds(origin, new UnityEngine.Vector3(12f, 40f, 12f));
var filter = new UnityEngine.AI.NavMeshQueryFilter { areaMask = 1, agentTypeID = 0 };
System.Func<UnityEngine.Vector3, bool> on = p => { UnityEngine.AI.NavMeshHit h; return UnityEngine.AI.NavMesh.SamplePosition(p, out h, 0.5f, filter); };
var far = origin + new UnityEngine.Vector3(100f, 0f, 100f);
var centre = origin;
var sb = new System.Text.StringBuilder();
System.Func<string> tri = () => (UnityEngine.AI.NavMesh.CalculateTriangulation().indices.Length / 3).ToString();
var baselineTris = tri();
sb.Append("baselineTris=" + baselineTris);
UnityEngine.AI.NavMeshData dataA = null, dataB = null, copy = null;
var instA = new UnityEngine.AI.NavMeshDataInstance(); var instB = instA; var instC = instA;
try
{

// A) small-bounds update on a fully built data
dataA = UnityEngine.AI.NavMeshBuilder.BuildNavMeshData(settings, floorOnly, full, UnityEngine.Vector3.zero, UnityEngine.Quaternion.identity);
instA = UnityEngine.AI.NavMesh.AddNavMeshData(dataA);
sb.Append(" | A built: tris=" + tri() + " far=" + on(far) + " centre=" + on(centre));
var sw = System.Diagnostics.Stopwatch.StartNew();
UnityEngine.AI.NavMeshBuilder.UpdateNavMeshData(dataA, settings, withObstacle, small);
sb.Append(" | A after small update (" + sw.ElapsedMilliseconds + " ms): tris=" + tri() + " far=" + on(far) + " centre=" + on(centre));

UnityEngine.AI.NavMesh.RemoveNavMeshData(instA); // isolate: each step reads only its own data
// B) Instantiate copy of a fully built data
dataB = UnityEngine.AI.NavMeshBuilder.BuildNavMeshData(settings, floorOnly, full, UnityEngine.Vector3.zero, UnityEngine.Quaternion.identity);
copy = UnityEngine.Object.Instantiate(dataB);
instB = UnityEngine.AI.NavMesh.AddNavMeshData(copy);
sb.Append(" | B copy registered: tris=" + tri() + " far=" + on(far) + " centre=" + on(centre));

UnityEngine.AI.NavMesh.RemoveNavMeshData(instB);
// C) full-bounds update with the obstacle
instC = UnityEngine.AI.NavMesh.AddNavMeshData(dataB);
sw.Restart();
UnityEngine.AI.NavMeshBuilder.UpdateNavMeshData(dataB, settings, withObstacle, full);
sb.Append(" | C after full update (" + sw.ElapsedMilliseconds + " ms): tris=" + tri() + " far=" + on(far) + " centre=" + on(centre) +
          " edge3m=" + on(origin + new UnityEngine.Vector3(3.5f, 0f, 0f)));

}
catch (System.Exception e) { sb.Append(" | EXCEPTION " + e.GetType().Name + ": " + e.Message); }
finally
{
    // RemoveNavMeshData is a no-op on an instance that was never added or is already removed.
    UnityEngine.AI.NavMesh.RemoveNavMeshData(instA); UnityEngine.AI.NavMesh.RemoveNavMeshData(instB); UnityEngine.AI.NavMesh.RemoveNavMeshData(instC);
    if (dataA != null) UnityEngine.Object.DestroyImmediate(dataA);
    if (dataB != null) UnityEngine.Object.DestroyImmediate(dataB);
    if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
}
var cleanupTris = tri();
sb.Append(" | cleanupTris=" + cleanupTris + " unchanged=" + (cleanupTris == baselineTris));
var outPath = System.IO.Path.Combine("artifacts", "navmesh-fix", "update-semantics.txt");
System.IO.File.WriteAllText(outPath, sb.ToString());
return sb.ToString();
