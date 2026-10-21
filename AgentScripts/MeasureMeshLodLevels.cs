// Measure the importer-generated LOD levels properly: triangles per level, plus what does NOT drop.
//
// `GetLod` takes (submeshIndex, levelIndex) - passing them the other way round throws
// IndexOutOfRangeException and reads as "no LODs", which is how a generated ladder looks broken when it
// is fine.
//
// The number worth having is not only triangles. Skinning is per-VERTEX, and mesh simplification reduces
// triangles far more readily than vertices - so a ladder can cut triangles by 90% and leave the skinning
// cost almost untouched. That distinction is the whole reason the LOD decision should be made on
// measured per-vertex cost rather than on a triangle count.
var sb = new global::System.Text.StringBuilder();
var fbx = @"Assets/00_Inbox/Models/Nurse_Retopo.fbx";

var mi = global::UnityEditor.AssetImporter.GetAtPath(fbx) as global::UnityEditor.ModelImporter;
sb.Append("generateMeshLods=").Append(mi.generateMeshLods)
  .Append(" maximumMeshLod=").Append(mi.maximumMeshLod).Append('\n');

var assets = global::UnityEditor.AssetDatabase.LoadAllAssetsAtPath(fbx);
global::UnityEngine.Mesh mesh = null;
foreach (var a in assets)
{
    var m = a as global::UnityEngine.Mesh;
    if (m != null && m.vertexCount > 0) { mesh = m; break; }
}
if (mesh == null) return "no mesh";

sb.Append("\nmesh '").Append(mesh.name).Append("'  lodCount=").Append(mesh.lodCount)
  .Append("  subMeshes=").Append(mesh.subMeshCount)
  .Append("  totalVerts=").Append(mesh.vertexCount).Append('\n');

// MeshLodRange's index members do not read back through reflection here (they report 0 while ToString
// shows real values), so the ranges are printed as they format themselves rather than via a member name
// that may not be `indexCount` in this Unity.
int lodCount = mesh.lodCount;
int subMeshes = mesh.subMeshCount;
sb.Append("per-level index ranges, as MeshLodRange reports them:\n");
for (int lod = 0; lod < lodCount; lod++)
{
    for (int sub = 0; sub < subMeshes; sub++)
    {
        var range = mesh.GetLod(sub, lod);
        sb.Append("  lod").Append(lod).Append("  ").Append(range.ToString()).Append('\n');
    }
}

// UVs and skin weights are shared across levels by the generator, so confirm they survive.
sb.Append("\nshared per-mesh data (the generator keeps these, which is why one baked atlas still fits):\n");
var uv = new global::System.Collections.Generic.List<global::UnityEngine.Vector2>();
mesh.GetUVs(0, uv);
sb.Append("  uv0 count=").Append(uv.Count).Append(" (== totalVerts means one UV set for every level)\n");
sb.Append("  boneWeights count=").Append(mesh.boneWeights.Length).Append('\n');
sb.Append("  bindposes=").Append(mesh.bindposes.Length).Append('\n');

// What the renderer would actually submit, and whether the scene object sees the LODs.
var go = global::UnityEngine.GameObject.Find("Nurse_Retopo");
var smr = go != null ? go.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>() : null;
if (smr != null)
{
    var live = smr.sharedMesh;
    sb.Append("\nlive renderer mesh lodCount=").Append(live != null ? live.lodCount : -1)
      .Append("  (the scene object picks the regenerated mesh up automatically)\n");
    sb.Append("renderer.lodBias / quality: QualitySettings.lodBias=")
      .Append(global::UnityEngine.QualitySettings.lodBias)
      .Append(" maximumLODLevel=").Append(global::UnityEngine.QualitySettings.maximumLODLevel).Append('\n');
    sb.Append("LODGroup on the object: ").Append(go.GetComponent<global::UnityEngine.LODGroup>() != null ? "yes" : "no")
      .Append("  (mesh LODs do NOT need one - they are inside the mesh)\n");
}

// Transition thresholds, read raw if the importer exposes them.
var so = new global::UnityEditor.SerializedObject(mi);
var pct = so.FindProperty("m_LODScreenPercentages");
if (pct != null && pct.isArray && pct.arraySize > 0)
{
    sb.Append("\nscreen-relative transition heights: ");
    for (int i = 0; i < pct.arraySize; i++)
        sb.Append(pct.GetArrayElementAtIndex(i).floatValue.ToString("0.000")).Append(i < pct.arraySize - 1 ? ", " : "");
    sb.Append('\n');
}
else sb.Append("\nscreen-relative transition heights: <empty - Unity derives the ladder automatically>\n");

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\lod-levels.txt", sb.ToString());
return sb.ToString();
