// Editor half of the pinned house GUIDs: before a bake, write a minimal plan or proxy shell at the exact path the
// baker will update in place, so a fresh checkout keeps the GUIDs and root fileID the tracked prefabs and catalog
// already reference. Never overwrites a mismatched asset; a fully pinned set writes nothing.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.City.Interiors;

namespace Zombera.World.City.Editor.Interiors
{
    /// <summary>Writes pinned plan/proxy shells before a bake and reports what it wrote.</summary>
    public static class HouseBakeGuidPin
    {
        private const string TableRelativePath = "tools/house-bake/pinned-guids.tsv";
        private const string NoGuid = "<none>";

        /// <summary>Pinned plan shells for every source that has a table row and no plan asset yet.</summary>
        public static string EnsurePlanShells(
            IReadOnlyList<string> sourcePaths, Func<string, string> resolvePlanPath) =>
            EnsureShells(sourcePaths, resolvePlanPath, false, out _);

        /// <summary>
        ///     Pinned proxy shells for every source that has a table row and no proxy prefab yet;
        ///     <paramref name="writtenPaths" /> lists the shells written this run, empty when none.
        /// </summary>
        public static string EnsureProxyShells(
            IReadOnlyList<string> sourcePaths, Func<string, string> resolveProxyPath,
            out IReadOnlyList<string> writtenPaths) =>
            EnsureShells(sourcePaths, resolveProxyPath, true, out writtenPaths);

        /// <summary>Reads one "key=N" count out of a pin summary, for appending unpinned=N to a fresh bake line.</summary>
        public static int ReadCount(string summary, string key)
        {
            if (string.IsNullOrEmpty(summary) || string.IsNullOrEmpty(key))
                return 0;

            var index = summary.IndexOf(key, StringComparison.Ordinal);
            if (index < 0)
                return 0;

            index += key.Length;
            var start = index;
            while (index < summary.Length && char.IsDigit(summary[index])) index++;
            return index > start && int.TryParse(summary.Substring(start, index - start), out var value)
                ? value
                : 0;
        }

        private static string EnsureShells(
            IReadOnlyList<string> sourcePaths, Func<string, string> resolvePath, bool proxy,
            out IReadOnlyList<string> writtenPaths)
        {
            if (!TryLoadTable(out var table, out var error))
            {
                writtenPaths = Array.Empty<string>();
                return "pins written=0 unpinned=0 failed=1 | " + error;
            }

            var run = new PinRun(table, proxy);
            var count = sourcePaths?.Count ?? 0;
            for (var i = 0; i < count; i++)
                PinSource(run, sourcePaths[i], resolvePath);

            if (run.Writes.Count == 0)
            {
                writtenPaths = Array.Empty<string>();
                return run.Summary.Format();
            }

            AssetDatabase.Refresh();
            VerifyWrites(run);
            writtenPaths = CollectWrittenPaths(run);
            return run.Summary.Format();
        }

        private static IReadOnlyList<string> CollectWrittenPaths(PinRun run)
        {
            var paths = new string[run.Writes.Count];
            for (var i = 0; i < paths.Length; i++)
                paths[i] = run.Writes[i].Path;
            return paths;
        }

        private static bool TryLoadTable(out Dictionary<string, HouseBakeGuidRow> table, out string error)
        {
            table = null;
            var path = ResolveProjectPath(TableRelativePath);
            if (!File.Exists(path))
            {
                error = "pinned table missing: " + path;
                return false;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(path);
            }
            catch (Exception exception)
            {
                error = "could not read " + path + ": " + exception.Message;
                return false;
            }

            table = HouseBakeGuidTable.Parse(lines, out error);
            return table != null && string.IsNullOrEmpty(error);
        }

        private static void PinSource(PinRun run, string sourcePath, Func<string, string> resolvePath)
        {
            var sourceGuid = string.IsNullOrEmpty(sourcePath)
                ? string.Empty
                : AssetDatabase.AssetPathToGUID(sourcePath);
            if (string.IsNullOrEmpty(sourceGuid) || !run.Table.TryGetValue(sourceGuid, out var row))
            {
                run.Summary.Unpinned++;
                return;
            }

            var target = resolvePath != null ? resolvePath(sourcePath) : null;
            if (string.IsNullOrEmpty(target))
            {
                run.Summary.AddMismatch(sourcePath + ": no target path");
                return;
            }

            var targetFile = ResolveProjectPath(target);
            if (File.Exists(targetFile))
            {
                CheckExisting(run, target, row);
                return;
            }

            if (File.Exists(targetFile + ".meta"))
            {
                run.Summary.AddMismatch(target + ": meta exists without its asset");
                return;
            }

            WriteShell(run, target, targetFile, row);
        }

        private static void CheckExisting(PinRun run, string target, HouseBakeGuidRow row)
        {
            var expectedGuid = run.Proxy ? row.ProxyGuid : row.PlanGuid;
            var actualGuid = AssetDatabase.AssetPathToGUID(target);
            if (!string.Equals(actualGuid, expectedGuid, StringComparison.Ordinal))
            {
                run.Summary.AddMismatch(
                    target + ": guid pinned=" + expectedGuid + " actual=" + Describe(actualGuid));
                return;
            }

            if (!run.Proxy)
                return;

            if (!TryGetRootFileId(target, out var actualFileId))
            {
                run.Summary.AddMismatch(target + ": root fileID could not be read");
                return;
            }

            if (actualFileId != row.ProxyRootFileId)
            {
                run.Summary.AddMismatch(
                    target + ": root fileID pinned=" + row.ProxyRootFileId + " actual=" + actualFileId);
            }
        }

