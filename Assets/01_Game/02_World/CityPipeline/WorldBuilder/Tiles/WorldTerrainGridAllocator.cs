using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Allocates Unity Terrain tiles for a finite world session grid.</summary>
    public sealed class WorldTerrainGridAllocator
    {
        /// <summary>
        ///     How far terrain trees are drawn at all. Matches the terrain-tree prototype cull distance that
        ///     CitySmallPropCullTool writes (2 km), so the terrain range and the LODGroup cull agree instead of
        ///     one cutting the other short.
        /// </summary>
        private const float TreeDrawDistanceMeters = 2000f;

        /// <summary>
        ///     Distance at which a tree switches from mesh to billboard. Unity's default is 50 m, which is why
        ///     a forest read only from very close.
        /// </summary>
        private const float TreeBillboardDistanceMeters = 250f;

        public Transform Root { get; set; }

        public Terrain[] Allocate(WorldMapSession session, TerrainGridProfile gridProfile, float seaLevelWorldY)
        {
            if (gridProfile == null) return System.Array.Empty<Terrain>();

            EnsureRoot();
            var tiles = Mathf.Max(1, session.TilesPerSide);
            var terrains = new Terrain[tiles * tiles];
            var index = 0;
            for (var z = 0; z < tiles; z++)
            {
                for (var x = 0; x < tiles; x++)
                    terrains[index++] = AllocateTile(session, gridProfile, seaLevelWorldY, new WorldTileCoord(x, z));
            }

            return terrains;
        }

        public Terrain AllocateTile(
            WorldMapSession session,
            TerrainGridProfile gridProfile,
            float seaLevelWorldY,
            WorldTileCoord coord)
        {
            if (gridProfile == null) return null;
            EnsureRoot();
            var tileSize = session.TileSizeMeters > 0f ? session.TileSizeMeters : WorldMapSizeSettings.TileSizeMeters;
            var baseY = gridProfile.GetTerrainBaseY(seaLevelWorldY);
            var origin = session.WorldOriginXZ;

            var data = new TerrainData
            {
                heightmapResolution = gridProfile.HeightmapResolution,
                alphamapResolution = gridProfile.AlphamapResolution,
                baseMapResolution = gridProfile.BaseMapResolution,
                size = new Vector3(tileSize, gridProfile.TerrainVerticalSize, tileSize)
            };

            try
            {
                data.SetDetailResolution(gridProfile.DetailResolution, gridProfile.DetailSamplesPerPatch);
            }
            catch
            {
                // Detail resolution may be rejected for invalid combos; keep terrain usable.
            }

            var go = Terrain.CreateTerrainGameObject(data);
            go.name = $"Terrain_{coord.X}_{coord.Z}";
            go.transform.SetParent(Root, false);
            go.transform.position = new Vector3(
                origin.x + coord.X * tileSize,
                baseY,
                origin.y + coord.Z * tileSize);

            var terrain = go.GetComponent<Terrain>();
            ConfigureTreeDrawRange(terrain);
            return terrain;
        }

        /// <summary>
        ///     Wilderness trees are Terrain TREE INSTANCES, so how far a forest is visible is a per-Terrain
        ///     setting rather than anything the placer controls.
        /// </summary>
        /// <remarks>
        ///     Nothing in the project ever set these, so every terrain took Unity's defaults - 5000 m draw
        ///     distance but only a 50 m billboard distance - and that 50 is why trees could only be made out
        ///     from very close: past it a tree becomes a billboard, and the prototype LODGroup's last level
        ///     (0.01) then culled it outright at roughly 1 km. Measured on the built world: 57,496 instances
        ///     placed correctly, none legible beyond about a kilometre.
        ///
        ///     The cull end of that is owned by the prototype prefabs and is retargeted by
        ///     CitySmallPropCullTool (terrain tree LODs -> 2 km); this sets the terrain-side range that has to
        ///     agree with it.
        /// </remarks>
        private static void ConfigureTreeDrawRange(Terrain terrain)
        {
            if (terrain == null)
                return;

            terrain.treeDistance = TreeDrawDistanceMeters;
            terrain.treeBillboardDistance = TreeBillboardDistanceMeters;
            // Longer cross-fade than the default 5 m, so the switch from mesh to billboard at 250 m reads as
            // a fade rather than a pop across a whole forest at once.
            terrain.treeCrossFadeLength = 12f;
        }

        private void EnsureRoot()
        {
            if (Root != null) return;
            var go = new GameObject("WorldTerrainGrid");
            Root = go.transform;
        }
    }
}
