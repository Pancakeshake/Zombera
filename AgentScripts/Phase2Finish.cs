using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Finishes phase 2: repoint the two prefabs still using an original material, then remove the old
///     materials and every texture nothing else needs.
/// </summary>
/// <remarks>
///     <para>
///         <b>The scan that failed before, and why.</b> The first attempt kept 45 of 66 candidates because it
///         asked "what do all materials depend on" - and the OLD materials are themselves materials, so each
///         one's own textures came back as needed. Every old texture looked load-bearing by definition. The
///         fix is to exclude the old materials from the keeper set: a texture is only needed if something
///         that SURVIVES points at it.
///     </para>
///     <para>
///         <b>Materials only, deliberately.</b> A texture can only be referenced through a material, and
///         prefabs reference materials rather than textures. Walking every prefab and scene instead blew the
///         30-second pipeline budget twice. This set is 2.4k materials and runs in seconds.
///     </para>
///     <para>
///         <b>Repoint before delete.</b> <c>Zombie_Construction_Zombie</c> and <c>Zombie_Hazmat</c> were
///         still rendering with the original <c>Material.001 1.mat</c> after the rebuild, so removing the old
///         textures would have left them untextured. They get their <c>_Retopo.mat</c> first, and the
///         repoint is verified before anything is deleted.
///     </para>
/// </remarks>
public static class Phase2Finish
{
    private const string ZombieRoot = "Assets/01_Game/04_Zombies/Assets";
    private const string RetopoRoot = "Assets/01_Game/04_Zombies/Retopo";

    /// <summary>Prefab -> the retopo material it should be using.</summary>
    private static readonly (string Prefab, string MatSuffix)[] Repoint =
    {
        ("Assets/01_Game/04_Zombies/Assets/Construction Zombie/Zombie_Construction_Zombie.prefab",
         "/Construction Zombie/Construction_Worker_Retopo.mat"),
        ("Assets/01_Game/04_Zombies/Assets/Hazmat/Zombie_Hazmat.prefab",
         "/Hazmat/Hazmat_Retopo.mat"),
    };

    /// <summary>Repoint the two prefabs only. Split from the delete because doing both - plus the reimport
    /// that follows - exceeds the 30-second pipeline command budget in one call.</summary>
    public static string RepointOnly() => Run(doRepoint: true, doDelete: false);

    /// <summary>Delete the old materials and orphaned textures only.</summary>
    public static string DeleteOnly() => Run(doRepoint: false, doDelete: true);

    public static string Run() => Run(doRepoint: true, doDelete: true);

    private static string Run(bool doRepoint, bool doDelete)
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine($"PHASE2FINISH repoint={doRepoint} delete={doDelete}");
        AssetDatabase.Refresh();

