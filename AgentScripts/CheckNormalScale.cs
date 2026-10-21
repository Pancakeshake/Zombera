var sb = new System.Text.StringBuilder();
string[][] ps = {
 new[] {"Patient","Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
                  "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.mat"},
 new[] {"Civilian","Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
                   "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.mat"},
};
foreach (var p in ps)
{
    var pf = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(p[1]);
    var om = pf.GetComponentInChildren<SkinnedMeshRenderer>(true).sharedMaterial;
    var nm = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(p[2]);
    sb.Append("== ").Append(p[0]).Append('\n');
    foreach (var pair in new[] { new[]{"ORIGINAL", om}, new[]{"RETOPO  ", nm} })
    {
        var m = pair[1];
        var bump = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
        sb.Append("   ").Append(pair[0])
          .Append(" bumpScale=").Append(m.HasProperty("_BumpScale") ? m.GetFloat("_BumpScale").ToString("F3") : "?")
          .Append(" occlusion=").Append(m.HasProperty("_OcclusionMap") && m.GetTexture("_OcclusionMap") != null ? m.GetTexture("_OcclusionMap").name : "<none>")
          .Append(" occStrength=").Append(m.HasProperty("_OcclusionStrength") ? m.GetFloat("_OcclusionStrength").ToString("F2") : "?")
          .Append('\n');
        sb.Append("             bump=").Append(bump != null ? bump.name : "<none>")
          .Append("  detailNormal=").Append(m.HasProperty("_DetailNormalMap") && m.GetTexture("_DetailNormalMap") != null ? m.GetTexture("_DetailNormalMap").name : "<none>")
          .Append('\n');
    }
}
return sb.ToString();
