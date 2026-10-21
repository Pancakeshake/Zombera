// Every FBX in the project whose importer is configured Humanoid, with its bone count and whether the
// generated avatar is valid.
//
// This answers "where is the rigged character" from the asset database rather than by filename pattern,
// which matters because a Meshy export can be rigged and still be named nothing like "rig".
var sb = new global::System.Text.StringBuilder();
var guids = global::UnityEditor.AssetDatabase.FindAssets("t:Model");
int models = 0, humanoid = 0, generic = 0;

foreach (var guid in guids)
{
    var path = global::UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
    if (string.IsNullOrEmpty(path)) continue;
    var mi = global::UnityEditor.AssetImporter.GetAtPath(path) as global::UnityEditor.ModelImporter;
    if (mi == null) continue;
    models++;

    var type = mi.animationType;
    if (type == global::UnityEditor.ModelImporterAnimationType.Human) humanoid++;
    else if (type == global::UnityEditor.ModelImporterAnimationType.Generic) generic++;
    else continue;

    // Only report rigged-ish models, but report BOTH humanoid and generic so a mis-configured rig is
    // visible rather than filtered away.
    var avatar = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Avatar>(path);
    int boneCount = 0;
    var reps = global::UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path);
    foreach (var a in reps)
    {
        var av = a as global::UnityEngine.Avatar;
        if (av != null && av.isValid) { boneCount = av.humanDescription.skeleton.Length; break; }
    }

    sb.Append(type == global::UnityEditor.ModelImporterAnimationType.Human ? "HUMANOID  " : "generic   ")
      .Append(path)
      .Append("\n    avatar=").Append(avatar != null ? avatar.name : "<none>")
      .Append(" valid=").Append(avatar != null && avatar.isValid)
      .Append(" human=").Append(avatar != null && avatar.isHuman)
      .Append(" skeletonBones=").Append(boneCount)
      .Append('\n');
}

sb.Append("\nmodels=").Append(models).Append(" humanoid=").Append(humanoid)
  .Append(" generic=").Append(generic).Append('\n');

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\rigged-models.txt", sb.ToString());
return sb.ToString();
