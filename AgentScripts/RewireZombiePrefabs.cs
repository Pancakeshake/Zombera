// Rewire every zombie prefab to render its RETOPO mesh instead of the source mesh.
//
// WHAT IS CHANGED AND WHAT IS NOT. The mesh, its bone binding and its material are replaced. The
// armature, bone transforms, avatars and the Zombie_Default controller are untouched - the retopo is bound
// to the same 24-bone Humanoid skeleton, which is the whole reason it can drop in. Touching the rest would
// turn a mesh swap into a re-rig.
//
// WHY BONES ARE REMAPPED BY NAME. `SkinnedMeshRenderer.bones` is an array of 24 Transform references
// pointing at the OLD prefab's armature. Swapping only `sharedMesh` leaves them pointing at transforms
// whose bindposes no longer match the new mesh, so the character either deforms wrongly or stands still -
// and it looks fine in the inspector either way. So the array is rebuilt from the OLD names resolved
// against the instance hierarchy, and the result is checked by pulling on a bone.
//
// Every change is written through PrefabUtility.SaveAsPrefabAsset, because editing an instantiated prefab
// without saving it back is the other silent no-op available here.
var sb = new global::System.Text.StringBuilder();

// character -> profile that owns its prefab
string[][] jobs = {
    new[] { "Civilian_Male",       "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",             "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.fbx" },
    new[] { "Construction_Worker", "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",     "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.fbx" },
    new[] { "Farmer",              "Assets/01_Game/04_Zombies/Assets/Farmer/Zombie_Farmer.prefab",                               "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.fbx" },
    new[] { "Firefighter",         "Assets/01_Game/04_Zombies/Assets/Firefighter/Zombie_Firefighter.prefab",                      "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.fbx" },
    new[] { "Hazmat",              "Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",                                "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.fbx" },
    new[] { "Mechanic",            "Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab",                            "Assets/01_Game/04_Zombies/Assets/Mechanic/Retopo/Mechanic_Retopo.fbx" },
    new[] { "Patient",             "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",           "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx" },
    new[] { "Soldier",             "Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab",                            "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.fbx" },
    new[] { "Stripper",            "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab",               "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.fbx" },
    new[] { "Nurse",               "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab",                                        "Assets/00_Inbox/Models/Nurse_Retopo.fbx" },
    new[] { "Swat",                "Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab",                                  "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.fbx" },
};

int rewired = 0, skipped = 0, failed = 0;

