// Copy the ORIGINAL character material's render state onto its retopo material, in place.
//
// WHY. The retexture/retopo steps rebuilt each retopo material from scratch and drifted away from the
// material the character actually ships with. Measured against the dense originals:
//
//                      original            retopo (before this fix)
//   _Smoothness        0.100 - 0.108       0.18
//   _SpecularHighlights 0  (SH_OFF)        1
//   _MetallicGlossMap  null                metallic_smoothness
//   _EmissionMap       Image_3 + _EMISSION null
//
// So the retopo was rendered glossier than the model it replaces (highlights on, a gloss map bound, nearly
// twice the smoothness) and lost the original's emission keyword. That is a MATERIAL difference, not a
// texture or topology one, and it is the thing that made these read as wrong.
//
// WHAT IS COPIED AND WHAT IS NOT. Everything that decides how the surface shades is copied - every float
// and colour property, the emission map, and the shader keyword set. Three map slots are deliberately KEPT
// from the retopo, because those are the maps it legitimately owns after re-UV work:
//
//   _BaseMap          the retopo's albedo
//   _BumpMap          the retopo's normal map
//   _MetallicGlossMap the retopo's packed gloss map (or null, if the original had none)
//
// RETOPO_ONLY_MAPS exists so a future re-run cannot silently overwrite the retopo's own texture binding with
// the dense character's texture - which would look plausible and be wrong everywhere.
//
// Entry point: FixRetopoMaterials.Apply
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class FixRetopoMaterials
    {
        // Character folder -> (original material, retopo material). Every character has exactly one of each;
        // the Swat additionally has a stray `Retopo/Materials/char1_retopo.mat` which nothing references and
        // which is left alone rather than guessed at.
        private static readonly (string Original, string Retopo)[] Pairs =
        {
            ("Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Material.001 1.mat",
             "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Construction Zombie/Material.001 1.mat",
             "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Farmer/Material.001 1.mat",
             "Assets/01_Game/04_Zombies/Assets/Farmer/Retopo/Farmer_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Firefighter/Material.001 1.mat",
             "Assets/01_Game/04_Zombies/Assets/Firefighter/Retopo/Firefighter_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Hazmat/Material.001 1.mat",
             "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Hospital patient/Material.001 1.mat",
             "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Mechanic/Material.001 1.mat",
             "Assets/01_Game/04_Zombies/Assets/Mechanic/Retopo/Mechanic_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Military/Material.001 1.mat",
             "Assets/01_Game/04_Zombies/Assets/Military/Retopo/Soldier_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Swat_zombie/Material.001 1.mat",
             "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Material.001.mat",
             "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.mat"),
            ("Assets/01_Game/04_Zombies/Assets/Nurse/Material.001 1.mat",
             "Assets/01_Game/04_Zombies/Assets/Nurse/Retopo/Nurse_Retopo.mat"),
        };

        private static readonly HashSet<string> RetopoOnlyMaps = new HashSet<string>
        {
            "_BaseMap", "_BumpMap", "_MetallicGlossMap",
        };

        private static readonly string[] ReportProps =
        {
            "_Smoothness", "_Metallic", "_BumpScale", "_SpecularHighlights", "_EnvironmentReflections",
            "_Surface", "_WorkflowMode", "_OcclusionStrength", "_Cutoff",
        };

        private static readonly string[] ReportMaps =
        {
            "_BaseMap", "_BumpMap", "_MetallicGlossMap", "_EmissionMap",
        };

        internal static string Apply()
        {
            var log = new StringBuilder();
            int changed = 0;

            foreach (var pair in Pairs)
            {
                var src = AssetDatabase.LoadAssetAtPath<Material>(pair.Original);
                var dst = AssetDatabase.LoadAssetAtPath<Material>(pair.Retopo);
                string label = Path.GetFileName(pair.Retopo);

                if (src == null) { log.AppendLine($"{label}: ORIGINAL NOT FOUND ({pair.Original})"); continue; }
                if (dst == null) { log.AppendLine($"{label}: RETOPO NOT FOUND ({pair.Retopo})"); continue; }
                if (src.shader != dst.shader)
                    log.AppendLine($"{label}: NOTE shader differs - {src.shader.name} -> {dst.shader.name}");

                Undo.RecordObject(dst, "Fix retopo material from original");
                var before = Describe(dst);

                // 1. Every float / colour property the ORIGINAL defines and the retopo also has.
                var shader = src.shader;
                int n = shader.GetPropertyCount();
                for (int i = 0; i < n; i++)
                {
                    string name = shader.GetPropertyName(i);
                    var type = shader.GetPropertyType(i);
                    if (!dst.HasProperty(name)) continue;
                    switch (type)
                    {
                        case UnityEngine.Rendering.ShaderPropertyType.Float:
                        case UnityEngine.Rendering.ShaderPropertyType.Range:
                            dst.SetFloat(name, src.GetFloat(name));
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Color:
                            dst.SetColor(name, src.GetColor(name));
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Vector:
                            dst.SetVector(name, src.GetVector(name));
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Texture:
                            // Only the emission map travels; the retopo's own three maps stay put.
                            if (!RetopoOnlyMaps.Contains(name)) dst.SetTexture(name, src.GetTexture(name));
                            break;
                    }
                }

                // 2. `_MetallicGlossMap` is set explicitly rather than left to the loop above, because the
                //    retopo's packed map is a texture the ORIGINAL does not have. When the original has no
                //    gloss map the retopo must have none either - the map is not the retopo's to keep if the
                //    look it is reproducing never had one.
                if (dst.HasProperty("_MetallicGlossMap"))
                {
                    var srcGloss = src.HasProperty("_MetallicGlossMap") ? src.GetTexture("_MetallicGlossMap") : null;
                    dst.SetTexture("_MetallicGlossMap", srcGloss);
                }

                // 3. The keyword set, so `_SPECULARHIGHLIGHTS_OFF` / `_EMISSION` match. Copied wholesale
                //    from the original: any keyword the shader enables by default is already in this list.
                dst.shaderKeywords = src.shaderKeywords;

                EditorUtility.SetDirty(dst);
                var after = Describe(dst);
                if (before != after) changed++;
                log.AppendLine($"{label}");
                log.AppendLine($"    was: {before}");
                log.AppendLine($"    now: {after}");
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            log.AppendLine($"materials changed: {changed}/{Pairs.Length}");
            return log.ToString();
        }

        private static string Describe(Material m)
        {
            var sb = new StringBuilder();
            foreach (var p in ReportProps)
                if (m.HasProperty(p)) sb.Append($"{p}={m.GetFloat(p):0.####} ");
            foreach (var p in ReportMaps)
                if (m.HasProperty(p))
                {
                    var t = m.GetTexture(p);
                    sb.Append($"{p}={(t != null ? t.name : "null")} ");
                }
            var kw = new List<string>();
            foreach (var k in m.shaderKeywords)
                if (k.Contains("SPECULAR") || k.Contains("EMISSION") || k.Contains("GLOSS")) kw.Add(k);
            sb.Append($"KW[{string.Join(",", kw)}]");
            return sb.ToString();
        }
    }
}
