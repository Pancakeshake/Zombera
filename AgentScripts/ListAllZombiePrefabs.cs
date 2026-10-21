// Every prefab under 04_Zombies, with the mesh it renders and the bones it is bound to.
//
// This is the pre-change state, captured so the rewiring can be verified against it: the goal is to change
// the MESH each prefab renders while leaving its bone binding, avatar and controller exactly as they are.
// Without this record, "it still works" and "I silently broke the rig" look identical.
var sb = new global::System.Text.StringBuilder();

var guids = global::UnityEditor.AssetDatabase.FindAssets("t:Prefab",
    new[] { "Assets/01_Game/04_Zombies" });

sb.Append("prefabs under 04_Zombies: ").Append(guids.Length).Append("\n\n");

foreach (var g in guids)
{
    var path = global::UnityEditor.AssetDatabase.GUIDToAssetPath(g);
    var root = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(path);
    if (root == null) continue;

    sb.Append(global::System.IO.Path.GetFileName(path)).Append('\n');

    var smrs = root.GetComponentsInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
    if (smrs.Length == 0) sb.Append("    <no SkinnedMeshRenderer>\n");

    foreach (var smr in smrs)
    {
        var mesh = smr.sharedMesh;
        sb.Append("    smr on '").Append(smr.gameObject.name).Append("'\n");
        sb.Append("        mesh='").Append(mesh != null ? mesh.name : "<null>")
          .Append("' verts=").Append(mesh != null ? mesh.vertexCount : -1)
          .Append('\n');
        sb.Append("        meshAsset=")
          .Append(mesh != null ? global::UnityEditor.AssetDatabase.GetAssetPath(mesh) : "<none>").Append('\n');
        sb.Append("        bones=").Append(smr.bones != null ? smr.bones.Length : 0)
          .Append(" rootBone=").Append(smr.rootBone != null ? smr.rootBone.name : "<null>")
          .Append('\n');
        // First few bone names, so a remap can be checked without dumping 24 transforms.
        if (smr.bones != null && smr.bones.Length > 0)
        {
            sb.Append("        boneNames=");
            for (int i = 0; i < global::UnityEngine.Mathf.Min(6, smr.bones.Length); i++)
                sb.Append(smr.bones[i] != null ? smr.bones[i].name : "<null>").Append(' ');
            sb.Append("...\n");
        }
        sb.Append("        materials=");
        foreach (var m in smr.sharedMaterials) sb.Append('[').Append(m != null ? m.name : "<null>").Append(']');
        sb.Append('\n');
    }

    foreach (var anim in root.GetComponentsInChildren<global::UnityEngine.Animator>(true))
        sb.Append("    animator '").Append(anim.gameObject.name).Append("' avatar=")
          .Append(anim.avatar != null ? anim.avatar.name : "<none>")
          .Append(" controller=").Append(anim.runtimeAnimatorController != null
              ? anim.runtimeAnimatorController.name : "<none>")
          .Append(" enabled=").Append(anim.enabled)
          .Append('\n');
    sb.Append('\n');
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\prefabs-before.txt", sb.ToString());
return sb.ToString();
