#if UNITY_EDITOR
// NavMeshTileCacheBuildCheck.cs
// Player-build gate: a missing or stale baked NavMesh tile cache makes every tile Recast-bake at runtime
// (measured 2-2.7 s per tile, against a 45 s Nav Mesh load budget), so refuse the build before it ships.
//
// WHY HERE. The cache folder is being untracked from git, so a player built from a clean clone before any world build
// would ship NO tiles and silently fall back to runtime bakes. The gate is READ-ONLY: it never bakes, relinks or saves.
// It is the same shape as the House Interior chunk gate (HouseChunkBuildCheck) - an IPreprocessBuildWithReport that
// collects every problem, names them, and throws one BuildFailedException ending with the exact fix to run.
//
// WHY THIS ASSEMBLY. Assets/Editor/NavMeshTileCacheBuildCheck.cs is covered by Assets/Editor/Zombera.Editor.asmdef,
// whose includePlatforms is ["Editor"] and whose references include Zombera.World - the assembly that owns
// StreamingNavMeshTileService and its diagnostics hash. No new assembly or reference is needed, and the gate cannot
// leak into a player build.
//
// THE DECISION IS NOT HERE. NavMeshTileCacheBuildRules (namespace Zombera.Editor, no UnityEngine/UnityEditor) decides
// what the measured facts mean, and runs under an offline NUnitLite host. This file only reads the folder and the
// manifest, resolves the expected settings hash, and formats the failure.
//
// SAME ASSUMPTION AS THE EXISTING TEST. The expected hash comes from a component on an INACTIVE probe GameObject, so
// Awake/OnEnable never run and no process-wide bake hook is published. That is exactly what
// Assets/Tests/Editor/WorldSessionLoad/NavMeshCacheSettingsHashTests.cs does to compute the hash the shipped file
// names must carry; the hash reads only serialized fields plus the active NavMesh build settings, which exist at
// construction. The probe object is destroyed immediately in a finally.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Zombera.World;

namespace Zombera.Editor
{
    /// <summary>Preprocess gate over the baked NavMesh tile cache and its c2 fingerprint manifest.</summary>
    public sealed class NavMeshTileCacheBuildCheck : IPreprocessBuildWithReport
    {
        /// <summary>Set to 1 to build anyway; logs one warning instead of failing.</summary>
        internal const string SkipEnvironmentVariable = "ZOMBERA_SKIP_NAVMESH_TILE_CHECK";

        /// <summary>Library folder c2's per-generation manifests live in (NavMeshTileFingerprintManifest.FolderName).</summary>
        private const string ManifestFolderName = "ZomberaNavMeshTileCache";

        private const string ManifestFilePrefix = "fingerprints-";
        private const string TileFilePrefix = "tile_";
        private const string TileFileExtension = ".asset";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (IsSkipped())
            {
                Debug.LogWarning("[NavMeshTileCacheBuildCheck] skipped because " + SkipEnvironmentVariable +
                                 "=1; the build may ship a missing or stale NavMesh tile cache.");
                return;
            }

            List<string> problems;
            string warning;
            try
            {
                problems = RunCheck(
                    ResolveCacheFolder(), ResolveManifestFolder(), ResolveExpectedSettingsHash(), out warning);
            }
            catch (Exception exception)
            {
                // A gate must not let an I/O failure read as "nothing to report": the cache's state is unknown, which
                // is exactly the condition it exists to refuse.
                throw new BuildFailedException(
                    "[NavMeshTileCacheBuildCheck] could not inspect the baked NavMesh tile cache (" +
                    exception.GetType().Name + ": " + exception.Message + "). " +
                    NavMeshTileCacheBuildRules.FixInstruction);
            }

            if (!string.IsNullOrEmpty(warning)) Debug.LogWarning(warning);
            if (problems.Count == 0) return;

            throw new BuildFailedException(BuildMessage(problems));
        }

