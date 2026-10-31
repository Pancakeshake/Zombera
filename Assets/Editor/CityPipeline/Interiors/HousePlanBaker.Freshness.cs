// Freshness half of HousePlanBaker: hashes each source prefab's non-proxy dependencies, compares that stamp with
// the plan asset, and re-bakes only stale sources through the same batched path BakeAll uses. Read-only checks
// never save; the build preprocessor calls CheckFreshness so a stale player build fails instead of shipping.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.Interiors;
using Zombera.World.City.Interiors;
using Zombera.World.CityPipeline.WorldBuilder.Stages;

namespace Zombera.World.City.Editor.Interiors
{
    public static partial class HousePlanBaker
    {
        /// <summary>Bump whenever baker OUTPUT changes, so every plan re-bakes once. v2: HouseWallEdge chunk tags.</summary>
        public const int BakerVersion = 2;

        private const string ProxyRoot = "Assets/02_Shared/Proxies/";
        private const string EnsureSummaryFileName = "ensure-fresh.txt";

        [MenuItem("Tools/World/House Interiors/Ensure Plans + Chunks Fresh")]
        private static void EnsureFreshMenu()
        {
            var summary = EnsureFresh();
            Debug.Log("[HousePlanBaker] " + summary);
        }

        /// <summary>SHA-256 over the source's non-proxy dependencies and their asset hashes, in ordinal order.</summary>
        public static string ComputeSourceHash(string sourcePrefabPath)
        {
            var dependencies = AssetDatabase.GetDependencies(sourcePrefabPath, true);
            var entries = new List<string>(dependencies.Length);
            for (var i = 0; i < dependencies.Length; i++)
            {
                var dependency = dependencies[i];
                if (string.IsNullOrEmpty(dependency)) continue;
                if (IsProxyPath(dependency)) continue;
                // Scripts are not hashed: a script edit rarely changes baked data, and hashing them failed the
                // build on no-op edits. A script or baker change that alters chunk output must bump BakerVersion,
                // or stale chunks will pass this check.
                if (!HouseChunkFreshness.IsHashedDependency(dependency)) continue;
                entries.Add(dependency + "|" + AssetDatabase.GetAssetDependencyHash(dependency));
            }

            entries.Sort(StringComparer.Ordinal);
            return HouseChunkFreshness.Combine(entries);
        }

        /// <summary>Every stale source prefab and its first stale reason, read-only (never bakes or saves).</summary>
        public static List<KeyValuePair<string, string>> CheckFreshness() =>
            CheckFreshness(CollectPrefabPaths());

        /// <summary>Repairs only stale sources; a fully fresh set writes nothing (not even SaveAssets).</summary>
        public static string EnsureFresh()
        {
            var sources = CollectPrefabPaths();
            // Shells first: a fresh checkout has no plan assets, and the bake updates an existing asset in place.
            var pins = HouseBakeGuidPin.EnsurePlanShells(sources, ResolvePlanAssetPath);
            if (HouseChunkPipelineHook.IsFailure(pins)) return pins;

            var stale = CheckFreshness(sources);
            if (stale.Count == 0) return "house chunks fresh (" + sources.Count + " sources)" + FreshPinSuffix(pins);

            var paths = new List<string>(stale.Count);
            for (var i = 0; i < stale.Count; i++) paths.Add(stale[i].Key);

            var bake = BakePaths(paths);
            var relink = RelinkChunks();
            // Stamping must follow the source re-save's import, or the stamp is the pre-save hash.
            var stamped = StampBaked(bake);
            AssetDatabase.SaveAssets();
            return "stale=" + stale.Count + "/" + sources.Count + " | " + FormatStale(stale)
                   + " | " + bake + " | " + relink + " | stamped=" + stamped + " | " + pins;
        }

