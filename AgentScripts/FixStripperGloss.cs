var mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(
    "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Retopo/Stripper_Retopo.mat");
if (mat == null) return "stripper material not found";
// No roughness map exists for this character, so it has no per-region data to scale. Matching it to the
// set's typical value keeps it consistent instead of being the one glossy outlier.
mat.SetFloat("_Smoothness", 0.10f);
UnityEditor.EditorUtility.SetDirty(mat);
UnityEditor.AssetDatabase.SaveAssets();
return "Stripper_Retopo smoothness 0.18 -> " + mat.GetFloat("_Smoothness").ToString("F2")
     + "  gloss=" + (mat.HasProperty("_MetallicGlossMap") && mat.GetTexture("_MetallicGlossMap") != null
         ? mat.GetTexture("_MetallicGlossMap").name : "<none>");