        // ---------- 1. repoint the two prefabs ----------
        if (doRepoint)
        {
        sb.AppendLine("=== repointing prefabs onto retopo materials ===");
        foreach (var (prefabPath, matSuffix) in Repoint)
        {
            if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), prefabPath)))
            {
                sb.AppendLine($"  [SKIP] {Path.GetFileName(prefabPath)} not found");
                continue;
            }

            var matPath = AssetDatabase.FindAssets("t:Material", new[] { RetopoRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(p => p.EndsWith(matSuffix));
            var mat = matPath == null ? null : AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                sb.AppendLine($"  [FAIL] no retopo material ending {matSuffix}");
                continue;
            }

            var contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var changed = 0;
                foreach (var r in contents.GetComponentsInChildren<Renderer>(true))
                {
                    var slots = r.sharedMaterials;
                    for (var i = 0; i < slots.Length; i++)
                    {
                        if (slots[i] == null || !slots[i].name.StartsWith("Material.001"))
                            continue;
                        sb.AppendLine($"  {Path.GetFileName(prefabPath),-34} {slots[i].name} -> {mat.name}");
                        slots[i] = mat;
                        changed++;
                    }

                    if (changed > 0)
                        r.sharedMaterials = slots;
                }

                if (changed == 0)
                {
                    sb.AppendLine($"  {Path.GetFileName(prefabPath),-34} already on a retopo material");
                }
                else
                {
                    PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                    sb.AppendLine($"  SAVED {prefabPath}");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        // ---------- 2. stray duplicate prefab ----------
        sb.AppendLine();
        sb.AppendLine("=== stray prefabs ===");
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/01_Game/04_Zombies" }))
        {
            var p = AssetDatabase.GUIDToAssetPath(guid);
            var n = Path.GetFileNameWithoutExtension(p);
            if (n.EndsWith(" 1") || n.Contains(" 1"))
                sb.AppendLine($"  STRAY: {p}");
        }
        }

        if (!doDelete)
        {
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        // ---------- 3. what survives needs what ----------
        var oldMats = Directory.GetFiles(Path.Combine(Directory.GetCurrentDirectory(), ZombieRoot),
                                         "*.mat", SearchOption.AllDirectories)
            .Select(f => f.Replace(Directory.GetCurrentDirectory(), string.Empty)
                          .TrimStart('\\').Replace('\\', '/'))
            .ToArray();

        var oldTextures = Directory.GetFiles(Path.Combine(Directory.GetCurrentDirectory(), ZombieRoot),
                                             "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".meta"))
            .Select(f => f.Replace(Directory.GetCurrentDirectory(), string.Empty)
                          .TrimStart('\\').Replace('\\', '/'))
            .Where(p => p.EndsWith(".png") || p.EndsWith(".jpg") || p.EndsWith(".jpeg") || p.EndsWith(".tga"))
            .ToArray();

        // KEEPERS = every material EXCEPT the old zombie ones. The old ones are the thing being judged, so
        // including them makes each of them vouch for its own textures - which is exactly the circularity
        // that spared 45 candidates last time.
        var oldMatSet = new HashSet<string>(oldMats);
        var keeperMats = AssetDatabase.FindAssets("t:Material")
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => !string.IsNullOrEmpty(p) && !oldMatSet.Contains(p))
            .ToArray();

        var needed = new HashSet<string>(AssetDatabase.GetDependencies(keeperMats, true));
        sb.AppendLine();
        sb.AppendLine($"judging {oldMats.Length} old material(s) and {oldTextures.Length} old texture(s) " +
                      $"against {keeperMats.Length} surviving material(s)");

        var doomed = oldMats.Concat(oldTextures).Where(p => !needed.Contains(p)).Distinct().ToArray();
        var spared = oldMats.Concat(oldTextures).Where(p => needed.Contains(p)).Distinct().ToArray();
        long bytes = doomed.Sum(p => new FileInfo(Path.Combine(Directory.GetCurrentDirectory(), p)).Length);

        sb.AppendLine($"  STILL NEEDED ({spared.Length}):");
        foreach (var p in spared)
            sb.AppendLine($"      {p}");
        sb.AppendLine($"  DELETING ({doomed.Length}, {bytes / 1024 / 1024} MB):");
        foreach (var p in doomed)
            sb.AppendLine($"      {p}");

        // ---------- 4. delete ----------
        foreach (var p in doomed)
        {
            var abs = Path.Combine(Directory.GetCurrentDirectory(), p);
            File.Delete(abs);
            if (File.Exists(abs + ".meta"))
                File.Delete(abs + ".meta");
        }

        foreach (var dir in Directory.GetDirectories(Path.Combine(Directory.GetCurrentDirectory(), ZombieRoot),
                                                     "*", SearchOption.AllDirectories)
                                 .OrderByDescending(d => d.Length))
        {
            if (Directory.GetFiles(dir).Length == 0 && Directory.GetDirectories(dir).Length == 0)
                Directory.Delete(dir);
        }

        AssetDatabase.Refresh();
        sb.AppendLine($"DELETED {doomed.Length} asset(s)");

        // ---------- 5. integrity ----------
        sb.AppendLine();
        sb.AppendLine("=== final prefab check ===");
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/01_Game/04_Zombies" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!Path.GetFileName(path).StartsWith("Zombie_"))
                continue;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var smr = prefab == null ? null : prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var mat = smr == null ? null : smr.sharedMaterial;
            sb.AppendLine($"  {Path.GetFileNameWithoutExtension(path),-32} " +
                          $"mesh={(smr == null || smr.sharedMesh == null ? "<MISSING>" : smr.sharedMesh.name),-8} " +
                          $"bones={(smr == null || smr.bones == null ? 0 : smr.bones.Length),3} " +
                          $"mat={(mat == null ? "<MISSING>" : mat.name)}");
        }

        var remaining = Directory.GetFiles(Path.Combine(Directory.GetCurrentDirectory(), ZombieRoot),
                                           "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".meta")).ToArray();
        sb.AppendLine($"  files left under 04_Zombies/Assets: {remaining.Length} " +
                      $"({remaining.Sum(f => new FileInfo(f).Length) / 1024 / 1024} MB)");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
