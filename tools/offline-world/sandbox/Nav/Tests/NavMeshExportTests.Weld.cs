// NavMeshExportTests.Weld.cs — case (h) of `navmesh selftest`: the weld guard's EXACT/NEAR split.
//
// Split from NavMeshExportTests.cs so both files stay under the repo's 500-line rule (AGENTS.md §2).
// Exact duplicates are the shape NavMesh.CalculateTriangulation() actually emits (a shared corner per
// polygon and per tile), so they are unbudgeted; only NEAR merges (the vertex lands in the same 1 cm
// cell but differs by more than 1e-4 m) are examined, and brief 68 makes the guard their DISTANCE, not
// their COUNT. The live-shaped fixture (195,790 input vertices, 112,347 exact duplicates, 65,263
// triangles) must pass.
//
// Brief 68: the fixture's one near merge is nudged 0.0015 m, inside the 0.002 m limit, so (h) still
// PASSES; the refused fixture below nudges 0.003 m, which is now a DISTANCE failure.

using System;
using System.IO;

namespace Zombera.Sandbox.Nav.Tests
{
    internal static partial class NavMeshExportTests
    {
        /// <summary>
        ///     (h) The weld guard separates EXACT duplicates (expected from NavMesh.CalculateTriangulation,
        ///     unbudgeted) from NEAR merges, whose DISTANCE to the cell's first vertex is the guard. Also the
        ///     live shape: 65,263 triangles' 195,790 input vertices, 112,347 exact duplicates, must PASS.
        /// </summary>
        private static string WeldGuardV2(string root)
        {
            const int distinct = 12;
            var tripled = WeldFixtureInput(distinct, copies: 3, nearNudges: 1, triangles: 0);
            var write = NavMeshExportWriter.Write(tripled, NavMeshFixture.Settings,
                NavMeshFixture.HeightSource.Instance, NavMeshFixture.BlockerDigest,
                Path.Combine(root, "weld-guard-tripled"));
            if (write.WeldInputVertices != 3 * distinct + 1)
                return "tripled input is " + write.WeldInputVertices + ", expected " + (3 * distinct + 1);
            if (write.WeldExactMerges != 2 * distinct)
                return "tripled exact=" + write.WeldExactMerges + ", expected " + (2 * distinct);
            if (write.WeldNearMerges != 1) return "tripled near=" + write.WeldNearMerges + ", expected 1";
            if (write.WeldNearMaxMeters > NavMeshExportFormat.MaxNearMergeMeters)
                return "tripled near max=" + write.WeldNearMaxMeters + " exceeds the distance limit";
            if (write.Sidecar.Counts.WeldExactMerges != write.WeldExactMerges
                || write.Sidecar.Counts.WeldNearMerges != write.WeldNearMerges
                || write.Sidecar.Counts.WeldInputVertices != write.WeldInputVertices
                || write.Sidecar.Counts.WeldNearMaxMeters != write.WeldNearMaxMeters)
                return "sidecar weld counts disagree with the write result";

            var tripledVerify = VerifyDirectory(write.BinPath, null, tripled.Seed, null);
            if (tripledVerify.ExitCode != 0)
                return "tripled export did not verify: exit " + tripledVerify.ExitCode + " "
                       + string.Join(",", tripledVerify.Failures);
            Console.WriteLine("  weld guard: tripled input=" + write.WeldInputVertices
                              + " exact=" + write.WeldExactMerges + " near=" + write.WeldNearMerges);

            // A near merge at 0.003 m is over the 0.002 m limit: the condition the live export no longer
            // fails on (its merges were 0.000977 m), scaled down.
            var collapsed = WeldFixtureInput(100, copies: 1, nearNudges: 2, triangles: 0,
                nearNudgeMeters: 0.003f);
            var collapseFailure = ExpectWeldFailure(collapsed, Path.Combine(root, "weld-guard-collapse"));
            if (collapseFailure != null) return collapseFailure;

            // Live shape: 65,263 triangles' 195,790 vertices, 112,347 exact duplicates - must PASS.
            const int liveDistinct = 83443;
            const int liveTriangles = 65263;
            const int liveDuplicates = 112347;
            var live = WeldFixtureInput(liveDistinct, copies: 1, nearNudges: 0, triangles: liveTriangles,
                extraExactDuplicates: liveDuplicates);
            var liveWrite = NavMeshExportWriter.Write(live, NavMeshFixture.Settings,
                NavMeshFixture.HeightSource.Instance, NavMeshFixture.BlockerDigest,
                Path.Combine(root, "weld-guard-live"));
            if (liveWrite.WeldInputVertices != 195790)
                return "live input=" + liveWrite.WeldInputVertices + ", expected 195790";
            if (liveWrite.WeldExactMerges != liveDuplicates)
                return "live exact=" + liveWrite.WeldExactMerges + ", expected " + liveDuplicates;
            if (liveWrite.WeldNearMerges != 0) return "live near=" + liveWrite.WeldNearMerges + ", expected 0";
            if (liveWrite.Export.Triangles.Count != liveTriangles)
                return "live triangles=" + liveWrite.Export.Triangles.Count + ", expected " + liveTriangles;

            var liveVerify = VerifyDirectory(liveWrite.BinPath, null, live.Seed, null);
            if (liveVerify.ExitCode != 0)
                return "live shape did not verify: exit " + liveVerify.ExitCode + " "
                       + string.Join(",", liveVerify.Failures);
            Console.WriteLine("  weld guard: live input=" + liveWrite.WeldInputVertices
                              + " exact=" + liveWrite.WeldExactMerges + " near=" + liveWrite.WeldNearMerges
                              + " tris=" + liveWrite.Export.Triangles.Count
                              + " welded=" + liveWrite.Export.Vertices.Count);
            return null;
        }