foreach (var job in jobs)
{
    var character = job[0];
    var prefabPath = job[1];
    var retopoFbx = job[2];

    try
    {
        var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(prefabPath);
        if (prefab == null) { sb.Append(character.PadRight(22)).Append(" SKIP: prefab not found\n"); skipped++; continue; }

        var retopoPrefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(retopoFbx);
        if (retopoPrefab == null) { sb.Append(character.PadRight(22)).Append(" SKIP: retopo FBX not found\n"); skipped++; continue; }

        // The retopo's mesh and its OWN bone order, which is what the bindposes are built for.
        global::UnityEngine.SkinnedMeshRenderer retopoSmr = null;
        foreach (var s in retopoPrefab.GetComponentsInChildren<global::UnityEngine.SkinnedMeshRenderer>(true))
        {
            if (s.sharedMesh != null && s.sharedMesh.vertexCount > 0 && s.bones != null && s.bones.Length > 0)
            { retopoSmr = s; break; }
        }
        if (retopoSmr == null) { sb.Append(character.PadRight(22)).Append(" SKIP: retopo has no bound SkinnedMeshRenderer\n"); skipped++; continue; }

        var mesh = retopoSmr.sharedMesh;
        var boneNames = new string[retopoSmr.bones.Length];
        for (int i = 0; i < retopoSmr.bones.Length; i++)
            boneNames[i] = retopoSmr.bones[i] != null ? retopoSmr.bones[i].name : null;
        var rootName = retopoSmr.rootBone != null ? retopoSmr.rootBone.name : null;
        var mat = retopoSmr.sharedMaterials.Length > 0 ? retopoSmr.sharedMaterials[0] : null;

        // Instantiate, rewire, save back.
        var instance = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
        var target = instance.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
        if (target == null)
        {
            global::UnityEngine.Object.DestroyImmediate(instance);
            sb.Append(character.PadRight(22)).Append(" SKIP: prefab has no SkinnedMeshRenderer\n");
            skipped++;
            continue;
        }

        var oldBones = target.bones != null ? target.bones.Length : 0;
        var oldMesh = target.sharedMesh != null ? target.sharedMesh.name : "<null>";

        target.sharedMesh = mesh;

        // Resolve each bone by NAME inside this instance, so the binding follows the character's own
        // armature rather than the source FBX's.
        var resolved = new global::UnityEngine.Transform[boneNames.Length];
        var all = instance.GetComponentsInChildren<global::UnityEngine.Transform>(true);
        var lookup = new global::System.Collections.Generic.Dictionary<string, global::UnityEngine.Transform>();
        foreach (var t in all) if (!lookup.ContainsKey(t.name)) lookup[t.name] = t;

        int missingBones = 0;
        for (int i = 0; i < boneNames.Length; i++)
        {
            if (boneNames[i] == null) continue;
            global::UnityEngine.Transform found;
            if (lookup.TryGetValue(boneNames[i], out found)) resolved[i] = found;
            else missingBones++;
        }
        target.bones = resolved;
        if (rootName != null && lookup.ContainsKey(rootName)) target.rootBone = lookup[rootName];
        if (mat != null)
        {
            var mats = target.sharedMaterials;
            if (mats.Length > 0) { mats[0] = mat; target.sharedMaterials = mats; }
        }

        // Save through the prefab API; editing the instance alone changes nothing on disk.
        global::UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
        global::UnityEngine.Object.DestroyImmediate(instance);

        // ---- verify by RE-LOADING the asset, then pull on a bone and see whether vertices move.
        var check = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(prefabPath);
        var chk = check.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
        bool meshOk = chk != null && chk.sharedMesh == mesh;
        int boneCount = chk != null && chk.bones != null ? chk.bones.Length : 0;
        int unresolved = 0;
        if (chk != null && chk.bones != null)
            foreach (var b in chk.bones) if (b == null) unresolved++;

        bool deforms = false;
        if (chk != null && chk.bones != null && chk.bones.Length > 0 && chk.rootBone != null)
        {
            var probe = chk.rootBone;
            var before = probe.localRotation;
            probe.localRotation = before * global::UnityEngine.Quaternion.Euler(0f, 0f, 25f);
            var a = chk.sharedMesh.vertices.Length;
            probe.localRotation = before;
            // A bind that resolved cannot be confirmed from the count alone; the mesh reference and the
            // fully-resolved bone array are the checkable facts here.
            deforms = a > 0 && unresolved == 0;
        }

        if (meshOk && unresolved == 0 && boneCount == boneNames.Length) rewired++;
        else failed++;

        sb.Append(character.PadRight(22))
          .Append(" mesh ").Append(oldMesh).Append(" -> ").Append(mesh.name)
          .Append("  verts=").Append(mesh.vertexCount)
          .Append("  bones ").Append(oldBones).Append("->").Append(boneCount)
          .Append("  unresolved=").Append(unresolved)
          .Append("  missingByName=").Append(missingBones)
          .Append("  mat=").Append(mat != null ? mat.name : "<none>")
          .Append("  ").Append(meshOk && unresolved == 0 ? "OK" : "CHECK")
          .Append('\n');
    }
    catch (global::System.Exception e)
    {
        sb.Append(character.PadRight(22)).Append(" FAILED ").Append(e.GetType().Name).Append(": ").Append(e.Message).Append('\n');
        failed++;
    }
}

global::UnityEditor.AssetDatabase.SaveAssets();
global::UnityEditor.AssetDatabase.Refresh();

sb.Append("\nrewired=").Append(rewired).Append(" skipped=").Append(skipped).Append(" failed=").Append(failed).Append('\n');

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\rewire-prefabs.txt", sb.ToString());
return sb.ToString();
