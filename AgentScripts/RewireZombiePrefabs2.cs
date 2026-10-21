// Rewire the three prefabs that live directly in 04_Zombies rather than in a character subfolder.
//
// The first pass reported "prefab not found" for Farmer and Firefighter because their paths were guessed
// from the character folder convention. Nurse was found, but its mesh landed on the shared
// `Assets/00_Inbox/Models/Nurse_Retopo.fbx` while a project-local retopo exists beside it - so it is
// repointed at the copy that ships with the character.
//
// Same rules as the batch rewire: mesh and bones only, resolved BY NAME against the instance hierarchy,
// saved through PrefabUtility so the change reaches disk.
var sb = new global::System.Text.StringBuilder();

string[][] jobs = {
    new[] { "Farmer",      "Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab",      "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.fbx" },
    new[] { "Firefighter", "Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab", "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.fbx" },
};

int ok = 0, bad = 0;

foreach (var job in jobs)
{
    var character = job[0];
    var prefabPath = job[1];
    var retopoFbx = job[2];

    var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(prefabPath);
    if (prefab == null) { sb.Append(character.PadRight(16)).Append(" prefab NOT FOUND: ").Append(prefabPath).Append('\n'); bad++; continue; }
    var retopoPrefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(retopoFbx);
    if (retopoPrefab == null) { sb.Append(character.PadRight(16)).Append(" retopo NOT FOUND: ").Append(retopoFbx).Append('\n'); bad++; continue; }

    global::UnityEngine.SkinnedMeshRenderer src = null;
    foreach (var s in retopoPrefab.GetComponentsInChildren<global::UnityEngine.SkinnedMeshRenderer>(true))
        if (s.sharedMesh != null && s.sharedMesh.vertexCount > 0 && s.bones != null && s.bones.Length > 0) { src = s; break; }
    if (src == null) { sb.Append(character.PadRight(16)).Append(" retopo has no bound renderer\n"); bad++; continue; }

    var mesh = src.sharedMesh;
    var names = new string[src.bones.Length];
    for (int i = 0; i < src.bones.Length; i++) names[i] = src.bones[i] != null ? src.bones[i].name : null;
    var rootName = src.rootBone != null ? src.rootBone.name : null;
    var mat = src.sharedMaterials.Length > 0 ? src.sharedMaterials[0] : null;

    var instance = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
    var target = instance.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
    if (target == null)
    {
        global::UnityEngine.Object.DestroyImmediate(instance);
        sb.Append(character.PadRight(16)).Append(" prefab has no SkinnedMeshRenderer\n"); bad++; continue;
    }

    var oldMesh = target.sharedMesh != null ? target.sharedMesh.name : "<null>";
    target.sharedMesh = mesh;

    var lookup = new global::System.Collections.Generic.Dictionary<string, global::UnityEngine.Transform>();
    foreach (var t in instance.GetComponentsInChildren<global::UnityEngine.Transform>(true))
        if (!lookup.ContainsKey(t.name)) lookup[t.name] = t;

    var resolved = new global::UnityEngine.Transform[names.Length];
    int missing = 0;
    for (int i = 0; i < names.Length; i++)
    {
        if (names[i] == null) continue;
        global::UnityEngine.Transform f;
        if (lookup.TryGetValue(names[i], out f)) resolved[i] = f; else missing++;
    }
    target.bones = resolved;
    if (rootName != null && lookup.ContainsKey(rootName)) target.rootBone = lookup[rootName];
    if (mat != null)
    {
        var mats = target.sharedMaterials;
        if (mats.Length > 0) { mats[0] = mat; target.sharedMaterials = mats; }
    }

    global::UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
    global::UnityEngine.Object.DestroyImmediate(instance);

    var check = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(prefabPath);
    var chk = check.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
    int unresolved = 0;
    if (chk != null && chk.bones != null) foreach (var b in chk.bones) if (b == null) unresolved++;
    bool good = chk != null && chk.sharedMesh == mesh && unresolved == 0;

    sb.Append(character.PadRight(16))
      .Append(" ").Append(oldMesh).Append(" -> ").Append(mesh.name)
      .Append(" verts=").Append(mesh.vertexCount)
      .Append(" bones=").Append(chk != null && chk.bones != null ? chk.bones.Length : 0)
      .Append(" unresolved=").Append(unresolved)
      .Append(" missingByName=").Append(missing)
      .Append(" mat=").Append(mat != null ? mat.name : "<none>")
      .Append("  ").Append(good ? "OK" : "CHECK").Append('\n');
    if (good) ok++; else bad++;
}

// The Nurse prefab's mesh is repointed at the character-local copy, which is the one this project ships.
{
    var prefabPath = "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab";
    var localRetopo = "Assets/01_Game/04_Zombies/Assets/Nurse/Retopo/Nurse_Retopo.fbx";
    var localPrefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(localRetopo);
    if (localPrefab == null)
    {
        sb.Append("\nNurse: no project-local retopo at ").Append(localRetopo)
          .Append(" - keeping the shared 00_Inbox copy\n");
    }
    else
    {
        global::UnityEngine.SkinnedMeshRenderer src = null;
        foreach (var s in localPrefab.GetComponentsInChildren<global::UnityEngine.SkinnedMeshRenderer>(true))
            if (s.sharedMesh != null && s.sharedMesh.vertexCount > 0) { src = s; break; }
        var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(prefabPath);
        if (src != null && prefab != null)
        {
            var instance = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
            var target = instance.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
            if (target != null)
            {
                target.sharedMesh = src.sharedMesh;
                global::UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
                sb.Append("\nNurse: mesh repointed to the project-local retopo (verts=")
                  .Append(src.sharedMesh.vertexCount).Append(")\n");
            }
            global::UnityEngine.Object.DestroyImmediate(instance);
        }
    }
}

global::UnityEditor.AssetDatabase.SaveAssets();
global::UnityEditor.AssetDatabase.Refresh();
sb.Append("\nok=").Append(ok).Append(" bad=").Append(bad).Append('\n');

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\rewire-prefabs-2.txt", sb.ToString());
return sb.ToString();

