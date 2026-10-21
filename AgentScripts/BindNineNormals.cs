// Copy the source `normal.png` into each retopo folder and bind it.
//
// The previous pass reported "no normal" for seven characters whose folders plainly contain one. The
// cause was my own guard: it skipped any file whose name starts with `normal.` to avoid re-picking what
// an earlier run had published, and the SOURCE file is called exactly `normal.png` - so the guard
// excluded the very file it was looking for. A filter meant to prevent a duplicate silently removed the
// input.
//
// This copies by explicit name instead. The destination is `Retopo/normal.png`, which is the same name as
// the source, so the source must be excluded from its own search by DIRECTORY, not by filename.
var sb = new global::System.Text.StringBuilder();

string[] characters = { "Farmer", "Firefighter", "Hazmat", "Mechanic", "Patient", "Soldier", "Stripper" };
string[] folders = { "Farmer", "Firefighter", "Hazmat", "Mechanic", "Hospital patient", "Military", "Zombie_Stripper" };

global::UnityEngine.Shader shader = global::UnityEngine.Shader.Find("Universal Render Pipeline/Lit");
int bound = 0;

for (int i = 0; i < characters.Length; i++)
{
    var name = characters[i];
    var srcDir = "Assets/01_Game/04_Zombies/Assets/" + folders[i];
    var destDir = srcDir + "/Retopo";
    var srcNormal = srcDir + "/normal.png";
    var destNormal = destDir + "/normal.png";

    if (!global::System.IO.File.Exists(srcNormal.Replace('/', '\\')))
    {
        sb.Append(name.PadRight(16)).Append(" NO SOURCE normal.png\n");
        continue;
    }
    global::System.IO.Directory.CreateDirectory(destDir.Replace('/', '\\'));
    global::System.IO.File.Copy(srcNormal.Replace('/', '\\'), destNormal.Replace('/', '\\'), true);

    global::UnityEditor.AssetDatabase.Refresh(global::UnityEditor.ImportAssetOptions.ForceUpdate);

    // A normal map imported as a colour texture decodes through sRGB and skews every normal.
    var ti = global::UnityEditor.AssetImporter.GetAtPath(destNormal) as global::UnityEditor.TextureImporter;
    if (ti != null)
    {
        ti.textureType = global::UnityEditor.TextureImporterType.NormalMap;
        ti.sRGBTexture = false;
        ti.maxTextureSize = 2048;
        global::UnityEditor.EditorUtility.SetDirty(ti);
        ti.SaveAndReimport();
    }

    var normTex = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(destNormal);
    var matPath = destDir + "/" + name + "_Retopo.mat";
    var mat = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(matPath);
    if (mat == null) { sb.Append(name.PadRight(16)).Append(" NO MATERIAL at ").Append(matPath).Append('\n'); continue; }

    if (normTex != null)
    {
        mat.SetTexture("_BumpMap", normTex);
        mat.EnableKeyword("_NORMALMAP");
        bound++;
    }
    global::UnityEditor.EditorUtility.SetDirty(mat);

    // Re-assert on the renderer.
    var destFbx = destDir + "/" + name + "_Retopo.fbx";
    var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(destFbx);
    if (prefab != null)
    {
        foreach (var r in prefab.GetComponentsInChildren<global::UnityEngine.Renderer>(true))
        {
            var mats = r.sharedMaterials;
            if (mats.Length == 0) continue;
            mats[0] = mat;
            r.sharedMaterials = mats;
            global::UnityEditor.EditorUtility.SetDirty(prefab);
            break;
        }
    }

    global::UnityEditor.AssetDatabase.SaveAssets();
    sb.Append(name.PadRight(16)).Append(" normal=").Append(normTex != null ? normTex.name : "<null>")
      .Append(" type=").Append(ti != null ? ti.textureType.ToString() : "?")
      .Append(" sRGB=").Append(ti != null ? ti.sRGBTexture.ToString() : "?")
      .Append(" format=").Append(normTex != null ? normTex.format.ToString() : "?")
      .Append('\n');
}

global::UnityEditor.AssetDatabase.SaveAssets();
global::UnityEditor.AssetDatabase.Refresh();
sb.Append("\nnormal maps bound: ").Append(bound).Append(" / ").Append(characters.Length).Append('\n');

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\publish-nine-normals.txt", sb.ToString());
return sb.ToString();
