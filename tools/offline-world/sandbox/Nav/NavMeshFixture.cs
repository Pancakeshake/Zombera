// NavMeshFixture.cs — the deterministic synthetic 3-tile export the reader/validator is proved on.
//
// Tiles (0,0), (1,0) and (0,1) at 1 km, each a 5 x 5 grid of 196 m cells inset 10 m from the tile edge:
//   * tile (0,0) has one interior hole (cell 2,2) - the "building";
//   * tile (1,0) carries an overpass plate at y = 6 directly over four ground vertices (same XZ, other Y);
//   * a seam vertex at (1000, 0, 500) is emitted once by tile (0,0) and once by tile (1,0), so exactly one
//     weld merge is expected; the overpass must not merge;
//   * two seam links cross tile edges, and one closed-door record sits on the hole's west wall.
//
// FORMAT v2 (brief 56): the door carries a realistic stable key of the shape
// HouseOwnershipStore.BuildStableKey produces, so the strings section is exercised by EVERY test rather
// than only the dedicated (g) case. The key's numbers are arbitrary but plausible for a house at 1012.3 /
// 101.5 / 2045.6; the fixture never derives it by quantisation, so a change here is a visible edit.
//
// The heights are a deterministic analytic surface so the 17 x 17 digest is reproducible without IO. The
// real heightfield source replaces IHeightDigestSource later; nothing here is a placeholder for the format.

using System;

namespace Zombera.Sandbox.Nav
{
    internal static class NavMeshFixture
    {
        public const short TileAX = 0;
        public const short TileAZ = 0;
        public const short TileBX = 1;
        public const short TileBZ = 0;
        public const short TileCX = 0;
        public const short TileCZ = 1;

        /// <summary>The fixture house's stable key: <c>x:y:z|archetype</c>, as BuildStableKey writes it.</summary>
        public const string DoorStableKey = "10123:1015:20456|Residential_A";

        /// <summary>A second house's key, used by the dedupe case to prove first-use ordering.</summary>
        public const string SecondDoorStableKey = "20246:1015:2045|Residential_B";

        /// <summary>Grid cells per axis; cell size is 196 m with a 10 m inset.</summary>
        private const int Cells = 5;

        private const int GridPoints = Cells + 1;
        private const float InsetMeters = 10f;
        private const float CellMeters = 196f;

        /// <summary>The world XZ of the welded seam vertex, and of the seam link that starts there.</summary>
        public static readonly NavVertex SeamVertex = new(1000f, 0f, 500f);

        public static NavMeshSettings Settings => NavMeshSettings.Fixture;

        /// <summary>Blocker-content digest (§9). Fixed text, so a change to the fixture is a visible edit.</summary>
        public static string BlockerDigest => NavHash.Sha256Hex("fixture-blockers:layer7:planBlocker:v1");

        /// <summary>Builds with the cache version parsed from the live source, never a literal.</summary>
        public static NavMeshExport Build()
        {
            return Build(ResolveCacheVersion());
        }

        public static NavMeshExport Build(int cacheVersion)
        {
            var export = new NavMeshExport
            {
                Seed = 1,
                CacheVersion = cacheVersion,
                AgentType = 0,
                SettingsFingerprint = Settings.Fingerprint,
                BlockerDigest = BlockerDigest
            };

            AddGridTile(export, TileAX, TileAZ, hole: true, seamSpur: true, overpass: false);
            AddGridTile(export, TileBX, TileBZ, hole: false, seamSpur: true, overpass: true);
            AddGridTile(export, TileCX, TileCZ, hole: false, seamSpur: false, overpass: false);

            AddLinks(export);
            AddDoor(export);
            return export;
        }

        /// <summary>The cache version the live source declares, or an exception naming why it could not be read.</summary>
        public static int ResolveCacheVersion()
        {
            var path = NavMeshExportFile.DefaultCacheSourcePath();
            var version = NavMeshExportFile.TryParseCacheVersion(path, out var failure);
            if (version == null)
            {
                throw new InvalidOperationException("cannot read the live NavMeshCacheVersion from " + path
                                                                                               + ": " + failure);
            }

            return version.Value;
        }

        /// <summary>Analytic terrain: 2 m base, two low-frequency swells. Reproducible on any platform.</summary>
        public sealed class HeightSource : IHeightDigestSource
        {
            public static readonly HeightSource Instance = new();

