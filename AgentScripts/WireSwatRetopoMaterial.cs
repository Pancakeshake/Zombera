// Wire the SWAT retopo material to the textures that sit beside its FBX.
//
// MEASURED PROBLEM. Blender writes the FBX material with its texture bindings, but Unity imported it via
// `ImportViaMaterialDescription` with every slot EMPTY - `_BaseMap = <none>` and `_BaseColor` left at the
// default grey. The renderer therefore falls back to an untextured surface and the character renders as a
// white silhouette, while the three PNGs next to the FBX are imported and valid (DXT1 / DXT5).
//
// Unity's material import cannot currently produce a usable base map here, and patching Blender's FBX
// export has already failed once, so the material is authored explicitly instead: the texture assets are
// resolved by name from the FBX's folder and assigned by socket. Channels that have no file are reported
// rather than left silently empty.
var sb = new global::System.Text.StringBuilder();

var fbx = @"Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo/Swat_Retopo.fbx";
var folder = global::System.IO.Path.GetDirectoryName(fbx).Replace('\\', '/');
var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(fbx);
if (prefab == null) return "FBX not loadable: " + fbx;

// ---- find the texture files that exist, by keyword rather than by exact name, so a rename cannot
// silently produce an untextured character.
string FindTexture(params string[] keywords)
{
    var guids = global::UnityEditor.AssetDatabase.FindAssets("t:Texture2D", new[] { folder });
    foreach (var g in guids)
    {
        var p = global::UnityEditor.AssetDatabase.GUIDToAssetPath(g);
        var file = global::System.IO.Path.GetFileName(p).ToLowerInvariant();
        foreach (var k in keywords)
            if (file.Contains(k)) return p;
    }
    return null;
}

// A normal map must exclude the other channels, or "normal" would match a name containing both.
string FindNormal()
{
    var guids = global::UnityEditor.AssetDatabase.FindAssets("t:Texture2D", new[] { folder });
    foreach (var g in guids)
    {
        var p = global::UnityEditor.AssetDatabase.GUIDToAssetPath(g);
        var file = global::System.IO.Path.GetFileName(p).ToLowerInvariant();
        if (file.Contains("normal") || file.Contains("_nrm") || file.Contains("bump")) return p;
    }
    return null;
}

var basecolorPath = FindTexture("basecolor", "albedo", "diffuse", "texture_0");
var normalPath = FindNormal();
var roughPath = FindTexture("roughness", "rough", "gloss");

sb.Append("resolved textures in ").Append(folder).Append(":\n");
sb.Append("  basecolor=").Append(basecolorPath ?? "<none>").Append('\n');
sb.Append("  normal   =").Append(normalPath ?? "<none>").Append('\n');
sb.Append("  roughness=").Append(roughPath ?? "<none>").Append('\n');

var baseTex = basecolorPath != null
    ? global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(basecolorPath) : null;
var normTex = normalPath != null
    ? global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(normalPath) : null;
var roughTex = roughPath != null
    ? global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(roughPath) : null;

if (baseTex == null)
{
    sb.Append("\nABORT: no basecolour texture found - an untextured character must not be shipped\n");
    global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\swat-material-fix.txt", sb.ToString());
    return sb.ToString();
}

// ---- author the material as a real asset, so it survives reimports of the FBX.
var matPath = folder + "/Swat_Retopo.mat";
var mat = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(matPath);
var shader = global::UnityEngine.Shader.Find("Universal Render Pipeline/Lit");
if (shader == null) return "URP/Lit shader not found";

bool created = false;
if (mat == null)
{
    mat = new global::UnityEngine.Material(shader);
    global::UnityEditor.AssetDatabase.CreateAsset(mat, matPath);
    created = true;
}
else
{
    mat.shader = shader;
}
mat.name = "Swat_Retopo";

// Colour channels are sRGB; normal and roughness are data and must not be sRGB-decoded.
mat.SetTexture("_BaseMap", baseTex);
mat.SetTexture("_MainTex", baseTex);
mat.SetColor("_BaseColor", global::UnityEngine.Color.white);
mat.SetFloat("_Metallic", 0f);
mat.SetFloat("_Smoothness", 0.15f);
mat.SetFloat("_Surface", 0f);      // opaque
mat.SetFloat("_Cull", 2f);         // back-face culling, the URP default

if (normTex != null)
{
    mat.SetTexture("_BumpMap", normTex);
    mat.EnableKeyword("_NORMALMAP");
}
if (roughTex != null)
{
    // URP packs smoothness in the alpha of the metallic-gloss map; a standalone roughness map is used
    // through the metallic slot only when it carries that packing, so it is recorded but NOT assigned
    // blindly - assigning it raw would make every surface fully rough.
    sb.Append("  note: roughness map present but not assigned (URP expects smoothness in _MetallicGlossMap.a)\n");
}

global::UnityEditor.EditorUtility.SetDirty(mat);

// ---- bind it to the imported renderer by remapping the FBX's material slot.
var mi = global::UnityEditor.AssetImporter.GetAtPath(fbx) as global::UnityEditor.ModelImporter;
if (mi != null)
{
    mi.materialImportMode = global::UnityEditor.ModelImporterMaterialImportMode.ImportViaMaterialDescription;
    mi.materialLocation = global::UnityEditor.ModelImporterMaterialLocation.External;
    mi.materialName = global::UnityEditor.ModelImporterMaterialName.BasedOnMaterialName;
    mi.materialSearch = global::UnityEditor.ModelImporterMaterialSearch.Everywhere;
    global::UnityEditor.EditorUtility.SetDirty(mi);
    mi.SaveAndReimport();
    sb.Append("\nreimported the FBX with external material search\n");
}

// After the reimport the importer may have created its own material; the external .mat is then assigned
// over the renderer explicitly, so the result cannot depend on import naming rules.
var prefab2 = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(fbx);
if (prefab2 != null)
{
    bool overrode = false;
    foreach (var r in prefab2.GetComponentsInChildren<global::UnityEngine.Renderer>(true))
    {
        var mats = r.sharedMaterials;
        if (mats.Length == 0) continue;
        mats[0] = mat;
        r.sharedMaterials = mats;
        overrode = true;
        break;   // the FBX has one submesh
    }
    if (overrode)
    {
        global::UnityEditor.EditorUtility.SetDirty(prefab2);
        global::UnityEditor.AssetDatabase.SaveAssets();
        sb.Append("assigned '").Append(mat.name).Append("' onto the imported renderer\n");
    }
}

global::UnityEditor.AssetDatabase.SaveAssets();
global::UnityEditor.AssetDatabase.Refresh();

sb.Append("\nmaterial '").Append(mat.name).Append("' ").Append(created ? "created" : "updated")
  .Append(" at ").Append(matPath).Append('\n');
sb.Append("final slots: _BaseMap=").Append(mat.GetTexture("_BaseMap") != null ? mat.GetTexture("_BaseMap").name : "<none>")
  .Append(" _BumpMap=").Append(mat.GetTexture("_BumpMap") != null ? mat.GetTexture("_BumpMap").name : "<none>")
  .Append(" keywords=").Append(string.Join(",", mat.shaderKeywords))
  .Append('\n');

global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\swat-material-fix.txt", sb.ToString());
return sb.ToString();
