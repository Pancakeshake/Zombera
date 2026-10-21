// Verify the SWAT retopo where it will be CONSUMED - in Unity - against the original as a control.
//
// The Nurse taught this the hard way: every Blender-side check passed on an upside-down export, because
// Blender's importer applies its own axis conversion and hides the error. The same class of mistake is
// measurable here - skinning that did not survive export, an avatar that is not valid, a normal map
// decoded as colour, or bounds that drifted from the character it replaces.
//
// So nothing is asserted from the Blender side. This imports, then measures: world bounds and height
// against Swat_Zombie.fbx, the avatar's validity, whether the skeleton maps to Humanoid, and the import
// format of each texture.
var sb = new global::System.Text.StringBuilder();

var retopoPath = @"Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.fbx";
var originalPath = @"Assets/01_Game/04_Zombies/Assets/Swat_zombie/Swat_Zombie.fbx";

global::UnityEditor.AssetDatabase.Refresh(global::UnityEditor.ImportAssetOptions.ForceUpdate);

// ---- normal map must be imported AS a normal map, or it decodes through sRGB and flattens the shading.
// This exact trap cost the Nurse a day: Default / DXT1_SRGB instead of NormalMap / DXT5_UNorm.
var normalPath = @"Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_normal.png";
var nimp = global::UnityEditor.AssetImporter.GetAtPath(normalPath) as global::UnityEditor.TextureImporter;
if (nimp != null)
{
    if (nimp.textureType != global::UnityEditor.TextureImporterType.NormalMap || nimp.sRGBTexture)
    {
        nimp.textureType = global::UnityEditor.TextureImporterType.NormalMap;
        nimp.sRGBTexture = false;
        global::UnityEditor.EditorUtility.SetDirty(nimp);
        nimp.SaveAndReimport();
        sb.Append("corrected normal map import: ").Append(normalPath).Append('\n');
    }
    sb.Append("normal: type=").Append(nimp.textureType).Append(" sRGB=").Append(nimp.sRGBTexture).Append('\n');
}

// ---- the FBX importer: a Humanoid avatar is what lets the existing zombie clips retarget onto it.
var mi = global::UnityEditor.AssetImporter.GetAtPath(retopoPath) as global::UnityEditor.ModelImporter;
if (mi == null)
{
    return "retopo FBX not importable at " + retopoPath;
}
if (mi.animationType != global::UnityEditor.ModelImporterAnimationType.Human)
{
    mi.animationType = global::UnityEditor.ModelImporterAnimationType.Human;
    mi.avatarSetup = global::UnityEditor.ModelImporterAvatarSetup.CreateFromThisModel;
    global::UnityEditor.EditorUtility.SetDirty(mi);
    mi.SaveAndReimport();
    sb.Append("set importer to Humanoid (CreateFromThisModel)\n");
}
sb.Append("animationType=").Append(mi.animationType)
  .Append(" avatarSetup=").Append(mi.avatarSetup).Append('\n');

var retopoAvatar = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Avatar>(retopoPath);
sb.Append("avatar=").Append(retopoAvatar != null ? retopoAvatar.name : "<none>")
  .Append(" isValid=").Append(retopoAvatar != null && retopoAvatar.isValid)
  .Append(" isHuman=").Append(retopoAvatar != null && retopoAvatar.isHuman).Append('\n');

// ---- the mesh as Unity imported it
global::UnityEngine.Mesh retopoMesh = null;
foreach (var a in global::UnityEditor.AssetDatabase.LoadAllAssetsAtPath(retopoPath))
{
    var m = a as global::UnityEngine.Mesh;
    if (m != null && m.vertexCount > 0) { retopoMesh = m; break; }
}
if (retopoMesh != null)
{
    sb.Append("mesh '").Append(retopoMesh.name).Append("' verts=").Append(retopoMesh.vertexCount)
      .Append(" tris=").Append(retopoMesh.triangles.Length / 3)
      .Append(" subMeshes=").Append(retopoMesh.subMeshCount)
      .Append(" bones=").Append(retopoMesh.bindposes.Length)
      .Append(" lodCount=").Append(retopoMesh.lodCount).Append('\n');
    sb.Append("  uv0=").Append(retopoMesh.HasVertexAttribute(global::UnityEngine.Rendering.VertexAttribute.TexCoord0))
      .Append(" normals=").Append(retopoMesh.HasVertexAttribute(global::UnityEngine.Rendering.VertexAttribute.Normal))
      .Append(" tangents=").Append(retopoMesh.HasVertexAttribute(global::UnityEngine.Rendering.VertexAttribute.Tangent))
      .Append('\n');
}

