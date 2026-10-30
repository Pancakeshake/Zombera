#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Inventory;
using Zombera.World.City.Editor.Interiors;

namespace Zombera.Editor
{
    /// <summary>
    ///     Bounded bake job: for every prefab under the modular building root that contains a
    ///     <see cref="RoomVolume" />, run <see cref="HousePropTagStamper.StampWholeHouse" /> and mark every
    ///     tagged prop whose kind maps to a container with a <see cref="ContainerBehaviour" />.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     IDEMPOTENT BY CONSTRUCTION. The stamper only rewrites a tag whose values differ, and this job adds
    ///     <see cref="ContainerBehaviour" /> only when the prop has none. A prefab is saved ONLY when its
    ///     tag/behaviour signature changed, so a second run performs no <c>SaveAsPrefabAsset</c> at all and
    ///     the file stays byte-identical. That is stronger than relying on Unity's serializer to reproduce
    ///     the same YAML twice.
    ///     </para>
    ///     <para>
    ///     Never touches scenes. Every prefab is opened with <see cref="PrefabUtility.LoadPrefabContents" />
    ///     and released with <see cref="PrefabUtility.UnloadPrefabContents" />.
    ///     </para>
    /// </remarks>
    public static class HousePrefabStampJob
    {
        public const string PrefabRoot = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
        public const int MaxPrefabs = 200;
        public const string ReportPath = "artifacts/inventory-stamp/last-run.txt";

        private const string JobName = "house-prefab-stamp";
        private const string JobNameDryRun = "house-prefab-stamp-dry-run";

        /// <summary>Name fragments that mean "this prop probably should have been a container".</summary>
        private static readonly string[] _storageTokens =
        {
            "cabinet", "cupboard", "wardrobe", "armoire", "dresser", "tallboy", "lowboy",
            "pantry", "larder", "fridge", "refrigerator", "freezer", "shelf", "bookcase",
            "drawer", "chest", "locker", "safe", "toolbox", "tool chest", "workbench",
            "crate", "locker", "trash", "garbage", "bin", "storage", "stash", "container",
            "box", "rack", "pallet", "hutch", "linen", "desk", "stockpile"
        };

        /// <summary>Queues the save pass; returns false only when the queue refused the job.</summary>
        public static bool Queue()
        {
            return TryQueue(JobName, true);
        }

        /// <summary>Queues a dry run that reports what would change and writes nothing to prefabs.</summary>
        public static bool QueueDryRun()
        {
            return TryQueue(JobNameDryRun, false);
        }

        /// <summary>Synchronous entry for <c>unity command run_script</c> callers. Returns the report text.</summary>
        public static string Run()
        {
            return Execute(true, out _);
        }

        /// <summary>Synchronous dry run for <c>unity command run_script</c> callers.</summary>
        public static string RunDryRun()
        {
            return Execute(false, out _);
        }

