var sb = new System.Text.StringBuilder();
foreach (var n in new string[] { "Nurse_Zombie", "Nurse_Retopo" })
{
    var go = UnityEngine.GameObject.Find(n);
    if (go == null) { sb.Append(n).Append(": absent\n"); continue; }
    go.SetActive(true);
    sb.Append(n).Append(": re-enabled active=").Append(go.activeInHierarchy).Append('\n');
}
var cmp = UnityEngine.GameObject.Find("SwatRetopoComparison");
if (cmp != null) { UnityEngine.Object.DestroyImmediate(cmp); sb.Append("removed the comparison rig\n"); }
return sb.ToString();
