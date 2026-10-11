// Compare the imported FBX mesh bounds against the prefab instance's renderer bounds.
//
// WHY: the assembled run reported its pieces at renderer centres of x = -1.5, 1.5 and
// 4.5 while their transforms sat at 0, 3 and 6 - i.e. every piece's geometry appears
// to be shifted -1.5 from its transform. That is either a real import problem or a
// measurement artefact, and the two are told apart by reading the mesh asset itself
// rather than the instantiated object.

var sb = new System.Text.StringBuilder();

string[] names =
{
    "Arch_Kit_Standard_3m", "Arch_Kit_Left", "Arch_Kit_Right",
    "Arch_Kit_Middle", "Arch_Kit_Top_3m"
};

foreach (var n in names)
{
    var meshPath = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts/Meshes/" + n + ".fbx";
    var fbx = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(meshPath);
    if (fbx == null) { sb.Append(n + ": FBX NOT FOUND\n"); continue; }

    var mf = fbx.GetComponentInChildren<UnityEngine.MeshFilter>();
    if (mf == null) { sb.Append(n + ": no MeshFilter in FBX\n"); continue; }

    var b = mf.sharedMesh.bounds;
    sb.Append(string.Format("{0,-22} MESH bounds center={1} size={2}\n",
        n, b.center.ToString("F3"), b.size.ToString("F3")));

    // The FBX's own root transform, which is where a stray import rotation or scale
    // would show up.
    sb.Append(string.Format("{0,-22} FBX root localPos={1} localScale={2} localRot={3}\n",
        "", fbx.transform.localPosition.ToString("F3"),
        fbx.transform.localScale.ToString("F3"),
        fbx.transform.localRotation.eulerAngles.ToString("F1")));
}

return sb.ToString();
