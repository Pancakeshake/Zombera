// Rewire a SUBSET of zombie prefabs to their retopo mesh + material, from a comma-separated list.
//
// Same body as RewirePrefabsToRetopo, with the target list narrowed so a single character can be proved in
// Unity before the rest are touched. The full-set entry point stays in RewirePrefabsToRetopo.cs.
//
// Entry point: RewireOnePrefab.Apply "Patient"
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class RewireOnePrefab
    {
        private class Entry
        {
            internal string Key;
            internal string Prefab;
            internal string Fbx;
            internal string Mat;
        }

        private static readonly Entry[] All =
        {
            new Entry { Key = "Civilian", Prefab = "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab", Fbx = "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.fbx", Mat = "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.mat" },
            new Entry { Key = "Construction", Prefab = "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab", Fbx = "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.fbx", Mat = "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.mat" },
            new Entry { Key = "Farmer", Prefab = "Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab", Fbx = "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.fbx", Mat = "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.mat" },
            new Entry { Key = "Firefighter", Prefab = "Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab", Fbx = "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.fbx", Mat = "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.mat" },
            new Entry { Key = "Hazmat", Prefab = "Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab", Fbx = "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.fbx", Mat = "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.mat" },
            new Entry { Key = "Patient", Prefab = "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab", Fbx = "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx", Mat = "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.mat" },
            new Entry { Key = "Mechanic", Prefab = "Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab", Fbx = "Assets/01_Game/04_Zombies/Assets/Mechanic/Retopo/Mechanic_Retopo.fbx", Mat = "Assets/01_Game/04_Zombies/Assets/Mechanic/Retopo/Mechanic_Retopo.mat" },
            new Entry { Key = "Soldier", Prefab = "Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab", Fbx = "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.fbx", Mat = "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.mat" },
            new Entry { Key = "Swat", Prefab = "Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab", Fbx = "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.fbx", Mat = "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.mat" },
            new Entry { Key = "Stripper", Prefab = "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab", Fbx = "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.fbx", Mat = "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.mat" },
            new Entry { Key = "Nurse", Prefab = "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab", Fbx = "Assets/00_Inbox/Models/Nurse_Retopo.fbx", Mat = null },
        };

        private const string BackupRoot = "artifacts/prefab-backup-before-retopo-rewire";

        internal static string Apply()
        {
            var log = new StringBuilder();
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // The CLI's `run_script` takes no positional arguments, so the selection comes from an
            // environment variable. Empty means "every entry", which is also the whole-set path.
            // `System.` qualified: this namespace tree contains `Zombera.Environment`, so a bare
            // `Environment.GetEnvironmentVariable` binds to the namespace and fails to compile.
            string only = System.Environment.GetEnvironmentVariable("ZOMBERA_REWIRE_ONLY") ?? string.Empty;
            foreach (var k in only.Split(','))
                if (k.Trim().Length > 0) wanted.Add(k.Trim());
            log.AppendLine($"selection: {(wanted.Count == 0 ? "ALL" : string.Join(",", wanted))}");

            string projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            string backupDir = Path.Combine(projectRoot, BackupRoot);
            Directory.CreateDirectory(backupDir);

            int done = 0, considered = 0;
            foreach (var t in All)
            {
                if (wanted.Count > 0 && !wanted.Contains(t.Key)) continue;
                considered++;
                string label = Path.GetFileName(t.Prefab);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(t.Prefab);
                if (prefab == null) { log.AppendLine($"{label}: PREFAB NOT FOUND"); continue; }

                string backup = Path.Combine(backupDir, label);
                if (!File.Exists(backup)) File.Copy(Path.Combine(projectRoot, t.Prefab), backup);

                var fbxRoot = AssetDatabase.LoadAssetAtPath<GameObject>(t.Fbx);
                if (fbxRoot == null) { log.AppendLine($"{label}: RETOPO FBX NOT FOUND ({t.Fbx})"); continue; }
                var fbxSmr = fbxRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (fbxSmr == null || fbxSmr.sharedMesh == null)
                {
                    log.AppendLine($"{label}: retopo FBX has no skinned mesh"); continue;
                }
                Mesh retopoMesh = fbxSmr.sharedMesh;
                var mat = string.IsNullOrEmpty(t.Mat) ? null : AssetDatabase.LoadAssetAtPath<Material>(t.Mat);

                var instance = PrefabUtility.LoadPrefabContents(t.Prefab);
                try
                {
                    var smr = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                    if (smr == null) { log.AppendLine($"{label}: prefab has no SkinnedMeshRenderer"); continue; }
                    Mesh was = smr.sharedMesh;
                    // A bind sanity figure, reported rather than assumed: these must agree with the bones
                    // the prefab actually drives, or the character renders collapsed no matter how correct
                    // the asset references look.
                    int bones = smr.bones != null ? smr.bones.Length : 0;
                    int bindposes = retopoMesh.bindposes != null ? retopoMesh.bindposes.Length : 0;

                    smr.sharedMesh = retopoMesh;
                    if (mat != null)
                    {
                        var slots = new Material[Mathf.Max(1, smr.sharedMaterials.Length)];
                        for (int i = 0; i < slots.Length; i++) slots[i] = mat;
                        smr.sharedMaterials = slots;
                    }
                    PrefabUtility.SaveAsPrefabAsset(instance, t.Prefab);
                    done++;
                    log.AppendLine($"{t.Key}: {was?.triangles.Length / 3 ?? 0} tris -> " +
                                   $"{retopoMesh.triangles.Length / 3} tris, bones={bones}, bindposes={bindposes}, " +
                                   $"mat={(mat != null ? mat.name : "(unchanged)")}");
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(instance);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            log.AppendLine($"rewired {done}/{considered} considered");
            return log.ToString();
        }
    }
}