        /// <summary>True when a prefab name looks like storage even though the kind table did not map it.</summary>
        public static bool LooksLikeStorage(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return false;

            for (var i = 0; i < _storageTokens.Length; i++)
            {
                if (prefabName.IndexOf(_storageTokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        ///     Adds a <see cref="ContainerBehaviour" /> to a tagged prop when its kind maps. Idempotent: the
        ///     second call finds the existing component and adds nothing.
        /// </summary>
        public static bool EnsureContainerOn(GameObject prop, out ContainerKind kind)
        {
            kind = ContainerKind.None;
            if (prop == null) return false;

            var tag = prop.GetComponent<HousePropTag>();
            if (tag == null || !ContainerKindSupport.TryParse(tag.ContainerKind, out kind))
            {
                return false;
            }

            if (prop.GetComponent<ContainerBehaviour>() == null)
            {
                var previous = ContainerBehaviour.AllowEditModeRegistration;
                ContainerBehaviour.AllowEditModeRegistration = false;
                try
                {
                    prop.AddComponent<ContainerBehaviour>();
                }
                finally
                {
                    ContainerBehaviour.AllowEditModeRegistration = previous;
                }
            }

            return true;
        }

        /// <summary>
        ///     Runs the same container marking the save pass does, on a house that is still in memory, and
        ///     returns how many tagged props mapped to a container kind. Idempotent; writes nothing.
        /// </summary>
        public static int StampContainers(GameObject root)
        {
            if (root == null) return 0;

            var counts = new Dictionary<ContainerKind, int>();
            MarkContainers(root, counts, new List<string>());
            var total = 0;
            foreach (var count in counts.Values) total += count;
            return total;
        }

        private static bool TryQueue(string jobName, bool save)
        {
            var started = EditorJobQueue.TryBegin(jobName, () => RunJob(save), out var error);
            if (!started)
            {
                Debug.LogWarning("[HousePrefabStampJob] Refused: " + error);
            }

            return started;
        }

        private static EditorJobResult RunJob(bool save)
        {
            var report = Execute(save, out var error);
            return string.IsNullOrEmpty(error)
                ? EditorJobResult.Success(report)
                : EditorJobResult.Failure(error, report);
        }

        /// <summary>Runs the scan and returns the report text. Always writes <see cref="ReportPath" />.</summary>
        public static string Execute(bool save, out string error)
        {
            error = null;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var paths = FindPrefabs();
            if (paths.Count > MaxPrefabs)
            {
                error = "Refused: " + paths.Count + " prefabs exceed the budget of " + MaxPrefabs + ".";
                var refused = BuildReport(save, paths.Count, 0, 0, 0, 0,
                    new Dictionary<ContainerKind, int>(), new List<string>(), true, stopwatch);
                WriteReport(refused);
                return refused;
            }

            var counts = new Dictionary<ContainerKind, int>();
            var unmatched = new List<string>();
            var withRooms = 0;
            var saved = 0;
            var wouldSave = 0;
            var tagged = 0;

            for (var i = 0; i < paths.Count; i++)
            {
                var path = paths[i];
                var root = PrefabUtility.LoadPrefabContents(path);
                if (root == null) continue;

                try
                {
                    if (root.GetComponentInChildren<RoomVolume>(true) == null) continue;
                    withRooms++;

                    var before = SignatureOf(root);
                    HousePropTagStamper.StampWholeHouse(root);
                    MarkContainers(root, counts, unmatched);
                    tagged += root.GetComponentsInChildren<HousePropTag>(true).Length;
                    var changed = SignatureOf(root) != before;

                    if (!changed) continue;
                    if (!save)
                    {
                        wouldSave++;
                        continue;
                    }

                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    saved++;
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            var report = BuildReport(save, paths.Count, withRooms, saved, wouldSave, tagged,
                counts, unmatched, false, stopwatch);
            if (save && saved >= 1)
                report += "houseChunksFreshness=" + HousePlanBaker.EnsureFresh() + System.Environment.NewLine;
            WriteReport(report);
            return report;
        }

        private static void MarkContainers(
            GameObject root,
            Dictionary<ContainerKind, int> counts,
            List<string> unmatched)
        {
            var tags = root.GetComponentsInChildren<HousePropTag>(true);
            for (var i = 0; i < tags.Length; i++)
            {
                var tag = tags[i];
                if (tag == null) continue;

                if (EnsureContainerOn(tag.gameObject, out var kind))
                {
                    counts.TryGetValue(kind, out var count);
                    counts[kind] = count + 1;
                    continue;
                }

                if (LooksLikeStorage(tag.gameObject.name) && !unmatched.Contains(tag.gameObject.name))
                {
                    unmatched.Add(tag.gameObject.name);
                }
            }
        }

        private static string SignatureOf(GameObject root)
        {
            var builder = new StringBuilder(256);
            var tags = root.GetComponentsInChildren<HousePropTag>(true);
            builder.Append(tags.Length);
            for (var i = 0; i < tags.Length; i++)
            {
                var tag = tags[i];
                if (tag == null) continue;
                builder.Append('|').Append(tag.PropIndex)
                    .Append(',').Append(tag.RoomIndex)
                    .Append(',').Append(tag.RoomType)
                    .Append(',').Append((int)tag.Role)
                    .Append(',').Append(tag.ContainerKind)
                    .Append(',').Append(tag.VolumeOverrideL)
                    .Append(',').Append(tag.GetComponent<ContainerBehaviour>() != null);
            }

            return builder.ToString();
        }

        private static List<string> FindPrefabs()
        {
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabRoot });
            var paths = new List<string>(guids.Length);
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(path);
                }
            }

            paths.Sort(StringComparer.Ordinal);
            return paths;
        }

        private static string BuildReport(
            bool save,
            int scanned,
            int withRooms,
            int saved,
            int wouldSave,
            int tagged,
            Dictionary<ContainerKind, int> counts,
            List<string> unmatched,
            bool refused,
            System.Diagnostics.Stopwatch stopwatch)
        {
            var builder = new StringBuilder(512);
            builder.AppendLine("mode=" + (save ? "save" : "dry-run"));
            builder.AppendLine("refused=" + (refused ? "true" : "false"));
            builder.AppendLine("prefabsScanned=" + scanned);
            builder.AppendLine("prefabsWithRooms=" + withRooms);
            builder.AppendLine("prefabsSaved=" + saved);
            builder.AppendLine("prefabsWouldSave=" + wouldSave);
            builder.AppendLine("propsTagged=" + tagged);
            builder.AppendLine("budget=" + MaxPrefabs);
            builder.AppendLine("containersPerKind=" + FormatCounts(counts));
            builder.AppendLine("unmatchedStorageProps=" + unmatched.Count);
            for (var i = 0; i < unmatched.Count; i++)
            {
                builder.AppendLine("unmatched=" + unmatched[i]);
            }

            builder.AppendLine("elapsedMs=" + stopwatch.ElapsedMilliseconds);
            return builder.ToString();
        }

        private static string FormatCounts(Dictionary<ContainerKind, int> counts)
        {
            if (counts.Count == 0) return "none";

            var parts = new List<string>(counts.Count);
            foreach (var pair in counts)
            {
                parts.Add(pair.Key + ":" + pair.Value);
            }

            parts.Sort(StringComparer.Ordinal);
            return string.Join(", ", parts);
        }

        private static void WriteReport(string report)
        {
            try
            {
                var root = Directory.GetParent(Application.dataPath);
                var path = Path.Combine(root != null ? root.FullName : Application.dataPath, ReportPath);
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(path, report, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[HousePrefabStampJob] Could not write the report: " + exception.Message);
            }
        }
    }
}
#endif
