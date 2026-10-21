// Compare the two SWAT retopo materials and make sure the prefab uses the textured one.
//
// `char1_retopo` is the material embedded in the Blender export; Unity regenerated it on reimport with
// empty slots (`base=<NONE>`). `Swat_Retopo.mat` is the asset authored explicitly with `_BaseMap` and
// `_BumpMap` bound. The prefab is pointing at the empty one, which renders untextured - the same failure
// mode as every other material problem in this pipeline, and invisible unless a slot is inspected.
var sb = new global::System.Text.StringBuilder();

var dir = "Assets/01_Game/04_Zombies/Assets/Swat_zombie/Retopo";

foreach (var guid in global::UnityEditor.AssetDatabase.FindAssets("t:Material", new[] { dir }))
{
    var p = global::UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
    var m = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(p);
    if (m == null) continue;
    var baseTex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
    var normTex = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
    sb.Append(p).Append('\n')
      .Append("    shader=").Append(m.shader != null ? m.shader.name : "<null>")
      .Append(" base=").Append(baseTex != null ? baseTex.name : "<NONE>")
      .Append(" normal=").Append(normTex != null ? normTex.name : "<none>")
      .Append(" keywords=").Append(string.Join(",", m.shaderKeywords))
      .Append('\n');
}

// Textures available in that folder, in case neither material points at something usable.
sb.Append("\ntextures in ").Append(dir).Append(":\n");
foreach (var guid in global::UnityEditor.AssetDatabase.FindAssets("t:Texture2D", new[] { dir }))
{
    var p = global::UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
    var t = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(p);
    sb.Append("    ").Append(global::System.IO.Path.GetFileName(p))
      .Append("  ").Append(t != null ? t.width + "x" + t.height : "?").Append('\n');
}

// Point whichever material the prefab uses at a real texture.
var prefabPath = "Assets/01_Game/04_Zombies/Assets/Zombie_Swat_zombie.prefab";
var prefab = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.GameObject>(prefabPath);
if (prefab != null)
{
    var smr = prefab.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
    var current = smr != null ? smr.sharedMaterial : null;
    sb.Append("\nprefab uses: ").Append(current != null ? current.name : "<null>").Append('\n');

    var good = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Material>(dir + "/Swat_Retopo.mat");
    if (good != null && current != null && current != good)
    {
        var instance = (global::UnityEngine.GameObject)global::UnityEditor.PrefabUtility.InstantiatePrefab(prefab);
        var target = instance.GetComponentInChildren<global::UnityEngine.SkinnedMeshRenderer>(true);
        if (target != null)
        {
            var mats = target.sharedMaterials;
            if (mats.Length > 0)
            {
                mats[0] = good;
                target.sharedMaterials = mats;
                global::UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
                sb.Append("REWIRED prefab material -> ").Append(good.name).Append('\n');
            }
        }
        global::UnityEngine.Object.DestroyImmediate(instance);
        global::UnityEditor.AssetDatabase.SaveAssets();
    }
    else if (good == null)
    {
        sb.Append("no Swat_Retopo.mat to switch to - binding the texture onto the existing material instead\n");
        if (current != null)
        {
            global::UnityEngine.Texture2D baseTex = null, normTex = null;
            foreach (var guid in global::UnityEditor.AssetDatabase.FindAssets("t:Texture2D", new[] { dir }))
            {
                var p = global::UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                var low = global::System.IO.Path.GetFileName(p).ToLowerInvariant();
                var t = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.Texture2D>(p);
                if (low.Contains("basecolor")) baseTex = t;
                else if (low.Contains("normal")) normTex = t;
            }
            if (baseTex != null) { current.SetTexture("_BaseMap", baseTex); current.SetTexture("_MainTex", baseTex); }
            if (normTex != null) { current.SetTexture("_BumpMap", normTex); current.EnableKeyword("_NORMALMAP"); }
            global::UnityEditor.EditorUtility.SetDirty(current);
            sb.Append("bound base=").Append(baseTex != null ? baseTex.name : "<none>")
              .Append(" normal=").Append(normTex != null ? normTex.name : "<none>").Append('\n');
        }
    }
}

global::UnityEditor.AssetDatabase.SaveAssets();
global::UnityEditor.AssetDatabase.Refresh();
global::System.IO.File.WriteAllText(@"A:\Zombera\artifacts\swat-material-fix2.txt", sb.ToString());
return sb.ToString();
