using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Phase 2: consolidate the scattered <c>Retopo/</c> folders into one, then remove the old source art.
/// </summary>
/// <remarks>
///     <para>
///         <b>Step 1 - consolidate.</b> Every zombie keeps its retopo assets in its own
///         <c>&lt;Zombie&gt;/Retopo/</c> folder, ten of them plus the Nurse's in the inbox. They move to
///         <c>Assets/01_Game/04_Zombies/Retopo/&lt;Character&gt;/</c> - a subfolder each, because every one
///         of them contains files called <c>basecolor.jpg</c>, <c>normal.png</c> and <c>roughness.png</c>
///         and a flat move would collide ten ways.
///     </para>
///     <para>
///         <b>Moved with <c>AssetDatabase.MoveAsset</c>, which preserves the GUID.</b> That is the whole
///         reason this is safe: the eleven prefabs reference these FBXs by GUID, so moving them keeps every
///         reference valid with nothing to repoint. A filesystem move would have broken all of them at once.
///     </para>
///     <para>
///         <b>Step 2 - delete, but only what nothing references.</b> Some old textures are still
///         load-bearing: <c>Farmer_Retopo.mat</c> and <c>Civilian_Male_Retopo.mat</c> both point at textures
///         in the OLD folders, and <c>Fire_Axe_material.mat</c> points at the Civilian's
///         <c>Image_3.jpg</c>. So the dependency set is computed from Unity rather than assumed, and only
///         assets outside it are removed.
///     </para>
/// </remarks>
public static class Phase2Cleanup
{
    private const string ZombieRoot = "Assets/01_Game/04_Zombies/Assets";
    private const string Consolidated = "Assets/01_Game/04_Zombies/Retopo";
    private const string NurseRetopo = "Assets/00_Inbox/Models/Nurse_Retopo.fbx";

    /// <summary>Report the plan without changing anything.</summary>
    public static string Plan() => Run(move: false, delete: false, scan: true);

    /// <summary>Move the retopo assets and remove the old source art.</summary>
    public static string Execute() => Run(move: true, delete: true, scan: true);

    /// <summary>Move only; leave the old art in place.</summary>
    public static string ConsolidateOnly() => Run(move: true, delete: false, scan: false);

    private static string Run(bool move, bool delete, bool scan)
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine($"PHASE2 move={move} delete={delete} scan={scan}");

        // ---------- discover the Retopo folders ----------
        //
        // Walked with the FILESYSTEM, not `AssetDatabase.FindAssets`. FindAssets over the project is what
        // blew the 30-second pipeline budget on the first two attempts - it walks and filters the whole
        // asset database twice per call, and this runs per folder. The directories are right there on disk.
        var rootAbs = Path.Combine(Directory.GetCurrentDirectory(), ZombieRoot);
        var retopoFolders = Directory.Exists(rootAbs)
            ? Directory.GetDirectories(rootAbs, "Retopo", SearchOption.AllDirectories)
                .OrderBy(d => d).ToArray()
            : new string[0];

        sb.AppendLine($"found {retopoFolders.Length} Retopo folder(s):");
        foreach (var f in retopoFolders)
            sb.AppendLine($"    {f.Replace(Directory.GetCurrentDirectory(), string.Empty).TrimStart('\\')}");

        // ---------- step 1: move ----------
        if (move)
        {
            sb.AppendLine();
            foreach (var folderAbs in retopoFolders)
            {
                var folder = folderAbs.Replace(Directory.GetCurrentDirectory(), string.Empty)
                                      .TrimStart('\\').Replace('\\', '/');
                // The character is the folder ABOVE `Retopo`.
                var character = Path.GetFileName(Path.GetDirectoryName(folderAbs));
                var destination = $"{Consolidated}/{character}";
                if (!AssetDatabase.IsValidFolder(destination))
                {
                    var parent = Path.GetDirectoryName(destination).Replace('\\', '/');
                    if (!AssetDatabase.IsValidFolder(parent))
                        AssetDatabase.CreateFolder(Path.GetDirectoryName(parent).Replace('\\', '/'),
                                                   Path.GetFileName(parent));
                    AssetDatabase.CreateFolder(parent, character);
                }

                var files = Directory.GetFiles(folderAbs)
                    .Where(f => !f.EndsWith(".meta"))
                    .OrderBy(f => f).ToArray();

                foreach (var srcAbs in files)
                {
                    var src = srcAbs.Replace(Directory.GetCurrentDirectory(), string.Empty)
                                    .TrimStart('\\').Replace('\\', '/');
                    var dst = $"{destination}/{Path.GetFileName(srcAbs)}";
                    var error = AssetDatabase.MoveAsset(src, dst);
                    sb.AppendLine(error.Length == 0
                        ? $"  moved {Path.GetFileName(srcAbs),-32} -> {destination}/"
                        : $"  [FAIL] move {src}: {error}");
                }

                // Remove the now-empty folder, so the old layout is gone rather than left behind.
                if (Directory.GetFiles(folderAbs).Length == 0 &&
                    Directory.GetDirectories(folderAbs).Length == 0)
                {
                    var removed = AssetDatabase.DeleteAsset(folder);
                    sb.AppendLine(removed
                        ? $"  removed empty folder {folder}"
                        : $"  [WARN] could not remove {folder}");
                }
                else
                {
                    sb.AppendLine($"  [WARN] {folder} is not empty after the move - left in place");
                }
            }
            AssetDatabase.Refresh();
        }