// ---- place both characters in the open scene and measure them where they render.
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();
sb.Append("\nactive scene '").Append(scene.name).Append("'\n");

// Clear any previous run so this is idempotent.
var oldRoot = global::UnityEngine.GameObject.Find("SwatRetopoComparison");
if (oldRoot != null) global::UnityEngine.Object.DestroyImmediate(oldRoot);

var root = new global::UnityEngine.GameObject("SwatRetopoComparison");
var objs = new global::System.Collections.Generic.List<global::UnityEngine.GameObject>();

foreach (var entry in new global::System.Collections.Generic.List<string[]> {
    new string[] { "retopo", retopoPath },
    new string[] { "original", originalPath } })
{
    var label = entry[0];
    var path = entry[1];
    var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(path);
    if (prefab == null) { sb.Append("  ").Append(label).Append(": not loadable\n"); continue; }

    var inst = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(prefab, scene);
    inst.name = "Swat_" + label;
    inst.transform.SetParent(root.transform, false);
    inst.transform.position = new global::UnityEngine.Vector3(label == "retopo" ? 0.8f : -0.8f, 0f, 0f);
    inst.transform.rotation = global::UnityEngine.Quaternion.identity;
    objs.Add(inst);

    var smr = inst.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>();
    if (smr == null) { sb.Append("  ").Append(label).Append(": no SkinnedMeshRenderer\n"); continue; }
    var b = smr.bounds;
    sb.Append("  ").Append(label).Append(": mesh=").Append(smr.sharedMesh != null ? smr.sharedMesh.name : "<null>")
      .Append(" bones=").Append(smr.bones != null ? smr.bones.Length : 0)
      .Append(" weighted=").Append(CountWeighted(smr))
      .Append('\n');
    sb.Append("      world bounds center=").Append(b.center).Append(" size=").Append(b.size)
      .Append("  y ").Append(b.min.y.ToString("0.0000")).Append(" .. ").Append(b.max.y.ToString("0.0000")).Append('\n');
    sb.Append("      materials=");
    foreach (var m in smr.sharedMaterials)
        sb.Append('[').Append(m != null ? m.name : "<null>").Append(']');
    sb.Append('\n');

    var anim = inst.GetComponentInChildren<global::UnityEngine.Animator>();
    sb.Append("      animator: avatar=")
      .Append(anim != null && anim.avatar != null ? anim.avatar.name : "<none>")
      .Append(" controller=")
      .Append(anim != null && anim.runtimeAnimatorController != null ? anim.runtimeAnimatorController.name : "<none>")
      .Append('\n');
}

// Frame the Scene View on the pair, so the screenshot is of them.
var view = global::UnityEditor.SceneView.lastActiveSceneView;
if (view != null)
{
    var bounds = new global::UnityEngine.Bounds(root.transform.position, new global::UnityEngine.Vector3(2.6f, 2f, 2f));
    foreach (var o in objs)
    {
        var r = o.GetComponentInChildren<global::UnityEngine.Renderer>();
        if (r != null) bounds.Encapsulate(r.bounds);
    }
    var pivot = bounds.center;
    var dist = global::UnityEngine.Mathf.Max(bounds.size.y, bounds.size.x) * 1.7f;
    var eye = pivot + new global::UnityEngine.Vector3(0f, 0f, -dist);
    view.pivot = pivot;
    view.rotation = global::UnityEngine.Quaternion.LookRotation(pivot - eye, global::UnityEngine.Vector3.up);
    view.orthographic = false;
    view.size = global::UnityEngine.Mathf.Max(bounds.size.y, bounds.size.x) * 0.75f;
    view.Repaint();
    sb.Append("\nframed: pivot=").Append(pivot).Append(" size=").Append(view.size.ToString("0.00")).Append('\n');
}
else sb.Append("\nno active Scene View to frame\n");

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\swat-unity-verify.txt", sb.ToString());
return sb.ToString();

// Skinning only counts if the weights moved with the mesh; a renderer can report bones while every
// vertex sits unweighted, which is exactly how the first export failed.
static int CountWeighted(global::UnityEngine.SkinnedMeshRenderer smr)
{
    if (smr.sharedMesh == null) return -1;
    var bw = smr.sharedMesh.boneWeights;
    if (bw == null || bw.Length == 0) return -1;
    int weighted = 0;
    for (int i = 0; i < bw.Length; i++)
        if (bw[i].weight0 > 0f || bw[i].weight1 > 0f || bw[i].weight2 > 0f || bw[i].weight3 > 0f)
            weighted++;
    return weighted;
}
