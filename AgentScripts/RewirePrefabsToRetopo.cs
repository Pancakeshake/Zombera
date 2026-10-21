// Point each Zombie_* prefab's SkinnedMeshRenderer at its retopo mesh + retopo material.
//
// STATE THIS CHANGES, and why it is needed. Every one of the eleven zombie prefabs renders the ORIGINAL
// dense mesh (6,940-7,292 tris). The retopos were published into `Retopo/` folders and then referenced by
// nothing, so no visual change was ever visible in the game. This is the step that puts them in front of the
// player.
//
// WHAT IS SWAPPED AND WHAT IS NOT:
//   - `sharedMesh`       -> the retopo FBX's mesh
//   - `sharedMaterials`  -> the retopo material (which now mirrors the original's render state; see
//                           FixRetopoMaterials)
//   - bones / rootBone   -> KEPT. The retopo FBX carries the same 24-bone Humanoid skeleton with the same
//                           bone names, so the prefab's existing transform hierarchy still drives it. The
//                           mesh's own bindposes come from the FBX and are what Unity skins against.
//
// A backup of every prefab is written before it is touched, because a mesh swap that binds wrongly is not
// visible from the asset side - it shows up as a collapsed or exploded character in play, and the fix is to
// restore the prefab rather than to reason about it.
//
// Entry point: RewirePrefabsToRetopo.Apply
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class RewirePrefabsToRetopo
    {
        // prefab path -> retopo mesh FBX, retopo material.
        private static readonly (string Prefab, string Fbx, string Mat)[] Targets =
        {
            ("Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
             "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.fbx",
             "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
             "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.fbx",
             "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab",
             "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.fbx",
             "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab",
             "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.fbx",
             "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",
             "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.fbx",
             "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
             "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx",
             "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab",
             "Assets/01_Game/04_Zombies/Assets/Mechanic/Retopo/Mechanic_Retopo.fbx",
             "Assets/01_Game/04_Zombies/Assets/Mechanic/Retopo/Mechanic_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab",
             "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.fbx",
             "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab",
             "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.fbx",
             "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab",
             "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.fbx",
             "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab",
             "Assets/00_Inbox/Models/Nurse_Retopo.fbx",
             null),
        };

        private const string BackupRoot = "artifacts/prefab-backup-before-retopo-rewire";

        internal static string Apply()
        {
            var log = new StringBuilder();
            string projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            string backupDir = Path.Combine(projectRoot, BackupRoot);
            Directory.CreateDirectory(backupDir);

            int done = 0;
            foreach (var t in Targets)
            {
                string label = Path.GetFileName(t.Prefab);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(t.Prefab);
                if (prefab == null) { log.AppendLine($"{label}: PREFAB NOT FOUND"); continue; }

                string backup = Path.Combine(backupDir, label);
                if (!File.Exists(backup)) File.Copy(Path.Combine(projectRoot, t.Prefab), backup);

                // The retopo mesh comes from the FBX's own renderer, so its bindposes travel with it.
                var fbxRoot = AssetDatabase.LoadAssetAtPath<GameObject>(t.Fbx);
                if (fbxRoot == null) { log.AppendLine($"{label}: RETOPO FBX NOT FOUND ({t.Fbx})"); continue; }
                var fbxSmr = fbxRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (fbxSmr == null || fbxSmr.sharedMesh == null)
                {
                    log.AppendLine($"{label}: retopo FBX has no skinned mesh"); continue;
                }
                Mesh retopoMesh = fbxSmr.sharedMesh;

                var mat = t.Mat != null ? AssetDatabase.LoadAssetAtPath<Material>(t.Mat) : null;
                if (t.Mat != null && mat == null) log.AppendLine($"{label}: NOTE retopo material not found, "
                                                                  + "keeping the prefab's existing one");

                var instance = PrefabUtility.LoadPrefabContents(t.Prefab);
                try
                {
                    var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                    if (smr == null) { log.AppendLine($"{label}: prefab has no SkinnedMeshRenderer"); continue; }

                    Mesh was = smr.sharedMesh;
                    string wasName = was != null ? $"{was.name} ({was.triangles.Length / 3} tris)" : "null";

                    smr.sharedMesh = retopoMesh;
                    if (mat != null)
                    {
                        var slots = new Material[Mathf.Max(1, smr.sharedMaterials.Length)];
                        for (int i = 0; i < slots.Length; i++) slots[i] = mat;
                        smr.sharedMaterials = slots;
                    }

                    PrefabUtility.SaveAsPrefabAsset(instance, t.Prefab);
                    done++;
                    log.AppendLine($"{label}");
                    log.AppendLine($"    mesh  {wasName}  ->  {retopoMesh.name} ({retopoMesh.triangles.Length / 3} tris)");
                    log.AppendLine($"    mat   -> {(mat != null ? mat.name : "(unchanged)")}");
                    log.AppendLine($"    bones {smr.bones.Length} kept, rootBone={(smr.rootBone != null ? smr.rootBone.name : "null")}, " +
                                   $"bindposes={retopoMesh.bindposes.Length}");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(instance);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            log.AppendLine($"prefabs rewired: {done}/{Targets.Length}");
            log.AppendLine($"prefab backups: {backupDir}");
            return log.ToString();
        }
    }
}
