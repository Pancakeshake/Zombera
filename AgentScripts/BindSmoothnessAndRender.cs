// Bind the packed metallic-smoothness map onto a retopo material and render it via its PREFAB.
//
// `_Smoothness` must be set to 1 when a metallic-gloss map is present: URP multiplies the map's alpha by
// that field, so leaving the old 0.15 would scale the packed smoothness down to 0.014 and make the surface
// look chalky instead of matte - a different wrong answer, not a fix.
//
// The check is a render of the PREFAB, not of the imported FBX: the prefab is what the game instantiates,
// and earlier in this session a bone-rotation test passed on a bind that rendered collapsed. Only the
// picture settles it.
var sb = new global::System.Text.StringBuilder();
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();

var prefabPath = "Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab";
var matPath = "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.mat";
var packedPath = "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/metallic_smoothness.png";

var packed = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(packedPath);
if (packed == null) return "packed map not found at " + packedPath;

// The alpha channel carries smoothness, and Unity strips alpha unless it is kept.
var ti = global::UnityEditor.AssetImporter.GetAtPath(packedPath) as global::UnityEditor.TextureImporter;
if (ti != null)
{
    ti.textureType = global::UnityEditor.TextureImporterType.Default;
    ti.sRGBTexture = false;            // linear DATA, not colour
    ti.alphaSource = global::UnityEditor.TextureImporterAlphaSource.FromInput;
    ti.alphaIsTransparency = false;
    global::UnityEditor.EditorUtility.SetDirty(ti);
    ti.SaveAndReimport();
    sb.Append("packed map: sRGB=").Append(ti.sRGBTexture)
      .Append(" alphaSource=").Append(ti.alphaSource)
      .Append(" format=").Append(packed.format).Append('\n');
}

var mat = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(matPath);
if (mat == null) return "material not found at " + matPath;

mat.SetTexture("_MetallicGlossMap", packed);
mat.SetFloat("_Smoothness", 1.0f);     // the map now carries it; 1.0 means "use it as authored"
mat.SetFloat("_Metallic", 0.0f);
mat.EnableKeyword("_METALLICGLOSSMAP");
global::UnityEditor.EditorUtility.SetDirty(mat);
global::UnityEditor.AssetDatabase.SaveAssets();
sb.Append("material '").Append(mat.name).Append("': _MetallicGlossMap=")
  .Append(mat.GetTexture("_MetallicGlossMap") != null ? mat.GetTexture("_MetallicGlossMap").name : "<none>")
  .Append(" _Smoothness=").Append(mat.GetFloat("_Smoothness"))
  .Append(" keywords=").Append(string.Join(",", mat.shaderKeywords)).Append('\n');

// Render the PREFAB.
foreach (var n in new[] { "RetopoNine", "PrefabLineup", "NursePair", "GlossCheck" })
{
    var old = global::UnityEngine.GameObject.Find(n);
    if (old != null) global::UnityEngine.Object.DestroyImmediate(old);
}
foreach (var n in new[] { "Nurse_Zombie", "Nurse_Retopo" })
{
    var go = global::UnityEngine.GameObject.Find(n);
    if (go != null) go.SetActive(false);
}

var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(prefabPath);
if (prefab == null) return sb.Append("prefab not found: ").Append(prefabPath).ToString();

var root = new global::UnityEngine.GameObject("GlossCheck");
var inst = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(prefab, scene);
inst.transform.SetParent(root.transform, false);
inst.transform.position = global::UnityEngine.Vector3.zero;
foreach (var a in inst.GetComponentsInChildren<global::UnityEngine.Animator>(true)) a.enabled = false;

var smr = inst.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
sb.Append("prefab renderer meshVerts=").Append(smr != null && smr.sharedMesh != null ? smr.sharedMesh.vertexCount : -1)
  .Append(" mat=").Append(smr != null && smr.sharedMaterial != null ? smr.sharedMaterial.name : "<null>")
  .Append('\n');

var view = global::UnityEditor.SceneView.lastActiveSceneView;
if (view != null && smr != null)
{
    var b = smr.bounds;
    var eye = b.center + new global::UnityEngine.Vector3(0.35f, 0.25f, -1.45f);
    view.pivot = b.center;
    view.rotation = global::UnityEngine.Quaternion.LookRotation(b.center - eye, global::UnityEngine.Vector3.up);
    view.orthographic = false;
    view.size = b.size.magnitude * 0.42f;
    view.Repaint();
    sb.Append("framed at ").Append(b.center).Append(" size=").Append(view.size.ToString("0.00")).Append('\n');
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\gloss-check.txt", sb.ToString());
return sb.ToString();
