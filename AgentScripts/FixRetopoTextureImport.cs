// Refresh the retopo assets and correct the basecolour / normal-map importer settings.
//
// The bake writes its four channels from Blender, which knows nothing about how Unity should interpret
// them, so the imported normal map arrives as a plain colour texture: `textureType=Default` with
// `DXT1_SRGB` against the original's `NormalMap` / `DXT5_UNorm`. A tangent-space normal decoded through
// sRGB has every normal skewed, which flattens the shading - and DXT1 stores 5 bits per channel with no
// alpha, which is the wrong block format for a normal map.
var sb = new global::System.Text.StringBuilder();

var basecolor = @"Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_basecolor_2048.png";
var normal = @"Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_normal_2048.png";
var emission = @"Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_emission_2048.png";
var fbx = @"Assets/00_Inbox/Models/Nurse_Retopo.fbx";

global::UnityEditor.AssetDatabase.Refresh(global::UnityEditor.ImportAssetOptions.ForceUpdate);

// The normal map must be imported AS a normal map: sRGB off, NormalMap type (which is what selects an
// uncompressed/BC5-style format rather than DXT1).
var nimp = global::UnityEditor.AssetImporter.GetAtPath(normal) as global::UnityEditor.TextureImporter;
if (nimp == null) sb.Append("normal importer MISSING at ").Append(normal).Append('\n');
else
{
    sb.Append("normal before: type=").Append(nimp.textureType)
      .Append(" sRGB=").Append(nimp.sRGBTexture).Append('\n');
    nimp.textureType = global::UnityEditor.TextureImporterType.NormalMap;
    nimp.sRGBTexture = false;
    global::UnityEditor.EditorUtility.SetDirty(nimp);
    nimp.SaveAndReimport();
    sb.Append("normal after : type=").Append(nimp.textureType)
      .Append(" sRGB=").Append(nimp.sRGBTexture).Append('\n');
}

// Basecolour and emission are colour: sRGB ON, which is what they already are - asserted so a future
// change to the import defaults cannot silently flip them.
foreach (var p in new string[] { basecolor, emission })
{
    var imp = global::UnityEditor.AssetImporter.GetAtPath(p) as global::UnityEditor.TextureImporter;
    if (imp == null) { sb.Append("importer MISSING at ").Append(p).Append('\n'); continue; }
    if (!imp.sRGBTexture || imp.textureType != global::UnityEditor.TextureImporterType.Default)
    {
        imp.textureType = global::UnityEditor.TextureImporterType.Default;
        imp.sRGBTexture = true;
        global::UnityEditor.EditorUtility.SetDirty(imp);
        imp.SaveAndReimport();
        sb.Append("corrected colour import: ").Append(p).Append('\n');
    }
}

// Report what actually landed, read back from the imported assets rather than from the request.
foreach (var p in new string[] { basecolor, normal, emission })
{
    var t = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(p);
    var imp = global::UnityEditor.AssetImporter.GetAtPath(p) as global::UnityEditor.TextureImporter;
    sb.Append(p.Substring(p.LastIndexOf('/') + 1))
      .Append("  type=").Append(imp != null ? imp.textureType.ToString() : "?")
      .Append(" sRGB=").Append(imp != null ? imp.sRGBTexture.ToString() : "?")
      .Append(" format=").Append(t != null ? t.format.ToString() : "<not imported>")
      .Append(" mips=").Append(t != null ? t.mipmapCount : 0)
      .Append('\n');
}

var fbxAsset = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(fbx);
sb.Append("fbx loaded=").Append(fbxAsset != null).Append('\n');

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\reimport-report.txt", sb.ToString());
return sb.ToString();
