UnityEditor.AssetDatabase.Refresh(UnityEditor.ImportAssetOptions.ForceUpdate);
var sb = new System.Text.StringBuilder();
string[][] jobs = {
  new[] { "Nurse", "Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_baked.mat",
                  "Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_metallic_smoothness.png" },
  new[] { "Swat",  "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.mat",
                  "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_metallic_smoothness.png" }};
foreach (var j in jobs)
{
    var mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(j[1]);
    var tex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(j[2]);
    if (mat == null) { sb.Append(j[0]).Append(": no material\n"); continue; }
    if (tex == null) { sb.Append(j[0]).Append(": no packed map\n"); continue; }
    var ti = UnityEditor.AssetImporter.GetAtPath(j[2]) as UnityEditor.TextureImporter;
    if (ti != null) { ti.sRGBTexture = false; ti.alphaSource = UnityEditor.TextureImporterAlphaSource.FromInput; ti.SaveAndReimport(); }
    mat.SetTexture("_MetallicGlossMap", tex);
    mat.SetFloat("_Smoothness", 1.0f);
    mat.SetFloat("_Metallic", 0.0f);
    mat.EnableKeyword("_METALLICGLOSSMAP");
    UnityEditor.EditorUtility.SetDirty(mat);
    sb.Append(j[0].PadRight(8)).Append(" map=").Append(tex.name)
      .Append(" format=").Append(tex.format)
      .Append(" smoothness=").Append(mat.GetFloat("_Smoothness").ToString("F2"))
      .Append(" base=").Append(mat.GetTexture("_BaseMap") != null ? mat.GetTexture("_BaseMap").name : "<none>")
      .Append('\n');
}
UnityEditor.AssetDatabase.SaveAssets();
return sb.ToString();
