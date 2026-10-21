// Find the ModelImporter setting that puts a retopo FBX in the same space as the rig it must bind to.
//
// THE MEASUREMENT THAT PROMPTED THIS. Unity reports `fileScale = 0.01` for BOTH the shipping character FBX
// and the retopo FBX, but their geometry is authored differently, so the same 0.01 lands 100x apart:
//
//     dense   Patient_...    bounds.size = (1.2555, 1.7000, 0.3511)   bindpose inv translation 0.9586
//     retopo  Patient_Retopo bounds.size = (0.0136, 0.0038, 0.0170)   bindpose inv translation 0.0096
//
// The retopo is the right SHAPE and the right proportions - it is uniformly 100x too small, which is what
// makes it collapse onto a skeleton whose bones sit at metre distances. That is a property of the import,
// not of the file, so it should be fixable by a setting rather than by regenerating the asset.
//
// This tries the candidate settings in order, re-imports, and reports the resulting bounds for each, so the
// answer is read off the measurement instead of argued from the documentation. The winning combination is
// whatever brings `bounds.size` and the bindpose magnitude onto the dense figures.
//
// Entry point: ProbeImportScale.Apply
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class ProbeImportScale
    {
        private const string RetopoPath =
            "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.fbx";
        private const string DensePath =
            "Assets/01_Game/04_Zombies/Assets/Hospital patient/Hospital_Zombie.fbx";

        internal static string Apply()
        {
            var log = new StringBuilder();
            log.AppendLine("baseline:");
            log.AppendLine("  dense  " + Measure(DensePath));

            var candidates = new (string Label, bool UseFileScale, float GlobalScale)[]
            {
                ("as-is                          ", true, 1f),
                ("useFileScale=false, scale=1    ", false, 1f),
                ("useFileScale=false, scale=100  ", false, 100f),
                ("useFileScale=true,  scale=100  ", true, 100f),
            };

            var importer = AssetImporter.GetAtPath(RetopoPath) as ModelImporter;
            if (importer == null) return "no ModelImporter for " + RetopoPath;

            bool originalUseFileScale = importer.useFileScale;
            float originalGlobalScale = importer.globalScale;

            try
            {
                foreach (var c in candidates)
                {
                    importer.useFileScale = c.UseFileScale;
                    importer.globalScale = c.GlobalScale;
                    importer.SaveAndReimport();
                    log.AppendLine($"{c.Label} -> {Measure(RetopoPath)}");
                }
            }
            finally
            {
                // Leave the project exactly as found. This probe writes nothing it does not put back.
                importer.useFileScale = originalUseFileScale;
                importer.globalScale = originalGlobalScale;
                importer.SaveAndReimport();
                log.AppendLine($"restored: useFileScale={originalUseFileScale} globalScale={originalGlobalScale}");
                log.AppendLine($"after restore -> {Measure(RetopoPath)}");
            }
            return log.ToString();
        }

        private static string Measure(string path)
        {
            var meshes = AssetDatabase.LoadAllAssetsAtPath(path);
            foreach (var o in meshes)
            {
                if (!(o is Mesh m)) continue;
                var bp = m.bindposes;
                string bind = "n/a";
                if (bp.Length > 0)
                {
                    var t = bp[0].inverse.GetColumn(3);
                    bind = $"({t.x:F4}, {t.y:F4}, {t.z:F4})";
                }
                return $"mesh='{m.name}' verts={m.vertexCount} tris={m.triangles.Length / 3} " +
                       $"bindposes={bp.Length} size={m.bounds.size:F4} center={m.bounds.center:F4} " +
                       $"bindpose0.inv.t={bind}";
            }
            return "NO MESH";
        }
    }
}
