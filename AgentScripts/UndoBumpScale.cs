var sb = new System.Text.StringBuilder();
string[] mats = {
    "Assets/01_Game/04_Zombies/Assets/Hospital patient/Retopo/Patient_Retopo.mat",
    "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Retopo/Civilian_Male_Retopo.mat",
    "Assets/01_Game/04_Zombies/Assets/Hazmat/Retopo/Hazmat_Retopo.mat",
    "Assets/01_Game/04_Zombies/Assets/Construction Zombie/Retopo/Construction_Worker_Retopo.mat"};
foreach (var p in mats)
{
    var m = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(p);
    if (m == null) continue;
    if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 1.0f);   // undo the unfounded change
    UnityEditor.EditorUtility.SetDirty(m);
    sb.Append(System.IO.Path.GetFileNameWithoutExtension(p).PadRight(30))
      .Append(" _BumpScale=").Append(m.GetFloat("_BumpScale").ToString("F2"))
      .Append(" _Smoothness=").Append(m.GetFloat("_Smoothness").ToString("F3"))
      .Append('\n');
}
UnityEditor.AssetDatabase.SaveAssets();
// Clean the probe objects out of the scene.
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
foreach (var n in new[] { "Trio", "Pair", "SideBySide", "RetopoNine", "PrefabLineup", "GlossCheck", "DeformProbe" })
{ var o = GameObject.Find(n); if (o != null) UnityEngine.Object.DestroyImmediate(o); }
foreach (var n in new[] { "Nurse_Zombie", "Nurse_Retopo" })
{ var g = GameObject.Find(n); if (g != null) g.SetActive(true); }
return sb.ToString();
