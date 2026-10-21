// Compare the RETOPO's own skeleton against the skeleton of the prefab it was bound into.
//
// The deform test passed - rotating a bone moved vertices - yet the characters render collapsed. That is
// consistent: moving vertices proves the bind is LIVE, not that the REST pose is right. Skinning evaluates
// `bone.matrix * bindpose`, so if the prefab's bone transforms at rest differ from the retopo's own, every
// vertex lands somewhere else and the mesh folds in on itself.
//
// This measures that directly: the same bone, by name, in both skeletons, in world space.
var sb = new global::System.Text.StringBuilder();
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();

var root = new global::UnityEngine.GameObject("SkeletonCompare");
var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(
    "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab");
var fbx = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(
    "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.fbx");
if (prefab == null || fbx == null) return "prefab or retopo FBX not loadable";

var a = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(prefab, scene);
a.transform.position = new global::UnityEngine.Vector3(-50f, 0f, 0f);
var b = (global::UnityEngine.GameObject)global::UnityEngine.Object.Instantiate(fbx, new global::UnityEngine.Vector3(-60f, 0f, 0f), global::UnityEngine.Quaternion.identity);
a.transform.SetParent(root.transform, true);
b.transform.SetParent(root.transform, true);
foreach (var an in a.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;
foreach (var an in b.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;

var smrA = a.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
var smrB = b.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
sb.Append("prefab smr bones=").Append(smrA != null && smrA.bones != null ? smrA.bones.Length : -1)
  .Append(" rootBone=").Append(smrA != null && smrA.rootBone != null ? smrA.rootBone.name : "<null>").Append('\n');
sb.Append("retopo smr bones=").Append(smrB != null && smrB.bones != null ? smrB.bones.Length : -1)
  .Append(" rootBone=").Append(smrB != null && smrB.rootBone != null ? smrB.rootBone.name : "<null>").Append('\n');

// Bone world positions, by name, in both.
var mapA = new global::System.Collections.Generic.Dictionary<string, global::UnityEngine.Transform>();
foreach (var t in a.GetComponentsInChildren<global::UnityEngine.Transform>(true))
    if (!mapA.ContainsKey(t.name)) mapA[t.name] = t;
var mapB = new global::System.Collections.Generic.Dictionary<string, global::UnityEngine.Transform>();
foreach (var t in b.GetComponentsInChildren<global::UnityEngine.Transform>(true))
    if (!mapB.ContainsKey(t.name)) mapB[t.name] = t;

sb.Append("\n").Append("bone".PadRight(16)).Append("prefab localPos".PadRight(34))
  .Append("retopo localPos".PadRight(34)).Append("delta\n");
sb.Append(new string('-', 100)).Append('\n');

int compared = 0, diverged = 0;
foreach (var name in new[] { "Hips", "Spine02", "Spine01", "Spine", "neck", "Head",
                             "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftArm", "LeftForeArm", "LeftHand" })
{
    global::UnityEngine.Transform ta, tb;
    if (!mapA.TryGetValue(name, out ta) || !mapB.TryGetValue(name, out tb))
    {
        sb.Append(name.PadRight(16)).Append("missing in ").Append(mapA.ContainsKey(name) ? "retopo" : "prefab").Append('\n');
        continue;
    }
    compared++;
    var pa = ta.localPosition;
    var pb = tb.localPosition;
    var d = (pa - pb).magnitude;
    if (d > 0.001f) diverged++;
    sb.Append(name.PadRight(16))
      .Append(pa.ToString("F4").PadRight(34))
      .Append(pb.ToString("F4").PadRight(34))
      .Append(d.ToString("F5"))
      .Append(d > 0.001f ? "   <-- DIVERGES" : "")
      .Append('\n');
}

sb.Append("\ncompared=").Append(compared).Append(" diverged=").Append(diverged).Append('\n');
if (diverged > 0)
    sb.Append("READING: the prefab's bones do not sit where the retopo's do, so the mesh is skinned into a\n")
      .Append("         different space. Swapping bones in resolved the references but not the REST POSE.\n");

global::UnityEngine.Object.DestroyImmediate(a);
global::UnityEngine.Object.DestroyImmediate(b);
global::UnityEngine.Object.DestroyImmediate(root);
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\skeleton-compare.txt", sb.ToString());
return sb.ToString();
