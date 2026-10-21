// Render the original and the retopo with an UNLIT (albedo-only) material, and measure the pixels.
//
// Everything texture-side is now measured as identical: the published albedo is byte-identical to the
// source, and sampled at the mesh's own UVs it matches at ratio 1.000 across every percentile. So if the
// retopo still reads darker with an unlit material, the difference is the TEXTURE COVERAGE - which faces
// sample which pixels - and not the pixel values. If unlit comes out identical, the difference is entirely
// in how the surface responds to light, i.e. geometry and normals, and no texture work will change it.
//
// A single Unlit shader removes roughness, metallic, specular, environment and the normal map from the
// comparison in one move, leaving albedo * coverage as the only variable.
var sb = new global::System.Text.StringBuilder();
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();

foreach (var n in new[] { "Trio", "Pair", "SideBySide", "UnlitPair", "RetopoNine", "PrefabLineup", "GlossCheck" })
{
    var o = global::UnityEngine.GameObject.Find(n);
    if (o != null) global::UnityEngine.Object.DestroyImmediate(o);
}
foreach (var n in new[] { "Nurse_Zombie", "Nurse_Retopo" })
{
    var g = global::UnityEngine.GameObject.Find(n);
    if (g != null) g.SetActive(false);
}

var shader = global::UnityEngine.Shader.Find("Universal Render Pipeline/Unlit");
if (shader == null) shader = global::UnityEngine.Shader.Find("Unlit/Texture");
if (shader == null) return "no unlit shader available";

var original = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab");
var retopo = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx");
if (original == null || retopo == null) return "assets not found";

var root = new global::UnityEngine.GameObject("UnlitPair");

var a = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(original, scene);
a.transform.SetParent(root.transform, false);
a.transform.position = new global::UnityEngine.Vector3(-0.62f, 0f, 0f);
foreach (var an in a.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;

var b = (global::UnityEngine.GameObject)global::UnityEngine.Object.Instantiate(retopo);
b.transform.SetParent(root.transform, false);
b.transform.position = new global::UnityEngine.Vector3(0.62f, 0f, 0f);
foreach (var an in b.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;

var smrA = a.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
var smrB = b.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);

// Both get the SAME unlit material with the SAME albedo, so the only difference left is which pixels the
// geometry covers and how the UVs map them.
var texA = smrA != null && smrA.sharedMaterial != null ? smrA.sharedMaterial.GetTexture("_BaseMap") : null;
var texB = smrB != null && smrB.sharedMaterial != null ? smrB.sharedMaterial.GetTexture("_BaseMap") : null;
sb.Append("albedo A(original)=").Append(texA != null ? texA.name : "<none>")
  .Append("  B(retopo)=").Append(texB != null ? texB.name : "<none>").Append('\n');

if (smrA != null && texA != null)
{
    var ua = new global::UnityEngine.Material(shader);
    ua.SetTexture("_BaseMap", texA);
    ua.SetTexture("_MainTex", texA);
    ua.SetColor("_BaseColor", global::UnityEngine.Color.white);
    smrA.sharedMaterial = ua;
}
if (smrB != null && texB != null)
{
    var ub = new global::UnityEngine.Material(shader);
    ub.SetTexture("_BaseMap", texB);
    ub.SetTexture("_MainTex", texB);
    ub.SetColor("_BaseColor", global::UnityEngine.Color.white);
    smrB.sharedMaterial = ub;
}

var v = global::UnityEditor.SceneView.lastActiveSceneView;
if (v != null)
{
    var pivot = new global::UnityEngine.Vector3(0f, 0.86f, 0f);
    var eye = new global::UnityEngine.Vector3(0f, 0.86f, -3.5f);
    v.pivot = pivot;
    v.rotation = global::UnityEngine.Quaternion.LookRotation(pivot - eye, global::UnityEngine.Vector3.up);
    v.orthographic = true;
    v.size = 1.10f;
    v.Repaint();
}
sb.Append("LEFT = original (unlit)   RIGHT = retopo (unlit)\n");
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\unlit-pair.txt", sb.ToString());
return sb.ToString();
