// NavMeshExportFormat.cs — the ZNM2 export layout from PHASE2.md §1: constants, value records, the
// in-memory export and the export.json sidecar shape. Deliberately Unity-free and free of file IO, so
// the future Unity export probe (step B) can mirror the writer without linking this assembly.
//
// FORMAT v2 (brief 56). The magic stays `ZNM2`, the version field is 2. A door is keyed by
// `(stableKey, doorIndex)`, where stableKey is HouseOwnershipStore.BuildStableKey's
// `Quantise(x):Quantise(y):Quantise(z)|archetype`; the live `houseId` is carried for readability only.
// The per-door `lotIndex` i32 is gone (no live source ever supplied one), replaced by a u32 index into
// a deduplicated strings table. A v1 reader accepts v1 only and a v2 reader accepts v2 only, so either
// direction of a version mismatch is CORRUPT with a named `format-version-mismatch` failure.
//
// Byte layout (little-endian throughout; BinaryWriter is little-endian on every supported platform):
//   header  52 B  magic ZNM2, version u16, headerBytes u16, seed i32, cacheVersion i32, agentType i32,
//                  tileCount u32, vertexCount u32, triangleCount u32, linkCount u32, doorCount u32,
//                  stringCount u32, stringsBytes u32, flags u32
//   tiles   24 B  x i16, z i16, vertexStart u32, vertexCount u32, triStart u32, triCount u32, areaM2 f32
//   verts   12 B  x f32, y f32, z f32                       (welded; global indices)
//   tris    13 B  a u32, b u32, c u32, area u8
//   links   47 B  kind u8, flags u8, area u8, start[3] f32, end[3] f32, width f32, cost f32,
//                  agentType i32, sourceId i32, tileA u16, tileB u16
//   doors   40 B  houseId i32, stableKeyIndex u32, doorIndex u16, storey u8, flags u8, centre[3] f32,
//                  outward[2] f32, width f32, tile u32
//   strings 4+2n  count u32, then per string a u16 byte length and UTF-8 bytes; deduplicated, in
//                  first-use order over the door table. `stringsBytes` is the WHOLE section (count word
//                  included), so the header's counts still imply the exact file size.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Zombera.Sandbox.Nav
{
    internal static class NavMeshExportFormat
    {
        /// <summary><c>'Z','N','M','2'</c> read as a little-endian uint.</summary>
        public const uint Magic = 0x324D4E5A;

        /// <summary>Format v2: stable door keys. The byte layout is documented at the top of this file.</summary>
        public const ushort Version = 2;

        public const int HeaderBytes = 52;
        public const int TileBytes = 24;
        public const int VertexBytes = 12;
        public const int TriangleBytes = 13;
        public const int LinkBytes = 47;
        public const int DoorBytes = 40;

        /// <summary>The strings section's u32 entry count.</summary>
        public const int StringsCountBytes = 4;

        /// <summary>Each strings entry's u16 byte length.</summary>
        public const int StringLengthBytes = 2;

        /// <summary>17 x 17 height samples per tile (PHASE2.md §1, the cache-key gap).</summary>
        public const int HeightDigestPoints = 17;

        /// <summary>World tile size; the fixture, the live service and the tile table all use 1 km.</summary>
        public const float TileSizeMeters = 1000f;

        /// <summary>Vertices weld when their quantised (x, y, z) keys match at this resolution.</summary>
        public const float WeldQuantumMeters = 0.01f;

        /// <summary>
        ///     Two vertices in one 1 cm cell are the same vertex when every axis agrees within this distance.
        ///     NavMesh.CalculateTriangulation() repeats a shared corner per polygon and per tile (bit-identical
        ///     or within float round-off), so those merges are expected; only a vertex that lands in the cell
        ///     but differs by MORE than this is a genuine collapse.
        /// </summary>
        public const float WeldExactToleranceMeters = 0.0001f;

        /// <summary>
        ///     The largest max-axis distance a NEAR merge may have, in metres: two float32 steps at the world's
        ///     far edge. Measured live on 2026-10-30 (462aaf709, artifacts/probes/navmesh-weld-measure.txt), the
        ///     7,889 near merges of 195,790 input vertices topped out at 0.000977 m — exactly 2^-10 m, ONE
        ///     float32 step for coordinates between 8192 and 16384 m — on the far-X seam tiles, no triangle
        ///     degenerated (87,720 in, 87,720 out) and the worst tiles were the far-X ones. Every near merge
        ///     there was float round-off on a seam, so a COUNT budget (≈4% observed against 0.1% allowed) was
        ///     measuring world size, not error. The distance is the error.
        /// </summary>
        public const double MaxNearMergeMeters = 0.002;

        public const uint FlagComplete = 1u;

        public const string BinFileName = "navmesh.bin";
        public const string SidecarFileName = "export.json";

        public const string DefaultCacheSourceRelativePath =
            @"Assets\01_Game\02_World\Streaming\StreamingNavMeshTileService.NavMeshCache.cs";

        /// <summary>Exact size the header's counts imply, in bytes. <paramref name="stringsBytes"/> is the whole section.</summary>
        public static long ExpectedBytes(int tiles, int vertices, int triangles, int links, int doors,
            long stringsBytes)
        {
            return HeaderBytes
                   + (long)tiles * TileBytes
                   + (long)vertices * VertexBytes
                   + (long)triangles * TriangleBytes
                   + (long)links * LinkBytes
                   + (long)doors * DoorBytes
                   + stringsBytes;
        }

        /// <summary>The strings section's exact length: u32 count plus per entry a u16 length and UTF-8 bytes.</summary>
        public static long StringsSectionBytes(IReadOnlyList<string> strings)
        {
            if (strings == null) throw new ArgumentNullException(nameof(strings));
            var bytes = (long)StringsCountBytes;
            for (var index = 0; index < strings.Count; index++)
                bytes += StringLengthBytes + Encoding.UTF8.GetByteCount(strings[index] ?? string.Empty);
            return bytes;
        }

        /// <summary>True when the XZ point lies inside the tile's 1 km square (edges inclusive).</summary>
        public static bool TileContains(short tileX, short tileZ, float x, float z, float toleranceMeters = 0f)
        {
            var minX = (double)tileX * TileSizeMeters - toleranceMeters;
            var maxX = minX + TileSizeMeters + toleranceMeters;
            var minZ = (double)tileZ * TileSizeMeters - toleranceMeters;
            var maxZ = minZ + TileSizeMeters + toleranceMeters;
            return x >= minX && x <= maxX && z >= minZ && z <= maxZ;
        }

        /// <summary>Quantisation key for welding: 1 cm on all three axes, Y included.</summary>
        public static (long X, long Y, long Z) WeldKey(float x, float y, float z)
        {
            return (Quantise(x), Quantise(y), Quantise(z));
        }

        private static long Quantise(float value)
        {
            return (long)Math.Round(value / (double)WeldQuantumMeters, MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>One welded vertex. Global index in the bin.</summary>
    internal readonly record struct NavVertex(float X, float Y, float Z);

    /// <summary>One triangle; indices are global welded vertex indices.</summary>
    internal readonly record struct NavTriangle(uint A, uint B, uint C, byte Area);

    internal enum NavLinkKind : byte
    {
        Seam = 0,
        Door = 1
    }

    /// <summary>One link. <see cref="TileA"/> / <see cref="TileB"/> index the tile table, not world coords.</summary>
    internal readonly record struct NavLink(
        byte Kind, byte Flags, byte Area,
        NavVertex Start, NavVertex End,
        float Width, float Cost,
        int AgentType, int SourceId,
        ushort TileA, ushort TileB);

    /// <summary>
    ///     One door-table row. A closed door is a record, never a link (PHASE2.md §4). The row holds the
    ///     resolved <see cref="StableKey"/>; the writer turns it into the deduplicated strings table's
    ///     u32 index, and the reader resolves it back, so a round-trip compares strings.
    /// </summary>
    internal readonly record struct NavDoor(
        int HouseId, string StableKey, ushort DoorIndex,
        byte Storey, byte Flags,
        NavVertex Centre, float OutwardX, float OutwardZ, float Width,
        uint Tile);

    /// <summary>One tile-table row. <see cref="VertexStart"/> is the tile's own first-seen vertices.</summary>
    internal readonly record struct NavTile(
        short X, short Z,
        uint VertexStart, uint VertexCount,
        uint TriStart, uint TriCount,
        float AreaM2);

    /// <summary>The export settings that are folded into the sidecar fingerprint.</summary>
    internal readonly record struct NavMeshSettings(
        int AgentType, float AgentRadius, float AgentHeight, float AgentSlope, float AgentClimb,
        float VoxelSize, int TileSize, float MinRegionArea, string BlockerFlags)
    {
        /// <summary>The settings PHASE2.md §1 records for seed 1 (28-Oct resolved values).</summary>
        public static NavMeshSettings Fixture => new(
            0, 0.35f, 2f, 45f, 0.75f, 0.35f, 256, 2f, "layer7:planBlocker");

        /// <summary>Canonical, culture-free text compared by <c>navmesh verify</c>.</summary>
        public string Fingerprint => string.Format(
            CultureInfo.InvariantCulture,
            "agentType={0};radius={1:0.###};height={2:0.###};slope={3:0.###};climb={4:0.###};"
            + "voxel={5:0.###};tile={6};minRegion={7:0.###};blockers={8}",
            AgentType, AgentRadius, AgentHeight, AgentSlope, AgentClimb, VoxelSize, TileSize, MinRegionArea,
            BlockerFlags);
    }

    /// <summary>In-memory export. Writer input and reader output; JSON-only metadata is carried here too.</summary>
    internal sealed class NavMeshExport
    {
        public int Seed;
        public int CacheVersion;
        public int AgentType;
        public uint Flags = NavMeshExportFormat.FlagComplete;
        public string SettingsFingerprint = string.Empty;
        public string BlockerDigest = string.Empty;

        /// <summary>
        ///     Populated by the weld: the largest max-axis distance of any NEAR merge, in metres, and the tile
        ///     that emitted it. Zero when there were none. Never written to the bin; the sidecar carries it.
        /// </summary>
        public double WeldNearMaxMeters;
        public short WeldNearMaxTileX;
        public short WeldNearMaxTileZ;

        public List<NavTile> Tiles { get; } = new();
        public List<NavVertex> Vertices { get; } = new();
        public List<NavTriangle> Triangles { get; } = new();
        public List<NavLink> Links { get; } = new();
        public List<NavDoor> Doors { get; } = new();

        /// <summary>Populated by the reader: the deduplicated stable keys, in first-use order.</summary>
        public List<string> Strings { get; } = new();

        public bool Complete => (Flags & NavMeshExportFormat.FlagComplete) != 0;

        public NavMeshExport Clone()
        {
            var copy = new NavMeshExport
            {
                Seed = Seed,
                CacheVersion = CacheVersion,
                AgentType = AgentType,
                Flags = Flags,
                SettingsFingerprint = SettingsFingerprint,
                BlockerDigest = BlockerDigest,
                WeldNearMaxMeters = WeldNearMaxMeters,
                WeldNearMaxTileX = WeldNearMaxTileX,
                WeldNearMaxTileZ = WeldNearMaxTileZ
            };
            copy.Tiles.AddRange(Tiles);
            copy.Vertices.AddRange(Vertices);
            copy.Triangles.AddRange(Triangles);
            copy.Links.AddRange(Links);
            copy.Doors.AddRange(Doors);
            copy.Strings.AddRange(Strings);
            return copy;
        }
    }

    /// <summary>Per-tile 17 x 17 terrain heights. Stubbed until the real heightfield source lands.</summary>
    internal interface IHeightDigestSource
    {
        /// <summary>Height at column/row of the 17 x 17 grid over the tile, endpoints inclusive.</summary>
        float SampleHeight(int tileX, int tileZ, int column, int row);
    }

    internal sealed class NavSidecar
    {
        public string Format { get; set; } = "ZNM2";
        public int Version { get; set; } = NavMeshExportFormat.Version;
        public int FormatVersion { get; set; } = NavMeshExportFormat.Version;
        public int Seed { get; set; }
        public int CacheVersion { get; set; }
        public int AgentType { get; set; }
        public string SettingsFingerprint { get; set; } = string.Empty;
        public string BlockerDigest { get; set; } = string.Empty;
        public string BinSha256 { get; set; } = string.Empty;
        public long BinBytes { get; set; }
        public bool Complete { get; set; }
        public NavSidecarCounts Counts { get; set; } = new();
        public List<NavSidecarTile> Tiles { get; set; } = new();
    }

    internal sealed class NavSidecarCounts
    {
        public int Tiles { get; set; }
        public int Vertices { get; set; }
        public int Triangles { get; set; }
        public int Links { get; set; }
        public int Doors { get; set; }
        public int WeldInputVertices { get; set; }

        /// <summary>Merges where the vertex matched the cell's first vertex within 1e-4 m on every axis.</summary>
        public int WeldExactMerges { get; set; }

        /// <summary>Merges where the vertex landed in the same 1 cm cell but differed by more than 1e-4 m.</summary>
        public int WeldNearMerges { get; set; }

        /// <summary>
        ///     The largest max-axis distance of any NEAR merge, in metres; 0 when there were none. This, not
        ///     the near COUNT, is the guard: 7,889 near merges at 0.000977 m are float round-off, and more
        ///     than 0.1% of them is normal on a far-from-origin seam (brief 68).
        /// </summary>
        public double WeldNearMaxMeters { get; set; }
    }

    internal sealed class NavSidecarTile
    {
        public int X { get; set; }
        public int Z { get; set; }
        public uint VertexStart { get; set; }
        public uint VertexCount { get; set; }
        public uint TriStart { get; set; }
        public uint TriCount { get; set; }
        public float AreaM2 { get; set; }

        /// <summary>Row-major 17 x 17 heights, column = X, row = Z.</summary>
        public float[] HeightDigest { get; set; } = Array.Empty<float>();
    }

    internal static class NavHash
    {
        public static string Sha256Hex(string text)
        {
            return Sha256Hex(Encoding.UTF8.GetBytes(text));
        }

        public static string Sha256Hex(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return Hex(sha.ComputeHash(bytes));
        }

        public static string Hex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var value in bytes) builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }
    }
}