        private static void WriteShell(PinRun run, string target, string targetFile, HouseBakeGuidRow row)
        {
            if (!TryBuildShell(run, target, row, out var assetText, out var metaText, out var expectedGuid))
                return;

            var folder = Path.GetDirectoryName(targetFile);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);

            WriteUtf8(targetFile, assetText);
            WriteUtf8(targetFile + ".meta", metaText);
            run.Summary.Written++;
            run.Writes.Add(new PinWrite(target, expectedGuid, run.Proxy ? row.ProxyRootFileId : 0L, run.Proxy));
        }

        private static bool TryBuildShell(
            PinRun run,
            string target,
            HouseBakeGuidRow row,
            out string assetText,
            out string metaText,
            out string expectedGuid)
        {
            assetText = null;
            metaText = null;
            var assetName = Path.GetFileNameWithoutExtension(target);
            if (run.Proxy)
            {
                expectedGuid = row.ProxyGuid;
                assetText = HouseBakeGuidTable.BuildProxyShell(
                    assetName, row.ProxyRootFileId, NextFileId(row.ProxyRootFileId));
                metaText = HouseBakeGuidTable.BuildProxyMeta(row.ProxyGuid);
                return true;
            }

            expectedGuid = row.PlanGuid;
            var scriptGuid = ResolvePlanScriptGuid(run);
            if (string.IsNullOrEmpty(scriptGuid))
            {
                run.Summary.AddMismatch(target + ": HousePlanAsset script GUID could not be resolved");
                return false;
            }

            assetText = HouseBakeGuidTable.BuildPlanShell(assetName, scriptGuid);
            metaText = HouseBakeGuidTable.BuildPlanMeta(row.PlanGuid);
            return true;
        }

        private static void VerifyWrites(PinRun run)
        {
            for (var i = 0; i < run.Writes.Count; i++)
            {
                var write = run.Writes[i];
                var actualGuid = AssetDatabase.AssetPathToGUID(write.Path);
                if (!string.Equals(actualGuid, write.Guid, StringComparison.Ordinal))
                {
                    run.Summary.AddMismatch(
                        write.Path + ": after refresh guid pinned=" + write.Guid + " actual=" + Describe(actualGuid));
                    continue;
                }

                if (!write.Proxy)
                    continue;

                if (!TryGetRootFileId(write.Path, out var actualFileId))
                {
                    run.Summary.AddMismatch(write.Path + ": root fileID unreadable after refresh");
                    continue;
                }

                if (actualFileId != write.RootFileId)
                {
                    run.Summary.AddMismatch(
                        write.Path + ": after refresh root fileID pinned=" + write.RootFileId
                        + " actual=" + actualFileId);
                }
            }
        }

        /// <summary>From a temporary <see cref="HousePlanAsset" /> instance, so the shell cannot carry a stale GUID.</summary>
        private static string ResolvePlanScriptGuid(PinRun run)
        {
            if (run.PlanScriptGuid != null)
                return run.PlanScriptGuid;

            var temporary = ScriptableObject.CreateInstance<HousePlanAsset>();
            try
            {
                var script = MonoScript.FromScriptableObject(temporary);
                var path = script != null ? AssetDatabase.GetAssetPath(script) : null;
                run.PlanScriptGuid = string.IsNullOrEmpty(path)
                    ? string.Empty
                    : AssetDatabase.AssetPathToGUID(path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temporary);
            }

            return run.PlanScriptGuid;
        }

        private static bool TryGetRootFileId(string assetPath, out long fileId)
        {
            fileId = 0;
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            return root != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(root, out _, out fileId);
        }

        private static long NextFileId(long rootFileId) =>
            rootFileId == long.MaxValue ? rootFileId - 1 : rootFileId + 1;

        private static void WriteUtf8(string path, string text) =>
            File.WriteAllText(path, text, new UTF8Encoding(false));

        private static string Describe(string guid) => string.IsNullOrEmpty(guid) ? NoGuid : guid;

        /// <summary>Project root from Application.dataPath's parent, so the drive is never hard-coded.</summary>
        private static string ResolveProjectPath(string relativePath)
        {
            var parent = Directory.GetParent(Application.dataPath);
            var root = parent != null ? parent.FullName : Application.dataPath;
            return Path.Combine(root, relativePath);
        }

        private sealed class PinRun
        {
            internal PinRun(Dictionary<string, HouseBakeGuidRow> table, bool proxy)
            {
                Table = table;
                Proxy = proxy;
            }

            internal readonly Dictionary<string, HouseBakeGuidRow> Table;
            internal readonly bool Proxy;
            internal readonly PinSummary Summary = new();
            internal readonly List<PinWrite> Writes = new();
            internal string PlanScriptGuid;
        }

        private readonly struct PinWrite
        {
            internal PinWrite(string path, string guid, long rootFileId, bool proxy)
            {
                Path = path;
                Guid = guid;
                RootFileId = rootFileId;
                Proxy = proxy;
            }

            internal readonly string Path;
            internal readonly string Guid;
            internal readonly long RootFileId;
            internal readonly bool Proxy;
        }

        private sealed class PinSummary
        {
            internal int Written;
            internal int Unpinned;
            internal readonly List<string> Mismatches = new();

            internal void AddMismatch(string message) => Mismatches.Add(message);

            internal string Format()
            {
                var text = "pins written=" + Written + " unpinned=" + Unpinned + " failed=" + Mismatches.Count;
                return Mismatches.Count == 0 ? text : text + " | " + string.Join("; ", Mismatches);
            }
        }
    }
}
#endif
