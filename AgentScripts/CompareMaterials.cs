// Compare an ORIGINAL zombie material against its RETOPO replacement, channel by channel.
//
// The retopo materials look brighter on the characters whose packed smoothness is high (0.44-0.63: Patient,
// Construction_Worker, Civilian, Hazmat) and correct on those where it is low (0.03-0.15: Mechanic,
// Firefighter, Farmer, Soldier). That pattern points at environment specular rather than basecolour, but a
// numeric guess would be exactly the mistake already made once here - a constant `_Smoothness` of 0.15
// chosen by eye. So this reads what the SHIPPING materials actually use and reports the difference.
var sb = new global::System.Text.StringBuilder();

string[][] pairs = {
    new[] { "Civilian",       "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Swat_Zombie.fbx" },
    new[] { "Construction",   "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Construction_Zombie.fbx" },
    new[] { "Hazmat",         "Assets/01_Game/04_Zombies/Assets/Hazmat/Meshy_AI_Hazmat_Stance_biped_Animation_Walking_withSkin.fbx" },
    new[] { "Patient",        "Assets/01_Game/04_Zombies/Assets/Hospital patient/Hospital_Zombie.fbx" },
    new[] { "Firefighter",    "Assets/01_Game/04_Zombies/Assets/Firefighter/Meshy_AI_Camouflage_Firefighte_biped_Animation_Walking_withSkin.fbx" },
    new[] { "Mechanic",       "Assets/01_Game/04_Zombies/Assets/Mechanic/Meshy_AI_The_Mechanic_biped_Animation_Walking_withSkin.fbx" },
};

// The prefabs reference these by name; find them by loading the prefab instead of guessing.
string[] prefabs = {
    "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
    "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
    "Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
    "Assets/01_Game/04_Zombies/Assets/Firefighter/Zombie_Firefighter.prefab",
    "Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab",
};

void Describe(global::System.Text.StringBuilder b, string label, global::UnityEngine.Material m)
{
    if (m == null) { b.Append("    ").Append(label).Append(": <null>\n"); return; }
    var baseMap = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
    var gloss = m.HasProperty("_MetallicGlossMap") ? m.GetTexture("_MetallicGlossMap") : null;
    var bump = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
    b.Append("    ").Append(label).Append(" '").Append(m.name).Append("'\n");
    b.Append("        shader=").Append(m.shader != null ? m.shader.name : "<null>").Append('\n');
    b.Append("        smoothness=").Append(m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness").ToString("F3") : "n/a")
     .Append("  metallic=").Append(m.HasProperty("_Metallic") ? m.GetFloat("_Metallic").ToString("F3") : "n/a")
     .Append("  specHighlights=").Append(m.HasProperty("_SpecularHighlights") ? m.GetFloat("_SpecularHighlights").ToString("F0") : "n/a")
     .Append("  envRefl=").Append(m.HasProperty("_EnvironmentReflections") ? m.GetFloat("_EnvironmentReflections").ToString("F0") : "n/a")
     .Append('\n');
    b.Append("        base=").Append(baseMap != null ? baseMap.name : "<NONE>")
     .Append("  gloss=").Append(gloss != null ? gloss.name : "<none>")
     .Append("  bump=").Append(bump != null ? bump.name : "<none>")
     .Append('\n');
    b.Append("        keywords=").Append(string.Join(",", m.shaderKeywords)).Append('\n');
}

for (int i = 0; i < prefabs.Length; i++)
{
    var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(prefabs[i]);
    if (prefab == null) { sb.Append(prefabs[i]).Append(": not found\n"); continue; }
    var smr = prefab.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
    sb.Append("== ").Append(System.IO.Path.GetFileNameWithoutExtension(prefabs[i])).Append('\n');
    Describe(sb, "ORIGINAL", smr != null ? smr.sharedMaterial : null);

    // The retopo material sits beside the character's FBX.
    var folder = System.IO.Path.GetDirectoryName(prefabs[i]).Replace('\\', '/');
    var guids = global::UnityEditor.AssetDatabase.FindAssets("t:Material", new[] { folder });
    bool found = false;
    foreach (var g in guids)
    {
        var p = global::UnityEditor.AssetDatabase.GUIDToAssetPath(g);
        if (!p.Contains("/Retopo/")) continue;
        var m = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(p);
        if (m == null || m.name.Contains("char1")) continue;
        Describe(sb, "RETOPO  ", m);
        found = true;
        break;
    }
    if (!found) sb.Append("    RETOPO  : no /Retopo/ material found under ").Append(folder).Append('\n');
    sb.Append('\n');
}

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\material-compare.txt", sb.ToString());
return sb.ToString();
