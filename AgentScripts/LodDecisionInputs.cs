// Cheap skinning-cost estimate for the zombie population, from the real meshes and bone counts.
//
// The decision this informs: is a topology LOD worth authoring? That is only answerable if the cost of
// the geometry is a meaningful share of the frame. This measures the inputs to that (vert/tri/bone
// counts and material sharing) rather than guessing them.
var sb = new global::System.Text.StringBuilder();

var roots = new string[] { "Nurse_Retopo", "Nurse_Zombie" };
foreach (var rootName in roots)
{
    var go = global::UnityEngine.GameObject.Find(rootName);
    if (go == null) { sb.Append(rootName).Append(": not found\n"); continue; }
    var smr = go.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>();
    if (smr == null) { sb.Append(rootName).Append(": no SkinnedMeshRenderer\n"); continue; }
    var mesh = smr.sharedMesh;
    var anim = smr.GetComponent<global::UnityEngine.Animator>();
    sb.Append(rootName).Append('\n');
    sb.Append("  verts=").Append(mesh.vertexCount)
      .Append(" tris=").Append(mesh.triangles.Length / 3)
      .Append(" subMeshes=").Append(mesh.subMeshCount).Append('\n');
    sb.Append("  bones=").Append(smr.bones != null ? smr.bones.Length : 0)
      .Append(" skinned=").Append(smr.quality)
      .Append(" updateWhenOffscreen=").Append(smr.updateWhenOffscreen)
      .Append('\n');
    sb.Append("  materials=").Append(smr.sharedMaterials.Length);
    foreach (var m in smr.sharedMaterials)
        sb.Append(" [").Append(m != null ? m.name : "<null>").Append(']');
    sb.Append('\n');
    sb.Append("  shadowCasting=").Append(smr.shadowCastingMode)
      .Append(" receiveShadows=").Append(smr.receiveShadows)
      .Append('\n');
    if (anim != null)
        sb.Append("  animator controller=")
          .Append(anim.runtimeAnimatorController != null
              ? anim.runtimeAnimatorController.name + " (" + anim.runtimeAnimatorController.GetType().Name + ")"
              : "none")
          .Append(" avatar=").Append(anim.avatar != null ? anim.avatar.name : "none")
          .Append(" cullingMode=").Append(anim.cullingMode)
          .Append('\n');
    sb.Append('\n');
}

// Budgets the spawner actually uses, read from the live component so the estimate cannot drift from code.
var zm = global::UnityEngine.Object.FindFirstObjectByType<global::Zombera.Systems.ZombieManager>();
if (zm != null)
{
    var so = new global::UnityEditor.SerializedObject(zm);
    foreach (var f in new string[] { "maxManagedZombies", "minimumRuntimeZombieBudget", "maxManagedZombiesHardCap", "minimumNearbyZombieCount" })
    {
        var p = so.FindProperty(f);
        if (p != null) sb.Append("ZombieManager.").Append(f).Append(" = ").Append(p.intValue).Append('\n');
    }
}
else sb.Append("ZombieManager not present in this scene\n");

// Frame budget reference, so the numbers above can be read against something real.
sb.Append("\nApplication.targetFrameRate=").Append(global::UnityEngine.Application.targetFrameRate)
  .Append(" vSync=").Append(global::UnityEngine.QualitySettings.vSyncCount)
  .Append(" qualityLODBias=").Append(global::UnityEngine.QualitySettings.lodBias)
  .Append(" maxLODLevel=").Append(global::UnityEngine.QualitySettings.maximumLODLevel)
  .Append('\n');

global::System.IO.File.AppendAllText(@"A:\Zombera\artifacts\lod-decision-inputs.txt",
    "\n===== " + global::System.DateTime.Now.ToString("u") + " =====\n" + sb);
return sb.ToString();
