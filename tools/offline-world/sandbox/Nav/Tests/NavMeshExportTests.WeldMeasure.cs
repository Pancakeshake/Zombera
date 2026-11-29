// NavMeshExportTests.WeldMeasure.cs — case (i) of `navmesh selftest`: the MEASURE-ONLY weld (brief 67).
//
// The distance guard needs the near merge DISTANCE distribution, not just a count. This case feeds a
// fixture whose eight near merges are exactly one per (bucket x axis) pair, so the rendered histogram has
// a known value in every cell, and proves the measure never applies the guard that Write() applies.
// Brief 68 keeps the histogram text identical: the guard moved from the near COUNT to the near DISTANCE,
// and this case's refused fixture (0.003 m) is over the 0.002 m limit.

using System;

namespace Zombera.Sandbox.Nav.Tests
{
    internal static partial class NavMeshExportTests
    {
        /// <summary>
        ///     (i) A fixture with known near-merge distances renders the exact expected histogram, split
        ///     Y-only vs XZ, with the per-tile count; and a fixture that Write() refuses (one merge at
        ///     0.003 m, over the 0.002 m distance limit) is measured without throwing and without writing a bin.
        /// </summary>
        private static string WeldMeasure(string root)
        {
            var fixture = WeldMeasureFixture();
            var measure = NavMeshExportWriter.Measure(fixture);

            const string expected =
                "weld inputVertices=18 exactMerges=1 nearMerges=8\n"
                + "weld histogram maxAxisMeters (1e-4,1e-3]=2 (1e-3,2e-3]=2 (2e-3,5e-3]=2 (5e-3,1e-2]=2 "
                + "above=0 max=0.006836\n"
                + "weld axis Y-only near=4 (1e-4,1e-3]=1 (1e-3,2e-3]=1 (2e-3,5e-3]=1 (5e-3,1e-2]=1 "
                + "above=0 max=0.006836\n"
                + "weld axis XZ near=4 (1e-4,1e-3]=1 (1e-3,2e-3]=1 (2e-3,5e-3]=1 (5e-3,1e-2]=1 "
                + "above=0 max=0.006836\n"
                + "weld top tiles nearMerges:\n"
                + "  tile (0,0) near=8\n";

            var actual = measure.Render();
            if (actual != expected)
            {
                return "measure text differs from the expected histogram:\n--- expected ---\n" + expected
                       + "--- actual ---\n" + actual;
            }

            // The exact same fixture must still weld identically: the measure cannot change the bytes.
            var welded = NavMeshExportWriter.Weld(fixture, out var input, out var exact, out var near);
            if (input != measure.InputVertices || exact != measure.ExactMerges || near != measure.NearMerges)
                return "the weld counts disagree with the measure";
            if (welded.Vertices.Count != 9) return "welded vertices=" + welded.Vertices.Count + ", expected 9";

            // Write() refuses a merge at 0.003 m (over the 0.002 m distance limit); Measure() must not throw
            // and must not write a bin.
            var collapsed = WeldFixtureInput(100, copies: 1, nearNudges: 2, triangles: 0,
                nearNudgeMeters: 0.003f);
            var directory = System.IO.Path.Combine(root, "weld-measure-collapse");
            var refused = ExpectWeldFailure(collapsed, directory);
            if (refused != null) return "the normal guard changed: " + refused;
            var collapsedMeasure = NavMeshExportWriter.Measure(collapsed);
            if (collapsedMeasure.NearMerges != 2)
                return "measure near=" + collapsedMeasure.NearMerges + " on the refused fixture, expected 2";
            if (System.IO.Directory.Exists(directory) && System.IO.Directory.GetFiles(directory).Length != 0)
                return "the measure path wrote files into " + directory;

            // Top 10: twelve tiles with one near merge each; equal counts sort by X, so 0..9 are shown.
            var top = NavMeshExportWriter.Measure(WeldMeasureTopTilesFixture());
            var rows = 0;
            foreach (var line in top.Render().Split('\n'))
                if (line.StartsWith("  tile (", StringComparison.Ordinal)) rows++;
            if (rows != 10) return "the top-tiles list rendered " + rows + " rows, expected 10";
            if (!top.Render().Contains("  tile (0,0) near=1\n"))
                return "the top-tiles list is not ordered by X at equal counts";
            if (top.Render().Contains("  tile (10,0)")) return "the 11th tile leaked into the top 10";

            Console.WriteLine("  weld measure: near=8 buckets=1/1/1/1 max=0.006836"
                              + " yOnly=" + measure.YOnlyNear + " xz=" + measure.XzNear);
            return null;
        }

