// Import settings for the two albedo textures, plus every texture the retopo material
// uses. The question: is the retopo atlas landing in Unity as sRGB (correct for albedo)
// or linear (2.2x too dark)?
var sb = new global::System.Text.StringBuilder();
var paths = new string[]
{
    @"Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_basecolor_2048.png",
    @"Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_normal_2048.png",
    @"Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_roughness_2048.png",
    @"Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_emission_2048.png",
    @"Assets/01_Game/04_Zombies/Assets/Nurse/Image_0.jpg",
    @"Assets/01_Game/04_Zombies/Assets/Nurse/normal.png"
};

foreach (var p in paths)
{
    var imp = global::UnityEditor.AssetImporter.GetAtPath(p) as global::UnityEditor.TextureImporter;
    if (imp == null) { sb.Append(p).Append(" -> not a TextureImporter\n"); continue; }

    sb.Append("== ").Append(p).Append('\n');
    sb.Append("   sRGBTexture=").Append(imp.sRGBTexture)
      .Append("  textureType=").Append(imp.textureType)
      .Append("  alphaSource=").Append(imp.alphaSource)
      .Append("  alphaIsTransparency=").Append(imp.alphaIsTransparency)
      .Append('\n');
    sb.Append("   mipmapEnabled=").Append(imp.mipmapEnabled)
      .Append("  streamingMipmaps=").Append(imp.streamingMipmaps)
      .Append("  mipmapFilter=").Append(imp.mipmapFilter)
      .Append("  aniso=").Append(imp.anisoLevel)
      .Append("  wrapMode=").Append(imp.wrapMode)
      .Append('\n');
    sb.Append("   maxTextureSize=").Append(imp.maxTextureSize)
      .Append("  compression=").Append(imp.textureCompression)
      .Append("  crunched=").Append(imp.crunchedCompression)
      .Append("  npotScale=").Append(imp.npotScale)
      .Append('\n');
    sb.Append("   isReadable=").Append(imp.isReadable)
      .Append("  filterMode=").Append(imp.filterMode)
      .Append('\n');

    // What the GPU will actually be handed.
    var tex = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(p);
    if (tex != null)
        sb.Append("   imported: ").Append(tex.width).Append('x').Append(tex.height)
          .Append(" format=").Append(tex.format)
          .Append(" mipCount=").Append(tex.mipmapCount)
          .Append(" graphicsFormat=").Append(tex.graphicsFormat)
          .Append('\n');
    sb.Append('\n');
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\texture-import-settings.txt", sb.ToString());
return sb.ToString();
