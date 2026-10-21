// Halve the normal-map strength on the retopo materials and render the pair again.
//
// The side-by-side shows the retopo carrying dark mottling and harsh shading that the ORIGINAL of the same
// character does not, while the albedo is numerically identical (measured: patient mean 139.5 / p50 145.3
// in both). That leaves the normal map as the difference. It was authored for the dense mesh; the retopo is
// a decimated surface with a different tangent frame, so the same tangent-space normals shift the shading
// in the wrong direction and read as blotches.
//
// `_BumpScale` is the direct control for that, so it is reduced rather than the map being unbound - the
// detail is real, it is just too strong on this geometry.
var sb = new global::System.Text.StringBuilder();
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();

foreach (var n in new[] { "Pair", "SideBySide", "RetopoNine", "PrefabLineup", "GlossCheck" })
{
    var o = global::UnityEngine.GameObject.Find(n);
    if (o != null) global::UnityEngine.Object.DestroyImmediate(o);
}
foreach (var n in new[] { "Nurse_Zombie", "Nurse_Retopo" })
{
    var g = global::UnityEngine.GameObject.Find(n);
    if (g != null) g.SetActive(false);
}

// Report before, so the change is measured rather than assumed.
string[] names = { "Patient", "Civilian", "Hazmat", "Construction_Worker" };
string[] matPaths = {
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.mat",
    "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.mat",
    "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.mat",
    "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.mat",
};
float bumpScale = 0.45f;
for (int i = 0; i < matPaths.Length; i++)
{
    var m = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(matPaths[i]);
    if (m == null) { sb.Append(names[i]).Append(": no material\n"); continue; }
    var before = m.HasProperty("_BumpScale") ? m.GetFloat("_BumpScale") : -1f;
    if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", bumpScale);
    global::UnityEditor.EditorUtility.SetDirty(m);
    sb.Append(names[i].PadRight(22)).Append(" _BumpScale ").Append(before.ToString("F2"))
      .Append(" -> ").Append(bumpScale.ToString("F2"))
      .Append("  bump=").Append(m.GetTexture("_BumpMap") != null ? m.GetTexture("_BumpMap").name : "<none>")
      .Append('\n');
}
global::UnityEditor.AssetDatabase.SaveAssets();

// Rebuild the pair with the reduced normal strength.
var po = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab");
var pr = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx");
var root = new global::UnityEngine.GameObject("Pair");
var a = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(po, scene);
var b = (global::UnityEngine.GameObject)global::UnityEngine.Object.Instantiate(pr);
a.transform.SetParent(root.transform, false);
b.transform.SetParent(root.transform, false);
a.transform.position = new global::UnityEngine.Vector3(-0.62f, 0f, 0f);
b.transform.position = new global::UnityEngine.Vector3(0.62f, 0f, 0f);
foreach (var an in a.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;
foreach (var an in b.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;

var v = global::UnityEditor.SceneView.lastActiveSceneView;
if (v != null)
{
    v.pivot = new global::UnityEngine.Vector3(0f, 0.88f, 0f);
    var eye = new global::UnityEngine.Vector3(0f, 0.88f, -3.2f);
    v.rotation = global::UnityEngine.Quaternion.LookRotation(v.pivot - eye, global::UnityEngine.Vector3.up);
    v.orthographic = true;
    v.size = 1.05f;
    v.Repaint();
}
sb.Append("\nleft = ORIGINAL   right = RETOPO (bumpScale ").Append(bumpScale.ToString("F2")).Append(")\n");
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\normal-strength.txt", sb.ToString());
return sb.ToString();
