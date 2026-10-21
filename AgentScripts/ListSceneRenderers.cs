// Report every renderer in the active scene with its bounds, material and enabled state.
//
// The comparison screenshot came back with only three figures where four were expected, and the missing
// one is the ORIGINAL SWAT - so the control vanished, not the asset under test. A screenshot cannot say
// whether an object is absent, disabled, culled or simply outside the frame, so this lists them.
var sb = new global::System.Text.StringBuilder();
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();
sb.Append("active scene '").Append(scene.name).Append("'  rootObjects=").Append(scene.rootCount).Append('\n');

foreach (var rootGo in scene.GetRootGameObjects())
    sb.Append("  root: ").Append(rootGo.name).Append("  active=").Append(rootGo.activeInHierarchy).Append('\n');

sb.Append("\n=== SkinnedMeshRenderers ===\n");
int n = 0;
foreach (var smr in global::UnityEngine.Object.FindObjectsByType<global::UnityEngine.SkinnedMeshRenderer>(
             global::UnityEngine.FindObjectsSortMode.None))
{
    n++;
    var b = smr.bounds;
    var go = smr.gameObject;
    sb.Append(n).Append(". ").Append(Path(go.transform)).Append('\n');
    sb.Append("     activeInHierarchy=").Append(go.activeInHierarchy)
      .Append(" rendererEnabled=").Append(smr.enabled)
      .Append(" mesh=").Append(smr.sharedMesh != null ? smr.sharedMesh.name : "<null>")
      .Append(" verts=").Append(smr.sharedMesh != null ? smr.sharedMesh.vertexCount : -1)
      .Append('\n');
    sb.Append("     world center=").Append(b.center).Append(" size=").Append(b.size).Append('\n');
    sb.Append("     materials=");
    foreach (var m in smr.sharedMaterials)
        sb.Append('[').Append(m != null ? m.name : "<null>").Append(']');
    sb.Append('\n');
    if (smr.sharedMesh != null && smr.sharedMesh.vertexCount > 2000)
        sb.Append("     NOTE: high vertex count -> this is an ORIGINAL, not a retopo\n");
}

sb.Append("\n=== renderers total: ").Append(n).Append(" ===\n");

var cmp = global::UnityEngine.GameObject.Find("SwatRetopoComparison");
sb.Append("\nSwatRetopoComparison present=").Append(cmp != null).Append('\n');
if (cmp != null)
{
    sb.Append("  children: ").Append(cmp.transform.childCount).Append('\n');
    foreach (global::UnityEngine.Transform c in cmp.transform)
        sb.Append("    '").Append(c.name).Append("' pos=").Append(c.position)
          .Append(" active=").Append(c.gameObject.activeInHierarchy).Append('\n');
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\scene-renderers.txt", sb.ToString());
return sb.ToString();

static string Path(global::UnityEngine.Transform t)
{
    var s = t.name;
    var p = t.parent;
    while (p != null) { s = p.name + "/" + s; p = p.parent; }
    return s;
}