        /// <summary>
        ///     Measures one cache folder against one manifest folder and returns the problems (empty = pass).
        /// </summary>
        /// <remarks>
        ///     Takes both folder paths as arguments so the slot probe can run the exact same check against copies
        ///     outside Assets, without touching the real cache. Read-only, allocation-light, no Unity asset APIs -
        ///     the manifest format is c2's <c>fingerprints-&lt;settingsHash&gt;.json</c> sidecar.
        /// </remarks>
        /// <param name="cacheFolder">Absolute folder holding the <c>tile_*.asset</c> files.</param>
        /// <param name="manifestFolder">Absolute folder holding <c>fingerprints-&lt;hash&gt;.json</c>.</param>
        /// <param name="expectedHash">The settings generation the running build would load.</param>
        /// <param name="warning">A provenance warning (never a failure), or null.</param>
        internal static List<string> RunCheck(
            string cacheFolder, string manifestFolder, int expectedHash, out string warning)
        {
            var hash = expectedHash.ToString("x8", CultureInfo.InvariantCulture);
            var tileCount = CountExpectedHashTiles(cacheFolder, hash);
            var manifest = TryReadManifest(manifestFolder, hash, out var manifestExists, out var parseWarning);
            var entries = BuildEntryIdentities(cacheFolder, manifest);

            var facts = new NavMeshTileCacheBuildRules.Facts(
                hash, tileCount, manifestExists, entries.Count,
                manifest != null && !string.IsNullOrEmpty(manifest.lastPassUtc),
                manifest != null && manifest.lastPassComplete,
                manifest != null ? manifest.lastPassUtc : null,
                manifest != null ? manifest.lastPassSummary : null,
                entries);

            warning = ResolveWarning(facts, parseWarning);
            return NavMeshTileCacheBuildRules.Evaluate(facts);
        }

        /// <summary>Absolute folder this build's cached tiles live in.</summary>
        internal static string ResolveCacheFolder() =>
            Path.Combine(ResolveProjectRoot(), StreamingNavMeshTileService.NavMeshCacheFolderPath);

        /// <summary>Absolute folder c2's per-generation manifest files live in.</summary>
        internal static string ResolveManifestFolder() =>
            Path.Combine(ResolveProjectRoot(), "Library", ManifestFolderName);

        /// <summary>
        ///     The settings hash this build would look for, from a component whose serialized values are the code
        ///     defaults - the same assumption NavMeshCacheSettingsHashTests makes about the shipped cache.
        /// </summary>
        private static int ResolveExpectedSettingsHash()
        {
            GameObject root = null;
            try
            {
                // INACTIVE on purpose: AddComponent on an inactive GameObject defers Awake/OnEnable, and OnEnable
                // publishes a process-wide bake hook and subscribes to road/tile-stream events. The hash reads only
                // serialized fields plus the active NavMesh build settings, which are populated at construction.
                root = new GameObject("navmesh-tile-cache-build-check-probe");
                root.SetActive(false);
                var service = root.AddComponent<StreamingNavMeshTileService>();
                return service.ResolveNavMeshCacheSettingsHashForDiagnostics();
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static bool IsSkipped() =>
            string.Equals(System.Environment.GetEnvironmentVariable(SkipEnvironmentVariable), "1",
                StringComparison.Ordinal);

        private static string ResolveProjectRoot()
        {
            var parent = Directory.GetParent(Application.dataPath);
            return parent != null ? parent.FullName : Application.dataPath;
        }

        /// <summary>Tile files in the folder whose name carries the expected generation and an agent token.</summary>
        private static int CountExpectedHashTiles(string cacheFolder, string hash)
        {
            if (!Directory.Exists(cacheFolder)) return 0;

            var suffix = "_" + hash + TileFileExtension;
            var files = Directory.GetFiles(cacheFolder, TileFilePrefix + "*" + TileFileExtension);
            var count = 0;
            for (var i = 0; i < files.Length; i++)
            {
                if (IsExpectedHashTile(Path.GetFileName(files[i]), suffix)) count++;
            }

            return count;
        }

        /// <summary>True for <c>tile_&lt;x&gt;_&lt;z&gt;_a&lt;agent&gt;_&lt;hash&gt;.asset</c>, never for another generation.</summary>
        private static bool IsExpectedHashTile(string fileName, string hashSuffix)
        {
            if (!fileName.StartsWith(TileFilePrefix, StringComparison.Ordinal)) return false;
            if (!fileName.EndsWith(hashSuffix, StringComparison.Ordinal)) return false;

            // Strip the hash suffix: what remains is "<x>_<z>_a<agent>", so the last segment must be the agent token.
            var withoutSuffix = fileName.Substring(0, fileName.Length - hashSuffix.Length);
            var agentSeparator = withoutSuffix.LastIndexOf('_');
            if (agentSeparator < 0 || withoutSuffix.Length - agentSeparator <= 2) return false;
            return withoutSuffix[agentSeparator + 1] == 'a';
        }

        /// <summary>
        ///     Reads the one generation's manifest. A missing manifest is absent, a malformed one is absent WITH a
        ///     warning - c2 makes the same call and then re-bakes, so no entry from it may be trusted here either.
        /// </summary>
        private static ManifestDocument TryReadManifest(
            string manifestFolder, string hash, out bool read, out string warning)
        {
            read = false;
            warning = null;

            var path = Path.Combine(manifestFolder, ManifestFilePrefix + hash + ".json");
            if (!File.Exists(path)) return null;

            try
            {
                var document = JsonUtility.FromJson<ManifestDocument>(File.ReadAllText(path));
                if (document == null || document.entries == null) return null;

                read = true;
                return document;
            }
            catch (Exception exception)
            {
                warning = "[NavMeshTileCacheBuildCheck] could not read manifest '" + path + "' (" +
                          exception.GetType().Name + ": " + exception.Message +
                          "); treating the cache provenance as unknown.";
                return null;
            }
        }

        /// <summary>One identity per distinct manifest entry file name - the same accounting c2's dictionary uses.</summary>
        private static List<NavMeshTileCacheBuildRules.ManifestEntryIdentity> BuildEntryIdentities(
            string cacheFolder, ManifestDocument manifest)
        {
            var identities = new List<NavMeshTileCacheBuildRules.ManifestEntryIdentity>();
            if (manifest == null || manifest.entries == null) return identities;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < manifest.entries.Count; i++)
            {
                var entry = manifest.entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.file) || !seen.Add(entry.file)) continue;

                var file = new FileInfo(Path.Combine(cacheFolder, entry.file));
                var exists = file.Exists;
                identities.Add(new NavMeshTileCacheBuildRules.ManifestEntryIdentity(
                    entry.file, exists,
                    exists ? file.Length : -1, entry.length,
                    exists ? file.LastWriteTimeUtc.Ticks : -1, entry.lastWriteUtcTicks));
            }

