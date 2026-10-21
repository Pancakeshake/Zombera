using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Gives the Nurse a real <c>.mat</c> asset in its folder, so all eleven zombie folders are uniform.
/// </summary>
/// <remarks>
///     The Nurse's material is the one Unity's ModelImporter generates for the FBX and keeps INSIDE the
///     model asset - it has no path of its own, so it cannot be moved the way the other ten retopo
///     materials were. This finds it among the FBX's sub-assets, clones it into the folder, and points the
///     prefab at the clone.
///
///     A first attempt read it via the prefab's <c>SkinnedMeshRenderer.sharedMaterial</c> and got null,
///     while the same prefab read through <c>AssetDatabase.FindAssets</c> in the same run reported
///     <c>Nurse_baked</c>. Rather than keep chasing why those two disagree, this takes the material from the
///     source that is unambiguous: the FBX's own sub-assets.
/// </remarks>
public static class ExtractNurseMaterial
{
    private const string NurseFolder = "Assets/01_Game/04_Zombies/Assets/Nurse";
    private const string NursePrefab = NurseFolder + "/Zombie_Nurse.prefab";
    private const string RetopoFbx = "Assets/01_Game/04_Zombies/Retopo/Nurse/Nurse_Retopo.fbx";

    public static string Run()
    {
        var sb = new StringBuilder(3072);

        var source = AssetDatabase.LoadAllAssetsAtPath(RetopoFbx).OfType<Material>().FirstOrDefault();
        sb.AppendLine($"material on {RetopoFbx}: {(source == null ? "<none>" : source.name)}");
        if (source == null)
        {
            sb.AppendLine("[FAIL] the FBX carries no material sub-asset");
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        var matPath = $"{NurseFolder}/{source.name}.mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        Material target = existing;
        if (target == null)
        {
            target = new Material(source);
            AssetDatabase.CreateAsset(target, matPath);
            AssetDatabase.SaveAssets();
            sb.AppendLine($"created {matPath}");
        }
        else
        {
            sb.AppendLine($"{matPath} already exists");
        }

        var contents = PrefabUtility.LoadPrefabContents(NursePrefab);
        try
        {
            var replaced = 0;
            foreach (var r in contents.GetComponentsInChildren<Renderer>(true))
            {
                var slots = r.sharedMaterials;
                for (var i = 0; i < slots.Length; i++)
                {
                    if (slots[i] == null || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(slots[i])))
                    {
                        slots[i] = target;
                        replaced++;
                    }
                }
                if (replaced > 0)
                    r.sharedMaterials = slots;
            }

            PrefabUtility.SaveAsPrefabAsset(contents, NursePrefab);
            sb.AppendLine($"replaced {replaced} embedded material slot(s) on the prefab");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // Report every folder, so the result is judged on the whole set rather than the one just touched.
        sb.AppendLine();
        sb.AppendLine("=== all zombie folders ===");
        var assetsRoot = Path.Combine(Directory.GetCurrentDirectory(), "Assets/01_Game/04_Zombies/Assets");
        foreach (var dir in Directory.GetDirectories(assetsRoot).OrderBy(d => d))
        {
            var files = Directory.GetFiles(dir).Where(f => !f.EndsWith(".meta")).ToArray();
            var mats = files.Count(f => f.EndsWith(".mat"));
            var tex = files.Count(f => f.EndsWith(".png") || f.EndsWith(".jpg"));
            var prefabs = files.Count(f => f.EndsWith(".prefab"));
            var data = files.Count(f => Path.GetFileName(f).StartsWith("ZT_"));
            sb.AppendLine($"  {(mats >= 1 && prefabs == 1 && data >= 1 ? "OK  " : "GAP ")} " +
                          $"{Path.GetFileName(dir),-24} mat={mats} tex={tex} prefab={prefabs} data={data}");
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(NursePrefab);
        var smr = prefab == null ? null : prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
        sb.AppendLine($"Nurse material now: " +
                      $"{(smr == null || smr.sharedMaterial == null ? "<none>" : smr.sharedMaterial.name)}");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
