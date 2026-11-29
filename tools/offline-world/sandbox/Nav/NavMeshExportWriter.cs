// NavMeshExportWriter.cs — turns an in-memory export into `navmesh.bin` + `export.json`.
//
// The format is written here and nowhere else, so the Unity export probe (step B) can mirror these
// writes from this file alone. Welding is part of writing and lives in NavMeshExportWriter.Weld.cs (split
// so both files stay under the repo's 500-line rule): input vertices are quantised to 1 cm on (x, y, z) -
// Y included, so an overpass at the same XZ stays a separate level - and the merges are split into EXACT
// duplicates (expected from NavMesh.CalculateTriangulation, unbudgeted) and NEAR merges, both reported in
// the sidecar. A NEAR merge is refused when its max-axis distance to the cell's FIRST vertex exceeds
// MaxNearMergeMeters; the COUNT is not a budget (brief 68 - 7,889 near merges at 0.000977 m were float
// round-off, and a count budget measured world size instead of error). The weld also refuses a triangle it
// makes degenerate (two corners collapsing into one welded index).
//
// FORMAT v2 (brief 56). The door table's stable keys become a deduplicated strings section in
// first-use order; each door record carries the u32 index instead of the removed lotIndex. The table is
// derived from the door order, so two runs over the same doors are byte-identical. The bin layout does NOT
// change for brief 68: the near-merge distance lives in the sidecar only.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Zombera.Sandbox.Nav
{
    internal sealed class NavWriteResult
    {
        public string Directory;
        public string BinPath;
        public string SidecarPath;
        public NavMeshExport Export;
        public NavSidecar Sidecar;
        public int WeldInputVertices;
        public int WeldExactMerges;
        public int WeldNearMerges;
        public double WeldNearMaxMeters;
        public long BinBytes;
        public string BinSha256;

        public double BytesPerTriangle => Export.Triangles.Count == 0
            ? 0d
            : BinBytes / (double)Export.Triangles.Count;

        /// <summary>Bytes of the vertex + triangle sections per triangle (the §1 "positions+indices" estimate).</summary>
        public double MeshBytesPerTriangle => Export.Triangles.Count == 0
            ? 0d
            : (Export.Vertices.Count * (double)NavMeshExportFormat.VertexBytes
               + Export.Triangles.Count * (double)NavMeshExportFormat.TriangleBytes)
              / Export.Triangles.Count;
    }

    internal static partial class NavMeshExportWriter
    {
        /// <summary>
        ///     Welds, writes both files, and returns what was written. <paramref name="heights"/> supplies the
        ///     per-tile 17 x 17 digest; <paramref name="blockerDigest"/> is the §9 blocker-content digest.
        /// </summary>
        public static NavWriteResult Write(
            NavMeshExport source,
            NavMeshSettings settings,
            IHeightDigestSource heights,
            string blockerDigest,
            string directory)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (heights == null) throw new ArgumentNullException(nameof(heights));
            if (string.IsNullOrEmpty(directory)) throw new ArgumentException("directory is required", nameof(directory));

            var welded = Weld(source, out var inputVertices, out var exactMerges, out var nearMerges);
            if (welded.WeldNearMaxMeters > NavMeshExportFormat.MaxNearMergeMeters)
            {
                throw new FormatException("weld near merge at " + Meters(welded.WeldNearMaxMeters)
                                          + " m on tile (" + welded.WeldNearMaxTileX + ","
                                          + welded.WeldNearMaxTileZ + ") exceeds the limit "
                                          + Meters(NavMeshExportFormat.MaxNearMergeMeters) + " m");
            }

            welded.AgentType = settings.AgentType;
            welded.SettingsFingerprint = settings.Fingerprint;
            welded.BlockerDigest = blockerDigest ?? string.Empty;

            var bin = WriteBin(welded);
            var sha = NavHash.Sha256Hex(bin);
            var sidecar = BuildSidecar(welded, heights, bin.LongLength, sha, inputVertices, exactMerges,
                nearMerges);

            System.IO.Directory.CreateDirectory(directory);
            var binPath = Path.Combine(directory, NavMeshExportFormat.BinFileName);
            var sidecarPath = Path.Combine(directory, NavMeshExportFormat.SidecarFileName);
            File.WriteAllBytes(binPath, bin);
            File.WriteAllText(sidecarPath, JsonSerializer.Serialize(sidecar, JsonOptions()) + "\n",
                new UTF8Encoding(false));

            return new NavWriteResult
            {
                Directory = directory,
                BinPath = binPath,
                SidecarPath = sidecarPath,
                Export = welded,
                Sidecar = sidecar,
                WeldInputVertices = inputVertices,
                WeldExactMerges = exactMerges,
                WeldNearMerges = nearMerges,
                WeldNearMaxMeters = welded.WeldNearMaxMeters,
                BinBytes = bin.LongLength,
                BinSha256 = sha
            };
        }

        /// <summary>
        ///     The deduplicated stable-key table in first-use order, plus each door's u32 index into it.
        ///     Throws on a door without a key, because `(stableKey, doorIndex)` is the door's identity and an
        ///     empty key would make two houses collide.
        /// </summary>
        public static List<string> StringTable(IReadOnlyList<NavDoor> doors, out uint[] stableKeyIndex)
        {
            if (doors == null) throw new ArgumentNullException(nameof(doors));
            var table = new List<string>();
            var map = new Dictionary<string, uint>(StringComparer.Ordinal);
            stableKeyIndex = new uint[doors.Count];
            for (var index = 0; index < doors.Count; index++)
            {
                var door = doors[index];
                if (string.IsNullOrEmpty(door.StableKey))
                {
                    throw new FormatException("door " + door.HouseId + "/" + door.DoorIndex
                                              + " has no stable key; the door identity is (stableKey, doorIndex)");
                }

                if (!map.TryGetValue(door.StableKey, out var tableIndex))
                {
                    var byteCount = Encoding.UTF8.GetByteCount(door.StableKey);
                    if (byteCount > ushort.MaxValue)
                    {
                        throw new FormatException("stable key of door " + door.HouseId + "/" + door.DoorIndex
                                                  + " is " + byteCount + " UTF-8 bytes; the format's u16 length caps at "
                                                  + ushort.MaxValue);
                    }

                    tableIndex = (uint)table.Count;
                    map.Add(door.StableKey, tableIndex);
                    table.Add(door.StableKey);
                }

                stableKeyIndex[index] = tableIndex;
            }

            return table;
        }

        /// <summary>Serialises the welded export. Used directly by the determinism test.</summary>
        public static byte[] WriteBin(NavMeshExport export)
        {
            var strings = StringTable(export.Doors, out var stableKeyIndex);
            var stringsBytes = NavMeshExportFormat.StringsSectionBytes(strings);
            if (stringsBytes > uint.MaxValue)
            {
                throw new FormatException("strings section is " + stringsBytes + " B, the header's u32 caps at "
                                          + uint.MaxValue);
            }

            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, new UTF8Encoding(false), true))
            {
                writer.Write(NavMeshExportFormat.Magic);
                writer.Write(NavMeshExportFormat.Version);
                writer.Write((ushort)NavMeshExportFormat.HeaderBytes);
                writer.Write(export.Seed);
                writer.Write(export.CacheVersion);
                writer.Write(export.AgentType);
                writer.Write((uint)export.Tiles.Count);
                writer.Write((uint)export.Vertices.Count);
                writer.Write((uint)export.Triangles.Count);
                writer.Write((uint)export.Links.Count);
                writer.Write((uint)export.Doors.Count);
                writer.Write((uint)strings.Count);
                writer.Write((uint)stringsBytes);
                writer.Write(export.Flags);

                foreach (var tile in export.Tiles)
                {
                    writer.Write(tile.X);
                    writer.Write(tile.Z);
                    writer.Write(tile.VertexStart);
                    writer.Write(tile.VertexCount);
                    writer.Write(tile.TriStart);
                    writer.Write(tile.TriCount);
                    writer.Write(tile.AreaM2);
                }

                foreach (var vertex in export.Vertices)
                {
                    writer.Write(vertex.X);
                    writer.Write(vertex.Y);
                    writer.Write(vertex.Z);
                }

                foreach (var triangle in export.Triangles)
                {
                    writer.Write(triangle.A);
                    writer.Write(triangle.B);
                    writer.Write(triangle.C);
                    writer.Write(triangle.Area);
                }

                foreach (var link in export.Links)
                {
                    writer.Write(link.Kind);
                    writer.Write(link.Flags);
                    writer.Write(link.Area);
                    WriteVertex(writer, link.Start);
                    WriteVertex(writer, link.End);
                    writer.Write(link.Width);
                    writer.Write(link.Cost);
                    writer.Write(link.AgentType);
                    writer.Write(link.SourceId);
                    writer.Write(link.TileA);
                    writer.Write(link.TileB);
                }

                for (var index = 0; index < export.Doors.Count; index++)
                {
                    var door = export.Doors[index];
                    writer.Write(door.HouseId);
                    writer.Write(stableKeyIndex[index]);
                    writer.Write(door.DoorIndex);
                    writer.Write(door.Storey);
                    writer.Write(door.Flags);
                    WriteVertex(writer, door.Centre);
                    writer.Write(door.OutwardX);
                    writer.Write(door.OutwardZ);
                    writer.Write(door.Width);
                    writer.Write(door.Tile);
                }

                // The strings section: u32 count, then per entry a u16 byte length and the UTF-8 bytes.
                writer.Write((uint)strings.Count);
                foreach (var value in strings)
                {
                    var bytes = Encoding.UTF8.GetBytes(value);
                    writer.Write((ushort)bytes.Length);
                    writer.Write(bytes);
                }
            }

            var expected = NavMeshExportFormat.ExpectedBytes(export.Tiles.Count, export.Vertices.Count,
                export.Triangles.Count, export.Links.Count, export.Doors.Count, stringsBytes);
            if (stream.Length != expected)
            {
                throw new FormatException("wrote " + stream.Length + " bytes, the header's counts imply " + expected);
            }

            return stream.ToArray();
        }

        private static void WriteVertex(BinaryWriter writer, NavVertex vertex)
        {
            writer.Write(vertex.X);
            writer.Write(vertex.Y);
            writer.Write(vertex.Z);
        }

        private static NavSidecar BuildSidecar(
            NavMeshExport export, IHeightDigestSource heights, long binBytes, string sha,
            int inputVertices, int exactMerges, int nearMerges)
        {
            var sidecar = new NavSidecar
            {
                Seed = export.Seed,
                CacheVersion = export.CacheVersion,
                AgentType = export.AgentType,
                SettingsFingerprint = export.SettingsFingerprint,
                BlockerDigest = export.BlockerDigest,
                BinSha256 = sha,
                BinBytes = binBytes,
                Complete = export.Complete,
                Counts = new NavSidecarCounts
                {
                    Tiles = export.Tiles.Count,
                    Vertices = export.Vertices.Count,
                    Triangles = export.Triangles.Count,
                    Links = export.Links.Count,
                    Doors = export.Doors.Count,
                    WeldInputVertices = inputVertices,
                    WeldExactMerges = exactMerges,
                    WeldNearMerges = nearMerges,
                    WeldNearMaxMeters = export.WeldNearMaxMeters
                }
            };

            foreach (var tile in export.Tiles)
            {
                var digest = new float[NavMeshExportFormat.HeightDigestPoints * NavMeshExportFormat.HeightDigestPoints];
                for (var row = 0; row < NavMeshExportFormat.HeightDigestPoints; row++)
                for (var column = 0; column < NavMeshExportFormat.HeightDigestPoints; column++)
                {
                    var height = heights.SampleHeight(tile.X, tile.Z, column, row);
                    digest[row * NavMeshExportFormat.HeightDigestPoints + column] =
                        MathF.Round(height, 3, MidpointRounding.AwayFromZero);
                }

                sidecar.Tiles.Add(new NavSidecarTile
                {
                    X = tile.X,
                    Z = tile.Z,
                    VertexStart = tile.VertexStart,
                    VertexCount = tile.VertexCount,
                    TriStart = tile.TriStart,
                    TriCount = tile.TriCount,
                    AreaM2 = tile.AreaM2,
                    HeightDigest = digest
                });
            }

            return sidecar;
        }

        public static JsonSerializerOptions JsonOptions()
        {
            return new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
        }
    }
}
