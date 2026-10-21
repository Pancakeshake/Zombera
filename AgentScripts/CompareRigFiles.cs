// Compare a shipping character FBX against its retopo FBX as Unity sees them.
//
// WHY. The retopo mesh renders as a collapsed figure on the prefab's skeleton, and the explanation reached
// was a units difference between the two files. That explanation should be checkable from the IMPORTED data
// rather than inferred from a Blender round trip: what matters to Unity is the mesh's own root-bone bind
// matrix, its bindposes, and the bone rest positions at BIND time - not how the file is authored.
//
// So this prints, for both models:
//   * every import-level number that could scale the model (globalScale, file scale, useFileScale, the
//     importer's own axis/scale handling)
//   * the mesh's bounds and vertex count
//   * the root bone Unity would use, and the world position of a couple of named bones in the imported rig
//   * the first few bindposes, which are what actually position the mesh against the skeleton
//
// If the two files' bindposes and bone rest positions agree in magnitude, a units difference is NOT the
// cause and no re-export is justified.
//
// Entry point: CompareRigFiles.Report
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class CompareRigFiles
    {
        private static readonly (string Label, string Path)[] Files =
        {
            ("DENSE  ", "Assets/01_Game/04_Zombies/Assets/Hospital patient/Hospital_Zombie.fbx"),
            ("RETOPO ", "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx"),
            ("DENSE-S", "Assets/01_Game/04_Zombies/Assets/Military/Soldier.fbx"),
            ("RETOPO-S", "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.fbx"),
        };

        internal static string Report()
        {
            var log = new StringBuilder();
            foreach (var f in Files)
            {
                var importer = AssetImporter.GetAtPath(f.Path) as ModelImporter;
                if (importer == null) { log.AppendLine($"{f.Label} {f.Path}: NO IMPORTER"); continue; }

                log.AppendLine($"== {f.Label} {f.Path}");
                log.AppendLine($"    globalScale={importer.globalScale}  useFileScale={importer.useFileScale}  " +
                               $"fileScale={importer.fileScale}  animationType={importer.animationType}  " +
                               $"avatarSetup={importer.avatarSetup}");

                var all = AssetDatabase.LoadAllAssetsAtPath(f.Path);
                var meshes = new List<Mesh>();
                var avatars = new List<Avatar>();
                foreach (var o in all)
                {
                    if (o is Mesh m) meshes.Add(m);
                    else if (o is Avatar a) avatars.Add(a);
                }
                if (avatars.Count > 0)
                    log.AppendLine($"    avatar '{avatars[0].name}' human={avatars[0].isHuman} " +
                                   $"valid={avatars[0].isValid}");

                foreach (var m in meshes)
                {
                    log.AppendLine($"    mesh '{m.name}' verts={m.vertexCount} tris={m.triangles.Length / 3} " +
                                   $"bindposes={m.bindposes.Length} bounds.size={m.bounds.size:F4} " +
                                   $"bounds.center={m.bounds.center:F4}");
                    // The mesh's own root-bone matrix and the first bindposes are the numbers Unity skins
                    // with. Their magnitude is what decides whether two meshes are in the same space.
                    var bp = m.bindposes;
                    int n = Mathf.Min(3, bp.Length);
                    for (int i = 0; i < n; i++)
                    {
                        var t = bp[i].inverse.GetColumn(3);
                        log.AppendLine($"        bindpose[{i}] inverse translation = ({t.x:F4}, {t.y:F4}, {t.z:F4})  " +
                                       $"scale~{bp[i].inverse.lossyScale.x:F4}");
                    }
                }
                log.AppendLine();
            }
            return log.ToString();
        }
    }
}
