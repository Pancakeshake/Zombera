using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder.Tiles
{
    /// <summary>
    ///     Sorts the builder's generated content into world tiles and records it on a
    ///     <see cref="WorldTileContentIndex" />. Nothing is destroyed here: individual props are moved into
    ///     "Tile_{X}_{Z}" buckets so a whole tile can be switched off later, and objects too large to belong
    ///     to one tile are recorded as spanning objects tested by their own bounds.
    ///
    ///     Some things are deliberately left where they are. Terrains stay under WorldTerrainGrid and areas
    ///     stay under CityNamedAreas, because roughly twenty-five build-stage readers look those up as
    ///     direct children of those containers. The index points at them; it does not move them.
    ///
    ///     Build is idempotent: a second pass finds only buckets under a bucketed container, skips them by
    ///     their prefix, and rebuilds the same assignments without moving anything.
    /// </summary>
    public static class WorldTileContentGrouping
    {
        private const string TerrainPrefix = "Terrain_";
        private const string TerrainGridContainerName = "WorldTerrainGrid";
        private const string AreasContainerName = "CityNamedAreas";
        private const string RoadNetworkContainerName = "ProceduralRoadNetwork";
        private const string NatureRootName = "NatureRoot";
        private const string MountainTunnelsContainerName = "MountainTunnels";
        private const string WaterCrossingsContainerName = "WaterCrossings";

        /// <summary>Both "Terrain_X_Z" and "Tile_X_Z" split into exactly three parts.</summary>
        private const int CoordNamePartCount = 3;

        private static readonly string[] BucketContainerNames =
        {
            "ParkedCars",
            "StreetFurniture",
            "Road Lamps",
            "TrafficLights",
            "StreetSigns",
        };

        private static bool _loggedAddedIndex;

        /// <summary>
        ///     Rebuilds the tile index from the current hierarchy. Returns a one-line report:
        ///     "terrains= areas= bucketed= buckets= content= spanning=".
        /// </summary>
        public static string Build(Transform builderRoot, out WorldTileContentIndex index)
        {
            index = null;
            if (builderRoot == null) { return EmptyReport(); }

            index = GetOrAddIndex(builderRoot);
            if (index == null) { return EmptyReport(); }

            var terrainTiles = CollectTerrainTiles(builderRoot, out var origin, out var tileSize);
            index.Configure(origin, tileSize);
            AddTerrains(index, terrainTiles);

            var areas = AddAreas(builderRoot, index);
            var buckets = BucketFlatContainers(builderRoot, index, out var moved);
            var tileContent = ClassifySpanningAndTileContent(builderRoot, index, out var spanning);
            var content = areas + buckets + tileContent;

            return "terrains=" + terrainTiles.Count +
                   " areas=" + areas +
                   " bucketed=" + moved +
                   " buckets=" + buckets +
                   " content=" + content +
                   " spanning=" + spanning;
        }

        private static WorldTileContentIndex GetOrAddIndex(Transform builderRoot)
        {
            var index = builderRoot.GetComponent<WorldTileContentIndex>();
            if (index != null) { return index; }

            index = builderRoot.gameObject.AddComponent<WorldTileContentIndex>();
            if (!_loggedAddedIndex)
            {
                _loggedAddedIndex = true;
                Debug.Log("WorldTileContentGrouping: added WorldTileContentIndex to '" +
                          builderRoot.name + "'.", builderRoot);
            }
            return index;
        }

        /// <summary>
        ///     Reads the terrain grid without touching it, and derives the grid origin from the first tile
        ///     that actually has TerrainData. Falls back to zero / 1000 when there is no grid.
        /// </summary>
        private static List<TerrainTile> CollectTerrainTiles(
            Transform builderRoot, out Vector2 origin, out float tileSize)
        {
            origin = Vector2.zero;
            tileSize = 1000f;

            var tiles = new List<TerrainTile>();
            var grid = builderRoot.Find(TerrainGridContainerName);
            if (grid == null) { return tiles; }

            var configured = false;
            for (var i = 0; i < grid.childCount; i++)
            {
                var child = grid.GetChild(i);
                if (!TryParseCoord(child.name, TerrainPrefix, out var coord)) { continue; }

                var terrain = child.GetComponent<Terrain>();
                if (terrain == null || terrain.terrainData == null) { continue; }

                if (!configured)
                {
                    tileSize = terrain.terrainData.size.x;
                    if (tileSize <= 0f) { tileSize = 1000f; }
                    var position = child.position;
                    origin = new Vector2(position.x - coord.X * tileSize,
                                         position.z - coord.Z * tileSize);
                    configured = true;
                }

                tiles.Add(new TerrainTile(coord, child.gameObject));
            }
            return tiles;
        }

        private static void AddTerrains(WorldTileContentIndex index, List<TerrainTile> terrainTiles)
        {
            for (var i = 0; i < terrainTiles.Count; i++)
            {
                index.AddTerrain(terrainTiles[i].Coord, terrainTiles[i].TerrainObject);
            }
        }

        /// <summary>Every direct child of CityNamedAreas is one record; the areas are not reparented.</summary>
        private static int AddAreas(Transform builderRoot, WorldTileContentIndex index)
        {
            var container = builderRoot.Find(AreasContainerName);
            if (container == null) { return 0; }

            var count = 0;
            for (var i = 0; i < container.childCount; i++)
            {
                var child = container.GetChild(i);
                index.AddContent(index.CoordOf(child.position), child.gameObject);
                count++;
            }
            return count;
        }

        /// <summary>Buckets the five flat prop containers and NatureRoot; returns the final bucket count.</summary>
        private static int BucketFlatContainers(
            Transform builderRoot, WorldTileContentIndex index, out int moved)
        {
            moved = 0;
            var buckets = 0;

            var network = builderRoot.Find(RoadNetworkContainerName);
            if (network != null)
            {
                for (var i = 0; i < BucketContainerNames.Length; i++)
                {
                    var container = network.Find(BucketContainerNames[i]);
                    buckets += BucketOneContainer(container, index, ref moved);
                }
            }

            buckets += BucketOneContainer(builderRoot.Find(NatureRootName), index, ref moved);
            return buckets;
        }

        /// <summary>
        ///     Moves every non-bucket child of one container into its tile bucket, then prunes empty buckets.
        ///     Children are snapshotted first because reparenting mutates the container while it is read.
        /// </summary>
        private static int BucketOneContainer(
            Transform container, WorldTileContentIndex index, ref int moved)
        {
            if (container == null) { return 0; }

            // Buckets are looked up through a map, not Transform.Find: NatureRoot can hold tens of thousands
            // of children, and Find scans them all for every child moved.
            var children = SnapshotChildren(container);
            var buckets = MapExistingBuckets(container);
            for (var i = 0; i < children.Count; i++)
            {
                MoveIntoBucket(children[i], container, index, buckets, ref moved);
            }

            DestroyEmptyBuckets(container);
            return AddBuckets(container, index);
        }

        private static List<Transform> SnapshotChildren(Transform container)
        {
            var children = new List<Transform>(container.childCount);
            for (var i = 0; i < container.childCount; i++)
            {
                children.Add(container.GetChild(i));
            }
            return children;
        }

        private static Dictionary<WorldTileCoord, Transform> MapExistingBuckets(Transform container)
        {
            var map = new Dictionary<WorldTileCoord, Transform>();
            for (var i = 0; i < container.childCount; i++)
            {
                var child = container.GetChild(i);
                if (!TryParseCoord(child.name, WorldTileContentIndex.BucketPrefix, out var coord)) { continue; }
                map[coord] = child;
            }
            return map;
        }

        private static void MoveIntoBucket(
            Transform child, Transform container, WorldTileContentIndex index,
            Dictionary<WorldTileCoord, Transform> buckets, ref int moved)
        {
            if (child == null) { return; }
            if (IsBucket(child.name)) { return; }

            var coord = index.CoordOf(child.position);
            if (!buckets.TryGetValue(coord, out var bucket))
            {
                bucket = CreateBucket(container, coord);
                buckets.Add(coord, bucket);
            }
            child.SetParent(bucket, true);
            moved++;
        }

        private static Transform CreateBucket(Transform container, WorldTileCoord coord)
        {
            var go = new GameObject(WorldTileContentIndex.BucketPrefix + coord.X + "_" + coord.Z);
            var bucket = go.transform;
            bucket.SetParent(container, false);
            bucket.localPosition = Vector3.zero;
            bucket.localRotation = Quaternion.identity;
            bucket.localScale = Vector3.one;
            return bucket;
        }

        private static void DestroyEmptyBuckets(Transform container)
        {
            for (var i = container.childCount - 1; i >= 0; i--)
            {
                var child = container.GetChild(i);
                if (!IsBucket(child.name)) { continue; }
                if (child.childCount > 0) { continue; }
                Destroy(child.gameObject);
            }
        }

        /// <summary>Records every remaining bucket, parsing its tile back out of "Tile_{X}_{Z}".</summary>
        private static int AddBuckets(Transform container, WorldTileContentIndex index)
        {
            var count = 0;
            for (var i = 0; i < container.childCount; i++)
            {
                var child = container.GetChild(i);
                if (child.childCount == 0) { continue; }
                if (!TryParseCoord(child.name, WorldTileContentIndex.BucketPrefix, out var coord))
                {
                    continue;
                }
                index.AddContent(coord, child.gameObject);
                count++;
            }
            return count;
        }

        /// <summary>
        ///     Classifies the children of the road layer folders, tunnels and bridges: a child that stays
        ///     inside one tile becomes tile content, anything crossing a seam becomes spanning.
        /// </summary>
        private static int ClassifySpanningAndTileContent(
            Transform builderRoot, WorldTileContentIndex index, out int spanning)
        {
            spanning = 0;
            var content = 0;

            var network = builderRoot.Find(RoadNetworkContainerName);
            if (network != null)
            {
                content += ClassifyRoadLayers(network, index, ref spanning);
            }

            content += ClassifyContainer(
                builderRoot.Find(MountainTunnelsContainerName), index, ref spanning);
            content += ClassifyContainer(
                builderRoot.Find(WaterCrossingsContainerName), index, ref spanning);
            content += ClassifyContainer(
                builderRoot.Find(RegionalSiteConstruction.RootName), index, ref spanning);
            return content;
        }

        /// <summary>
        ///     Every direct child of ProceduralRoadNetwork except the five bucketed containers is a layer
        ///     folder whose own direct children are the measurable objects.
        /// </summary>
        private static int ClassifyRoadLayers(
            Transform network, WorldTileContentIndex index, ref int spanning)
        {
            var content = 0;
            for (var i = 0; i < network.childCount; i++)
            {
                var container = network.GetChild(i);
                if (IsBucketContainerName(container.name)) { continue; }
                content += ClassifyContainer(container, index, ref spanning);
            }
            return content;
        }

        private static int ClassifyContainer(
            Transform container, WorldTileContentIndex index, ref int spanning)
        {
            if (container == null) { return 0; }

            var content = 0;
            for (var i = 0; i < container.childCount; i++)
            {
                var child = container.GetChild(i);
                if (!TryWorldBoundsXZ(child.gameObject, out var bounds)) { continue; }

                var min = index.CoordOf(new Vector3(bounds.xMin, 0f, bounds.yMin));
                var max = index.CoordOf(new Vector3(bounds.xMax, 0f, bounds.yMax));
                if (min == max)
                {
                    index.AddContent(min, child.gameObject);
                    content++;
                    continue;
                }

                index.AddSpanning(child.gameObject, bounds);
                spanning++;
            }
            return content;
        }

        /// <summary>World-space XZ bounds of everything drawn under a GameObject, or false when it draws nothing.</summary>
        private static bool TryWorldBoundsXZ(GameObject go, out Rect bounds)
        {
            bounds = default;
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) { return false; }

            var combined = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) { combined.Encapsulate(renderers[i].bounds); }

            var min = combined.min;
            var max = combined.max;
            bounds = Rect.MinMaxRect(min.x, min.z, max.x, max.z);
            return true;
        }

        private static bool TryParseCoord(string name, string prefix, out WorldTileCoord coord)
        {
            coord = default;
            if (string.IsNullOrEmpty(name)) { return false; }
            if (!name.StartsWith(prefix, StringComparison.Ordinal)) { return false; }

            var parts = name.Split('_');
            if (parts.Length != CoordNamePartCount) { return false; }
            if (!int.TryParse(parts[1], out var x)) { return false; }
            if (!int.TryParse(parts[2], out var z)) { return false; }

            coord = new WorldTileCoord(x, z);
            return true;
        }

        private static bool IsBucket(string name) =>
            !string.IsNullOrEmpty(name) &&
            name.StartsWith(WorldTileContentIndex.BucketPrefix, StringComparison.Ordinal);

        private static bool IsBucketContainerName(string name)
        {
            for (var i = 0; i < BucketContainerNames.Length; i++)
            {
                if (string.Equals(name, BucketContainerNames[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        ///     Edit-safe delete. DestroyImmediate in the editor because Destroy is deferred to the end of the
        ///     frame, and a deferred bucket would still be counted and re-indexed in this pass.
        /// </summary>
        private static void Destroy(UnityEngine.Object target)
        {
            if (target == null) { return; }
#if UNITY_EDITOR
            if (!Application.isPlaying) { UnityEngine.Object.DestroyImmediate(target); return; }
#endif
            UnityEngine.Object.Destroy(target);
        }

        private static string EmptyReport() =>
            "terrains=0 areas=0 bucketed=0 buckets=0 content=0 spanning=0";

        private readonly struct TerrainTile
        {
            public TerrainTile(WorldTileCoord coord, GameObject terrainObject)
            {
                Coord = coord;
                TerrainObject = terrainObject;
            }

            public WorldTileCoord Coord { get; }
            public GameObject TerrainObject { get; }
        }
    }
}
