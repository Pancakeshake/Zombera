UnityEditor.AssetDatabase.Refresh(UnityEditor.ImportAssetOptions.ForceUpdate);
var sb = new System.Text.StringBuilder();
string[] ps = {
 "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
 "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
 "Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab",
 "Assets/01_Game/04_Zombies/Assets/Zombie_Firefighter.prefab",
 "Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",
 "Assets/01_Game/04_Zombies/Assets/Mechanic/Zombie_Mechanic.prefab",
 "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
 "Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab",
 "Assets/01_Game/04_Zombies/Assets/Zombie_Stripper/Zombie_Zombie_Stripper.prefab",
 "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab",
 "Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab"};
foreach (var p in ps)
{
    var go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(p);
    var smr = go != null ? go.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
    var mesh = smr != null ? smr.sharedMesh : null;
    sb.Append(System.IO.Path.GetFileName(p).PadRight(34))
      .Append(" verts=").Append(mesh != null ? mesh.vertexCount.ToString() : "?")
      .Append("  asset=").Append(mesh != null ? UnityEditor.AssetDatabase.GetAssetPath(mesh) : "<none>")
      .Append('\n');
}
return sb.ToString();
