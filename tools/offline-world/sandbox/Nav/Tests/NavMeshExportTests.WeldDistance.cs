// NavMeshExportTests.WeldDistance.cs — cases (j)-(l) of `navmesh selftest`: the DISTANCE guard (brief 68).
//
// Brief 62 split the weld's merges into EXACT and NEAR; brief 67 measured the near merges' distances and
// showed every one of the live export's 7,889 near merges was float round-off (max 0.000977 m = one float32
// step at the world's far edge). Brief 68 therefore replaces the near COUNT budget with the near DISTANCE:
// an export fails when ANY near merge is further than MaxNearMergeMeters (0.002 m), or when the weld makes a
// triangle degenerate. A high near COUNT is normal and proves nothing about error.
//
//   (j) many near merges, all within the limit, PASS - even though the count is over the old 0.1% share;
//   (k) one near merge at 0.003 m FAILS, and the message names the distance, the tile and the limit;
//   (l) a triangle the weld collapses to two equal indices FAILS (the check is new in brief 68).

using System;
using System.Globalization;
using System.IO;

namespace Zombera.Sandbox.Nav.Tests
{
    internal static partial class NavMeshExportTests
    {
        /// <summary>
        ///     (j) 100 distinct vertices plus two 0.0015 m nudges: 2 near merges of 102 input vertices is
        ///     ≈2%, over the old 0.1% share (which floored at 1), yet every distance is inside 0.002 m, so the
        ///     export must PASS, verify, and carry the distance in the sidecar.
        /// </summary>
        private static string WeldDistancePasses(string root)
        {
            const int distinct = 100;
            const int nudges = 2;
            var source = WeldFixtureInput(distinct, copies: 1, nearNudges: nudges, triangles: 0);
            var write = NavMeshExportWriter.Write(source, NavMeshFixture.Settings,
                NavMeshFixture.HeightSource.Instance, NavMeshFixture.BlockerDigest,
                Path.Combine(root, "weld-distance-many"));

            if (write.WeldInputVertices != distinct + nudges)
                return "input=" + write.WeldInputVertices + ", expected " + (distinct + nudges);
            if (write.WeldNearMerges != nudges)
                return "near=" + write.WeldNearMerges + ", expected " + nudges;
            if (write.WeldNearMaxMeters <= NavMeshExportFormat.WeldExactToleranceMeters)
                return "max=" + write.WeldNearMaxMeters + " is not a NEAR merge";
            if (write.WeldNearMaxMeters > NavMeshExportFormat.MaxNearMergeMeters)
                return "max=" + write.WeldNearMaxMeters + " exceeds the limit";
            if (write.Sidecar.Counts.WeldNearMaxMeters != write.WeldNearMaxMeters)
                return "sidecar weldNearMaxMeters is " + write.Sidecar.Counts.WeldNearMaxMeters
                       + ", write result is " + write.WeldNearMaxMeters;

            var verify = VerifyDirectory(write.BinPath, null, source.Seed, null);
            if (verify.ExitCode != 0)
                return "the many-near export did not verify: exit " + verify.ExitCode + " "
                       + string.Join(",", verify.Failures);

            Console.WriteLine("  weld distance: near=" + write.WeldNearMerges + "/" + write.WeldInputVertices
                              + " input (>0.1%) max="
                              + write.WeldNearMaxMeters.ToString("0.000000", CultureInfo.InvariantCulture)
                              + " accepted");
            return null;
        }

        /// <summary>
        ///     (k) One near merge at 0.003 m: over the 0.002 m limit, so Write() must refuse it with a message
        ///     that names the offending distance, the tile, and the limit - and it must write no files.
        /// </summary>
        private static string WeldDistanceFails(string root)
        {
            var source = WeldFixtureInput(12, copies: 1, nearNudges: 1, triangles: 0, nearNudgeMeters: 0.003f);
            var directory = Path.Combine(root, "weld-distance-over");
            var failure = ExpectWeldFailure(source, directory);
            if (failure != null) return failure;

            if (Directory.Exists(directory) && Directory.GetFiles(directory).Length != 0)
                return "a refused export wrote files into " + directory;
            return null;
        }

        /// <summary>
        ///     (l) Two corners 0.0015 m apart share a 1 cm cell, so the weld maps both to one index and the
        ///     triangle becomes (0,0,1). That is a genuine collapse the distance guard cannot see, so the weld
        ///     refuses it. A source triangle that was ALREADY degenerate is not the weld's doing and is
        ///     accepted, which proves the check is targeted rather than a blanket triangle validation.
        /// </summary>
        private static string WeldDegenerateFails(string root)
        {
            try
            {
                NavMeshExportWriter.Write(WeldDegenerateFixture(alreadyDegenerate: false),
                    NavMeshFixture.Settings, NavMeshFixture.HeightSource.Instance,
                    NavMeshFixture.BlockerDigest, Path.Combine(root, "weld-degenerate"));
                return "a weld-collapsed triangle was accepted";
            }
            catch (FormatException exception)
            {
                if (!exception.Message.Contains("degenerate triangle", StringComparison.Ordinal)
                    || !exception.Message.Contains("tile (0,0)", StringComparison.Ordinal))
                    return "FormatException does not name the collapsed triangle and its tile: "
                           + exception.Message;
                Console.WriteLine("  " + exception.GetType().Name + ": " + exception.Message);
            }

            var control = WeldDegenerateFixture(alreadyDegenerate: true);
            var write = NavMeshExportWriter.Write(control, NavMeshFixture.Settings,
                NavMeshFixture.HeightSource.Instance, NavMeshFixture.BlockerDigest,
                Path.Combine(root, "weld-degenerate-control"));
            if (write.WeldNearMerges != 1)
                return "the degenerate control's near merges are " + write.WeldNearMerges + ", expected 1";
            return null;
        }

        /// <summary>
        ///     Three vertices in one tile: (10, 0, 10), (10.0015, 0, 10) - same 1 cm cell, so a 0.0015 m NEAR
        ///     merge inside the limit - and (13, 0, 10). The single triangle is either (0,1,2), which the weld
        ///     collapses to (0,0,1), or the already-degenerate (0,0,1).
        /// </summary>
        private static NavMeshExport WeldDegenerateFixture(bool alreadyDegenerate)
        {
            var export = new NavMeshExport
            {
                Seed = 1,
                CacheVersion = NavMeshFixture.ResolveCacheVersion(),
                AgentType = 0,
                SettingsFingerprint = NavMeshFixture.Settings.Fingerprint,
                BlockerDigest = NavMeshFixture.BlockerDigest
            };

            export.Vertices.Add(new NavVertex(10f, 0f, 10f));
            export.Vertices.Add(new NavVertex(10.0015f, 0f, 10f));
            export.Vertices.Add(new NavVertex(13f, 0f, 10f));
            export.Triangles.Add(alreadyDegenerate
                ? new NavTriangle(0u, 0u, 2u, 0)
                : new NavTriangle(0u, 1u, 2u, 0));
            export.Tiles.Add(new NavTile(0, 0, 0, (uint)export.Vertices.Count, 0, 1, 0f));
            return export;
        }
    }
}
