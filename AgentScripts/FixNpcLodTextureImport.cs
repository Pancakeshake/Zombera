// Correct the NPC LOD chain's texture importer settings, and report what the material actually samples.
//
// The bake writes four channels from Blender, which knows nothing about how Unity should interpret them, so
// the normal map arrives as a plain colour texture. A tangent-space normal decoded through sRGB has every
// normal skewed, which flattens shading into a "dark on one side, light on the other" look - and the Default
// type selects DXT1, which is 5 bits per channel with no alpha, the wrong block format for a vector map.
//
// Roughness and metallic are DATA, not colour: sRGB off. They are set here even though the FBX did not wire
// them into the URP material (Blender writes them as FBX material scalars, and URP wants them packed into
// _MetallicGlossMap's R and A), so that if they are wired later they are at least sampled correctly.
//
// Read back from the imported assets rather than from the request, because "I set it" and "it landed" are
// different claims.
var sb = new global::System.Text.StringBuilder();

const string fbm = "Assets/00_Inbox/Models/NPC_LODChain/NPC_LODs.fbm/";
const string fbx = "Assets/00_Inbox/Models/NPC_LODChain/NPC_LODs.fbx";

global::UnityEditor.AssetDatabase.Refresh(global::UnityEditor.ImportAssetOptions.ForceUpdate);

// path -> (isColour, isNormal)
var wanted = new (string Path, bool Colour, bool Normal)[]
{
    (fbm + "NPC_LOD0_basecolor_2048.png", true,  false),
    (fbm + "NPC_LOD0_normal_2048.png",    false, true),
    (fbm + "NPC_LOD0_roughness_2048.png", false, false),
    (fbm + "NPC_LOD0_metallic_2048.png",  false, false),
};

foreach (var w in wanted)
{
    var imp = global::UnityEditor.AssetImporter.GetAtPath(w.Path) as global::UnityEditor.TextureImporter;
    if (imp == null)
    {
        sb.Append("importer MISSING at ").Append(w.Path).Append('\n');
        continue;
    }

    var type = w.Normal
        ? global::UnityEditor.TextureImporterType.NormalMap
        : global::UnityEditor.TextureImporterType.Default;
    var srgb = w.Colour;

    if (imp.textureType != type || imp.sRGBTexture != srgb)
    {
        sb.Append("fixing ").Append(w.Path.Substring(w.Path.LastIndexOf('/') + 1))
          .Append(": type=").Append(imp.textureType).Append("->").Append(type)
          .Append(" sRGB=").Append(imp.sRGBTexture).Append("->").Append(srgb).Append('\n');
        imp.textureType = type;
        imp.sRGBTexture = srgb;
        global::UnityEditor.EditorUtility.SetDirty(imp);
        imp.SaveAndReimport();
    }
}

sb.Append("\n--- imported state ---\n");
foreach (var w in wanted)
{
    var t = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(w.Path);
    var imp = global::UnityEditor.AssetImporter.GetAtPath(w.Path) as global::UnityEditor.TextureImporter;
    sb.Append(w.Path.Substring(w.Path.LastIndexOf('/') + 1).PadRight(30))
      .Append(" type=").Append(imp != null ? imp.textureType.ToString() : "?")
      .Append(" sRGB=").Append(imp != null ? imp.sRGBTexture.ToString() : "?")
      .Append(" format=").Append(t != null ? t.format.ToString() : "<not imported>")
      .Append(" mips=").Append(t != null ? t.mipmapCount : 0)
      .Append('\n');
}

// What the material under test actually resolves, per tier. All three must share the same material for the
// shared-atlas claim to hold.
sb.Append("\n--- materials ---\n");
var asset = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(fbx);
if (asset == null)
{
    sb.Append("FBX NOT LOADED at ").Append(fbx).Append('\n');
}
else
{
    foreach (var r in asset.GetComponentsInChildren<global::UnityEngine.SkinnedMeshRenderer>(true))
    {
        var mat = r.sharedMaterial;
        if (mat == null) { sb.Append(r.name).Append(": <no material>\n"); continue; }
        sb.Append(r.name).Append(" mat='").Append(mat.name)
          .Append("' shader='").Append(mat.shader.name).Append("'\n");
        var texCount = 0;
        foreach (var p in mat.GetTexturePropertyNames())
        {
            var tex = mat.GetTexture(p);
            if (tex == null) continue;
            texCount++;
            sb.Append("    ").Append(p.PadRight(18)).Append(" -> ").Append(tex.name).Append('\n');
        }
        if (texCount == 0) sb.Append("    <no textures assigned>\n");

        // Scalars that stand in for the maps URP cannot take directly.
        if (mat.HasProperty("_Smoothness"))
            sb.Append("    _Smoothness = ").Append(mat.GetFloat("_Smoothness")).Append('\n');
        if (mat.HasProperty("_Metallic"))
            sb.Append("    _Metallic   = ").Append(mat.GetFloat("_Metallic")).Append('\n');
    }
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\npc-lodchain\texture-import-report.txt", sb.ToString());
return sb.ToString();