        // ---------- the Nurse's retopo lives in the inbox; move it in for consistency ----------
        if (move && File.Exists(NurseRetopo))
        {
            var dst = $"{Consolidated}/Nurse/Nurse_Retopo.fbx";
            if (!AssetDatabase.IsValidFolder($"{Consolidated}/Nurse"))
                AssetDatabase.CreateFolder(Consolidated, "Nurse");
            var err = AssetDatabase.MoveAsset(NurseRetopo, dst);
            sb.AppendLine(err.Length == 0
                ? $"  moved Nurse_Retopo.fbx -> {dst}"
                : $"  [WARN] Nurse retopo move: {err}");
            AssetDatabase.Refresh();
        }

        // ---------- step 2: what old art is still referenced ----------
        if (!scan)
        {
            sb.AppendLine();
            sb.AppendLine("MOVE ONLY - deletion scan skipped");
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        // Old art = assets under the zombie folders that are NOT under a `Retopo` folder, are not the
        // ZombieType `.asset` files, and are not the prefabs we rebuilt.
        var oldArt = AssetDatabase.FindAssets(string.Empty, new[] { ZombieRoot })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => !AssetDatabase.IsValidFolder(p))
            .Where(p => p.IndexOf("/Retopo/", System.StringComparison.OrdinalIgnoreCase) < 0)
            .Where(p => !p.EndsWith(".asset") && !p.EndsWith(".prefab"))
            .OrderBy(p => p).ToArray();

        // Ask Unity, do not guess: the union of everything the surviving assets depend on.
        var keepers = AssetDatabase.FindAssets("t:Material t:Prefab t:Scene t:AnimatorController")
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => !string.IsNullOrEmpty(p))
            .ToArray();
        sb.AppendLine();
        sb.AppendLine($"computing dependencies of {keepers.Length} material/prefab/scene/controller asset(s) ...");
        var needed = new HashSet<string>(AssetDatabase.GetDependencies(keepers, true));

        var doomed = new List<string>();
        var spared = new List<string>();
        long doomedBytes = 0;
        foreach (var p in oldArt)
        {
            if (needed.Contains(p))
            {
                spared.Add(p);
                continue;
            }
            doomed.Add(p);
            var info = new FileInfo(Path.Combine(Directory.GetCurrentDirectory(), p));
            if (info.Exists)
                doomedBytes += info.Length;
        }

        sb.AppendLine();
        sb.AppendLine($"OLD ART: {oldArt.Length} candidate(s), {spared.Count} still referenced, " +
                      $"{doomed.Count} unreferenced ({doomedBytes / 1024 / 1024} MB)");
        sb.AppendLine("  STILL REFERENCED - kept:");
        foreach (var p in spared)
            sb.AppendLine($"      {p}");
        sb.AppendLine("  UNREFERENCED - to be deleted:");
        foreach (var p in doomed)
            sb.AppendLine($"      {p}");

        if (!delete)
        {
            sb.AppendLine();
            sb.AppendLine("PLAN ONLY - nothing deleted");
            Debug.Log(sb.ToString());
            return sb.ToString();
        }

        sb.AppendLine();
        var deleted = 0;
        foreach (var p in doomed)
        {
            if (AssetDatabase.DeleteAsset(p))
                deleted++;
            else
                sb.AppendLine($"  [FAIL] could not delete {p}");
        }

        // Empty folders left behind by the deletions.
        foreach (var dir in Directory.GetDirectories(
                     Path.Combine(Directory.GetCurrentDirectory(), ZombieRoot), "*",
                     SearchOption.AllDirectories)
                     .OrderByDescending(d => d.Length))
        {
            if (Directory.GetFiles(dir).Length == 0 && Directory.GetDirectories(dir).Length == 0)
            {
                var rel = dir.Replace(Directory.GetCurrentDirectory(), string.Empty)
                             .TrimStart('\\').Replace('\\', '/');
                AssetDatabase.DeleteAsset(rel);
            }
        }

        AssetDatabase.Refresh();
        sb.AppendLine($"DELETED {deleted}/{doomed.Count} asset(s)");

        // ---------- verify the prefabs still resolve ----------
        sb.AppendLine();
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { ZombieRoot }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!Path.GetFileName(path).StartsWith("Zombie_"))
                continue;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var smr = prefab == null ? null : prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            sb.AppendLine($"  {Path.GetFileNameWithoutExtension(path),-30} " +
                          $"mesh={(smr == null || smr.sharedMesh == null ? "<MISSING>" : smr.sharedMesh.name)} " +
                          $"bones={(smr == null || smr.bones == null ? 0 : smr.bones.Length)}");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
