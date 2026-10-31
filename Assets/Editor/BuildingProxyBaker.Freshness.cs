// Freshness half of BuildingProxyBaker: reads the proxy manifest, decides which proxies are stale, rebuilds only
// those in place, and writes the manifest / re-wires the streamed-city catalog only when something actually
// changed. A fully current set writes nothing - no asset, no catalog, no SaveAssets.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.City;
using Zombera.World.City.Editor.Interiors;
using Zombera.World.City.Interiors;
using Zombera.World.CityPipeline.WorldBuilder.Stages;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    internal static partial class BuildingProxyBaker
    {
        /// <summary>
        ///     Bump whenever proxy OUTPUT changes, so every proxy rebuilds once. v3: per-edge plan blockers.
        ///     v4: NavBlocker boxes carry the prop's scale in box.size, with localScale 1.
        ///     v5: PlanEdges is one object holding N BoxColliders (not one child per edge).
        /// </summary>
        public const int ProxyBakerVersion = 5;

        private const string ManifestFileName = "_proxy-bake-manifest.txt";
        private const string ManifestPath = ModularSingleLevelHouseGeneratorTool.DefaultProxyOutputFolder
                                            + "/" + ManifestFileName;
        private const string CatalogAssetPath = "Assets/Resources/World/StreamedCityCatalog.asset";
        private const float CatalogSwapDistanceMeters = 10f;
        private const string ApplyRelativeDir = "artifacts/house-interior/apply";
        private const string EnsureSummaryFileName = "ensure-proxies-fresh.txt";

        [MenuItem("Tools/World/House Interiors/Ensure Building Proxies Fresh")]
        private static void EnsureProxiesFreshMenu()
        {
            var summary = EnsureProxiesFresh();
            Debug.Log("[BuildingProxyBaker] " + summary);
        }

        /// <summary>Every stale source prefab and its first stale reason, read-only (never rebuilds or saves).</summary>
        public static List<KeyValuePair<string, string>> CheckProxyFreshness()
        {
            var sources = CollectSourcePrefabPaths(ModularSingleLevelHouseGeneratorTool.DefaultOutputFolder);
            var states = CollectProxyStates(sources, ReadManifest());
            var stale = new List<KeyValuePair<string, string>>();
            for (var i = 0; i < states.Count; i++)
            {
                if (states[i].StaleReason != null)
                    stale.Add(new KeyValuePair<string, string>(states[i].SourcePath, states[i].StaleReason));
            }

            return stale;
        }

        /// <summary>Rebuilds only stale proxies; a fully fresh set writes nothing (not even SaveAssets).</summary>
        public static string EnsureProxiesFresh()
        {
            var sources = CollectSourcePrefabPaths(ModularSingleLevelHouseGeneratorTool.DefaultOutputFolder);
            // Shells first: a fresh checkout has no proxy prefabs, and the bake updates an existing prefab in place.
            var pins = HouseBakeGuidPin.EnsureProxyShells(sources, ResolveProxyPath, out var writtenPaths);
            if (HouseChunkPipelineHook.IsFailure(pins)) return pins;

            var manifest = ReadManifest();
            // A written shell is empty but can inherit a surviving manifest line, whose stamp still matches, so
            // Evaluate would call it fresh and ship the shell. Dropping the line makes it "not in manifest".
            DropShellManifestLines(sources, manifest, writtenPaths);
            var states = CollectProxyStates(sources, manifest);
            var rebuild = RebuildStale(states);
            var catalogRewired = false;

            if (rebuild.Rebuilt > 0)
            {
                // Save first: GPU-instancing edits change the source material hash, and the manifest stamp must
                // describe what is on disk or the next run would report "source changed" once more.
                AssetDatabase.SaveAssets();
                RefreshRebuiltStamps(states);
                WriteManifest(states, manifest);
                if (rebuild.Created > 0)
                {
                    catalogRewired = TryRewireCatalog(sources);
                    if (catalogRewired)
                        AssetDatabase.SaveAssets();
                }
            }

            return FormatSummary(sources.Count, CountOrphans(sources), rebuild, catalogRewired)
                   + PinSuffix(rebuild, pins);
        }

        /// <summary>A rebuild carries the full pin line; a fresh set only repeats a non-zero unpinned count.</summary>
        private static string PinSuffix(RebuildSummary rebuild, string pins)
        {
            if (rebuild.Rebuilt > 0) return " | " + pins;
            var unpinned = HouseBakeGuidPin.ReadCount(pins, "unpinned=");
            return unpinned > 0 ? " unpinned=" + unpinned : string.Empty;
        }

        /// <summary>
        ///     Re-stamps every proxy from its current source without rebuilding one. Refuses the whole pass - writing
        ///     nothing - when a proxy file is missing, a manifest line is missing, or a line carries a different
        ///     ProxyBakerVersion. A "source changed" stamp is exactly the stale state this pass repairs.
        /// </summary>
        public static string StampProxiesOnly()
        {
            var sources = CollectSourcePrefabPaths(ModularSingleLevelHouseGeneratorTool.DefaultOutputFolder);
            var manifest = ReadManifest();
            var states = CollectProxyStates(sources, manifest);
            var refused = CollectStampRefusals(states);
            if (refused.Count > 0) return "REFUSED (nothing written): " + FormatRefusals(refused);

            var unchanged = RestampProxies(states, manifest);
            WriteManifest(states, manifest);
            return "proxies stamped=" + states.Count + "/" + states.Count + " unchanged=" + unchanged;
        }

        /// <summary>ProxyFreshness.Evaluate's refusals: "no proxy", "not in manifest", "baker version X->Y".</summary>
        private static bool IsStampRefusal(string reason) =>
            reason != null && !string.Equals(reason, "source changed", StringComparison.Ordinal);

        private static List<KeyValuePair<string, string>> CollectStampRefusals(List<ProxyState> states)
        {
            var refused = new List<KeyValuePair<string, string>>();
            for (var i = 0; i < states.Count; i++)
            {
                if (IsStampRefusal(states[i].StaleReason))
                    refused.Add(new KeyValuePair<string, string>(states[i].SourcePath, states[i].StaleReason));
            }

            return refused;
        }

        private static int RestampProxies(
            List<ProxyState> states, Dictionary<string, ProxyManifestLine> manifest)
        {
            var unchanged = 0;
            for (var i = 0; i < states.Count; i++)
            {
                var state = states[i];
                var previous = manifest[state.SourcePath];
                state.Stamp = ComputeProxyStamp(state.SourcePath);
                if (string.Equals(previous.Stamp, state.Stamp, StringComparison.Ordinal)) unchanged++;
                // WriteManifest rewrites only a line whose state is marked Rebuilt; no rebuild happened here.
                state.Rebuilt = true;
            }

            return unchanged;
        }

        private static string FormatRefusals(List<KeyValuePair<string, string>> refused)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < refused.Count; i++)
            {
                if (i > 0) builder.Append("; ");
                builder.Append(refused[i].Key).Append(": ").Append(refused[i].Value);
            }

            return builder.ToString();
        }

        /// <summary>Queues <see cref="EnsureProxiesFresh"/>; returns the queue verdict.</summary>
        public static string QueueEnsureProxiesFresh() =>
            EditorJobQueue.TryBegin("building proxy freshness", RunQueuedEnsureProxiesFresh, out var error)
                ? "QUEUED -> " + ApplyRelativeDir + "/" + EnsureSummaryFileName
                : "REFUSED: " + error;

        private static List<ProxyState> CollectProxyStates(
            List<string> sources, Dictionary<string, ProxyManifestLine> manifest)
        {
            var states = new List<ProxyState>(sources.Count);
            for (var i = 0; i < sources.Count; i++)
                states.Add(BuildProxyState(sources[i], manifest));

            return states;
        }

        /// <summary>
        ///     Removes the manifest line for each written shell. The manifest key is the SOURCE prefab path
        ///     (<see cref="ReadManifest" /> stores <see cref="ProxyManifestLine.SourcePath" /> and
        ///     <see cref="CollectProxyStates" /> looks it up by the same source list), so a written proxy path is
        ///     resolved back through <see cref="ResolveProxyPath" /> rather than used as a key.
        /// </summary>
        private static void DropShellManifestLines(
            List<string> sources, Dictionary<string, ProxyManifestLine> manifest,
            IReadOnlyList<string> writtenPaths)
        {
            if (manifest.Count == 0 || writtenPaths == null || writtenPaths.Count == 0)
                return;

            var written = new HashSet<string>(writtenPaths, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < sources.Count; i++)
            {
                var proxyPath = ResolveProxyPath(sources[i]);
                if (proxyPath != null && written.Contains(proxyPath))
                    manifest.Remove(sources[i]);
            }
        }

        private static ProxyState BuildProxyState(
            string sourcePath, Dictionary<string, ProxyManifestLine> manifest)
        {
            var proxyPath = ResolveProxyPath(sourcePath);
            var proxyExists = !string.IsNullOrEmpty(proxyPath)
                              && AssetDatabase.LoadAssetAtPath<Object>(proxyPath) != null;
            var inManifest = manifest.TryGetValue(sourcePath, out var entry);
            var stamp = ComputeProxyStamp(sourcePath);
            var reason = ProxyFreshness.Evaluate(
                proxyExists,
                inManifest,
                inManifest ? entry.Stamp : null,
                inManifest ? entry.Version : 0,
                stamp,
                ProxyBakerVersion);

            return new ProxyState
            {
                SourcePath = sourcePath,
                ProxyPath = proxyPath,
                Stamp = stamp,
                StaleReason = reason
            };
        }

        /// <summary>The proxy path that TryBuildProxy would produce, resolved WITHOUT creating folders.</summary>
        private static string ResolveProxyPath(string sourcePath)
        {
            var proxyName = ResolveProxyName(sourcePath);
            var folder = ResolveProxyFolder(
                ModularSingleLevelHouseGeneratorTool.DefaultProxyOutputFolder,
                ModularSingleLevelHouseGeneratorTool.ResolveProxyRelativeFolder(sourcePath));
            if (string.IsNullOrEmpty(proxyName) || folder == null)
                return null;

            return folder + "/" + proxyName + ".prefab";
        }

        /// <summary>Source dependency hash plus the plan's own hash/version when the source carries a HouseIdentity.</summary>
        private static string ComputeProxyStamp(string sourcePath)
        {
            var sourceHash = HousePlanBaker.ComputeSourceHash(sourcePath);
            var sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            var plan = sourcePrefab != null ? sourcePrefab.GetComponent<HouseIdentity>()?.Plan : null;
            return ProxyFreshness.CombineStamp(
                sourceHash, plan?.SourceHash, plan?.BakerVersion ?? 0, plan != null);
        }

        private static RebuildSummary RebuildStale(List<ProxyState> states)
        {
            var summary = new RebuildSummary();
            for (var i = 0; i < states.Count; i++)
            {
                var state = states[i];
                if (state.StaleReason == null)
                    continue;

                var relativeFolder =
                    ModularSingleLevelHouseGeneratorTool.ResolveProxyRelativeFolder(state.SourcePath);
                if (TryRebuildProxyInPlace(
                        state.SourcePath,
                        ModularSingleLevelHouseGeneratorTool.DefaultProxyOutputFolder,
                        relativeFolder,
                        out var proxyPath,
                        out var created,
                        out var failureReason))
                {
                    state.Rebuilt = true;
                    state.ProxyPath = proxyPath;
                    summary.Rebuilt++;
                    if (created) summary.Created++;
                    continue;
                }

                summary.Failed++;
                summary.Failures.Add(state.SourcePath + ": " + failureReason);
            }

            return summary;
        }

        private static void RefreshRebuiltStamps(List<ProxyState> states)
        {
            for (var i = 0; i < states.Count; i++)
            {
                if (states[i].Rebuilt)
                    states[i].Stamp = ComputeProxyStamp(states[i].SourcePath);
            }
        }

        private static Dictionary<string, ProxyManifestLine> ReadManifest()
        {
            var entries = new Dictionary<string, ProxyManifestLine>(StringComparer.OrdinalIgnoreCase);
            var path = ResolveProjectPath(ManifestPath);
            if (!File.Exists(path))
                return entries;

            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
                AddManifestLine(entries, lines[i]);

            return entries;
        }

        private static void AddManifestLine(
            Dictionary<string, ProxyManifestLine> entries, string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;

            if (ProxyFreshness.TryParseManifestLine(line, out var entry))
                entries[entry.SourcePath] = entry;
        }

        /// <summary>Rewrites one line per source, keeping the previous line for a source whose rebuild failed.</summary>
        private static void WriteManifest(
            List<ProxyState> states, Dictionary<string, ProxyManifestLine> manifest)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < states.Count; i++)
                AppendManifestLine(builder, states[i], manifest);

            var path = ResolveProjectPath(ManifestPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
        }

        private static void AppendManifestLine(
            StringBuilder builder, ProxyState state, Dictionary<string, ProxyManifestLine> manifest)
        {
            if (state.Rebuilt)
            {
                builder.AppendLine(ProxyFreshness.FormatManifestLine(new ProxyManifestLine(
                    state.SourcePath, state.ProxyPath, state.Stamp, ProxyBakerVersion)));
                return;
            }

            if (manifest.TryGetValue(state.SourcePath, out var previous))
                builder.AppendLine(ProxyFreshness.FormatManifestLine(previous));
        }

        /// <summary>Only called when a proxy was newly created; a fully fresh / in-place run never touches the catalog.</summary>
        private static bool TryRewireCatalog(List<string> sources)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<StreamedCityCatalog>(CatalogAssetPath);
            if (catalog == null)
                return false;

            var proxies = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < sources.Count; i++)
                AddProxyIfPresent(proxies, sources[i]);

            // Same updater settings StreamedCityProxySwapTool uses; kept local because that class is private.
            var updater = new StreamedCityProxyCatalogUpdater(
                ModularSingleLevelHouseGeneratorTool.DefaultProxyOutputFolder, CatalogSwapDistanceMeters);
            updater.WireCatalogToGeneratedProxies(catalog, proxies);
            return true;
        }

        private static void AddProxyIfPresent(
            Dictionary<string, GameObject> proxies, string sourcePath)
        {
            var proxyPath = ResolveProxyPath(sourcePath);
            if (string.IsNullOrEmpty(proxyPath))
                return;

            var proxy = AssetDatabase.LoadAssetAtPath<GameObject>(proxyPath);
            if (proxy != null)
                proxies[sourcePath] = proxy;
        }

        /// <summary>Proxies under the output folder with no source. Never deleted, only counted.</summary>
        private static int CountOrphans(List<string> sources)
        {
            var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < sources.Count; i++)
            {
                var proxyPath = ResolveProxyPath(sources[i]);
                if (!string.IsNullOrEmpty(proxyPath))
                    expected.Add(proxyPath);
            }

            var existing = CollectSourcePrefabPaths(
                ModularSingleLevelHouseGeneratorTool.DefaultProxyOutputFolder);
            var orphans = 0;
            for (var i = 0; i < existing.Count; i++)
            {
                if (!expected.Contains(existing[i]))
                    orphans++;
            }

            return orphans;
        }

        private static string FormatSummary(
            int sourceCount, int orphans, RebuildSummary rebuild, bool catalogRewired)
        {
            var fresh = sourceCount - rebuild.Rebuilt - rebuild.Failed;
            var line = "proxies fresh=" + fresh + " rebuilt=" + rebuild.Rebuilt
                       + " created=" + rebuild.Created + " failed=" + rebuild.Failed
                       + " catalogRewired=" + (catalogRewired ? "yes" : "no")
                       + " orphans=" + orphans;
            if (rebuild.Failures.Count > 0)
                line += " | " + string.Join("; ", rebuild.Failures);

            return line;
        }

        private static EditorJobResult RunQueuedEnsureProxiesFresh()
        {
            var summary = EnsureProxiesFresh();
            var wrote = TryWriteEnsureSummary(summary, out var path);
            if (HouseChunkPipelineHook.IsFailure(summary))
                return EditorJobResult.Failure("building proxy freshness: " + summary, summary);
            if (!wrote)
                return EditorJobResult.Failure("could not write " + path, summary);
            return EditorJobResult.Success(summary);
        }

        private static bool TryWriteEnsureSummary(string summary, out string path)
        {
            path = ResolveProjectPath(ApplyRelativeDir + "/" + EnsureSummaryFileName);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, (summary ?? string.Empty) + "\n");
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[BuildingProxyBaker] could not write " + path + ": " + exception.Message);
                return false;
            }
        }

        /// <summary>Project root from Application.dataPath's parent, so the drive is never hard-coded.</summary>
        private static string ResolveProjectPath(string relativePath)
        {
            var parent = Directory.GetParent(Application.dataPath);
            var root = parent != null ? parent.FullName : Application.dataPath;
            return Path.Combine(root, relativePath);
        }

        private sealed class ProxyState
        {
            internal string SourcePath;
            internal string ProxyPath;
            internal string Stamp;
            internal string StaleReason;
            internal bool Rebuilt;
        }

        private sealed class RebuildSummary
        {
            internal int Rebuilt;
            internal int Created;
            internal int Failed;
            internal readonly List<string> Failures = new();
        }
    }
}
#endif
