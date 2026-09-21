using UnityEngine;
using Zombera.Core;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Construction args for <see cref="WorldMapSession"/> (keeps the ctor under Sonar S107).</summary>
    public readonly struct WorldMapSessionArgs
    {
        public WorldMapSizeTier Tier { get; init; }
        public int Seed { get; init; }
        public int ProfileVersion { get; init; }
        public Vector2 WorldOriginXZ { get; init; }
        public int TilesPerSide { get; init; }
        public float TileSizeMeters { get; init; }
        public Rect WorldBoundsXZ { get; init; }
        public Rect CoreWorldBoundsXZ { get; init; }
        public int OceanRingTiles { get; init; }
    }

    /// <summary>Immutable identity of a generated world map session.</summary>
    public readonly struct WorldMapSession
    {
        public WorldMapSizeTier Tier { get; }
        public int Seed { get; }
        public int ProfileVersion { get; }
        public Vector2 WorldOriginXZ { get; }
        public int TilesPerSide { get; }
        public float TileSizeMeters { get; }
        public Rect WorldBoundsXZ { get; }

        /// <summary>
        ///     Playable / settlement interior. Equals <see cref="WorldBoundsXZ"/> when no ocean ring.
        /// </summary>
        public Rect CoreWorldBoundsXZ { get; }

        public int OceanRingTiles { get; }

        public WorldMapSession(in WorldMapSessionArgs args)
        {
            Tier = args.Tier;
            Seed = args.Seed;
            ProfileVersion = args.ProfileVersion;
            WorldOriginXZ = args.WorldOriginXZ;
            TilesPerSide = args.TilesPerSide;
            TileSizeMeters = args.TileSizeMeters;
            WorldBoundsXZ = args.WorldBoundsXZ;
            OceanRingTiles = Mathf.Max(0, args.OceanRingTiles);
            CoreWorldBoundsXZ = args.CoreWorldBoundsXZ.width > 0f && args.CoreWorldBoundsXZ.height > 0f
                ? args.CoreWorldBoundsXZ
                : args.WorldBoundsXZ;
        }

        public static WorldMapSession Create(
            WorldMapSizeTier tier,
            int seed,
            int profileVersion,
            Vector2 originXZ,
            int tilesPerSide,
            float tileSizeMeters)
        {
            var sideMeters = tilesPerSide * tileSizeMeters;
            var bounds = new Rect(originXZ.x, originXZ.y, sideMeters, sideMeters);
            return new WorldMapSession(new WorldMapSessionArgs
            {
                Tier = tier,
                Seed = seed,
                ProfileVersion = profileVersion,
                WorldOriginXZ = originXZ,
                TilesPerSide = tilesPerSide,
                TileSizeMeters = tileSizeMeters,
                WorldBoundsXZ = bounds,
                CoreWorldBoundsXZ = bounds,
                OceanRingTiles = 0
            });
        }

        /// <summary>
        ///     Builds a session whose full grid includes an ocean-ring shelf around a core playable square.
        /// </summary>
        public static WorldMapSession CreateWithOceanRing(
            WorldMapSizeTier tier,
            int seed,
            int profileVersion,
            Vector2 coreOriginXZ,
            int coreTilesPerSide,
            int oceanRingTiles,
            float tileSizeMeters)
        {
            var coreTiles = Mathf.Max(1, coreTilesPerSide);
            var ring = Mathf.Max(0, oceanRingTiles);
            var tileSize = tileSizeMeters > 0f ? tileSizeMeters : WorldMapSizeSettings.TileSizeMeters;
            var fullTiles = coreTiles + ring * 2;
            var fullSide = fullTiles * tileSize;
            var coreSide = coreTiles * tileSize;
            // THE FRAME STARTS AT THE ORIGIN AND THE CORE SITS INSIDE IT, OFFSET BY THE RING. Those are two
            // separate things and conflating them produced both of the failures this method has had:
            //
            //   * `origin = coreOrigin - ring * tileSize`, which is what this used to be, put the FRAME in the
            //     negative and left the core at the corner of it - so the whole generated world did not start at
            //     the origin the profile names, and the sea sat on the west and south edges only;
            //   * `origin = coreOrigin`, which is what it became, anchored the frame correctly but APPENDED the
            //     ring on +X/+Z, turning the ring into an L along two sides instead of a band around the core.
            //
            // The core keeps its authored size and is pushed inward by exactly one ring width, so the frame spans
            // 0..fullSide and the core spans ringOffset..fullSide-ringOffset with sea on ALL FOUR sides.
            var ringOffset = ring * tileSize;
            var origin = coreOriginXZ;
            var coreOrigin = new Vector2(coreOriginXZ.x + ringOffset, coreOriginXZ.y + ringOffset);
            var fullBounds = new Rect(origin.x, origin.y, fullSide, fullSide);
            var coreBounds = new Rect(coreOrigin.x, coreOrigin.y, coreSide, coreSide);
            return new WorldMapSession(new WorldMapSessionArgs
            {
                Tier = tier,
                Seed = seed,
                ProfileVersion = profileVersion,
                WorldOriginXZ = origin,
                TilesPerSide = fullTiles,
                TileSizeMeters = tileSize,
                WorldBoundsXZ = fullBounds,
                CoreWorldBoundsXZ = coreBounds,
                OceanRingTiles = ring
            });
        }
    }
}
