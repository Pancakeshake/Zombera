// Pure decision for the player-build gate over the baked NavMesh tile cache.
//
// WHY THIS EXISTS. The cache folder (Assets/01_Game/02_World/Streaming/Resources/NavMeshTiles) is being untracked
// from git, so a player built from a clean clone before any world build would ship NO tiles. Every tile would then
// be Recast-baked at runtime - measured 2-2.7 s per tile, which once hit the 45 s Nav Mesh load timeout. The build
// must therefore refuse to ship without a CURRENT cache, and that decision is here rather than in the gate so it can
// be exercised offline.
//
// THE FOUR FAILURES. (a) no tile_*_a<agent>_<expectedHash>.asset file exists; (b) a manifest entry's asset is
// missing, or its length / last-write UTC ticks differ from the recorded identity; (c) the manifest records that the
// LAST pipeline pass was incomplete (timed out, or any failure count above 0); (d) fewer expected-hash tile files
// exist than the manifest has entries. With no manifest and tiles present the cache PASSES but the caller warns that
// its provenance is unknown (for example, tiles written by editor play on cache misses).
//
// WHY IT IS PURE. No UnityEngine, no UnityEditor, no UnityEngine.AI. The identity of a cache file is metadata
// (existence, length, last-write ticks), so the whole decision can run in an offline NUnitLite host -
// artifacts/navmesh-fix/stage-c3/tests/NavMeshTileCacheBuildRulesTests - instead of only inside a build.

using System.Collections.Generic;

namespace Zombera.Editor
{
    /// <summary>
    ///     The decision behind the player-build NavMesh tile-cache gate: given the counts, the manifest flags and
    ///     each entry's identity, which problems (if any) must fail the build?
    /// </summary>
    public static class NavMeshTileCacheBuildRules
    {
        /// <summary>Problems named in the build message. Mirrors the House chunk gate's cap so a huge list stays readable.</summary>
        public const int MaxReportedProblems = 20;

        /// <summary>The exact instruction the build message must end with.</summary>
        public const string FixInstruction =
            "run a full world build (World Builder hub, or AgentScripts/navmesh/c1-fullbuild.cs -> " +
            "C1FullBuild.Queue()) so the QueueNavMesh stage writes a current cache, then build again";

        /// <summary>
        ///     One manifest entry's identity compared against the file on disk. <c>Expected*</c> values are what the
        ///     manifest recorded when the asset was written; the others are what the file reports now.
        /// </summary>
        public readonly struct ManifestEntryIdentity
        {
            /// <summary>The cache asset file name the manifest records.</summary>
            public readonly string File;

            /// <summary>The asset exists in the cache folder.</summary>
            public readonly bool Exists;

            /// <summary>The asset's current byte length, or -1 when it does not exist.</summary>
            public readonly long Length;

            /// <summary>The manifest's recorded byte length.</summary>
            public readonly long ExpectedLength;

            /// <summary>The asset's current last-write UTC ticks, or -1 when it does not exist.</summary>
            public readonly long LastWriteUtcTicks;

            /// <summary>The manifest's recorded last-write UTC ticks.</summary>
            public readonly long ExpectedLastWriteUtcTicks;

            public ManifestEntryIdentity(
                string file, bool exists, long length, long expectedLength,
                long lastWriteUtcTicks, long expectedLastWriteUtcTicks)
            {
                File = file;
                Exists = exists;
                Length = length;
                ExpectedLength = expectedLength;
                LastWriteUtcTicks = lastWriteUtcTicks;
                ExpectedLastWriteUtcTicks = expectedLastWriteUtcTicks;
            }
        }

        /// <summary>Everything the gate measured, in the form the pure decision consumes.</summary>
        public readonly struct Facts
        {
            /// <summary>The current settings generation, hex x8, as it appears in every cache file name.</summary>
            public readonly string ExpectedHash;

            /// <summary>Tile files in the cache folder whose name carries <see cref="ExpectedHash" />.</summary>
            public readonly int ExpectedHashTileCount;

            /// <summary>True when fingerprints-&lt;hash&gt;.json was present and parsed.</summary>
            public readonly bool ManifestExists;

            /// <summary>Entries the manifest holds (one per distinct asset file name).</summary>
            public readonly int ManifestEntryCount;

            /// <summary>True when the manifest carries a last-pass record (i.e. it was written by a c3 build).</summary>
            public readonly bool LastPassRecorded;

            /// <summary>True when the last recorded pipeline pass timed out or failed a tile.</summary>
            public readonly bool LastPassComplete;

            /// <summary>ISO-8601 UTC time of the last recorded pass.</summary>
            public readonly string LastPassUtc;

            /// <summary>The last recorded pass's <c>EditorBakeReport.Describe()</c> text.</summary>
            public readonly string LastPassSummary;

            /// <summary>One identity per manifest entry; null is treated as empty.</summary>
            public readonly IReadOnlyList<ManifestEntryIdentity> Entries;

            public Facts(
                string expectedHash, int expectedHashTileCount, bool manifestExists, int manifestEntryCount,
                bool lastPassRecorded, bool lastPassComplete, string lastPassUtc, string lastPassSummary,
                IReadOnlyList<ManifestEntryIdentity> entries)
            {
                ExpectedHash = expectedHash;
                ExpectedHashTileCount = expectedHashTileCount;
                ManifestExists = manifestExists;
                ManifestEntryCount = manifestEntryCount;
                LastPassRecorded = lastPassRecorded;
                LastPassComplete = lastPassComplete;
                LastPassUtc = lastPassUtc;
                LastPassSummary = lastPassSummary;
                Entries = entries;
            }
        }

