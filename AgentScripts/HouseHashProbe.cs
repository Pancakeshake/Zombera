#if UNITY_EDITOR
// HouseHashProbe.cs - read-only freshness probe for the baked house plans, run from OUTSIDE Assets:
//   unity command run_script --file AgentScripts/HouseHashProbe.cs --entry HouseHashProbe.Dump --args '["before"]'
//   unity command run_script --file AgentScripts/HouseHashProbe.cs --entry HouseHashProbe.Compare --args '["a","b"]'
// One call per entry; nothing waits and no static state carries between calls.
//
// Output: A:/Zombera/artifacts/house-interior/apply/hash-probe/<label>.tsv and <label>-deps.tsv.
// It computes both hashes itself - including and excluding .cs dependencies - so the same probe runs against the
// current live baker and against overlay-31. Reads assets only: no SetDirty, no SaveAssets, no write under Assets.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using Zombera.Interiors;
using Zombera.World.City.Interiors;

public static class HouseHashProbe
{
    private const string SourceRoot = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
    private const string ChunkRoot = "Assets/02_Shared/Proxies/HouseChunks";
    private const string ProxyRoot = "Assets/02_Shared/Proxies/";
    private const string OutputDir = "A:/Zombera/artifacts/house-interior/apply/hash-probe";
    private const string Header = "source\tstoredHash\tincludingScripts\tequal\texcludingScripts";
    private const string DepsHeader = "source\tdep\tdepHash";

    /// <summary>Writes one row per source plus one row per dependency; returns the three counts.</summary>
    public static string Dump(string label)
    {
        var sources = CollectSources();
        var rows = new List<string> { Header };
        var depRows = new List<string> { DepsHeader };
        var equal = 0;
        for (var i = 0; i < sources.Count; i++)
        {
            var sourcePath = sources[i];
            var dependencies = CollectDependencies(sourcePath);
            var including = HouseChunkFreshness.Combine(HashEntries(dependencies, true));
            var excluding = HouseChunkFreshness.Combine(HashEntries(dependencies, false));
            var stored = StoredHash(sourcePath);
            var matches = string.Equals(stored, including, StringComparison.Ordinal);
            if (matches) equal++;
            rows.Add(sourcePath + "\t" + stored + "\t" + including + "\t" + (matches ? "yes" : "no")
                     + "\t" + excluding);
            AppendDependencyRows(depRows, sourcePath, dependencies);
        }

        Write(label + ".tsv", rows);
        Write(label + "-deps.tsv", depRows);
        return "sources=" + sources.Count + " equal=" + equal + " notEqual=" + (sources.Count - equal);
    }

    /// <summary>Compares two deps dumps and names every dependency whose asset hash differs.</summary>
    public static string Compare(string labelA, string labelB)
    {
        var hashesA = new Dictionary<string, string>(StringComparer.Ordinal);
        var hashesB = new Dictionary<string, string>(StringComparer.Ordinal);
        var reachA = new Dictionary<string, int>(StringComparer.Ordinal);
        var reachB = new Dictionary<string, int>(StringComparer.Ordinal);
        ReadDeps(labelA, hashesA, reachA);
        ReadDeps(labelB, hashesB, reachB);

        var changed = new SortedSet<string>(StringComparer.Ordinal);
        CollectChanged(hashesA, hashesB, changed);
        CollectChanged(hashesB, hashesA, changed);

        var builder = new StringBuilder("changed=" + changed.Count);
        foreach (var dep in changed)
        {
            builder.Append('\n').Append(dep)
                .Append(" a=").Append(ValueOrAbsent(hashesA, dep))
                .Append(" b=").Append(ValueOrAbsent(hashesB, dep))
                .Append(" sources=").Append(Math.Max(Reach(reachA, dep), Reach(reachB, dep)));
        }

        return builder.ToString();
    }

