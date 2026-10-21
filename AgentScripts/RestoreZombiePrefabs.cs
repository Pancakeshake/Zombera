// Restore every zombie prefab from the backup taken immediately before the retopo rewire.
//
// WHY. Swapping `sharedMesh` to a retopo FBX's mesh does NOT bind correctly. Rendered through Unity, all
// eleven prefabs came back as a collapsed, exploded figure: the retopo FBXs carry a metre-scale armature
// (object scale 1.0, vertices in metres) while these prefabs' skeletons are the source FBXs' centimetre
// rigs (armature scale 0.01, bones AND vertices in centimetres). Unity derives the skinning transform from
// the FILE'S OWN armature, so a metre bindpose on a centimetre skeleton collapses the mesh - and the swap
// itself reports nothing wrong, because every reference resolves and every mesh has the right triangle count.
//
// The backup is a plain file copy, so restoring is a copy back rather than a reconstruction.
//
// Entry point: RestoreZombiePrefabs.Apply
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class RestoreZombiePrefabs
    {
        private const string BackupRoot = "artifacts/prefab-backup-before-retopo-rewire";

        // Where each backed-up prefab belongs. The backup is keyed by the prefab's file name, which is not
        // always enough to locate it (two `Zombie_Farmer.prefab`-shaped files live in different folders), so
        // the destination is spelled out.
        private static readonly (string BackupName, string Destination)[] Map =
        {
            ("Zombie_Civilian_Zombie.prefab",
             "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab"),
            ("Zombie_Construction_Zombie.prefab",
             "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab"),
            ("Zombie_Farmer.prefab", "Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab"),
            ("Zombie_Firefighter.prefab", "Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab"),
            ("Zombie_Hazmat.prefab", "Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab"),
            ("Zombie_Hospital_patient.prefab",
             "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab"),
            ("Zombie_Mechanic.prefab", "Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab"),
            ("Zombie_Military.prefab", "Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab"),
            ("Zombie_Swat_zombie.prefab",
             "Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab"),
            ("Zombie_Zombie_Stripper.prefab",
             "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab"),
            ("Zombie_Nurse.prefab", "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab"),
        };

        internal static string Apply()
        {
            var log = new StringBuilder();
            string projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            string backupDir = Path.Combine(projectRoot, BackupRoot);
            if (!Directory.Exists(backupDir))
                return $"backup directory not found: {backupDir}";

            int restored = 0;
            foreach (var entry in Map)
            {
                string src = Path.Combine(backupDir, entry.BackupName);
                string dst = Path.Combine(projectRoot, entry.Destination);
                if (!File.Exists(src)) { log.AppendLine($"{entry.BackupName}: NO BACKUP"); continue; }
                if (!File.Exists(dst)) { log.AppendLine($"{entry.BackupName}: DESTINATION MISSING"); continue; }
                File.Copy(src, dst, true);
                restored++;
                log.AppendLine($"restored {entry.BackupName} -> {entry.Destination}");
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            log.AppendLine($"prefabs restored: {restored}/{Map.Length}");
            return log.ToString();
        }
    }
}
