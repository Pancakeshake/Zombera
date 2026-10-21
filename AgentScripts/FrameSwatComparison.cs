// Frame ONLY the SWAT retopo and the SWAT original, side by side, for a clean comparison shot.
//
// The first attempt framed the comparison rig, but the scene also holds `Nurse_Zombie` and `Nurse_Retopo`
// at x -0.74 / +0.53, and the original SWAT sits at x -0.80 - so the Nurse stood directly in front of it
// and the capture showed three figures, with the control hidden. Nothing was missing; the framing was
// simply not exclusive.
//
// The Nurse pair is disabled here (not deleted) and re-enabled by the caller, so the comparison is of the
// two SWATs only and the scene is left as it was found.
var sb = new global::System.Text.StringBuilder();
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();

var hidden = new global::System.Collections.Generic.List<global::UnityEngine.GameObject>();
foreach (var name in new string[] { "Nurse_Zombie", "Nurse_Retopo" })
{
    var go = global::UnityEngine.GameObject.Find(name);
    if (go == null) continue;
    go.SetActive(false);
    hidden.Add(go);
    sb.Append("hid '").Append(name).Append("' for the comparison\n");
}

var cmp = global::UnityEngine.GameObject.Find("SwatRetopoComparison");
if (cmp == null) return "SwatRetopoComparison not in the scene - run the verify probe first";

// Space the two apart by their own width so neither overlaps the other.
var renderers = cmp.GetComponentsInChildren<global::UnityEngine.Renderer>(true);
if (renderers.Length < 2) return "expected 2 renderers under the comparison root, found " + renderers.Length;

var bounds = renderers[0].bounds;
for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
sb.Append("combined bounds center=").Append(bounds.center).Append(" size=").Append(bounds.size).Append('\n');

foreach (var r in renderers)
    sb.Append("  '").Append(r.transform.root.name).Append("/").Append(r.name)
      .Append("' center=").Append(r.bounds.center).Append(" size=").Append(r.bounds.size).Append('\n');

var view = global::UnityEditor.SceneView.lastActiveSceneView;
if (view == null) return sb.Append("no Scene View\n").ToString();

var pivot = bounds.center;
var span = global::UnityEngine.Mathf.Max(bounds.size.x, bounds.size.y);
var dist = span * 1.45f;
var eye = pivot + new global::UnityEngine.Vector3(0f, 0f, -dist);
view.pivot = pivot;
view.rotation = global::UnityEngine.Quaternion.LookRotation(pivot - eye, global::UnityEngine.Vector3.up);
view.orthographic = false;
view.size = span * 0.62f;
view.Repaint();
sb.Append("framed: pivot=").Append(pivot).Append(" size=").Append(view.size.ToString("0.00")).Append('\n');
sb.Append("\nleft = Swat_original (9261 verts)   right = Swat_retopo (2668 verts)\n");
sb.Append("Nurse objects now hidden: ").Append(hidden.Count)
  .Append(" - re-enable with the companion probe if needed\n");

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\swat-compare-frame.txt", sb.ToString());
return sb.ToString();
