// Copy each character's authored textures beside its retopo, then bind them.
//
// The first publish looked in `artifacts/pipeline/batch/<name>/` for textures. That folder holds the
// intermediate .blend files, not images, so all nine came out with `textures=0` and an untextured
// material - which renders as a pale silhouette. The authored maps live beside each character's SOURCE
// FBX in the project, which is where this reads them from.
//
// Names are normalised to `basecolor.<ext>`, `normal.<ext>`, `roughness.<ext>` so the material can find
// them by suffix rather than by guessing the export convention (which differs: Image_0.jpg for most,
// Baked_BaseColor.png for the Stripper).
var sb = new global::System.Text.StringBuilder();

string[] characters = { "Civilian_Male", "Construction_Worker", "Farmer", "Firefighter", "Hazmat",
                        "Mechanic", "Patient", "Soldier", "Stripper" };
string[] folders = { "Civilian Zombie", "Construction Zombie", "Farmer", "Firefighter", "Hazmat",
                     "Mechanic", "Hospital patient", "Military", "Zombie_Stripper" };

var shader = global::UnityEngine.Shader.Find("Universal Render Pipeline/Lit");
int done = 0, missing = 0;

for (int i = 0; i < characters.Length; i++)
{
    var name = characters[i];
    var srcDir = "Assets/01_Game/04_Zombies/Assets/" + folders[i];
    var destDir = srcDir + "/Retopo";
    global::System.IO.Directory.CreateDirectory(destDir.Replace('/', '\\'));

    // Collect candidate files by keyword, excluding the other channels so "normal" cannot swallow
    // a name that also contains "basecolor wording".
    var files = new global::System.Collections.Generic.List<string>();
    foreach (var ext in new[] { "*.png", "*.jpg", "*.jpeg", "*.tga" })
        files.AddRange(global::System.IO.Directory.GetFiles(srcDir.Replace('/', '\\'), ext));

    string Pick(string kind)
    {
        foreach (var f in files)
        {
            var low = global::System.IO.Path.GetFileName(f).ToLowerInvariant();
            // Skip anything already published by an earlier run.
            if (low.StartsWith("basecolor") || low.StartsWith("normal.") || low.StartsWith("roughness")) continue;
            if (kind == "basecolor")
            {
                if (low.Contains("normal") || low.Contains("rough")) continue;
                if (low.Contains("image_0") || low.Contains("basecolor") || low.Contains("albedo")
                    || low.Contains("texture_0") || low.Contains("diffuse")) return f;
            }
            else if (kind == "normal")
            {
                if (low.Contains("rough")) continue;
                if (low.Contains("normal")) return f;
            }
            else
            {
                if (low.Contains("normal")) continue;
                if (low.Contains("rough")) return f;
            }
        }
        return null;
    }

    int copied = 0;
    foreach (var kind in new[] { "basecolor", "normal", "roughness" })
    {
        var found = Pick(kind);
        if (found == null) { sb.Append("  ").Append(name).Append(": no ").Append(kind).Append('\n'); continue; }
        var ext = global::System.IO.Path.GetExtension(found).ToLowerInvariant();
        var dest = destDir + "/" + kind + ext;
        global::System.IO.File.Copy(found, dest.Replace('/', '\\'), true);
        // Remove a stale copy under the other extension, or two files claim the same channel.
        var other = global::System.IO.Path.Combine(destDir.Replace('/', '\\'),
            kind + (ext == ".png" ? ".jpg" : ".png"));
        if (global::System.IO.File.Exists(other)) global::System.IO.File.Delete(other);
        copied++;
    }

    global::UnityEditor.AssetDatabase.Refresh(global::UnityEditor.ImportAssetOptions.ForceUpdate);

    // Import settings: normal maps are data (no sRGB, NormalMap type); colour is sRGB.
    foreach (var g in global::UnityEditor.AssetDatabase.FindAssets("t:Texture2D", new[] { destDir }))
    {
        var p = global::UnityEditor.AssetDatabase.GUIDToAssetPath(g);
        var ti = global::UnityEditor.AssetImporter.GetAtPath(p) as global::UnityEditor.TextureImporter;
        if (ti == null) continue;
        bool isNormal = global::System.IO.Path.GetFileName(p).ToLowerInvariant().StartsWith("normal");
        ti.textureType = isNormal ? global::UnityEditor.TextureImporterType.NormalMap
                                  : global::UnityEditor.TextureImporterType.Default;
        ti.sRGBTexture = !isNormal;
        ti.maxTextureSize = 2048;
        global::UnityEditor.EditorUtility.SetDirty(ti);
        ti.SaveAndReimport();
    }

    // Bind.
    var matPath = destDir + "/" + name + "_Retopo.mat";
    var mat = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(matPath);
    if (mat == null)
    {
        mat = new global::UnityEngine.Material(shader);
        global::UnityEditor.AssetDatabase.CreateAsset(mat, matPath);
    }
    mat.shader = shader;

    global::UnityEngine.Texture2D Load(string kind)
    {
        foreach (var g in global::UnityEditor.AssetDatabase.FindAssets("t:Texture2D", new[] { destDir }))
        {
            var p = global::UnityEditor.AssetDatabase.GUIDToAssetPath(g);
            var low = global::System.IO.Path.GetFileName(p).ToLowerInvariant();
            if (low.StartsWith(kind))
                return global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(p);
        }
        return null;
    }

    var baseTex = Load("basecolor");
    var normTex = Load("normal");
    if (baseTex != null)
    {
        mat.SetTexture("_BaseMap", baseTex);
        mat.SetTexture("_MainTex", baseTex);
    }
    mat.SetColor("_BaseColor", global::UnityEngine.Color.white);
    mat.SetFloat("_Metallic", 0f);
    mat.SetFloat("_Smoothness", 0.15f);
    if (normTex != null)
    {
        mat.SetTexture("_BumpMap", normTex);
        mat.EnableKeyword("_NORMALMAP");
    }
    global::UnityEditor.EditorUtility.SetDirty(mat);

    // Re-assert the material on the renderer, since reimporting the FBX regenerates its own.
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
    if (baseTex != null) done++; else missing++;

    sb.Append(name.PadRight(22)).Append(" textures=").Append(copied)
      .Append(" basecolor=").Append(baseTex != null ? baseTex.name : "<NONE>")
      .Append(" normal=").Append(normTex != null ? normTex.name : "<none>")
      .Append('\n');
}

global::UnityEditor.AssetDatabase.SaveAssets();
global::UnityEditor.AssetDatabase.Refresh();
sb.Append("\ntextured=").Append(done).Append("  still untextured=").Append(missing).Append('\n');

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\publish-nine-textures.txt", sb.ToString());
return sb.ToString();
