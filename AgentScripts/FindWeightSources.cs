// Which FBX models in the project are SKINNED HUMANOID CHARACTERS - i.e. usable as a weight source?
//
// A retopo needs three things from its weight source: an armature, a mesh bound to it, and per-vertex
// bone weights. Of the 260 humanoid-configured models in this project, most fail at least one of those -
// animation libraries have a skeleton and no mesh, and character kits ship body parts without weights.
//
// So this filters on the actual requirement rather than on the importer setting: load each model, find a
// SkinnedMeshRenderer, and count vertices whose boneWeights are non-zero. A model with zero weighted
// vertices can look rigged in the Project window and bind nothing.
var sb = new global::System.Text.StringBuilder();
var guids = global::UnityEditor.AssetDatabase.FindAssets("t:Model");
int scanned = 0, humanoid = 0, usable = 0;

foreach (var guid in guids)
{
    var path = global::UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
    if (string.IsNullOrEmpty(path)) continue;
    var mi = global::UnityEditor.AssetImporter.GetAtPath(path) as global::UnityEditor.ModelImporter;
    if (mi == null) continue;
    scanned++;

    var avatar = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Avatar>(path);
    bool isHuman = avatar != null && avatar.isHuman;

    var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(path);
    if (prefab == null) continue;

    var smrs = prefab.GetComponentsInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
    if (smrs.Length == 0) continue;
    if (isHuman) humanoid++;

    int verts = 0, weighted = 0, bones = 0;
    foreach (var smr in smrs)
    {
        if (smr.sharedMesh == null) continue;
        verts += smr.sharedMesh.vertexCount;
        bones = global::UnityEngine.Mathf.Max(bones, smr.bones != null ? smr.bones.Length : 0);
        var bw = smr.sharedMesh.boneWeights;
        if (bw == null) continue;
        for (int i = 0; i < bw.Length; i++)
            if (bw[i].weight0 > 0f || bw[i].weight1 > 0f || bw[i].weight2 > 0f || bw[i].weight3 > 0f)
                weighted++;
    }

    if (weighted == 0) continue;
    usable++;
    sb.Append(isHuman ? "HUMANOID " : "generic  ")
      .Append(path).Append('\n')
      .Append("    skinnedMeshes=").Append(smrs.Length)
      .Append(" verts=").Append(verts)
      .Append(" weighted=").Append(weighted)
      .Append(" bones=").Append(bones)
      .Append(" avatar=").Append(avatar != null ? avatar.name : "<none>")
      .Append('\n');
}

sb.Append("\nscanned=").Append(scanned).Append("  humanoid=").Append(humanoid)
  .Append("  with skinned+weighted mesh=").Append(usable).Append('\n');

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\weight-sources.txt", sb.ToString());
return sb.ToString();
