using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// Dump: material name -> the real texture asset paths it uses.
//
// Guessing texture filenames from a material name does not work here, and the
// measured result was unambiguous: an index of 926 texture files and ZERO matches.
// The project's material names are custom (M_Pine_Tree_Bark, painted_plaster_wall_
// greige_satin) and its texture files use a different convention again, so any
// suffix-hint scheme is a guess. Unity already knows the answer - it is in the
// material's own texture slots - so the mapping is dumped from there and written
// beside the FBX for Blender to read.
internal static class DumpMaterialTextures
{
    private const string OutPath = @"A:\Zombera\zombera_city_export\materials.tsv";

    public static string Run()
    {
        // Only materials actually referenced by renderers in the exported region
        // matter, but dumping every loaded material is simpler and none of the
        // extra entries cost anything at the Blender end.
        var mats = new HashSet<Material>();
        foreach (var mr in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            if (mr.sharedMaterial != null) mats.Add(mr.sharedMaterial);

        var sb = new StringBuilder();
        sb.Append("# name\talbedo\tnormal\troughness\tmetallic\tocclusion\n");
        int withAlbedo = 0;

        foreach (var m in mats)
        {
            string albedo = TexPath(m, "_BaseMap", "_MainTex", "_BaseColorMap");
            string normal = TexPath(m, "_BumpMap", "_NormalMap");
            string rough = TexPath(m, "_MetallicGlossMap", "_SpecGlossMap");
            // URP packs metallic in R and smoothness in A of _MetallicGlossMap, so
            // there is usually no separate roughness map; the channel is recorded
            // by the Blender side reading green when a dedicated map exists.
            string metal = TexPath(m, "_MetallicMap");
            string occ = TexPath(m, "_OcclusionMap");
            if (!string.IsNullOrEmpty(albedo)) withAlbedo++;

            sb.Append(m.name).Append('\t')
              .Append(albedo).Append('\t')
              .Append(normal).Append('\t')
              .Append(rough).Append('\t')
              .Append(metal).Append('\t')
              .Append(occ).Append('\n');
        }

        Directory.CreateDirectory(Path.GetDirectoryName(OutPath));
        File.WriteAllText(OutPath, sb.ToString(), new UTF8Encoding(false));
        return "DUMP_MATERIALS=" + mats.Count + "\nDUMP_WITH_ALBEDO=" + withAlbedo +
               "\nDUMP_PATH=" + OutPath + "\n";
    }

    private static string TexPath(Material m, params string[] slots)
    {
        foreach (var s in slots)
        {
            if (!m.HasProperty(s)) continue;
            var t = m.GetTexture(s);
            if (t == null) continue;
            var path = AssetDatabase.GetAssetPath(t);
            if (!string.IsNullOrEmpty(path)) return path;
        }
        return string.Empty;
    }
}
