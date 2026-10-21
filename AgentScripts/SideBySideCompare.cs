// Render the ORIGINAL character and its RETOPO side by side, under identical lighting.
//
// Every materials change in this session has been made by comparing NUMBERS, and the two attempts went the
// wrong way in turn: a constant 0.15 read as too glossy, then matching the packed roughness maps read as
// too bright, then matching the originals' 0.10 with highlights off read as too dark. Numbers cannot settle
// this - the question is what the two look like next to each other, and that has never been rendered.
//
// Both instances are the SAME character, so silhouette, texture and lighting rig are held constant and the
// only variable is the material and mesh. Original on the left, retopo on the right.
var sb = new global::System.Text.StringBuilder();
var scene = global::UnityEngine.SceneManagement.SceneManager.GetActiveScene();

foreach (var n in new[] { "RetopoNine", "PrefabLineup", "GlossCheck", "SideBySide" })
{
    var o = global::UnityEngine.GameObject.Find(n);
    if (o != null) global::UnityEngine.Object.DestroyImmediate(o);
}
foreach (var n in new[] { "Nurse_Zombie", "Nurse_Retopo" })
{
    var g = global::UnityEngine.GameObject.Find(n);
    if (g != null) g.SetActive(false);
}

// character -> { prefab (original mesh), retopo fbx }
string[][] jobs = {
    new[] { "Patient", "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
                       "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx" },
    new[] { "Civilian", "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
                        "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.fbx" },
    new[] { "Hazmat", "Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",
                      "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.fbx" },
    new[] { "Construction", "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
                            "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.fbx" },
};

var root = new global::UnityEngine.GameObject("SideBySide");
float rowZ = 0f;
foreach (var job in jobs)
{
    var original = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(job[1]);
    var retopo = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(job[2]);
    if (original == null || retopo == null) { sb.Append(job[0]).Append(": missing asset\n"); continue; }

    var a = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(original, scene);
    var b = (global::UnityEngine.GameObject)global::UnityEngine.Object.Instantiate(retopo);
    a.transform.SetParent(root.transform, false);
    b.transform.SetParent(root.transform, false);
    a.transform.position = new global::UnityEngine.Vector3(-0.55f, 0f, rowZ);
    b.transform.position = new global::UnityEngine.Vector3(0.55f, 0f, rowZ);
    a.transform.rotation = global::UnityEngine.Quaternion.identity;
    b.transform.rotation = global::UnityEngine.Quaternion.identity;
    foreach (var an in a.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;
    foreach (var an in b.GetComponentsInChildren<global::UnityEngine.Animator>(true)) an.enabled = false;

    var sa = a.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
    var sm = b.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
    sb.Append(job[0].PadRight(14))
      .Append(" L(original) verts=").Append(sa != null && sa.sharedMesh != null ? sa.sharedMesh.vertexCount : -1)
      .Append(" mat=").Append(sa != null && sa.sharedMaterial != null ? sa.sharedMaterial.name : "<null>")
      .Append(" smooth=").Append(sa != null && sa.sharedMaterial != null && sa.sharedMaterial.HasProperty("_Smoothness")
          ? sa.sharedMaterial.GetFloat("_Smoothness").ToString("F3") : "?")
      .Append(" | R(retopo) verts=").Append(sm != null && sm.sharedMesh != null ? sm.sharedMesh.vertexCount : -1)
      .Append(" mat=").Append(sm != null && sm.sharedMaterial != null ? sm.sharedMaterial.name : "<null>")
      .Append(" smooth=").Append(sm != null && sm.sharedMaterial != null && sm.sharedMaterial.HasProperty("_Smoothness")
          ? sm.sharedMaterial.GetFloat("_Smoothness").ToString("F3") : "?")
      .Append('\n');
    rowZ += 2.2f;
}

sb.Append("\nrows: Patient, Civilian, Hazmat, Construction (left = ORIGINAL, right = RETOPO)\n");
sb.Append("rowsZ=0..").Append(rowZ.ToString("F1")).Append('\n');
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\side-by-side.txt", sb.ToString());
return sb.ToString();

