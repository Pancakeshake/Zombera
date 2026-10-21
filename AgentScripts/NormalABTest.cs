// Isolate what makes the retopo look darker: render it with and without the normal map, beside the original.
//
// Three material changes have been made by comparing numbers and each was reported wrong in a different
// direction, so this settles the cause by A/B rather than by reasoning:
//
//   A  original          (left)
//   B  retopo, normal ON (middle)
//   C  retopo, normal OFF (right)
//
// If B and C match, the normal map is not the cause and the difference is in the baked albedo's shading.
// If C is lighter and matches A, the normal map is the cause and `_BumpScale` is the right control.
var sb = new global::System.Text.StringBuilder();
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();

foreach (var n in new[] { "Pair", "SideBySide", "Trio", "RetopoNine", "PrefabLineup", "GlossCheck" })
{
    var o = global::UnityEngine.GameObject.Find(n);
    if (o != null) global::UnityEngine.Object.DestroyImmediate(o);
}
foreach (var n in new[] { "Nurse_Zombie", "Nurse_Retopo" })
{
    var g = global::UnityEngine.GameObject.Find(n);
    if (g != null) g.SetActive(false);
}

var original = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab");
var retopo = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx");
var matPath = "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.mat";
var mat = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(matPath);

var root = new global::UnityEngine.GameObject("Trio");

// A: the original
var a = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(original, scene);
a.transform.SetParent(root.transform, false);
a.transform.position = new global::UnityEngine.Vector3(-0.75f, 0f, 0f);
foreach (var an in a.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;

// B: retopo, normal untouched
var b = (global::UnityEngine.GameObject)global::UnityEngine.Object.Instantiate(retopo);
b.transform.SetParent(root.transform, false);
b.transform.position = global::UnityEngine.Vector3.zero;
foreach (var an in b.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;
var smrB = b.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
sb.Append("B (normal ON) : ").Append(smrB != null && smrB.sharedMaterial != null ? smrB.sharedMaterial.name : "<null>")
  .Append(" bump=").Append(mat != null && mat.GetTexture("_BumpMap") != null ? mat.GetTexture("_BumpMap").name : "<none>")
  .Append(" bumpScale=").Append(mat != null && mat.HasProperty("_BumpScale") ? mat.GetFloat("_BumpScale").ToString("F2") : "?")
  .Append(" smooth=").Append(mat != null && mat.HasProperty("_Smoothness") ? mat.GetFloat("_Smoothness").ToString("F3") : "?")
  .Append('\n');

// C: retopo with the normal map removed, via a material instance so the asset is untouched.
var c = (global::UnityEngine.GameObject)global::UnityEngine.Object.Instantiate(retopo);
c.transform.SetParent(root.transform, false);
c.transform.position = new global::UnityEngine.Vector3(0.75f, 0f, 0f);
foreach (var an in c.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;
var smrC = c.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
if (smrC != null && smrC.sharedMaterial != null)
{
    var inst = new global::UnityEngine.Material(smrC.sharedMaterial);
    inst.SetTexture("_BumpMap", null);
    inst.DisableKeyword("_NORMALMAP");
    smrC.sharedMaterial = inst;
    sb.Append("C (normal OFF): ").Append(inst.name)
      .Append(" bump=").Append(inst.GetTexture("_BumpMap") != null ? inst.GetTexture("_BumpMap").name : "<none>")
      .Append('\n');
}

var v = global::UnityEditor.SceneView.lastActiveSceneView;
if (v != null)
{
    // Straight-on from the FRONT: pivot and eye share the same y and z, differing only in x, so the view
    // is square to the row rather than looking down or along it.
    var pivot = new global::UnityEngine.Vector3(0f, 0.86f, 0f);
    var eye = new global::UnityEngine.Vector3(0f, 0.86f, -3.5f);
    v.pivot = pivot;
    v.rotation = global::UnityEngine.Quaternion.LookRotation(pivot - eye, global::UnityEngine.Vector3.up);
    v.orthographic = true;
    v.size = 1.10f;
    v.Repaint();
    sb.Append("framed front-on, orthoSize=1.10\n");
}
sb.Append("A = ORIGINAL   B = RETOPO normal ON   C = RETOPO normal OFF\n");
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\normal-ab.txt", sb.ToString());
return sb.ToString();
