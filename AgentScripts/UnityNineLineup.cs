// Place all nine retopos in a row in the open scene, for a rendering check.
//
// The Blender-side audit already proved each mesh is rigged, UV'd and textured. What it cannot prove is
// whether Unity RENDERS them - the two failures that reached the screen both looked fine on disk: a
// material whose slots were empty, and a normal map decoded as colour. So the check is the picture.
//
// Instances are static (Animator disabled) because this is a texture and silhouette check; the retopo
// meshes are bound to the same 24-bone Humanoid skeleton, which is what lets the shipping
// Zombie_Default controller drive them in play.
var sb = new global::System.Text.StringBuilder();
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();

// Clear a previous run so this is idempotent.
foreach (var n in new[] { "RetopoNine", "NursePair" })
{
    var old = global::UnityEngine.GameObject.Find(n);
    if (old != null) global::UnityEngine.Object.DestroyImmediate(old);
}

string[] characters = { "Civilian_Male", "Construction_Worker", "Farmer", "Firefighter", "Hazmat",
                        "Mechanic", "Patient", "Soldier", "Stripper" };
string[] folders = { "Civilian Zombie", "Construction Zombie", "Farmer", "Firefighter", "Hazmat",
                     "Mechanic", "Hospital patient", "Military", "Zombie_Stripper" };

// The Nurse and SWAT pairs are in the scene from earlier work and would overlap the row.
foreach (var n in new[] { "Nurse_Zombie", "Nurse_Retopo" })
{
    var go = global::UnityEngine.GameObject.Find(n);
    if (go != null) go.SetActive(false);
}

var root = new global::UnityEngine.GameObject("RetopoNine");
float spacing = 1.15f;
var placed = new global::System.Collections.Generic.List<global::UnityEngine.GameObject>();

for (int i = 0; i < characters.Length; i++)
{
    var path = "Assets/01_Game/04_Zombies/Assets/" + folders[i] + "/Retopo/" + characters[i] + "_Retopo.fbx";
    var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(path);
    if (prefab == null) { sb.Append(characters[i]).Append(": NOT FOUND at ").Append(path).Append('\n'); continue; }

    var inst = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(prefab, scene);
    inst.name = characters[i] + "_Retopo";
    inst.transform.SetParent(root.transform, false);
    inst.transform.position = new global::UnityEngine.Vector3((i - (characters.Length - 1) / 2f) * spacing, 0f, 0f);
    inst.transform.rotation = global::UnityEngine.Quaternion.identity;
    placed.Add(inst);

    var smr = inst.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>();
    if (smr == null) { sb.Append(characters[i]).Append(": no SkinnedMeshRenderer\n"); continue; }

    var mat = smr.sharedMaterial;
    var baseTex = mat != null && mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : null;
    var normTex = mat != null && mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
    var b = smr.bounds;

    sb.Append(characters[i].PadRight(22))
      .Append(" meshVerts=").Append(smr.sharedMesh != null ? smr.sharedMesh.vertexCount : -1)
      .Append(" bones=").Append(smr.bones != null ? smr.bones.Length : 0)
      .Append(" h=").Append(b.size.y.ToString("0.000"))
      .Append('\n')
      .Append("                       mat=").Append(mat != null ? mat.name : "<null>")
      .Append(" base=").Append(baseTex != null ? baseTex.name : "<NONE>")
      .Append(" normal=").Append(normTex != null ? normTex.name : "<none>")
      .Append('\n');
}

var view = global::UnityEditor.SceneView.lastActiveSceneView;
if (view != null && placed.Count > 0)
{
    var bounds = new global::UnityEngine.Bounds(root.transform.position, global::UnityEngine.Vector3.one);
    foreach (var o in placed)
    {
        var r = o.GetComponentInChildren<global::UnityEngine.Renderer>();
        if (r != null) bounds.Encapsulate(r.bounds);
    }
    var pivot = bounds.center;
    var dist = global::UnityEngine.Mathf.Max(bounds.size.x, bounds.size.y) * 1.05f;
    var eye = pivot + new global::UnityEngine.Vector3(0f, 0f, -dist);
    view.pivot = pivot;
    view.rotation = global::UnityEngine.Quaternion.LookRotation(pivot - eye, global::UnityEngine.Vector3.up);
    view.orthographic = true;
    view.size = global::UnityEngine.Mathf.Max(bounds.size.y * 0.62f, bounds.size.x * 0.30f);
    view.Repaint();
    sb.Append("\nframed pivot=").Append(pivot).Append(" orthoSize=").Append(view.size.ToString("0.00")).Append('\n');
}
else sb.Append("\nno Scene View, or nothing placed\n");

sb.Append("\nplaced=").Append(placed.Count).Append(" / ").Append(characters.Length).Append('\n');
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\unity-nine-lineup.txt", sb.ToString());
return sb.ToString();
