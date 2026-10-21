// Instantiate every REWIRED PREFAB in a row and frame them.
//
// This renders the prefabs themselves rather than the retopo FBX assets, so what is on screen is what the
// game will spawn - the mesh, its material binding and its bone remapping all in play at once. The earlier
// lineup used the imported models directly, which would still look right even if the prefab rewiring had
// silently failed.
var sb = new global::System.Text.StringBuilder();
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();

foreach (var n in new[] { "RetopoNine", "NursePair", "PrefabLineup", "DeformProbe" })
{
    var old = global::UnityEngine.GameObject.Find(n);
    if (old != null) global::UnityEngine.Object.DestroyImmediate(old);
}
foreach (var n in new[] { "Nurse_Zombie", "Nurse_Retopo" })
{
    var go = global::UnityEngine.GameObject.Find(n);
    if (go != null) go.SetActive(false);
}

string[] prefabs = {
    "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
    "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
    "Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab",
    "Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab",
    "Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",
    "Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab",
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
    "Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab",
    "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab",
    "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab",
    "Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab",
};

var root = new global::UnityEngine.GameObject("PrefabLineup");
var placed = new global::System.Collections.Generic.List<global::UnityEngine.GameObject>();
float spacing = 1.15f;

for (int i = 0; i < prefabs.Length; i++)
{
    var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(prefabs[i]);
    if (prefab == null) { sb.Append(prefabs[i]).Append(" NOT FOUND\n"); continue; }

    var inst = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(prefab, scene);
    inst.transform.SetParent(root.transform, false);
    inst.transform.position = new global::UnityEngine.Vector3((i - (prefabs.Length - 1) / 2f) * spacing, 0f, 0f);
    inst.transform.rotation = global::UnityEngine.Quaternion.identity;

    // Animation off: this checks appearance, and a run cycle would hide texture detail.
    foreach (var a in inst.GetComponentsInChildren<global::UnityEngine.Animator>(true)) a.enabled = false;
    placed.Add(inst);

    var smr = inst.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
    var mat = smr != null ? smr.sharedMaterial : null;
    var baseTex = mat != null && mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : null;
    sb.Append(global::System.IO.Path.GetFileNameWithoutExtension(prefabs[i]).PadRight(30))
      .Append(" verts=").Append(smr != null && smr.sharedMesh != null ? smr.sharedMesh.vertexCount : -1)
      .Append(" mat=").Append(mat != null ? mat.name : "<null>")
      .Append(" base=").Append(baseTex != null ? baseTex.name : "<NONE>")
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
    view.pivot = pivot;
    view.rotation = global::UnityEngine.Quaternion.LookRotation(
        pivot - (pivot + new global::UnityEngine.Vector3(0f, 0f, -dist)), global::UnityEngine.Vector3.up);
    view.orthographic = true;
    view.size = global::UnityEngine.Mathf.Max(bounds.size.y * 0.60f, bounds.size.x * 0.29f);
    view.Repaint();
    sb.Append("\nframed pivot=").Append(pivot).Append(" orthoSize=").Append(view.size.ToString("0.00")).Append('\n');
}

sb.Append("placed=").Append(placed.Count).Append(" / ").Append(prefabs.Length).Append('\n');
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\prefab-lineup.txt", sb.ToString());
return sb.ToString();
