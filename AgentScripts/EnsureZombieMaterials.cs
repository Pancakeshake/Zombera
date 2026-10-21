using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Gives the Nurse an explicit material asset, then verifies every zombie folder is complete and every
///     prefab resolves its material.
/// </summary>
/// <remarks>
///     The other ten zombies have a real <c>.mat</c> that was moved into their folder. The Nurse does not:
///     its material is the one Unity's ModelImporter generates for the FBX and keeps <b>inside the model
///     asset</b>, so it has no path of its own and cannot be moved. Extracting it into the folder makes the
///     eleven folders consistent and gives the Nurse a material that can be edited without touching the FBX.
/// </remarks>
public static class EnsureZombieMaterials
{
    private const string AssetsRoot = "Assets/01_Game/04_Zombies/Assets";
    private const string NursePrefab = "Assets/01_Game/04_Zombies/Assets/Nurse/Zombie_Nurse.prefab";
    private const string NurseRetopoFbx = "Assets/01_Game/04_Zombies/Retopo/Nurse/Nurse_Retopo.fbx";

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        // ---- give the Nurse a material asset ----
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(NursePrefab);
        var smr = prefab == null ? null : prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
        var current = smr == null ? null : smr.sharedMaterial;
        sb.AppendLine($"Nurse current material: {(current == null ? "<none>" : current.name)} " +
                      $"path='{AssetDatabase.GetAssetPath(current)}'");

        if (current != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(current)))
        {
            var clone = new Material(current);
            var matPath = $"{AssetsRoot}/Nurse/Nurse_baked.mat";
            AssetDatabase.CreateAsset(clone, matPath);
            AssetDatabase.SaveAssets();
            sb.AppendLine($"  extracted embedded material -> {matPath}");

            var contents = PrefabUtility.LoadPrefabContents(NursePrefab);
            try
            {
                foreach (var r in contents.GetComponentsInChildren<Renderer>(true))
                {
                    var slots = r.sharedMaterials;
                    for (var i = 0; i < slots.Length; i++)
                    {
                        if (slots[i] != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(slots[i])))
                            slots[i] = clone;
                    }
                    r.sharedMaterials = slots;
                }
                PrefabUtility.SaveAsPrefabAsset(contents, NursePrefab);
                sb.AppendLine("  prefab repointed at the extracted material");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }
        else if (current != null)
        {
            sb.AppendLine("  already backed by a .mat asset - nothing to extract");
        }

        // ---- per-folder completeness ----
        sb.AppendLine();
        sb.AppendLine("=== folder contents ===");
        foreach (var dir in Directory.GetDirectories(
                     Path.Combine(Directory.GetCurrentDirectory(), AssetsRoot)).OrderBy(d => d))
        {
            var name = Path.GetFileName(dir);
            var files = Directory.GetFiles(dir).Where(f => !f.EndsWith(".meta")).ToArray();
            var mats = files.Count(f => f.EndsWith(".mat"));
            var tex = files.Count(f => f.EndsWith(".png") || f.EndsWith(".jpg"));
            var prefabs = files.Count(f => f.EndsWith(".prefab"));
            var data = files.Count(f => Path.GetFileName(f).StartsWith("ZT_"));
            var ok = mats >= 1 && prefabs == 1 && data >= 1;
            sb.AppendLine($"  {(ok ? "OK  " : "GAP ")} {name,-24} mat={mats} tex={tex} prefab={prefabs} data={data}");
        }

        // ---- every prefab must resolve mesh + material + avatar ----
        sb.AppendLine();
        sb.AppendLine("=== prefab integrity ===");
        var broken = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { AssetsRoot }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!Path.GetFileName(path).StartsWith("Zombie_"))
                continue;
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var r = go == null ? null : go.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var animator = go == null ? null : go.GetComponent<Animator>();
            var mesh = r == null ? null : r.sharedMesh;
            var mat = r == null ? null : r.sharedMaterial;
            var ok = mesh != null && mat != null && animator != null && animator.avatar != null &&
                     r.bones != null && r.bones.Length == 24;
            if (!ok)
                broken++;
            sb.AppendLine($"  {(ok ? "OK  " : "FAIL")} {Path.GetFileNameWithoutExtension(path),-30} " +
                          $"mesh={(mesh == null ? "<MISSING>" : mesh.name),-8} " +
                          $"mat={(mat == null ? "<MISSING>" : mat.name),-30} " +
                          $"bones={(r == null || r.bones == null ? 0 : r.bones.Length),3} " +
                          $"avatar={(animator == null || animator.avatar == null ? "<none>" : animator.avatar.name)}");
        }

        sb.AppendLine($"broken: {broken}");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