            public float SampleHeight(int tileX, int tileZ, int column, int row)
            {
                const double step = NavMeshExportFormat.TileSizeMeters
                                    / (NavMeshExportFormat.HeightDigestPoints - 1);
                var x = tileX * (double)NavMeshExportFormat.TileSizeMeters + column * step;
                var z = tileZ * (double)NavMeshExportFormat.TileSizeMeters + row * step;
                return (float)(2d + Math.Sin(x * 0.0011) * 1.5d + Math.Cos(z * 0.0013) * 1.2d);
            }
        }

        private static void AddGridTile(NavMeshExport export, short tileX, short tileZ,
            bool hole, bool seamSpur, bool overpass)
        {
            var firstVertex = export.Vertices.Count;
            for (var row = 0; row < GridPoints; row++)
            for (var column = 0; column < GridPoints; column++)
            {
                export.Vertices.Add(new NavVertex(WorldX(tileX, column), 0f, WorldZ(tileZ, row)));
            }

            var firstTriangle = export.Triangles.Count;
            var area = 0d;
            for (var row = 0; row < Cells; row++)
            for (var column = 0; column < Cells; column++)
            {
                if (hole && row == 2 && column == 2) continue;

                var a = (uint)(firstVertex + row * GridPoints + column);
                var b = a + 1;
                var d = a + GridPoints;
                var c = d + 1;
                AddTriangle(export, a, b, c, ref area);
                AddTriangle(export, a, c, d, ref area);
            }

            if (overpass)
            {
                var raised = (uint)export.Vertices.Count;
                export.Vertices.Add(new NavVertex(WorldX(tileX, 1), 6f, WorldZ(tileZ, 1)));
                export.Vertices.Add(new NavVertex(WorldX(tileX, 2), 6f, WorldZ(tileZ, 1)));
                export.Vertices.Add(new NavVertex(WorldX(tileX, 2), 6f, WorldZ(tileZ, 2)));
                export.Vertices.Add(new NavVertex(WorldX(tileX, 1), 6f, WorldZ(tileZ, 2)));
                AddTriangle(export, raised, raised + 1, raised + 2, ref area);
                AddTriangle(export, raised, raised + 2, raised + 3, ref area);
            }

            if (seamSpur)
            {
                // The duplicate is the last vertex of THIS tile, so the merge is this tile's shared-vertex case.
                var seam = (uint)export.Vertices.Count;
                export.Vertices.Add(SeamVertex);
                var near = (uint)(firstVertex + 2 * GridPoints + (tileX == TileBX ? 0 : Cells));
                AddTriangle(export, seam, near, near + GridPoints, ref area);
            }

            export.Tiles.Add(new NavTile(tileX, tileZ,
                (uint)firstVertex, (uint)(export.Vertices.Count - firstVertex),
                (uint)firstTriangle, (uint)(export.Triangles.Count - firstTriangle),
                (float)area));
        }

        private static void AddTriangle(NavMeshExport export, uint a, uint b, uint c, ref double area)
        {
            export.Triangles.Add(new NavTriangle(a, b, c, 0));
            var pa = export.Vertices[(int)a];
            var pb = export.Vertices[(int)b];
            var pc = export.Vertices[(int)c];
            area += Math.Abs((pb.X - pa.X) * (pc.Z - pa.Z) - (pc.X - pa.X) * (pb.Z - pa.Z)) * 0.5d;
        }

        private static void AddLinks(NavMeshExport export)
        {
            export.Links.Add(new NavLink((byte)NavLinkKind.Seam, 0, 0,
                new NavVertex(1000f, 0f, 500f), new NavVertex(1000f, 0f, 560f),
                0.9f, -1f, 0, 1, 0, 1));
            export.Links.Add(new NavLink((byte)NavLinkKind.Seam, 0, 0,
                new NavVertex(500f, 0f, 1000f), new NavVertex(560f, 0f, 1000f),
                0.9f, -1f, 0, 2, 0, 2));
        }

        private static void AddDoor(NavMeshExport export)
        {
            // Closed-door record at the midpoint of the hole's west wall (x = 402, z = 402..598).
            export.Doors.Add(new NavDoor(557, DoorStableKey, 0, 0, 0,
                new NavVertex(402f, 0f, 500f), -1f, 0f, 0.9f, 0));
        }

        private static float WorldX(short tileX, int column)
        {
            return tileX * NavMeshExportFormat.TileSizeMeters + InsetMeters + column * CellMeters;
        }

        private static float WorldZ(short tileZ, int row)
        {
            return tileZ * NavMeshExportFormat.TileSizeMeters + InsetMeters + row * CellMeters;
        }
    }
}
