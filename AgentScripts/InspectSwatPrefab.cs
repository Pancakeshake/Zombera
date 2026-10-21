// What the shipped SWAT prefab actually references: mesh, skeleton, avatar, controller.
//
// This settles where the SWAT's geometry and rig come from, which decides whether a retopo can reuse the
// existing prefab wiring or needs its own.
var sb = new global::System.Text.StringBuilder();

var prefabPath = @"Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab";
var root = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(prefabPath);
if (root == null) return "prefab not found: " + prefabPath;

sb.Append("prefab ").Append(root.name).Append('\n');
foreach (var smr in root.GetComponentsInChildren<global::UnityEngine.SkinnedMeshRenderer>(true))
{
    var mesh = smr.sharedMesh;
    sb.Append("  SkinnedMeshRenderer '").Append(smr.name).Append("'\n");
    sb.Append("      mesh=").Append(mesh != null ? mesh.name : "<null>");
    if (mesh != null)
    {
        sb.Append(" verts=").Append(mesh.vertexCount)
          .Append(" tris=").Append(mesh.triangles.Length / 3)
          .Append(" lodCount=").Append(mesh.lodCount)
          .Append("  src=").Append(global::UnityEditor.AssetDatabase.GetAssetPath(mesh));
    }
    sb.Append('\n');
    sb.Append("      bones=").Append(smr.bones != null ? smr.bones.Length : 0)
      .Append(" rootBone=").Append(smr.rootBone != null ? smr.rootBone.name : "<null>")
      .Append('\n');
    sb.Append("      materials=");
    foreach (var m in smr.sharedMaterials)
    {
        sb.Append('[').Append(m != null ? m.name : "<null>").Append(']');
        if (m != null && m.mainTexture != null)
            sb.Append(" tex=").Append(m.mainTexture.name);
    }
    sb.Append('\n');

    var anim = smr.GetComponent<global::UnityEngine.Animator>();
    if (anim != null)
    {
        sb.Append("      Animator: avatar=").Append(anim.avatar != null ? anim.avatar.name : "<none>")
          .Append(" avatarSrc=").Append(anim.avatar != null
              ? global::UnityEditor.AssetDatabase.GetAssetPath(anim.avatar) : "-")
          .Append('\n');
        sb.Append("                controller=").Append(anim.runtimeAnimatorController != null
              ? anim.runtimeAnimatorController.name : "<none>")
          .Append(" cullingMode=").Append(anim.cullingMode)
          .Append('\n');
    }
    else sb.Append("      Animator: <none on this renderer>\n");
}

// Any other Animator on the prefab (e.g. on the root).
foreach (var anim in root.GetComponentsInChildren<global::UnityEngine.Animator>(true))
{
    sb.Append("Animator on '").Append(anim.gameObject.name).Append("': avatar=")
      .Append(anim.avatar != null ? anim.avatar.name : "<none>")
      .Append(" controller=").Append(anim.runtimeAnimatorController != null
          ? anim.runtimeAnimatorController.name : "<none>")
      .Append('\n');
}

// The FBX the SWAT mesh comes from, plus its importer animation type - a retopo must match this.
var fbx = @"Assets/01_Game/04_Zombies/Assets/Swat_zombie/Swat_Zombie.fbx";
var mi = global::UnityEditor.AssetImporter.GetAtPath(fbx) as global::UnityEditor.ModelImporter;
if (mi != null)
{
    sb.Append("\n").Append(fbx).Append('\n');
    var clips = global::UnityEditor.AssetDatabase.LoadAllAssetsAtPath(fbx);
    int clipCount = 0;
    foreach (var c in clips) if (c is global::UnityEngine.AnimationClip) clipCount++;
    sb.Append("  animationType=").Append(mi.animationType)
      .Append(" avatarSetup=").Append(mi.avatarSetup)
      .Append(" clips=").Append(clipCount)
      .Append('\n');
    var av = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Avatar>(fbx);
    sb.Append("  avatar=").Append(av != null ? av.name : "<none>")
      .Append(" isValid=").Append(av != null && av.isValid)
      .Append(" isHuman=").Append(av != null && av.isHuman)
      .Append('\n');
}

// And the Nurse's, for comparison - the retopo pipeline already produces that one successfully.
var nurseFbx = @"Assets/00_Inbox/Models/Nurse_Retopo.fbx";
var nmi = global::UnityEditor.AssetImporter.GetAtPath(nurseFbx) as global::UnityEditor.ModelImporter;
if (nmi != null)
{
    sb.Append("\n").Append(nurseFbx).Append("  (the known-good retopo target)\n");
    sb.Append("  animationType=").Append(nmi.animationType)
      .Append(" avatarSetup=").Append(nmi.avatarSetup)
      .Append(" generateMeshLods=").Append(nmi.generateMeshLods)
      .Append('\n');
    var nav = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Avatar>(nurseFbx);
    sb.Append("  avatar=").Append(nav != null ? nav.name : "<none>")
      .Append(" isValid=").Append(nav != null && nav.isValid)
      .Append(" isHuman=").Append(nav != null && nav.isHuman)
      .Append('\n');
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\swat-prefab-wiring.txt", sb.ToString());
return sb.ToString();
