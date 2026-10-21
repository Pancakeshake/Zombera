// Pack and bind a metallic-smoothness map for every retopo material.
//
// URP's Lit shader takes roughness from the ALPHA of `_MetallicGlossMap` (metallic in red) multiplied by
// `_Smoothness`. This pipeline bound basecolour and normal but left roughness unbound, so `_Smoothness`
// stayed a constant and every retopo rendered uniformly glossy - reported as "material became all glossy"
// on the Firefighter, whose authored roughness is 0.90 (very matte) against a constant implying 0.85
// smoothness.
//
// The packed PNGs are produced by scripts/pack_metallic_smoothness.py; this binds them and sets
// `_Smoothness = 1`, because a map multiplied by the old 0.15 would render chalky instead of matte - a
// different wrong answer.
var sb = new global::System.Text.StringBuilder();

string[] characters = { "Civilian_Male", "Construction_Worker", "Farmer", "Firefighter", "Hazmat",
                        "Mechanic", "Patient", "Soldier", "Stripper" };
string[] folders = { "Civilian Zombie", "Construction Zombie", "Farmer", "Firefighter", "Hazmat",
                     "Mechanic", "Hospital patient", "Military", "Zombie_Stripper" };

int bound = 0, missing = 0;

for (int i = 0; i < characters.Length; i++)
{
    var name = characters[i];
    var dir = "Assets/01_Game/04_Zombies/Assets/" + folders[i] + "/Retopo";
    var packedPath = dir + "/metallic_smoothness.png";
    var matPath = dir + "/" + name + "_Retopo.mat";

    var packed = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(packedPath);
    var mat = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(matPath);
    if (mat == null) { sb.Append(name.PadRight(22)).Append(" NO MATERIAL at ").Append(matPath).Append('\n'); missing++; continue; }
    if (packed == null) { sb.Append(name.PadRight(22)).Append(" no packed map (run the packer)\n"); missing++; continue; }

    // The alpha carries the data, so the importer must keep it and must not treat it as colour.
    var ti = global::UnityEditor.AssetImporter.GetAtPath(packedPath) as global::UnityEditor.TextureImporter;
    if (ti != null && (ti.sRGBTexture || ti.alphaSource != global::UnityEditor.TextureImporterAlphaSource.FromInput))
    {
        ti.sRGBTexture = false;
        ti.alphaSource = global::UnityEditor.TextureImporterAlphaSource.FromInput;
        ti.alphaIsTransparency = false;
        global::UnityEditor.EditorUtility.SetDirty(ti);
        ti.SaveAndReimport();
    }

    mat.SetTexture("_MetallicGlossMap", packed);
    mat.SetFloat("_Smoothness", 1.0f);
    mat.SetFloat("_Metallic", 0.0f);
    mat.EnableKeyword("_METALLICGLOSSMAP");
    global::UnityEditor.EditorUtility.SetDirty(mat);
    bound++;

    sb.Append(name.PadRight(22))
      .Append(" map=").Append(packed.name)
      .Append(" format=").Append(packed.format)
      .Append(" smoothness=").Append(mat.GetFloat("_Smoothness").ToString("F2"))
      .Append(" base=").Append(mat.GetTexture("_BaseMap") != null ? mat.GetTexture("_BaseMap").name : "<NONE>")
      .Append(" normal=").Append(mat.GetTexture("_BumpMap") != null ? mat.GetTexture("_BumpMap").name : "<none>")
      .Append('\n');
}

// The Nurse and SWAT ship their own materials; keep them consistent too.
foreach (var pair in new[] {
    new[] { "Assets/00_Inbox/Models/Nurse_Retopo.fbm/Nurse_baked.mat", "Nurse" },
    new[] { "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.mat", "Swat" } })
{
    var mat = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(pair[0]);
    if (mat == null) { sb.Append(pair[1].PadRight(22)).Append(" material not found\n"); continue; }
    sb.Append(pair[1].PadRight(22))
      .Append(" smoothness=").Append(mat.HasProperty("_Smoothness") ? mat.GetFloat("_Smoothness").ToString("F2") : "?")
      .Append(" glossMap=").Append(mat.HasProperty("_MetallicGlossMap") && mat.GetTexture("_MetallicGlossMap") != null
          ? mat.GetTexture("_MetallicGlossMap").name : "<none>")
      .Append("  (their roughness maps need packing separately)\n");
}

global::UnityEditor.AssetDatabase.SaveAssets();
global::UnityEditor.AssetDatabase.Refresh();
sb.Append("\nbound=").Append(bound).Append(" missing=").Append(missing).Append('\n');
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\smoothness-bound.txt", sb.ToString());
return sb.ToString();
