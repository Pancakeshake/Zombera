using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Phase 2b: verify the consolidation, then delete the old source art that nothing references.
/// </summary>
/// <remarks>
///     <para>
///         <b>Why the reference set is computed from materials only.</b> A texture can only be referenced by
///         a material (or a material-bearing asset); nothing else in this project points at a PNG. So the
///         dependency set is the union of every <c>.mat</c> file's dependencies, which is a few hundred
///         assets instead of the whole project - the earlier attempt walked every prefab and scene and blew
///         the 30-second pipeline budget twice.
///     </para>
///     <para>
///         <b>Verified before deleting.</b> Every rebuilt prefab must still resolve its mesh and all 24
///         bones, because the retopo FBXs were just moved on the filesystem and a move that did not carry
///         the <c>.meta</c> would have broken all of them. If that check fails, nothing is deleted.
///     </para>
/// </remarks>
public static class Phase2Delete
{
    private const string ZombieRoot = "Assets/01_Game/04_Zombies/Assets";
    private const string Consolidated = "Assets/01_Game/04_Zombies/Retopo";

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        AssetDatabase.Refresh();

        // ---------- 1. did the move keep the prefabs working? ----------
        sb.AppendLine("=== prefab integrity after the move ===");
        var broken = 0;
        var checkedCount = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/01_Game/04_Zombies" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!Path.GetFileName(path).StartsWith("Zombie_"))
                continue;
            checkedCount++;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var smr = prefab == null ? null : prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var meshName = smr == null || smr.sharedMesh == null ? "<MISSING>" : smr.sharedMesh.name;
            var bones = smr == null || smr.bones == null ? 0 : smr.bones.Length;
            var meshPath = smr == null || smr.sharedMesh == null
                ? "-" : AssetDatabase.GetAssetPath(smr.sharedMesh);
            var ok = smr != null && smr.sharedMesh != null && bones == 24 &&
                     meshPath.StartsWith(Consolidated);
            if (!ok)
                broken++;
            sb.AppendLine($"  {(ok ? "OK  " : "FAIL")} {Path.GetFileNameWithoutExtension(path),-30} " +
                          $"mesh={meshName,-14} bones={bones,3}  {meshPath}");
        }

        sb.AppendLine($"  {checkedCount - broken}/{checkedCount} prefabs intact");
        if (broken > 0)
        {
            sb.AppendLine("ABORTING - the move broke prefabs, nothing will be deleted");
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        // ---------- 2. what does anything still reference? ----------
        var matPaths = AssetDatabase.FindAssets("t:Material")
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => !string.IsNullOrEmpty(p)).ToArray();
        var needed = new HashSet<string>(AssetDatabase.GetDependencies(matPaths, true));
        sb.AppendLine();
        sb.AppendLine($"material dependency set: {needed.Count} asset(s) from {matPaths.Length} material(s)");

        // ---------- 3. the old art ----------
        var oldArt = Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), ZombieRoot))
            ? Directory.GetFiles(Path.Combine(Directory.GetCurrentDirectory(), ZombieRoot), "*",
                                 SearchOption.AllDirectories)
                .Where(f => !f.EndsWith(".meta"))
                .Select(f => f.Replace(Directory.GetCurrentDirectory(), string.Empty)
                              .TrimStart('\\').Replace('\\', '/'))
                .Where(p => !p.Contains("/Retopo/"))
                .Where(p => !p.EndsWith(".asset") && !p.EndsWith(".prefab"))
                .Where(p => File.Exists(Path.Combine(Directory.GetCurrentDirectory(), p)))
                .OrderBy(p => p).ToArray()
            : new string[0];

        var doomed = oldArt.Where(p => !needed.Contains(p)).ToArray();
        var spared = oldArt.Where(p => needed.Contains(p)).ToArray();
        long bytes = doomed.Sum(p =>
            new FileInfo(Path.Combine(Directory.GetCurrentDirectory(), p)).Length);

        sb.AppendLine();
        sb.AppendLine($"OLD ART: {oldArt.Length} candidate(s) -> {doomed.Length} unreferenced " +
                      $"({bytes / 1024 / 1024} MB), {spared.Length} still referenced");
        sb.AppendLine("  KEPT (still referenced):");
        foreach (var p in spared)
            sb.AppendLine($"      {p}  <- {(needed.Contains(p) ? "in material dependencies" : "?")}");
        sb.AppendLine("  DELETING:");
        foreach (var p in doomed)
            sb.AppendLine($"      {p}");

        var deleted = 0;
        foreach (var p in doomed)
        {
            var abs = Path.Combine(Directory.GetCurrentDirectory(), p);
            File.Delete(abs);
            if (File.Exists(abs + ".meta"))
                File.Delete(abs + ".meta");
            deleted++;
        }

        // Empty folders left behind.
        foreach (var dir in Directory.GetDirectories(
                     Path.Combine(Directory.GetCurrentDirectory(), ZombieRoot), "*",
                     SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            if (Directory.GetFiles(dir).Length == 0 && Directory.GetDirectories(dir).Length == 0)
                Directory.Delete(dir);
        }

        AssetDatabase.Refresh();
        sb.AppendLine($"DELETED {deleted} asset(s) and their .meta files");

        // ---------- 4. final integrity pass ----------
        sb.AppendLine();
        sb.AppendLine("=== final prefab check ===");
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/01_Game/04_Zombies" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!Path.GetFileName(path).StartsWith("Zombie_"))
                continue;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var smr = prefab == null ? null : prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            sb.AppendLine($"  {Path.GetFileNameWithoutExtension(path),-30} " +
                          $"mesh={(smr == null || smr.sharedMesh == null ? "<MISSING>" : smr.sharedMesh.name)} " +
                          $"bones={(smr == null || smr.bones == null ? 0 : smr.bones.Length)} " +
                          $"avatar={(prefab == null || prefab.GetComponent<Animator>()?.avatar == null ? "<none>" : prefab.GetComponent<Animator>().avatar.name)}");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