            return identities;
        }

        /// <summary>The provenance warning for a tiles-without-manifest pass, or the parse note, or null.</summary>
        private static string ResolveWarning(NavMeshTileCacheBuildRules.Facts facts, string parseWarning)
        {
            if (!NavMeshTileCacheBuildRules.HasUnknownProvenance(facts)) return parseWarning;

            var message = "[NavMeshTileCacheBuildCheck] " + facts.ExpectedHashTileCount +
                          " tile file(s) exist for settings hash '" + facts.ExpectedHash +
                          "' but there is no readable " + ManifestFilePrefix + facts.ExpectedHash +
                          ".json manifest, so the cache provenance is unknown (for example, tiles written by " +
                          "editor play on cache misses). The build is allowed.";
            return parseWarning == null ? message : message + " " + parseWarning;
        }

        /// <summary>The failure text: every named problem (already capped) plus the exact fix to run.</summary>
        private static string BuildMessage(List<string> problems)
        {
            var message = new StringBuilder(1024);
            message.AppendLine(
                "[NavMeshTileCacheBuildCheck] the baked NavMesh tile cache is missing or stale - a player built from " +
                "it would Recast-bake every tile at runtime (2-2.7 s per tile, against a 45 s Nav Mesh load budget):");

            for (var i = 0; i < problems.Count; i++) message.AppendLine("  " + problems[i]);

            message.Append(NavMeshTileCacheBuildRules.FixInstruction);
            return message.ToString();
        }

        // The manifest is c2's sidecar, parsed here with the fields this gate reads. JsonUtility tolerates the extra
        // per-entry fields (fingerprint) and an older manifest without the last-pass fields (treated as unrecorded).
        [Serializable]
        private sealed class ManifestEntry
        {
            public string file;
            public long length;
            public long lastWriteUtcTicks;
        }

        [Serializable]
        private sealed class ManifestDocument
        {
            public List<ManifestEntry> entries;
            public bool lastPassComplete;
            public string lastPassUtc;
            public string lastPassSummary;
        }
    }
}
#endif
