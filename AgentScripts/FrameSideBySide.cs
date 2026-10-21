var root = GameObject.Find("SideBySide");
if (root == null) return "no root";
var rs = root.GetComponentsInChildren<Renderer>(true);
var min = new Vector3(1e9f,1e9f,1e9f); var max = new Vector3(-1e9f,-1e9f,-1e9f);
foreach (var r in rs) { min = Vector3.Min(min, r.bounds.min); max = Vector3.Max(max, r.bounds.max); }
var centre = (min + max) * 0.5f;
var v = UnityEditor.SceneView.lastActiveSceneView;
if (v == null) return "no scene view";
// Eye level: a 1.7 m character's mid-height, looking horizontally, so rows do not stack visually.
var eye = new Vector3(centre.x + 0.2f, 0.95f, centre.z - 3.0f);
v.pivot = new Vector3(centre.x, 0.95f, centre.z);
v.rotation = Quaternion.LookRotation(v.pivot - eye, Vector3.up);
v.orthographic = true;
v.size = 2.1f;
v.Repaint();
return "framed horizontal: rows=" + rs.Length + " z-extent=" + (max.z - min.z).ToString("F1");
