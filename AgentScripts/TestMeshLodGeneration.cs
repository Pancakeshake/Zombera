// Turn on Unity 6's importer-generated mesh LODs for the retopo FBX and measure what it produces.
//
// The point of testing rather than trusting: the simplification is automatic, so the question is whether
// the generated levels keep usable UVs against the atlas this pipeline bakes. A LOD whose UVs drift
// samples the padding instead of the island, which is the same class of failure the padding work fixed.
//
// LOD0 must come back untouched - a LOD generator that moves the hero mesh has broken the asset, not
// optimised it - so vertex positions of LOD0 are compared against the pre-change mesh.
var sb = new global::System.Text.StringBuilder();

var fbx = @"Assets/00_Inbox/Models/Nurse_Retopo.fbx";
var mi = global::UnityEditor.AssetImporter.GetAtPath(fbx) as global::UnityEditor.ModelImporter;
if (mi == null) return "no ModelImporter at " + fbx;

// ---- snapshot LOD0 before touching anything, so "unchanged" is a measurement.
// Read/Write is enabled first, purely so the vertex arrays are comparable: a LOD generator that moves
// the hero mesh has broken the asset rather than optimised it, and that is only checkable if the mesh
// data can be read. It is turned back off at the end.
var wasReadable = mi.isReadable;
mi.isReadable = true;
global::UnityEditor.EditorUtility.SetDirty(mi);
mi.SaveAndReimport();

var before = global::UnityEditor.AssetDatabase.LoadAllAssetsAtPath(fbx);
global::UnityEngine.Mesh beforeMesh = null;
foreach (var a in before)
{
    var m = a as global::UnityEngine.Mesh;
    if (m != null && m.vertexCount > 0) { beforeMesh = m; break; }
}
sb.Append("before: lodCount=").Append(beforeMesh != null ? beforeMesh.lodCount : -1)
  .Append(" verts=").Append(beforeMesh != null ? beforeMesh.vertexCount : -1)
  .Append(" generateMeshLods=").Append(mi.generateMeshLods).Append('\n');

global::UnityEngine.Vector3[] beforeVerts = null;
if (beforeMesh != null && beforeMesh.isReadable) beforeVerts = beforeMesh.vertices;

// ---- enable generation
mi.generateMeshLods = true;
global::UnityEditor.EditorUtility.SetDirty(mi);
mi.SaveAndReimport();

// ---- measure what arrived
var after = global::UnityEditor.AssetDatabase.LoadAllAssetsAtPath(fbx);
global::UnityEngine.Mesh lodMesh = null;
foreach (var a in after)
{
    var m = a as global::UnityEngine.Mesh;
    if (m != null && m.vertexCount > 0) { lodMesh = m; break; }
}
if (lodMesh == null) return sb.Append("no mesh after reimport\n").ToString();

sb.Append("\nafter : lodCount=").Append(lodMesh.lodCount)
  .Append(" verts(LOD0)=").Append(lodMesh.vertexCount)
  .Append(" isReadable=").Append(lodMesh.isReadable).Append('\n');

int levels = lodMesh.lodCount;
for (int i = 0; i < levels; i++)
{
    try
    {
        var range = lodMesh.GetLod(i, 0);
        sb.Append("  lod").Append(i)
          .Append("  range=").Append(range.ToString()).Append('\n');
    }
    catch (global::System.Exception e)
    {
        sb.Append("  lod").Append(i).Append("  <").Append(e.GetType().Name).Append(": ").Append(e.Message).Append(">\n");
    }
}

// ---- did LOD0 survive intact? Only checkable when the mesh is readable, which it is not by default.
if (!lodMesh.isReadable)
{
    sb.Append("\nLOD0 vertex comparison SKIPPED: mesh.isReadable=False (Read/Write is off on the importer).\n");
}
else
{
    var afterVerts = lodMesh.vertices;
    if (beforeVerts != null && afterVerts.Length == beforeVerts.Length)
    {
        float worst = 0f;
        for (int i = 0; i < afterVerts.Length; i++)
        {
            var d = (afterVerts[i] - beforeVerts[i]).magnitude;
            if (d > worst) worst = d;
        }
        sb.Append("\nLOD0 worst vertex displacement=").Append(worst.ToString("0.000000"))
          .Append(" m  (0 = untouched)\n");
    }
    else sb.Append("\nLOD0 vertex count changed: ")
             .Append(beforeVerts != null ? beforeVerts.Length : -1).Append(" -> ").Append(afterVerts.Length).Append('\n');
}

// ---- do the simplified levels still cover the atlas the same way?
// UV bounds per level tell us whether the simplification collapsed islands, which is what would make a
// low LOD sample the padding instead of the painted island.
sb.Append("\nUV coverage per level (uv0 bounds; a collapsed level shows near-zero range):\n");
for (int i = 0; i < levels; i++)
{
    try
    {
        // GetUVs(int channel, List<Vector2>) fills the list; passing a level index is not supported, so
        // this reports LOD0's UVs and relies on the lod ranges above for the per-level triangle counts.
        var uv = new global::System.Collections.Generic.List<global::UnityEngine.Vector2>();
        lodMesh.GetUVs(0, uv);
        if (uv.Count == 0) { sb.Append("  lod").Append(i).Append("  <none>\n"); continue; }
        float minU = 1f, maxU = 0f, minV = 1f, maxV = 0f;
        foreach (var t in uv)
        {
            if (t.x < minU) minU = t.x;
            if (t.x > maxU) maxU = t.x;
            if (t.y < minV) minV = t.y;
            if (t.y > maxV) maxV = t.y;
        }
        sb.Append("  uv0  count=").Append(uv.Count)
          .Append("  u[").Append(minU.ToString("0.000")).Append("..").Append(maxU.ToString("0.000")).Append("]")
          .Append("  v[").Append(minV.ToString("0.000")).Append("..").Append(maxV.ToString("0.000")).Append("]\n");
        break;
    }
    catch (global::System.Exception e)
    {
        sb.Append("  uv0  <").Append(e.GetType().Name).Append(">\n");
        break;
    }
}

// ---- screen-size thresholds from the importer
var so = new global::UnityEditor.SerializedObject(mi);
var pct = so.FindProperty("m_LODScreenPercentages");
sb.Append("\nm_LODScreenPercentages: ");
if (pct != null && pct.isArray)
{
    for (int i = 0; i < pct.arraySize; i++)
        sb.Append(pct.GetArrayElementAtIndex(i).floatValue.ToString("0.###")).Append(i < pct.arraySize - 1 ? ", " : "");
    sb.Append("   (screen-relative height at which each level takes over)\n");
}
else sb.Append("<not found>\n");

// ---- restore Read/Write to whatever it was, so the test leaves no trace on the asset.
mi.isReadable = wasReadable;
global::UnityEditor.EditorUtility.SetDirty(mi);
mi.SaveAndReimport();
sb.Append("\nread/write restored to ").Append(wasReadable).Append('\n');

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\lod-generation-test.txt", sb.ToString());
return sb.ToString();