        /// <summary>
        ///     One exact duplicate plus eight near pairs, one per bucket in each axis class. Every distance
        ///     is a binary fraction so the rendered F6 value is exact on every platform:
        ///     1/2048, 4/2048, 8/2048, 14/2048 metres.
        /// </summary>
        private static NavMeshExport WeldMeasureFixture()
        {
            var export = new NavMeshExport
            {
                Seed = 1,
                CacheVersion = NavMeshFixture.ResolveCacheVersion(),
                AgentType = 0,
                SettingsFingerprint = NavMeshFixture.Settings.Fingerprint,
                BlockerDigest = NavMeshFixture.BlockerDigest
            };

            // Cell 4000 on every axis; the second copy is the one EXACT merge.
            export.Vertices.Add(new NavVertex(40f, 0f, 40f));
            export.Vertices.Add(new NavVertex(40f, 0f, 40f));

            // XZ: the differing axis is X (or Z for bucket 3); y stays identical.
            AddPair(export, 10f, 0f, 10f, 10.00048828125f, 0f, 10f);
            AddPair(export, 13f, 0f, 10f, 13.001953125f, 0f, 10f);
            AddPair(export, 16f, 0f, 10f, 16f, 0f, 10.00390625f);
            AddPair(export, 18.99658203125f, 0f, 10f, 19.00341796875f, 0f, 10f);

            // Y-only: x and z are identical, only y differs. Bucket 4 tracks the cell's first vertex.
            AddPair(export, 22f, 0f, 10f, 22f, 0.00048828125f, 10f);
            AddPair(export, 25f, 0f, 10f, 25f, 0.001953125f, 10f);
            AddPair(export, 28f, 0f, 10f, 28f, 0.00390625f, 10f);
            AddPair(export, 31f, -0.00341796875f, 10f, 31f, 0.00341796875f, 10f);

            export.Tiles.Add(new NavTile(0, 0, 0, (uint)export.Vertices.Count, 0, 0, 0f));
            return export;
        }

        private static void AddPair(NavMeshExport export, float firstX, float firstY, float firstZ,
            float nearX, float nearY, float nearZ)
        {
            export.Vertices.Add(new NavVertex(firstX, firstY, firstZ));
            export.Vertices.Add(new NavVertex(nearX, nearY, nearZ));
        }

        /// <summary>Twelve tiles, one near merge each: enough to prove the report caps the list at ten.</summary>
        private static NavMeshExport WeldMeasureTopTilesFixture()
        {
            var export = new NavMeshExport
            {
                Seed = 1,
                CacheVersion = NavMeshFixture.ResolveCacheVersion(),
                AgentType = 0,
                SettingsFingerprint = NavMeshFixture.Settings.Fingerprint,
                BlockerDigest = NavMeshFixture.BlockerDigest
            };

            for (var tile = 0; tile < 12; tile++)
            {
                var start = (uint)export.Vertices.Count;
                var x = 10f + tile * 3f;
                export.Vertices.Add(new NavVertex(x, 0f, 10f));
                export.Vertices.Add(new NavVertex(x + 0.00048828125f, 0f, 10f));
                export.Tiles.Add(new NavTile((short)tile, 0, start, 2, 0, 0, 0f));
            }

            return export;
        }
    }
}
