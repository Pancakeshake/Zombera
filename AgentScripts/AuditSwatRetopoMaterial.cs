// What does the imported SWAT retopo material ACTUALLY sample, in Unity?
//
// The scene render shows the retopo as a white silhouette while the original SWAT beside it is textured,
// so the model is not sampling its albedo. This reports the material Unity generated for the FBX, every
// texture slot, and whether each texture resolves to a real imported asset - because "the material exists"
// and "the material samples the mesh's texture" are different claims, and only the second one renders.
var sb = new global::System.Text.StringBuilder();

var fbx = @"Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.fbx";
var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(fbx);
if (prefab == null) return "FBX not loadable: " + fbx;

sb.Append("=== renderers on the imported prefab ===\n");
foreach (var r in prefab.GetComponentsInChildren<global::UnityEngine.Renderer>(true))
{
    sb.Append("'").Append(r.name).Append("' (").Append(r.GetType().Name).Append(")\n");
    var mats = r.sharedMaterials;
    for (int i = 0; i < mats.Length; i++)
    {
        var m = mats[i];
        if (m == null) { sb.Append("   [").Append(i).Append("] <null>\n"); continue; }
        var path = global::UnityEditor.AssetDatabase.GetAssetPath(m);
        sb.Append("   [").Append(i).Append("] material='").Append(m.name)
          .Append("' shader=").Append(m.shader != null ? m.shader.name : "<null>")
          .Append("\n        assetPath=").Append(string.IsNullOrEmpty(path) ? "<built-in / not an asset>" : path)
          .Append('\n');
        sb.Append("        keywords=").Append(string.Join(",", m.shaderKeywords)).Append('\n');

        foreach (var slot in new string[] { "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap", "_EmissionMap" })
        {
            if (!m.HasProperty(slot)) continue;
            var t = m.GetTexture(slot);
            if (t == null) { sb.Append("        ").Append(slot).Append(" = <none>\n"); continue; }
            var tpath = global::UnityEditor.AssetDatabase.GetAssetPath(t);
            sb.Append("        ").Append(slot).Append(" = '").Append(t.name).Append("'")
              .Append(" path=").Append(string.IsNullOrEmpty(tpath) ? "<none>" : tpath)
              .Append('\n');
        }
        if (m.HasProperty("_BaseColor"))
        {
            var c = m.GetColor("_BaseColor");
            sb.Append("        _BaseColor=").Append(c).Append('\n');
        }
    }
}

// Also check the source texture files are imported and what they became.
sb.Append("\n=== texture assets beside the FBX ===\n");
var folder = global::System.IO.Path.GetDirectoryName(fbx).Replace('\\', '/');
foreach (var name in new string[] { "Swat_basecolor.png", "Swat_normal.png", "Swat_roughness.png" })
{
    var p = folder + "/" + name;
    var imp = global::UnityEditor.AssetImporter.GetAtPath(p) as global::UnityEditor.TextureImporter;
    var tex = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(p);
    sb.Append(name).Append("  exists=").Append(tex != null)
      .Append(" type=").Append(imp != null ? imp.textureType.ToString() : "?")
      .Append(" sRGB=").Append(imp != null ? imp.sRGBTexture.ToString() : "?")
      .Append(" format=").Append(tex != null ? tex.format.ToString() : "?")
      .Append(" size=").Append(tex != null ? tex.width + "x" + tex.height : "?")
      .Append('\n');
}

// Blender writes embedded materials by default; if the FBX carries none, Unity leaves the slot empty and
// the renderer falls back to the default white material, which is exactly what the scene shows.
var mi = global::UnityEditor.AssetImporter.GetAtPath(fbx) as global::UnityEditor.ModelImporter;
if (mi != null)
{
    sb.Append("\nModelImporter: materialImportMode=").Append(mi.materialImportMode)
      .Append(" materialLocation=").Append(mi.materialLocation)
      .Append(" materialName=").Append(mi.materialName)
      .Append('\n');
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\swat-material-audit.txt", sb.ToString());
return sb.ToString();
