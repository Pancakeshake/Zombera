// NavMeshExportTests.cs — pure-logic proof for the ZNM2 format (`navmesh selftest`). Same PASS/FAIL
// pattern as tests\SandboxTests.cs: every check returns null on success or a one-line reason.
//
// Everything runs in a temp folder. The live cache-version source is READ, never written: the staleness
// case copies it to temp, rewrites the number in the copy, and points verify at the copy.
//
// FORMAT v2 (brief 56) adds case (g): the door's stable key round-trips through the strings section, two
// doors of one house share one strings entry in first-use order, and a version mismatch (either
// direction of the v1/v2 equality gate) yields the named `format-version-mismatch` failure.
//
// Brief 62 adds case (h): exact duplicate vertices (the normal NavMesh.CalculateTriangulation shape) are
// unbudgeted, only NEAR merges are examined, and the live 195,790-vertex / 112,347-duplicate
// shape must pass. The case lives in NavMeshExportTests.Weld.cs so both files stay under 500 lines.
//
// Brief 68 replaces the near-merge COUNT budget with a DISTANCE guard, and adds cases (j)-(l) in
// NavMeshExportTests.WeldDistance.cs: many near merges all within 0.002 m pass, one merge at 0.003 m fails
// with the named distance/tile/limit message, and a weld-collapsed triangle fails.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Zombera.Sandbox.Nav.Tests
{
    internal static partial class NavMeshExportTests
    {
        public static int RunAll()
        {
            var root = Path.Combine(Path.GetTempPath(), "znm2-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var failures = 0;
                failures += Check("a_round_trip", () => RoundTrip(root));
                failures += Check("b_determinism", () => Determinism(root));
                failures += Check("c_welding", () => Welding(root));
                failures += Check("d_corruption", () => Corruption(root));
                failures += Check("e_staleness", () => Staleness(root));
                failures += Check("f_size_accounting", () => SizeAccounting(root));
                failures += Check("g_stable_door_key", () => StableDoorKey(root));
                failures += Check("h_weld_guard", () => WeldGuardV2(root));
                failures += Check("i_weld_measure", () => WeldMeasure(root));
                failures += Check("j_weld_distance_passes", () => WeldDistancePasses(root));
                failures += Check("k_weld_distance_fails", () => WeldDistanceFails(root));
                failures += Check("l_weld_degenerate", () => WeldDegenerateFails(root));
                Console.WriteLine(failures == 0 ? "navmesh selftest: 12/12 passed" : "navmesh selftest: " + failures + " failed");
                return failures == 0 ? 0 : 1;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(root)) Directory.Delete(root, true);
                }
                catch (IOException)
                {
                    // A leaked temp folder is not a test failure.
                }
            }
        }

        private static string RoundTrip(string root)
        {
            var write = WriteFixture(root, "roundtrip");
            var read = NavMeshExportFile.Read(write.BinPath);
            if (read.Corrupt) return "read failed: " + string.Join(",", read.Failures);

            var mismatch = Compare(write.Export, read.Export);
            if (mismatch != null) return mismatch;
            if (read.Sidecar == null) return "sidecar not read";
            if (read.Sidecar.BinSha256 != write.Sidecar.BinSha256) return "sha changed between write and read";
            if (read.Sidecar.Counts == null || read.Sidecar.Counts.Triangles != write.Export.Triangles.Count)
                return "sidecar triangle count lost";
            if (read.Sidecar.Tiles.Count != write.Export.Tiles.Count) return "sidecar tile count lost";
            foreach (var tile in read.Sidecar.Tiles)
                if (tile.HeightDigest == null || tile.HeightDigest.Length != 17 * 17)
                    return "height digest is not 17x17";

            // v2: the fixture's single door resolves its stable key from the strings section.
            if (read.Export.Strings.Count != 1) return "expected 1 strings entry, got " + read.Export.Strings.Count;
            if (read.Export.Strings[0] != NavMeshFixture.DoorStableKey) return "fixture stable key changed";

            var verify = VerifyDirectory(write.BinPath, null, write.Export.Seed, null);
            if (verify.ExitCode != 0) return "valid export did not verify: exit " + verify.ExitCode
                                              + " " + string.Join(",", verify.Failures);
            return null;
        }

        private static string Determinism(string root)
        {
            var first = WriteFixture(root, "determinism-a");
            var second = WriteFixture(root, "determinism-b");
            if (first.BinSha256 != second.BinSha256) return "sha differs between two writes";
            if (!File.ReadAllBytes(first.BinPath).SequenceEqual(File.ReadAllBytes(second.BinPath)))
                return "bin bytes differ between two writes";
            if (File.ReadAllText(first.SidecarPath) != File.ReadAllText(second.SidecarPath))
                return "sidecar bytes differ between two writes";

            var weldedA = NavMeshExportWriter.Weld(NavMeshFixture.Build(), out _, out _, out _);
            var weldedB = NavMeshExportWriter.Weld(NavMeshFixture.Build(), out _, out _, out _);
            var bytesA = NavMeshExportWriter.WriteBin(weldedA);
            var bytesB = NavMeshExportWriter.WriteBin(weldedB);
            if (bytesA.Length != bytesB.Length) return "in-memory bin length differs";
            for (var index = 0; index < bytesA.Length; index++)
                if (bytesA[index] != bytesB[index])
                    return "in-memory bin differs at byte " + index;
            return null;
        }

        private static string Welding(string root)
        {
            var write = WriteFixture(root, "weld");
            if (write.WeldExactMerges != 1) return "expected exactly 1 exact merge, got " + write.WeldExactMerges;
            if (write.WeldNearMerges != 0) return "expected no near merges, got " + write.WeldNearMerges;
            if (write.WeldInputVertices < 100) return "fixture input is suspiciously small: " + write.WeldInputVertices;

            var seamCount = write.Export.Vertices.Count(vertex =>
                vertex.X == 1000f && vertex.Y == 0f && vertex.Z == 500f);
            if (seamCount != 1) return "seam vertex welded to " + seamCount + " copies, expected 1";

            // The overpass plate shares XZ with the ground but sits at y = 6: two vertices at each corner XZ.
            foreach (var corner in new[]
                     {
                         (X: 1206f, Z: 206f), (X: 1402f, Z: 206f), (X: 1402f, Z: 402f), (X: 1206f, Z: 402f)
                     })
            {
                var atXz = write.Export.Vertices.Count(vertex => vertex.X == corner.X && vertex.Z == corner.Z);
                if (atXz != 2) return "overpass XZ (" + corner.X + "," + corner.Z + ") has " + atXz + " levels";
                var levels = write.Export.Vertices.Where(vertex => vertex.X == corner.X && vertex.Z == corner.Z)
                    .Select(vertex => vertex.Y).OrderBy(y => y).ToArray();
                if (levels[0] != 0f || levels[1] != 6f) return "overpass levels are " + levels[0] + "/" + levels[1];
            }

            if (write.Sidecar.Counts.WeldExactMerges != 1 || write.Sidecar.Counts.WeldNearMerges != 0)
                return "sidecar weld counts disagree";
            var nearShare = write.WeldNearMerges / (double)write.WeldInputVertices;
            Console.WriteLine("weld: input=" + write.WeldInputVertices + " exact=" + write.WeldExactMerges
                              + " near=" + write.WeldNearMerges
                              + " nearShare=" + nearShare.ToString("0.00000"));
            return null;
        }

        private static string Corruption(string root)
        {
            var valid = WriteFixture(root, "corrupt-valid");
            var counts = valid.Sidecar.Counts;

            var flip = CopyForCorruption(root, "corrupt-flip", valid);
            var flipBytes = File.ReadAllBytes(flip);
            flipBytes[NavMeshExportFormat.HeaderBytes + 3 * NavMeshExportFormat.TileBytes] ^= 0x40;
            File.WriteAllBytes(flip, flipBytes);
            var flipResult = VerifyDirectory(flip, null, valid.Export.Seed, null);
            var flipFailure = Expect(flipResult, 11, "sha256-mismatch");
            if (flipFailure != null) return "flip: " + flipFailure;

            var truncated = CopyForCorruption(root, "corrupt-truncated", valid);
            var full = File.ReadAllBytes(truncated);
            File.WriteAllBytes(truncated, full.Take(full.Length - 10).ToArray());
            var truncResult = VerifyDirectory(truncated, null, valid.Export.Seed, null);
            var truncFailure = Expect(truncResult, 11, "truncated");
            if (truncFailure != null) return "truncate: " + truncFailure;

            var triangle = CopyForCorruption(root, "corrupt-triangle", valid);
            var triangleBytes = File.ReadAllBytes(triangle);
            var triangleOffset = NavMeshExportFormat.HeaderBytes
                                 + counts.Tiles * NavMeshExportFormat.TileBytes
                                 + counts.Vertices * NavMeshExportFormat.VertexBytes;
            BitConverter.GetBytes(999999u).CopyTo(triangleBytes, triangleOffset);
            File.WriteAllBytes(triangle, triangleBytes);
            var triResult = VerifyDirectory(triangle, null, valid.Export.Seed, null);
            var triFailure = Expect(triResult, 11, "triangle-index-out-of-range");
            if (triFailure != null) return "triangle index: " + triFailure;

            var link = CopyForCorruption(root, "corrupt-link", valid);
            var linkBytes = File.ReadAllBytes(link);
            var linkOffset = NavMeshExportFormat.HeaderBytes
                             + counts.Tiles * NavMeshExportFormat.TileBytes
                             + counts.Vertices * NavMeshExportFormat.VertexBytes
                             + counts.Triangles * NavMeshExportFormat.TriangleBytes
                             + 3; // kind, flags, area
            BitConverter.GetBytes(99999f).CopyTo(linkBytes, linkOffset);
            File.WriteAllBytes(link, linkBytes);
            var linkResult = VerifyDirectory(link, null, valid.Export.Seed, null);
            var linkFailure = Expect(linkResult, 11, "link-endpoint-outside-tiles");
            if (linkFailure != null) return "link endpoint: " + linkFailure;

            return null;
        }

        private static string Staleness(string root)
        {
            var valid = WriteFixture(root, "stale-valid");
            var export = valid.Export;

            var fakeSource = Path.Combine(root, "fake-NavMeshCache.cs");
            var real = File.ReadAllText(NavMeshExportFile.DefaultCacheSourcePath());
            var patched = Regex.Replace(real, @"(NavMeshCacheVersion\s*=\s*)\d+", "${1}999");
            File.WriteAllText(fakeSource, patched, new UTF8Encoding(false));
            var cacheResult = VerifyDirectory(valid.BinPath, fakeSource, export.Seed, null);
            var cacheFailure = Expect(cacheResult, 10, "cacheVersion-mismatch");
            if (cacheFailure != null) return "cache version: " + cacheFailure;

            var seedResult = VerifyDirectory(valid.BinPath, null, export.Seed + 1, null);
            var seedFailure = Expect(seedResult, 10, "seed-mismatch");
            if (seedFailure != null) return "seed: " + seedFailure;

            var fingerprint = (NavMeshFixture.Settings with { AgentRadius = 0.4f }).Fingerprint;
            var fingerprintResult = VerifyDirectory(valid.BinPath, null, export.Seed, fingerprint);
            var fingerprintFailure = Expect(fingerprintResult, 10, "fingerprint-mismatch");
            if (fingerprintFailure != null) return "fingerprint: " + fingerprintFailure;

            // The terrain digest runs through IHeightDigestSource; a shifted stub must be classified STALE.
            var heightResult = NavMeshExportFile.Verify(new NavVerifyRequest
            {
                BinPath = valid.BinPath,
                Seed = export.Seed,
                SettingsFingerprint = NavMeshFixture.Settings.Fingerprint,
                CacheSourcePath = NavMeshExportFile.DefaultCacheSourcePath(),
                BlockerDigest = NavMeshFixture.BlockerDigest,
                Heights = new ShiftedHeights()
            });
            var heightFailure = Expect(heightResult, 10, "height-digest-mismatch");
            if (heightFailure != null) return "height digest: " + heightFailure;

            return null;
        }

        private sealed class ShiftedHeights : IHeightDigestSource
        {
            public float SampleHeight(int tileX, int tileZ, int column, int row)
            {
                return NavMeshFixture.HeightSource.Instance.SampleHeight(tileX, tileZ, column, row) + 0.5f;
            }
        }

        private static string SizeAccounting(string root)
        {
            var write = WriteFixture(root, "size");
            var actual = new FileInfo(write.BinPath).Length;
            var strings = NavMeshExportWriter.StringTable(write.Export.Doors, out _);
            var expected = NavMeshExportFormat.ExpectedBytes(write.Export.Tiles.Count,
                write.Export.Vertices.Count, write.Export.Triangles.Count, write.Export.Links.Count,
                write.Export.Doors.Count, NavMeshExportFormat.StringsSectionBytes(strings));
            if (actual != expected) return "bin is " + actual + " B, the layout implies " + expected + " B";
            if (write.Sidecar.BinBytes != actual) return "sidecar records " + write.Sidecar.BinBytes + " B";
            Console.WriteLine("size: bin=" + actual + "B tris=" + write.Export.Triangles.Count
                              + " bytesPerTri=" + write.BytesPerTriangle.ToString("0.00")
                              + " meshBytesPerTri=" + write.MeshBytesPerTriangle.ToString("0.00")
                              + " verts=" + write.Export.Vertices.Count + " links=" + write.Export.Links.Count
                              + " doors=" + write.Export.Doors.Count + " strings=" + strings.Count);
            return null;
        }

        /// <summary>
        ///     (g) The stable key is the door's identity: it round-trips, two doors of one house share one
        ///     strings entry in first-use order, and a version mismatch is the named CORRUPT failure.
        /// </summary>
        private static string StableDoorKey(string root)
        {
            var source = NavMeshFixture.Build();
            source.Doors.Add(new NavDoor(557, NavMeshFixture.DoorStableKey, 1, 0, 0,
                new NavVertex(402f, 0f, 598f), -1f, 0f, 0.9f, 0));
            source.Doors.Add(new NavDoor(901, NavMeshFixture.SecondDoorStableKey, 0, 0, 0,
                new NavVertex(420f, 0f, 500f), 1f, 0f, 0.9f, 0));

            var write = NavMeshExportWriter.Write(source, NavMeshFixture.Settings,
                NavMeshFixture.HeightSource.Instance, NavMeshFixture.BlockerDigest,
                Path.Combine(root, "stable-key"));
            var read = NavMeshExportFile.Read(write.BinPath);
            if (read.Corrupt) return "read failed: " + string.Join(",", read.Failures);
            if (read.Export.Doors.Count != 3) return "expected 3 doors, got " + read.Export.Doors.Count;

            // 1. The key round-trips.
            if (read.Export.Doors[0].StableKey != NavMeshFixture.DoorStableKey)
                return "door 0 key is '" + read.Export.Doors[0].StableKey + "'";
            if (read.Export.Doors[2].StableKey != NavMeshFixture.SecondDoorStableKey)
                return "door 2 key is '" + read.Export.Doors[2].StableKey + "'";

            // 2. Two doors of one house share ONE strings entry; the third house appends a second.
            if (read.Export.Strings.Count != 2)
                return "expected 2 strings entries for 3 doors / 2 houses, got " + read.Export.Strings.Count;
            if (read.Export.Strings[0] != NavMeshFixture.DoorStableKey
                || read.Export.Strings[1] != NavMeshFixture.SecondDoorStableKey)
                return "strings are not in first-use order: " + string.Join(" | ", read.Export.Strings);
            if (read.Export.Doors[0].StableKey != read.Export.Doors[1].StableKey)
                return "the two doors of house 557 resolved different keys";
            if (read.Export.Doors[0].DoorIndex == read.Export.Doors[1].DoorIndex)
                return "the two doors of house 557 lost their doorIndex";

            // The on-disk records carry the same u32 index: houseId i32 then stableKeyIndex u32.
            var bin = File.ReadAllBytes(write.BinPath);
            var doorStart = NavMeshExportFormat.HeaderBytes
                            + read.Export.Tiles.Count * NavMeshExportFormat.TileBytes
                            + read.Export.Vertices.Count * NavMeshExportFormat.VertexBytes
                            + read.Export.Triangles.Count * NavMeshExportFormat.TriangleBytes
                            + read.Export.Links.Count * NavMeshExportFormat.LinkBytes;
            const int keyIndexOffset = 4;
            var index0 = BitConverter.ToUInt32(bin, doorStart + keyIndexOffset);
            var index1 = BitConverter.ToUInt32(bin, doorStart + NavMeshExportFormat.DoorBytes + keyIndexOffset);
            var index2 = BitConverter.ToUInt32(bin, doorStart + 2 * NavMeshExportFormat.DoorBytes + keyIndexOffset);
            if (index0 != index1) return "house 557 doors index " + index0 + " and " + index1;
            if (index2 == index0) return "house 901 reused house 557's strings entry";
            if (index0 != 0u || index2 != 1u) return "indices are not first-use order: " + index0 + "," + index2;
            Console.WriteLine("  stable keys: 3 doors -> " + read.Export.Strings.Count
                              + " strings, indices " + index0 + "/" + index1 + "/" + index2);

            // 3. Version mismatch: this reader rejects an older AND a newer file by name. The v1 reader's gate
            //    was `if (ReadUInt16() != 1)`, so the on-disk version word below is exactly what makes a v1
            //    reader call a v2 file CORRUPT ("bad-version" in the shipped v1 code).
            var writtenVersion = BitConverter.ToUInt16(File.ReadAllBytes(write.BinPath), 4);
            if (writtenVersion != 2) return "on-disk version word is " + writtenVersion + ", expected 2";

            var versionOne = CopyForCorruption(root, "stable-key-v1", write);
            var versionOneBytes = File.ReadAllBytes(versionOne);
            BitConverter.GetBytes((ushort)1).CopyTo(versionOneBytes, 4);
            File.WriteAllBytes(versionOne, versionOneBytes);
            var v1Failure = Expect(VerifyDirectory(versionOne, null, source.Seed, null), 11,
                "format-version-mismatch(found=1,expected=2)");
            if (v1Failure != null) return "v1 bin: " + v1Failure;

            var versionThree = CopyForCorruption(root, "stable-key-v3", write);
            var versionThreeBytes = File.ReadAllBytes(versionThree);
            BitConverter.GetBytes((ushort)3).CopyTo(versionThreeBytes, 4);
            File.WriteAllBytes(versionThree, versionThreeBytes);
            var v3Failure = Expect(VerifyDirectory(versionThree, null, source.Seed, null), 11,
                "format-version-mismatch(found=3,expected=2)");
            if (v3Failure != null) return "v3 bin: " + v3Failure;

            // A v1 sidecar beside a v2 bin is a corrupt pair, not a stale export.
            var sidecarCopy = CopyForCorruption(root, "stable-key-sidecar", write);
            var sidecarPath = Path.Combine(Path.GetDirectoryName(sidecarCopy) ?? root,
                NavMeshExportFormat.SidecarFileName);
            var sidecarText = File.ReadAllText(sidecarPath);
            if (!sidecarText.Contains("\"version\": 2")) return "sidecar did not record version 2";
            File.WriteAllText(sidecarPath, sidecarText.Replace("\"version\": 2", "\"version\": 1"),
                new UTF8Encoding(false));
            var sidecarFailure = Expect(VerifyDirectory(sidecarCopy, null, source.Seed, null), 11,
                "sidecar-version-mismatch(sidecar=1,bin=2)");
            if (sidecarFailure != null) return "v1 sidecar: " + sidecarFailure;

            return null;
        }

        private static NavWriteResult WriteFixture(string root, string name)
        {
            var directory = Path.Combine(root, name);
            return NavMeshExportWriter.Write(NavMeshFixture.Build(), NavMeshFixture.Settings,
                NavMeshFixture.HeightSource.Instance, NavMeshFixture.BlockerDigest, directory);
        }

        private static string CopyForCorruption(string root, string name, NavWriteResult valid)
        {
            var directory = Path.Combine(root, name);
            Directory.CreateDirectory(directory);
            var bin = Path.Combine(directory, NavMeshExportFormat.BinFileName);
            File.Copy(valid.BinPath, bin);
            File.Copy(valid.SidecarPath, Path.Combine(directory, NavMeshExportFormat.SidecarFileName));
            return bin;
        }

        private static NavVerifyResult VerifyDirectory(string binPath, string cacheSource, int seed,
            string fingerprint)
        {
            return NavMeshExportFile.Verify(new NavVerifyRequest
            {
                BinPath = binPath,
                Seed = seed,
                SettingsFingerprint = fingerprint ?? NavMeshFixture.Settings.Fingerprint,
                CacheSourcePath = cacheSource ?? NavMeshExportFile.DefaultCacheSourcePath(),
                BlockerDigest = NavMeshFixture.BlockerDigest,
                Heights = NavMeshFixture.HeightSource.Instance
            });
        }

        private static string Expect(NavVerifyResult result, int exitCode, string failure)
        {
            if (result.ExitCode != exitCode) return "exit " + result.ExitCode + ", expected " + exitCode
                                                + " (" + string.Join(",", result.Failures) + ")";
            if (!result.Failures.Any(name => name.StartsWith(failure, StringComparison.Ordinal)))
                return "no '" + failure + "' failure: " + string.Join(",", result.Failures);
            Console.WriteLine("  " + failure + " -> exit " + result.ExitCode);
            return null;
        }

        private static string Compare(NavMeshExport expected, NavMeshExport actual)
        {
            if (actual == null) return "read produced no export";
            if (expected.Seed != actual.Seed) return "seed " + actual.Seed;
            if (expected.CacheVersion != actual.CacheVersion) return "cacheVersion " + actual.CacheVersion;
            if (expected.AgentType != actual.AgentType) return "agentType " + actual.AgentType;
            if (expected.Flags != actual.Flags) return "flags " + actual.Flags;
            if (expected.SettingsFingerprint != actual.SettingsFingerprint) return "settings fingerprint";
            if (expected.BlockerDigest != actual.BlockerDigest) return "blocker digest";
            if (!expected.Tiles.SequenceEqual(actual.Tiles)) return "tiles differ";
            if (!expected.Vertices.SequenceEqual(actual.Vertices)) return "vertices differ";
            if (!expected.Triangles.SequenceEqual(actual.Triangles)) return "triangles differ";
            if (!expected.Links.SequenceEqual(actual.Links)) return "links differ";
            if (!expected.Doors.SequenceEqual(actual.Doors)) return "doors differ";
            return null;
        }

        private static int Check(string name, Func<string> test)
        {
            try
            {
                var error = test();
                if (error == null)
                {
                    Console.WriteLine("PASS " + name);
                    return 0;
                }

                Console.WriteLine("FAIL " + name + ": " + error);
                return 1;
            }
            catch (Exception exception)
            {
                Console.WriteLine("FAIL " + name + ": " + exception.GetType().Name + ": " + exception.Message);
                return 1;
            }
        }
    }
}
