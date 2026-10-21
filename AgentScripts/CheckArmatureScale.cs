var sb = new System.Text.StringBuilder();
string[] ps = {
 "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
 "Assets/01_Game/04_Zombies/Assets/Zombie_Farmer.prefab",
 "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab",
 "Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab"};
foreach (var p in ps)
{
    var go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(p);
    if (go == null) { sb.Append(p).Append(" not found\n"); continue; }
    var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
    var arm = smr != null && smr.rootBone != null ? smr.rootBone.root : null;
    sb.Append(System.IO.Path.GetFileName(p).PadRight(34))
      .Append(" mesh=").Append(smr != null && smr.sharedMesh != null ? smr.sharedMesh.vertexCount.ToString() : "?")
      .Append(" rootBone.root=").Append(arm != null ? arm.name + " scale=" + arm.localScale.ToString("F4") : "<none>")
      .Append('\n');
}
return sb.ToString();
