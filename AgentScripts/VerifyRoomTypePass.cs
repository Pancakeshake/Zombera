using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.Roads;

/// <summary>
///     End-to-end check on one pass: does the configured tree folder resolve to real trees, and does any
///     source or asset still name the prop root that the gallery reorganization deleted?
/// </summary>
/// <remarks>
///     The tree check deliberately re-implements the loader's own rule — root-level prefabs whose name
///     contains Tree, Pine or Bush — instead of calling it. <c>CityLotDecorationCatalogLoader</c> is
///     <c>internal</c> to another assembly, and this file is compiled into a throwaway one, so calling it is
///     not available. What matters for the question being asked is not who does the counting but whether the
///     folder named in the live config contains anything to count.
/// </remarks>
public static class VerifyRoomTypePass
{
    /// <summary>The prop root the gallery reorganization deleted. Still referenced = still broken.</summary>
    private const string DeadRoot = "02_Shared/Prefabs/Props/";

    private const string ConfigPath =
        "Assets/02_Shared/ScriptableObjects/World/City/CItygen/CityStreetscapeConfig.asset";

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        var config = AssetDatabase.LoadAssetAtPath<CityStreetscapeConfig>(ConfigPath);
        sb.AppendLine("=== TREE FOLDER");

        if (config == null)
        {
            sb.AppendLine($"    no CityStreetscapeConfig at {ConfigPath}");
        }
        else
        {
            var folder = config.treePrefabFolder;
            sb.AppendLine($"    configured folder      {folder}");

            // THE GUARD THAT WAS MISSING. The old value was a well-formed string pointing at a folder that no
            // longer existed, and an empty catalog is not an error at ANY call site — PlaceTrees logs a warning
            // and places zero. So a dead folder is reported as a failure here rather than left to be discovered
            // from an absence of trees in a built world.
            if (!AssetDatabase.IsValidFolder(folder))
            {
                sb.AppendLine("    FAIL folder does not exist — trees would place as zero, silently");
            }
            else
            {
                var trees = CountRootLevelPrefabs(folder, IsTreePrefab);
                var message = trees > 0
                    ? $"{trees} tree prefab(s) at the folder root"
                    : "folder exists but holds no root-level tree prefab";
                sb.AppendLine($"    content                {message}");
            }
        }

        sb.AppendLine();
        sb.AppendLine($"=== DEAD PROP ROOT ({DeadRoot})");

        // A filesystem walk rather than AssetDatabase.FindAssets: the search filter has no OR and a
        // space-separated filter list ANDs, so "t:TextAsset t:MonoScript" matches nothing at all. A grep is
        // what this question actually is.
        var hits = new List<string>(16);
        var scanned = 0;

        foreach (var file in Directory.EnumerateFiles("Assets", "*", SearchOption.AllDirectories))
        {
            var ext = Path.GetExtension(file);
            if (ext != ".cs" && ext != ".asset")
                continue;

            scanned++;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                if (lines[i].Contains(DeadRoot))
                    hits.Add($"    {file.Replace('\\', '/')}:{i + 1}  {lines[i].Trim()}");
        }

        sb.AppendLine($"    scanned {scanned} .cs/.asset file(s)");
        if (hits.Count == 0)
        {
            sb.AppendLine("    none — no source or asset still names the deleted root");
        }
        else
        {
            foreach (var hit in hits)
                sb.AppendLine(hit);
            sb.AppendLine($"    {hits.Count} reference(s) left");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>Root-level prefabs only — the loader's own rule, so a nested folder cannot inflate this.</summary>
    private static int CountRootLevelPrefabs(string folder, System.Func<string, bool> nameFilter)
    {
        var normalized = folder.Replace('\\', '/').TrimEnd('/');
        var count = 0;

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrWhiteSpace(path))
                continue;

            var lastSlash = path.LastIndexOf('/');
            var parent = lastSlash > 0 ? path.Substring(0, lastSlash) : string.Empty;
            if (!string.Equals(parent, normalized, System.StringComparison.OrdinalIgnoreCase))
                continue;

            var name = Path.GetFileNameWithoutExtension(path);
            if (nameFilter(name))
                count++;
        }

        return count;
    }

    private static bool IsTreePrefab(string name) =>
        name.IndexOf("Tree", System.StringComparison.OrdinalIgnoreCase) >= 0
        || name.IndexOf("Pine", System.StringComparison.OrdinalIgnoreCase) >= 0
        || name.IndexOf("Bush", System.StringComparison.OrdinalIgnoreCase) >= 0;
}
