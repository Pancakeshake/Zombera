var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
foreach (var n in new[] { "GlossCheck", "RetopoNine", "PrefabLineup" })
{ var o = GameObject.Find(n); if (o != null) UnityEngine.Object.DestroyImmediate(o); }
foreach (var n in new[] { "Nurse_Zombie", "Nurse_Retopo" })
{ var g = GameObject.Find(n); if (g != null) g.SetActive(false); }

var path = "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.fbx";
var pf = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
if (pf == null) return "retopo FBX not found";
var root = new GameObject("GlossCheck");
var inst = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(pf, scene);
inst.transform.SetParent(root.transform, false);
inst.transform.position = Vector3.zero;
foreach (var a in inst.GetComponentsInChildren<Animator>(true)) a.enabled = false;
var smr = inst.GetComponentInChildren<SkinnedMeshRenderer>(true);
var mat = smr != null ? smr.sharedMaterial : null;
var sb = new System.Text.StringBuilder();
sb.Append("meshVerts=").Append(smr != null && smr.sharedMesh != null ? smr.sharedMesh.vertexCount : -1).Append('\n');
if (mat != null)
{
    sb.Append("mat=").Append(mat.name)
      .Append(" smoothness=").Append(mat.HasProperty("_Smoothness") ? mat.GetFloat("_Smoothness").ToString("F3") : "?")
      .Append(" metallic=").Append(mat.HasProperty("_Metallic") ? mat.GetFloat("_Metallic").ToString("F3") : "?")
      .Append('\n');
    var mg = mat.HasProperty("_MetallicGlossMap") ? mat.GetTexture("_MetallicGlossMap") : null;
    sb.Append("_MetallicGlossMap=").Append(mg != null ? mg.name : "<NONE>")
      .Append("  base=").Append(mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != null ? mat.GetTexture("_BaseMap").name : "<none>")
      .Append("  normal=").Append(mat.HasProperty("_BumpMap") && mat.GetTexture("_BumpMap") != null ? mat.GetTexture("_BumpMap").name : "<none>")
      .Append('\n');
}
var view = UnityEditor.SceneView.lastActiveSceneView;
if (view != null && smr != null)
{
    var b = smr.bounds;
    var eye = b.center + new Vector3(0.30f, 0.22f, -1.35f);
    view.pivot = b.center;
    view.rotation = Quaternion.LookRotation(b.center - eye, Vector3.up);
    view.orthographic = false;
    view.size = b.size.magnitude * 0.40f;
    view.Repaint();
    sb.Append("framed size=").Append(view.size.ToString("F2")).Append('\n');
}
return sb.ToString();

