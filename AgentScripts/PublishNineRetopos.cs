// Publish the nine batch retopos into the project, then wire each one's material.
//
// Each retopo goes to `<character folder>/Retopo/` beside its source, with the authored textures copied
// next to it. Import settings are set explicitly because both have silently produced a wrong result
// before: a HUMAN avatar is what lets the existing zombie clips retarget, and a normal map imported as a
// colour texture decodes through sRGB and flattens the shading (Default/DXT1_SRGB instead of
// NormalMap/DXT5_UNorm - measured on the Nurse).
//
// The material is authored as a .mat asset rather than left to the FBX importer. Measured on the SWAT:
// Unity imported its material with EVERY slot empty (_BaseMap = <none>, default grey base colour), so the
// character rendered as a white silhouette. Assigning the texture explicitly is the fix.
var sb = new global::System.Text.StringBuilder();

string[] characters = { "Civilian_Male", "Construction_Worker", "Farmer", "Firefighter", "Hazmat",
                        "Mechanic", "Patient", "Soldier", "Stripper" };
string[] folders = { "Civilian Zombie", "Construction Zombie", "Farmer", "Firefighter", "Hazmat",
                     "Mechanic", "Hospital patient", "Military", "Zombie_Stripper" };

var shader = global::UnityEngine.Shader.Find("Universal Render Pipeline/Lit");
if (shader == null) return "URP/Lit shader not found - cannot build materials";

int published = 0, wired = 0, failed = 0;

for (int i = 0; i < characters.Length; i++)
{
    var name = characters[i];
    var folder = folders[i];
    var destDir = "Assets/01_Game/04_Zombies/Assets/" + folder + "/Retopo";
    var destFbx = destDir + "/" + name + "_Retopo.fbx";
    var srcFbx = @"A:\Zombera\artifacts\pipeline\batch\" + name + "_Retopo.fbx";
    var srcTexDir = @"A:\Zombera\artifacts\pipeline\batch\" + name;

    try
    {
        global::System.IO.Directory.CreateDirectory(destDir);

        if (!global::System.IO.File.Exists(srcFbx))
        {
            sb.Append(name).Append(": FAILED - no export at ").Append(srcFbx).Append('\n');
            failed++;
            continue;
        }
        global::System.IO.File.Copy(srcFbx, destFbx.Replace('/', '\\'), true);

        // Textures, renamed to a stable convention so the material can find them by keyword.
        var copiedTex = new global::System.Collections.Generic.List<string>();
        foreach (var f in global::System.IO.Directory.GetFiles(srcTexDir, "*.png"))
        {
            var stem = global::System.IO.Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
            string target = null;
            if (stem.Contains("basecolor") || stem.Contains("albedo") || stem.Contains("image_0") || stem.EndsWith("_0"))
                target = "basecolor.png";
            else if (stem.Contains("normal"))
                target = "normal.png";
            else if (stem.Contains("rough"))
                target = "roughness.png";
            if (target == null) continue;
            var destTex = destDir + "/" + target;
            global::System.IO.File.Copy(f, destTex.Replace('/', '\\'), true);
            copiedTex.Add(destTex);
        }

        global::UnityEditor.AssetDatabase.Refresh(global::UnityEditor.ImportAssetOptions.ForceUpdate);
        published++;

        // ---- import settings
        foreach (var tex in copiedTex)
        {
            var ti = global::UnityEditor.AssetImporter.GetAtPath(tex) as global::UnityEditor.TextureImporter;
            if (ti == null) continue;
            if (tex.EndsWith("normal.png"))
            {
                ti.textureType = global::UnityEditor.TextureImporterType.NormalMap;
                ti.sRGBTexture = false;
            }
            else
            {
                ti.textureType = global::UnityEditor.TextureImporterType.Default;
                ti.sRGBTexture = true;    // colour channels must be sRGB
            }
            ti.maxTextureSize = 2048;
            global::UnityEditor.EditorUtility.SetDirty(ti);
            ti.SaveAndReimport();
        }

        var mi = global::UnityEditor.AssetImporter.GetAtPath(destFbx) as global::UnityEditor.ModelImporter;
        if (mi != null)
        {
            if (mi.animationType != global::UnityEditor.ModelImporterAnimationType.Human)
            {
                mi.animationType = global::UnityEditor.ModelImporterAnimationType.Human;
                mi.avatarSetup = global::UnityEditor.ModelImporterAvatarSetup.CreateFromThisModel;
                global::UnityEditor.EditorUtility.SetDirty(mi);
                mi.SaveAndReimport();
            }
            // LODs are free here and the levels share LOD0's UVs, so one atlas still fits.
            if (!mi.generateMeshLods)
            {
                mi.generateMeshLods = true;
                global::UnityEditor.EditorUtility.SetDirty(mi);
                mi.SaveAndReimport();
            }
        }

        // ---- material
        var matPath = destDir + "/" + name + "_Retopo.mat";
        var mat = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(matPath);
        if (mat == null)
        {
            mat = new global::UnityEngine.Material(shader);
            global::UnityEditor.AssetDatabase.CreateAsset(mat, matPath);
        }
        else mat.shader = shader;
        mat.name = name + "_Retopo";

        string Find(string suffix)
        {
            var guids = global::UnityEditor.AssetDatabase.FindAssets("t:Texture2D", new[] { destDir });
            foreach (var g in guids)
            {
                var p = global::UnityEditor.AssetDatabase.GUIDToAssetPath(g);
                if (p.EndsWith(suffix)) return p;
            }
            return null;
        }

        var basePath = Find("basecolor.png");
        var normPath = Find("normal.png");
        var baseTex = basePath != null
            ? global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(basePath) : null;
        var normTex = normPath != null
            ? global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(normPath) : null;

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

        // ---- bind the material onto the imported renderer, since the FBX material arrives empty
        var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(destFbx);
        var av = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Avatar>(destFbx);
        int verts = 0, tris = 0;
        if (prefab != null)
        {
            foreach (var r in prefab.GetComponentsInChildren<global::UnityEngine.Renderer>(true))
            {
                var mats = r.sharedMaterials;
                if (mats.Length == 0) continue;
                mats[0] = mat;
                r.sharedMaterials = mats;
                wired++;
                var smr = r as global::UnityEngine.SkinnedMeshRenderer;
                if (smr != null && smr.sharedMesh != null)
                {
                    verts = smr.sharedMesh.vertexCount;
                    tris = smr.sharedMesh.triangles.Length / 3;
                }
                break;
            }
            global::UnityEditor.EditorUtility.SetDirty(prefab);
        }

        global::UnityEditor.AssetDatabase.SaveAssets();
        sb.Append(name).Append(": verts=").Append(verts).Append(" tris=").Append(tris)
          .Append(" avatar=").Append(av != null ? av.name : "<none>")
          .Append(" valid=").Append(av != null && av.isValid)
          .Append(" human=").Append(av != null && av.isHuman)
          .Append(" textures=").Append(copiedTex.Count)
          .Append(" mat=").Append(baseTex != null ? "bound" : "NO BASECOLOR")
          .Append('\n');
    }
    catch (global::System.Exception e)
    {
        sb.Append(name).Append(": FAILED ").Append(e.GetType().Name).Append(": ").Append(e.Message).Append('\n');
        failed++;
    }
}

global::UnityEditor.AssetDatabase.SaveAssets();
global::UnityEditor.AssetDatabase.Refresh();

sb.Append("\npublished=").Append(published).Append(" materialWired=").Append(wired)
  .Append(" failed=").Append(failed).Append('\n');

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\publish-nine.txt", sb.ToString());
return sb.ToString();
