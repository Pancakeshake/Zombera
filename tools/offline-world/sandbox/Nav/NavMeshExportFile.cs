// NavMeshExportFile.cs — reads `navmesh.bin` + `export.json` and validates the §1 contract.
//
// Validation is split by consequence. CORRUPT means the file cannot be trusted as the export it claims to
// be: bad magic/header, a version other than the format this reader speaks, a size that does not match the
// header's counts, a SHA-256 that disagrees with the sidecar, a triangle index outside the vertex list, a
// link endpoint outside every tile rect, a door stable-key index outside the strings table, an empty stable
// key, or a sidecar whose NEAR weld distance exceeds MaxNearMergeMeters (the count is reported, never
// budgeted: exact duplicates and a high near count are both normal, brief 68). STALE
// (NavMeshExportFile.Staleness.cs) means the file is
// a faithful export of something else: cache version, seed, settings fingerprint, blocker digest or height
// digest. Corrupt is never reported as stale; the verify exit code takes the worse of the two.
//
// FORMAT v2 (brief 56): the door table carries a u32 stable-key index into a strings section that follows
// the doors. A v1 reader accepts its own version only, so a v2 file is CORRUPT there ("bad-version" in the
// shipped v1 code); this reader is the mirror and names its failure `format-version-mismatch`.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Zombera.Sandbox.Nav
{
    internal sealed class NavReadResult
    {
        public NavMeshExport Export;
        public NavSidecar Sidecar;
        public List<string> Failures { get; } = new();

        public bool Corrupt => Failures.Count > 0;
    }

    internal static partial class NavMeshExportFile
    {
        public static JsonSerializerOptions JsonOptions()
        {
            return new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
        }

        /// <summary>Reads a bin and the sidecar beside it. Missing files are named failures, not exceptions.</summary>
        public static NavReadResult Read(string binPath)
        {
            var result = new NavReadResult();
            if (string.IsNullOrEmpty(binPath) || !File.Exists(binPath))
            {
                result.Failures.Add("missing-bin");
                return result;
            }

            var directory = Path.GetDirectoryName(Path.GetFullPath(binPath));
            var sidecarPath = Path.Combine(directory ?? string.Empty, NavMeshExportFormat.SidecarFileName);
            if (!File.Exists(sidecarPath))
            {
                result.Failures.Add("missing-sidecar");
                return result;
            }

            NavSidecar sidecar;
            try
            {
                sidecar = JsonSerializer.Deserialize<NavSidecar>(File.ReadAllText(sidecarPath), JsonOptions());
            }
            catch (Exception exception) when (exception is JsonException || exception is IOException)
            {
                result.Failures.Add("bad-sidecar(" + exception.GetType().Name + ")");
                return result;
            }

            if (sidecar == null)
            {
                result.Failures.Add("bad-sidecar(null)");
                return result;
            }

            var parsed = Read(File.ReadAllBytes(binPath), sidecar);
            parsed.Failures.InsertRange(0, result.Failures);
            return parsed;
        }

        /// <summary>Parses and validates one bin against a sidecar. Collects every failure it can name.</summary>
        public static NavReadResult Read(byte[] bin, NavSidecar sidecar)
        {
            var result = new NavReadResult { Sidecar = sidecar };
            if (sidecar == null)
            {
                result.Failures.Add("missing-sidecar");
                return result;
            }

            if (bin == null || bin.Length < NavMeshExportFormat.HeaderBytes)
            {
                result.Failures.Add("truncated(" + (bin?.Length ?? 0) + "B)");
                return result;
            }

            var sha = NavHash.Sha256Hex(bin);
            if (!string.IsNullOrEmpty(sidecar.BinSha256)
                && !string.Equals(sha, sidecar.BinSha256, StringComparison.OrdinalIgnoreCase))
            {
                result.Failures.Add("sha256-mismatch");
            }

            try
            {
                result.Export = Parse(bin, result.Failures);
            }
            catch (EndOfStreamException)
            {
                result.Failures.Add("truncated");
                return result;
            }

            if (result.Export == null) return result;

            result.Export.SettingsFingerprint = sidecar.SettingsFingerprint ?? string.Empty;
            result.Export.BlockerDigest = sidecar.BlockerDigest ?? string.Empty;
            Validate(result.Export, sidecar, bin.LongLength, result.Failures);
            return result;
        }

        private static NavMeshExport Parse(byte[] bin, List<string> failures)
        {
            using var stream = new MemoryStream(bin, false);
            using var reader = new BinaryReader(stream, new UTF8Encoding(false), false);

            if (reader.ReadUInt32() != NavMeshExportFormat.Magic)
            {
                failures.Add("bad-magic");
                return null;
            }

            var version = reader.ReadUInt16();
            if (version != NavMeshExportFormat.Version)
            {
                failures.Add("format-version-mismatch(found=" + version + ",expected="
                             + NavMeshExportFormat.Version + ")");
                return null;
            }

            if (reader.ReadUInt16() != NavMeshExportFormat.HeaderBytes)
            {
                failures.Add("bad-header-bytes");
                return null;
            }

            var export = new NavMeshExport
            {
                Seed = reader.ReadInt32(),
                CacheVersion = reader.ReadInt32(),
                AgentType = reader.ReadInt32()
            };
            var tileCount = reader.ReadUInt32();
            var vertexCount = reader.ReadUInt32();
            var triangleCount = reader.ReadUInt32();
            var linkCount = reader.ReadUInt32();
            var doorCount = reader.ReadUInt32();
            var stringCount = reader.ReadUInt32();
            var stringsBytes = reader.ReadUInt32();
            export.Flags = reader.ReadUInt32();

            if (stringsBytes < NavMeshExportFormat.StringsCountBytes)
            {
                failures.Add("strings-size-invalid(" + stringsBytes + "B)");
                return null;
            }

            var expected = NavMeshExportFormat.ExpectedBytes((int)tileCount, (int)vertexCount,
                (int)triangleCount, (int)linkCount, (int)doorCount, stringsBytes);
            if (bin.LongLength < expected)
            {
                failures.Add("truncated(expected=" + expected + "B,actual=" + bin.LongLength + "B)");
                return null;
            }

            if (bin.LongLength > expected)
            {
                failures.Add("size-mismatch(expected=" + expected + "B,actual=" + bin.LongLength + "B)");
            }

            for (var index = 0; index < tileCount; index++)
            {
                export.Tiles.Add(new NavTile(reader.ReadInt16(), reader.ReadInt16(), reader.ReadUInt32(),
                    reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadSingle()));
            }

            for (var index = 0; index < vertexCount; index++)
                export.Vertices.Add(new NavVertex(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));

            for (var index = 0; index < triangleCount; index++)
                export.Triangles.Add(new NavTriangle(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(),
                    reader.ReadByte()));

            for (var index = 0; index < linkCount; index++)
            {
                export.Links.Add(new NavLink(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(),
                    ReadVertex(reader), ReadVertex(reader), reader.ReadSingle(), reader.ReadSingle(),
                    reader.ReadInt32(), reader.ReadInt32(), reader.ReadUInt16(), reader.ReadUInt16()));
            }

            var doorKeyIndex = new uint[doorCount];
            for (var index = 0; index < doorCount; index++)
            {
                var houseId = reader.ReadInt32();
                doorKeyIndex[index] = reader.ReadUInt32();
                export.Doors.Add(new NavDoor(houseId, string.Empty, reader.ReadUInt16(),
                    reader.ReadByte(), reader.ReadByte(), ReadVertex(reader), reader.ReadSingle(),
                    reader.ReadSingle(), reader.ReadSingle(), reader.ReadUInt32()));
            }

            ReadStrings(reader, stream, export, stringCount, stringsBytes, failures);

            for (var index = 0; index < export.Doors.Count; index++)
            {
                var keyIndex = doorKeyIndex[index];
                if (keyIndex >= export.Strings.Count)
                {
                    failures.Add("door-stable-key-out-of-range(door=" + index + ",index=" + keyIndex
                                 + ",strings=" + export.Strings.Count + ")");
                    continue;
                }

                export.Doors[index] = export.Doors[index] with { StableKey = export.Strings[(int)keyIndex] };
            }

            return export;
        }

        /// <summary>The strings section that follows the door table: u32 count, then u16 length + UTF-8 bytes.</summary>
        private static void ReadStrings(BinaryReader reader, Stream stream, NavMeshExport export,
            uint stringCount, uint stringsBytes, List<string> failures)
        {
            var start = stream.Position;
            var sectionCount = reader.ReadUInt32();
            if (sectionCount != stringCount)
            {
                failures.Add("string-count-mismatch(header=" + stringCount + ",section=" + sectionCount + ")");
            }

            var minimumBytes = (long)NavMeshExportFormat.StringsCountBytes
                               + (long)sectionCount * NavMeshExportFormat.StringLengthBytes;
            if (minimumBytes > stringsBytes)
            {
                failures.Add("string-count-out-of-range(section=" + sectionCount
                             + ",stringsBytes=" + stringsBytes + ")");
                return;
            }

            for (var index = 0u; index < sectionCount; index++)
            {
                var length = reader.ReadUInt16();
                var bytes = reader.ReadBytes(length);
                if (bytes.Length != length)
                {
                    failures.Add("truncated");
                    return;
                }

                export.Strings.Add(Encoding.UTF8.GetString(bytes));
            }

            var consumed = stream.Position - start;
            if (consumed != stringsBytes)
            {
                failures.Add("strings-size-mismatch(expected=" + stringsBytes + "B,actual=" + consumed + "B)");
            }
        }

        private static NavVertex ReadVertex(BinaryReader reader)
        {
            return new NavVertex(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        private static void Validate(NavMeshExport export, NavSidecar sidecar, long binBytes, List<string> failures)
        {
            var tileRangeFailures = 0;
            foreach (var tile in export.Tiles)
            {
                if (tile.VertexStart + tile.VertexCount > (uint)export.Vertices.Count
                    || tile.TriStart + tile.TriCount > (uint)export.Triangles.Count)
                {
                    tileRangeFailures++;
                }
            }

            if (tileRangeFailures > 0) failures.Add("tile-range(" + tileRangeFailures + ")");

            var badTriangles = 0;
            foreach (var triangle in export.Triangles)
            {
                if (triangle.A >= export.Vertices.Count || triangle.B >= export.Vertices.Count
                                                         || triangle.C >= export.Vertices.Count)
                {
                    badTriangles++;
                }
            }

            if (badTriangles > 0) failures.Add("triangle-index-out-of-range(" + badTriangles + ")");

            var badEndpoints = 0;
            foreach (var link in export.Links)
            {
                if (!InsideAnyTile(export, link.Start) || !InsideAnyTile(export, link.End)) badEndpoints++;
            }

            if (badEndpoints > 0) failures.Add("link-endpoint-outside-tiles(" + badEndpoints + ")");

            var badDoorTiles = 0;
            var badDoorKeys = 0;
            foreach (var door in export.Doors)
            {
                if (door.Tile >= export.Tiles.Count) badDoorTiles++;
                if (string.IsNullOrEmpty(door.StableKey)) badDoorKeys++;
            }

            if (badDoorTiles > 0) failures.Add("door-tile-out-of-range(" + badDoorTiles + ")");
            if (badDoorKeys > 0) failures.Add("door-stable-key-empty(" + badDoorKeys + ")");

            ValidateSidecar(export, sidecar, binBytes, failures);
        }

        private static void ValidateSidecar(NavMeshExport export, NavSidecar sidecar, long binBytes,
            List<string> failures)
        {
            // The sidecar's own version word must speak the same format as the bin it describes. A v1
            // sidecar beside a v2 bin (or the reverse) is not a fixable manifest: it is a corrupt pair.
            if (sidecar.Version != NavMeshExportFormat.Version)
            {
                failures.Add("sidecar-version-mismatch(sidecar=" + sidecar.Version
                             + ",bin=" + NavMeshExportFormat.Version + ")");
            }

            if (sidecar.FormatVersion != NavMeshExportFormat.Version)
            {
                failures.Add("sidecar-format-version-mismatch(sidecar=" + sidecar.FormatVersion
                             + ",bin=" + NavMeshExportFormat.Version + ")");
            }

            var counts = sidecar.Counts;
            if (counts == null)
            {
                failures.Add("manifest-count-mismatch");
                return;
            }

            if (counts.Tiles != export.Tiles.Count || counts.Vertices != export.Vertices.Count
                                                    || counts.Triangles != export.Triangles.Count
                                                    || counts.Links != export.Links.Count
                                                    || counts.Doors != export.Doors.Count)
            {
                failures.Add("manifest-count-mismatch");
            }

            // A sidecar that still carries the old single weldMerges key leaves both split counts at 0,
            // so this also rejects a pre-split manifest rather than silently accepting a broken total.
            if (counts.WeldInputVertices - counts.WeldExactMerges - counts.WeldNearMerges
                != export.Vertices.Count)
            {
                failures.Add("manifest-weld-count");
            }

            // The guard is the DISTANCE, not the count: 7,889 near merges at 0.000977 m are float round-off
            // on a far-from-origin seam, so a count budget rejects a perfectly good export (brief 68).
            if (counts.WeldNearMaxMeters > NavMeshExportFormat.MaxNearMergeMeters)
            {
                failures.Add("weld-near-max-distance("
                             + counts.WeldNearMaxMeters.ToString("0.000000", CultureInfo.InvariantCulture)
                             + ">expected="
                             + NavMeshExportFormat.MaxNearMergeMeters.ToString("0.000000",
                                 CultureInfo.InvariantCulture) + ")");
            }

            var expected = NavMeshExportFormat.ExpectedBytes(export.Tiles.Count, export.Vertices.Count,
                export.Triangles.Count, export.Links.Count, export.Doors.Count,
                NavMeshExportFormat.StringsSectionBytes(export.Strings));
            if (sidecar.BinBytes != binBytes || sidecar.BinBytes != expected)
            {
                failures.Add("manifest-size-mismatch");
            }

            if (sidecar.Tiles == null || sidecar.Tiles.Count != export.Tiles.Count)
            {
                failures.Add("manifest-tile-mismatch");
                return;
            }

            for (var index = 0; index < export.Tiles.Count; index++)
            {
                var binTile = export.Tiles[index];
                var jsonTile = sidecar.Tiles[index];
                if (jsonTile.X != binTile.X || jsonTile.Z != binTile.Z
                                            || jsonTile.VertexStart != binTile.VertexStart
                                            || jsonTile.VertexCount != binTile.VertexCount
                                            || jsonTile.TriStart != binTile.TriStart
                                            || jsonTile.TriCount != binTile.TriCount)
                {
                    failures.Add("manifest-tile-mismatch");
                    return;
                }
            }
        }

        private static bool InsideAnyTile(NavMeshExport export, NavVertex vertex)
        {
            foreach (var tile in export.Tiles)
                if (NavMeshExportFormat.TileContains(tile.X, tile.Z, vertex.X, vertex.Z))
                    return true;
            return false;
        }
    }
}
