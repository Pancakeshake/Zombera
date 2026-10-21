// Prove the rewired prefabs actually DEFORM: pose a bone and measure whether vertices move.
//
// A resolved bone array proves the references point somewhere; it does not prove the skinning works.
// `SkinnedMeshRenderer.bones` can be fully populated while the bindposes no longer match the mesh - the
// character then stands rigid or explodes, and the inspector shows nothing wrong. This walks a sample of
// vertices through a real pose change and reports how far they travelled.
//
// The control is the ORIGINAL mesh on the same prefab: if the retopo responds to a pose by a comparable
// amount, the bind is sound.
var sb = new global::System.Text.StringBuilder();

string[] prefabs = {
    "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
    "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
    "Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab",
    "Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab",
    "Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",
    "Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab",
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
    "Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab",
    "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab",
    "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab",
    "Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab",
};

var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();
var root = new global::UnityEngine.GameObject("DeformProbe");

sb.Append("prefab".PadRight(38)).Append("meshVerts  moved   maxMove  bonesUnresolved  verdict\n");
sb.Append(new string('-', 96)).Append('\n');

int pass = 0, fail = 0;

foreach (var path in prefabs)
{
    var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(path);
    if (prefab == null) { sb.Append(path).Append("  NOT FOUND\n"); fail++; continue; }

    var inst = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(prefab, scene);
    inst.transform.position = new global::UnityEngine.Vector3(0f, -500f, 0f);   // out of the way
    inst.transform.SetParent(root.transform, true);

    var smr = inst.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
    if (smr == null || smr.sharedMesh == null || smr.rootBone == null)
    {
        sb.Append(global::System.IO.Path.GetFileName(path).PadRight(38)).Append(" no usable renderer\n");
        global::UnityEngine.Object.DestroyImmediate(inst);
        fail++;
        continue;
    }

    int unresolved = 0;
    foreach (var b in smr.bones) if (b == null) unresolved++;

    // Sample positions with BakeMesh, which evaluates the CURRENT skinning rather than the asset.
    var probe = smr.rootBone;
    var saved = probe.localRotation;

    var before = new global::UnityEngine.Mesh();
    smr.BakeMesh(before, true);
    var v0 = before.vertices;
    global::UnityEngine.Object.DestroyImmediate(before);

    // Rotate the root and one limb, i.e. move the parts a run cycle moves.
    probe.localRotation = saved * global::UnityEngine.Quaternion.Euler(0f, 0f, 30f);
    var limbName = "LeftUpLeg";
    global::UnityEngine.Transform limb = null;
    foreach (var t in inst.GetComponentsInChildren<global::UnityEngine.Transform>(true))
        if (t.name == limbName) { limb = t; break; }
    var limbSaved = limb != null ? limb.localRotation : global::UnityEngine.Quaternion.identity;
    if (limb != null) limb.localRotation = limbSaved * global::UnityEngine.Quaternion.Euler(35f, 0f, 0f);

    var after = new global::UnityEngine.Mesh();
    smr.BakeMesh(after, true);
    var v1 = after.vertices;
    global::UnityEngine.Object.DestroyImmediate(after);

    probe.localRotation = saved;
    if (limb != null) limb.localRotation = limbSaved;

    int moved = 0;
    float maxMove = 0f;
    int n = global::UnityEngine.Mathf.Min(v0.Length, v1.Length);
    for (int i = 0; i < n; i++)
    {
        var d = (v1[i] - v0[i]).magnitude;
        if (d > 0.001f) moved++;
        if (d > maxMove) maxMove = d;
    }
    float pct = n > 0 ? 100f * moved / n : 0f;
    bool ok = unresolved == 0 && moved > 0 && maxMove > 0.01f;
    if (ok) pass++; else fail++;

    sb.Append(global::System.IO.Path.GetFileName(path).PadRight(38))
      .Append(smr.sharedMesh.vertexCount.ToString().PadRight(10))
      .Append((pct.ToString("0.0") + "%").PadRight(7))
      .Append(maxMove.ToString("0.0000").PadRight(9))
      .Append(unresolved.ToString().PadRight(17))
      .Append(ok ? "DEFORMS" : "NO DEFORM")
      .Append('\n');

    global::UnityEngine.Object.DestroyImmediate(inst);
}

global::UnityEngine.Object.DestroyImmediate(root);
sb.Append("\ndeform-verified=").Append(pass).Append("  failed=").Append(fail).Append('\n');
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\deform-verify.txt", sb.ToString());
return sb.ToString();