        /// <summary>
        ///     The problems that must fail the build, in the order (a) no tiles, (b) entry identities, (c) incomplete
        ///     last pass, (d) count shortfall. An empty list is a pass.
        /// </summary>
        /// <remarks>
        ///     Capped at <see cref="MaxReportedProblems" /> named problems plus one <c>... and N more</c> line, so a
        ///     folder whose whole generation vanished cannot produce an unbounded message. The caller adds the fix.
        /// </remarks>
        public static List<string> Evaluate(Facts facts)
        {
            var problems = new List<string>();

            if (facts.ExpectedHashTileCount <= 0) problems.Add(NoTilesProblem(facts.ExpectedHash));

            // Without a manifest there is no identity, count or pass record to compare: the tile-presence check above
            // is the whole decision, and the caller reports that the cache provenance is unknown.
            if (!facts.ManifestExists) return Cap(problems);

            AddEntryProblems(problems, facts.Entries);
            AddLastPassProblem(problems, facts);
            AddCountShortfallProblem(problems, facts);
            return Cap(problems);
        }

        /// <summary>
        ///     True when the cache has tiles but no manifest, which is a PASS with a provenance warning - never a fail.
        /// </summary>
        /// <remarks>
        ///     Tiles can legitimately appear without a manifest: editor play writes a cache asset on a miss, and that
        ///     write happens outside a pipeline pass, so it records no entry. The build is allowed; the warning is
        ///     what stops "unknown" from reading as "verified".
        /// </remarks>
        public static bool HasUnknownProvenance(Facts facts) =>
            !facts.ManifestExists && facts.ExpectedHashTileCount > 0;

        private static string NoTilesProblem(string hash) =>
            "no tile_*_a<agent>_" + hash + ".asset files exist - the cache for the current settings generation is empty";

        private static void AddEntryProblems(List<string> problems, IReadOnlyList<ManifestEntryIdentity> entries)
        {
            if (entries == null) return;
            for (var i = 0; i < entries.Count; i++) AddEntryProblem(problems, entries[i]);
        }

        private static void AddEntryProblem(List<string> problems, ManifestEntryIdentity entry)
        {
            if (!entry.Exists)
            {
                problems.Add("manifest entry '" + entry.File + "': asset file is missing");
                return;
            }

            if (entry.Length != entry.ExpectedLength)
            {
                problems.Add("manifest entry '" + entry.File + "': file length " + entry.Length +
                             " != manifest " + entry.ExpectedLength);
            }

            if (entry.LastWriteUtcTicks != entry.ExpectedLastWriteUtcTicks)
            {
                problems.Add("manifest entry '" + entry.File + "': last-write UTC ticks " + entry.LastWriteUtcTicks +
                             " != manifest " + entry.ExpectedLastWriteUtcTicks);
            }
        }

        private static void AddLastPassProblem(List<string> problems, Facts facts)
        {
            if (!facts.LastPassRecorded || facts.LastPassComplete) return;

            problems.Add(
                "the manifest records that the LAST pipeline pass was incomplete (lastPassUtc=" +
                (string.IsNullOrEmpty(facts.LastPassUtc) ? "unknown" : facts.LastPassUtc) + "): " +
                (string.IsNullOrEmpty(facts.LastPassSummary) ? "no summary recorded" : facts.LastPassSummary));
        }

        private static void AddCountShortfallProblem(List<string> problems, Facts facts)
        {
            if (facts.ExpectedHashTileCount >= facts.ManifestEntryCount) return;

            problems.Add("only " + facts.ExpectedHashTileCount + " tile file(s) exist for settings hash " +
                         facts.ExpectedHash + " but the manifest holds " + facts.ManifestEntryCount + " entries");
        }

        private static List<string> Cap(List<string> problems)
        {
            if (problems.Count <= MaxReportedProblems) return problems;

            var hidden = problems.Count - MaxReportedProblems;
            var capped = problems.GetRange(0, MaxReportedProblems);
            capped.Add("... and " + hidden + " more");
            return capped;
        }
    }
}
