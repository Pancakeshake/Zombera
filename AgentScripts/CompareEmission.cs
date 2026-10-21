var sb = new System.Text.StringBuilder();
string[][] ps = {
 new[] {"Civilian",     "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
                        "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.mat"},
 new[] {"Construction", "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
                        "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.mat"},
 new[] {"Patient",      "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
                        "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.mat"},
};
foreach (var p in ps)
{
    var pf = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(p[1]);
    var old = pf != null ? pf.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
    var om = old != null ? old.sharedMaterial : null;
    var nm = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(p[2]);
    sb.Append("== ").Append(p[0]).Append('\n');
    foreach (var pair in new[] { new[]{"ORIGINAL", om != null ? om.name : "<null>"}, new[]{"RETOPO  ", nm != null ? nm.name : "<null>"} })
        sb.Append("   ").Append(pair[0]).Append(" = ").Append(pair[1]).Append('\n');

    void Dump(string tag, Material m)
    {
        if (m == null) { sb.Append("   ").Append(tag).Append(" <null>\n"); return; }
        var em = m.HasProperty("_EmissionMap") ? m.GetTexture("_EmissionMap") : null;
        var ec = m.HasProperty("_EmissionColor") ? m.GetColor("_EmissionColor") : Color.black;
        var st = m.HasProperty("_Surface") ? m.GetFloat("_Surface") : -1f;
        sb.Append("   ").Append(tag)
          .Append(" smooth=").Append(m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness").ToString("F3") : "?")
          .Append(" spec=").Append(m.HasProperty("_SpecularHighlights") ? m.GetFloat("_SpecularHighlights").ToString("F0") : "?")
          .Append(" env=").Append(m.HasProperty("_EnvironmentReflections") ? m.GetFloat("_EnvironmentReflections").ToString("F0") : "?")
          .Append('\n');
        sb.Append("            emissionMap=").Append(em != null ? em.name : "<none>")
          .Append("  emissionColor=").Append(ec)
          .Append("  surface=").Append(st.ToString("F0"))
          .Append('\n');
        sb.Append("            baseColorField=").Append(m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor").ToString() : "n/a")
          .Append("  keywords=").Append(string.Join(",", m.shaderKeywords)).Append('\n');
    }
    Dump("ORIGINAL", om);
    Dump("RETOPO  ", nm);
    sb.Append('\n');
}
return sb.ToString();