        /// <summary>A fully fresh set keeps its old line; only an unpinned source adds the pin count.</summary>
        private static string FreshPinSuffix(string pins)
        {
            var unpinned = HouseBakeGuidPin.ReadCount(pins, "unpinned=");
            return unpinned > 0 ? " unpinned=" + unpinned : string.Empty;
        }

        /// <summary>
        ///     Stamps every successfully baked plan with the source hash read only after the batch's deferred imports
        ///     have landed. Returns the number of plans stamped.
        /// </summary>
        private static int StampBaked(BakeSummary summary)
        {
            var stamped = 0;
            for (var i = 0; i < summary.BakedPaths.Count; i++)
            {
                var sourcePath = summary.BakedPaths[i];
                var plan = AssetDatabase.LoadAssetAtPath<HousePlanAsset>(ResolvePlanAssetPath(sourcePath));
                if (plan == null) continue;
                plan.EditorSetFreshness(ComputeSourceHash(sourcePath), BakerVersion);
                EditorUtility.SetDirty(plan);
                stamped++;
            }

            return stamped;
        }

        /// <summary>Queues <see cref="EnsureFresh"/>; returns the queue verdict.</summary>
        public static string QueueEnsureFresh() =>
            EditorJobQueue.TryBegin("house chunk freshness", RunQueuedEnsureFresh, out var error)
                ? "QUEUED -> " + ApplyRelativeDir + "/" + EnsureSummaryFileName
                : "REFUSED: " + error;

        private static List<KeyValuePair<string, string>> CheckFreshness(List<string> sources)
        {
            var stale = new List<KeyValuePair<string, string>>();
            for (var i = 0; i < sources.Count; i++)
            {
                var reason = EvaluateSource(sources[i]);
                if (reason != null) stale.Add(new KeyValuePair<string, string>(sources[i], reason));
            }

            return stale;
        }

        private static string EvaluateSource(string sourcePath)
        {
            var plan = AssetDatabase.LoadAssetAtPath<HousePlanAsset>(ResolvePlanAssetPath(sourcePath));
            var planExists = plan != null;
            return HouseChunkFreshness.Evaluate(
                planExists,
                planExists && HasChunks(plan),
                planExists ? plan.SourceHash : null,
                planExists ? plan.BakerVersion : 0,
                ComputeSourceHash(sourcePath),
                BakerVersion);
        }

        /// <summary>The same chunk test the runtime uses: a non-null roof or any non-null storey entry.</summary>
        private static bool HasChunks(HousePlanAsset plan)
        {
            var storeys = plan.StoreyChunks;
            return HouseChunkFreshness.HasChunks(
                plan.RoofChunk != null, storeys.Count, index => storeys[index] != null);
        }

        private static bool IsProxyPath(string path) =>
            path.Replace('\\', '/').StartsWith(ProxyRoot, StringComparison.Ordinal);

        private static string FormatStale(List<KeyValuePair<string, string>> stale)
        {
            var builder = new StringBuilder("stale: ");
            for (var i = 0; i < stale.Count; i++)
            {
                if (i > 0) builder.Append("; ");
                builder.Append(stale[i].Key).Append(": ").Append(stale[i].Value);
            }

            return builder.ToString();
        }

        private static EditorJobResult RunQueuedEnsureFresh()
        {
            var summary = EnsureFresh();
            var wrote = TryWriteEnsureSummary(summary, out var path);
            if (TryReadFailureCount(summary, out var failed) && failed > 0)
                return EditorJobResult.Failure(
                    "house chunk freshness: " + failed + " prefab(s) failed", summary);
            if (!wrote) return EditorJobResult.Failure("could not write " + path, summary);
            return EditorJobResult.Success(summary);
        }

        private static bool TryWriteEnsureSummary(string summary, out string path)
        {
            path = ResolveApplyPath(EnsureSummaryFileName);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, (summary ?? string.Empty) + "\n");
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[HousePlanBaker] could not write " + path + ": " + exception.Message);
                return false;
            }
        }
    }
}
#endif
