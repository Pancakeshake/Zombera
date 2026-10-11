// Measure the Z extent of each arch kit prefab instance plus the garage fill, so the
// fill can be anchored into the SAME wall-plane frame as the arch it plugs.
//
// Why this matters: the FBX out of this pipeline arrives with its geometry offset
// (the unit conversion rides on the root node), so each prefab is re-anchored at
// import. The arch tiles were anchored on X and Y; if the fill is anchored on Z by a
// different rule, its sheet ends up proud of or behind the wall plane and it will not
// sit flush in the opening.

var sb = new System.Text.StringBuilder();
const string Root =
    "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts/";

string[] names =
{
    "Arch_Kit_Left", "Arch_Kit_Right", "Arch_Kit_Standard_3m",
    "Arch_Kit_Middle", "Arch_Kit_Top_3m", "Arch_Kit_Garage_Fill"
};

foreach (var n in names)
{
    var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(Root + n + ".prefab");
    if (prefab == null) { sb.Append(n + ": NOT FOUND\n"); continue; }

    var rends = prefab.GetComponentsInChildren<UnityEngine.Renderer>(true);
    if (rends.Length == 0) { sb.Append(n + ": no renderers\n"); continue; }

    var b = rends[0].bounds;
    for (var i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);

    sb.Append(string.Format(
        "{0,-24} size=({1:F4}, {2:F4}, {3:F4})  centre=({4:F4}, {5:F4}, {6:F4})  z=[{7:F4}..{8:F4}]\n",
        n, b.size.x, b.size.y, b.size.z, b.center.x, b.center.y, b.center.z,
        b.min.z, b.max.z));
}

return sb.ToString();