    private static List<string> CollectSources()
    {
        var paths = new List<string>();
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { SourceRoot });
        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                paths.Add(path);
        }

        paths.Sort(StringComparer.OrdinalIgnoreCase);
        return paths;
    }

    /// <summary>Every non-proxy dependency, sorted ordinal; scripts are kept so both hashes can be built.</summary>
    private static List<string> CollectDependencies(string sourcePath)
    {
        var dependencies = AssetDatabase.GetDependencies(sourcePath, true);
        var paths = new List<string>(dependencies.Length);
        for (var i = 0; i < dependencies.Length; i++)
        {
            var dependency = dependencies[i];
            if (string.IsNullOrEmpty(dependency)) continue;
            if (IsProxyPath(dependency)) continue;
            paths.Add(dependency);
        }

        paths.Sort(StringComparer.Ordinal);
        return paths;
    }

    private static List<string> HashEntries(List<string> dependencies, bool includeScripts)
    {
        var entries = new List<string>(dependencies.Count);
        for (var i = 0; i < dependencies.Count; i++)
        {
            if (!includeScripts && IsScript(dependencies[i])) continue;
            entries.Add(dependencies[i] + "|" + AssetDatabase.GetAssetDependencyHash(dependencies[i]));
        }

        return entries;
    }

    private static string StoredHash(string sourcePath)
    {
        var plan = AssetDatabase.LoadAssetAtPath<HousePlanAsset>(ResolvePlanAssetPath(sourcePath));
        return plan != null && plan.SourceHash != null ? plan.SourceHash : string.Empty;
    }

    /// <summary>Replicates HousePlanBaker.ResolvePlanAssetPath, which is private in both baker versions.</summary>
    private static string ResolvePlanAssetPath(string sourcePath)
    {
        var relative = sourcePath.Substring(SourceRoot.Length).TrimStart('/');
        var directory = Path.GetDirectoryName(relative);
        directory = string.IsNullOrEmpty(directory) ? string.Empty : directory.Replace('\\', '/');
        var folder = directory.Length == 0 ? ChunkRoot : ChunkRoot + "/" + directory;
        return folder + "/" + Path.GetFileNameWithoutExtension(sourcePath) + "_Plan.asset";
    }

    private static void AppendDependencyRows(
        List<string> rows, string sourcePath, List<string> dependencies)
    {
        for (var i = 0; i < dependencies.Count; i++)
        {
            rows.Add(sourcePath + "\t" + dependencies[i] + "\t"
                     + AssetDatabase.GetAssetDependencyHash(dependencies[i]));
        }
    }

    private static void ReadDeps(
        string label, Dictionary<string, string> hashes, Dictionary<string, int> reach)
    {
        var path = Path.Combine(OutputDir, label + "-deps.tsv");
        if (!File.Exists(path)) return;

        var lines = File.ReadAllLines(path);
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("source\t", StringComparison.Ordinal)) continue;
            var parts = lines[i].Split('\t');
            if (parts.Length != 3) continue;
            hashes[parts[1]] = parts[2];
            reach[parts[1]] = Reach(reach, parts[1]) + 1;
        }
    }

    private static void CollectChanged(
        Dictionary<string, string> left, Dictionary<string, string> right, SortedSet<string> changed)
    {
        foreach (var pair in left)
        {
            if (!right.TryGetValue(pair.Key, out var other)
                || !string.Equals(pair.Value, other, StringComparison.Ordinal))
                changed.Add(pair.Key);
        }
    }

    private static string ValueOrAbsent(Dictionary<string, string> hashes, string key) =>
        hashes.TryGetValue(key, out var value) ? value : "<absent>";

    private static int Reach(Dictionary<string, int> reach, string key) =>
        reach.TryGetValue(key, out var value) ? value : 0;

    private static bool IsProxyPath(string path) =>
        path.Replace('\\', '/').StartsWith(ProxyRoot, StringComparison.Ordinal);

    private static bool IsScript(string path) =>
        path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    private static void Write(string fileName, List<string> lines)
    {
        Directory.CreateDirectory(OutputDir);
        File.WriteAllLines(Path.Combine(OutputDir, fileName), lines, new UTF8Encoding(false));
    }
}
#endif