        /// <summary>
        ///     Asserts that a fixture is refused with the named near-merge DISTANCE FormatException: the
        ///     message must name the offending distance, the tile and the limit.
        /// </summary>
        private static string ExpectWeldFailure(NavMeshExport source, string directory,
            string expectedMeters = "0.003000")
        {
            try
            {
                NavMeshExportWriter.Write(source, NavMeshFixture.Settings,
                    NavMeshFixture.HeightSource.Instance, NavMeshFixture.BlockerDigest, directory);
                return "a near merge beyond the " + NavMeshExportFormat.MaxNearMergeMeters
                       + " m limit was accepted";
            }
            catch (FormatException exception)
            {
                if (!exception.Message.Contains("weld near merge at", StringComparison.Ordinal)
                    || !exception.Message.Contains(expectedMeters, StringComparison.Ordinal)
                    || !exception.Message.Contains("tile (0,0)", StringComparison.Ordinal)
                    || !exception.Message.Contains("limit 0.002000 m", StringComparison.Ordinal))
                    return "FormatException does not name the distance, tile and limit: " + exception.Message;
                Console.WriteLine("  " + exception.GetType().Name + ": " + exception.Message);
                return null;
            }
        }

        /// <summary>
        ///     A one-tile weld fixture: <paramref name="distinct"/> grid-spaced vertices, each written
        ///     <paramref name="copies"/> times, plus <paramref name="extraExactDuplicates"/> repeats of the
        ///     first vertices and <paramref name="nearNudges"/> copies nudged
        ///     <paramref name="nearNudgeMeters"/> inside the same 1 cm cell. The default nudge is 0.0015 m,
        ///     inside the 0.002 m distance limit, so a fixture that only adds near merges PASSES.
        /// </summary>
        private static NavMeshExport WeldFixtureInput(int distinct, int copies, int nearNudges, int triangles,
            int extraExactDuplicates = 0, float nearNudgeMeters = 0.0015f)
        {
            var export = new NavMeshExport
            {
                Seed = 1,
                CacheVersion = NavMeshFixture.ResolveCacheVersion(),
                AgentType = 0,
                SettingsFingerprint = NavMeshFixture.Settings.Fingerprint,
                BlockerDigest = NavMeshFixture.BlockerDigest
            };

            for (var index = 0; index < distinct; index++)
            for (var copy = 0; copy < copies; copy++)
                export.Vertices.Add(WeldVertexAt(index));

            for (var extra = 0; extra < extraExactDuplicates; extra++)
                export.Vertices.Add(WeldVertexAt(extra % distinct));

            for (var nudge = 0; nudge < nearNudges; nudge++)
            {
                var vertex = WeldVertexAt(nudge % distinct);
                export.Vertices.Add(new NavVertex(vertex.X + nearNudgeMeters, vertex.Y, vertex.Z));
            }

            for (var index = 0; index < triangles; index++)
            {
                var a = (uint)(index % distinct);
                var b = (uint)((index + 1) % distinct);
                var c = (uint)((index + 2) % distinct);
                export.Triangles.Add(new NavTriangle(a, b, c, 0));
            }

            export.Tiles.Add(new NavTile(0, 0, 0, (uint)export.Vertices.Count, 0, (uint)triangles, 0f));
            return export;
        }

        /// <summary>3 m grid, inset 10 m: 289 per row, so 83,443 distinct points fit inside one 1 km tile.</summary>
        private static NavVertex WeldVertexAt(int index)
        {
            const int columns = 289;
            const float spacing = 3f;
            return new NavVertex(10f + (index % columns) * spacing, 0f, 10f + (index / columns) * spacing);
        }
    }
}
