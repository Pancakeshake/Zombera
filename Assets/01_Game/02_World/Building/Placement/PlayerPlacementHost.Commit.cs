// Commit path for PlayerPlacementHost (PLAN §5.4). Header: PlayerPlacementHost.cs.
//
// A confirmed pose becomes a ConstructionSite: a real piece instance (the same standalone prefab the ghost
// used), a StructureRecord in the tile cache, a NavMesh carve lease through PlayerStructureFixup, and a
// `build` job on the board. Nothing is consumed here - the first job tick is what charges materials - so a
// cancel before that tick is a full refund by construction (there is nothing to refund).
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.World.Building;
using Zombera.World.Building.Construction;
using Zombera.World.Building.Streaming;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Placement
{
    public sealed partial class PlayerPlacementHost
    {
        [Header("Commit")]
        [Tooltip("Parent for committed sites. Null parents them under this component's transform.")]
        [SerializeField]
        private Transform _siteRoot;

        [SerializeField] private bool _logCommits;

        private bool _loggedMissingWorkHost;
        private bool _loggedMissingStreamHost;

        /// <summary>
        ///     Commits the confirmed pose. Returns true once the site exists, even if the build job could not
        ///     be posted yet (the site is still a valid save record and a later post can adopt it).
        /// </summary>
        private bool CommitPlacement(in PlacementConfirmed confirmed)
        {
            if (!_placementWorld.TryResolveTile(confirmed.Pose.Position, out var tile))
            {
                return false;
            }

            if (!BuildCatalog.TryGet(confirmed.DefId, out var def) || def == null)
            {
                return false;
            }

            if (!_visuals.TryGet(confirmed.DefId, out var prefab) || prefab == null)
            {
                LogMissingVisualOnce();
                return false;
            }

            var position = confirmed.Pose.Position.ToVector3();
            var root = Instantiate(
                prefab,
                position,
                Quaternion.Euler(0f, confirmed.Pose.YawDegrees, 0f),
                _siteRoot != null ? _siteRoot : transform);
            root.name = def.Id + "_site";
            BuildVfxHooks.EnsureSurfaceMarker(root, def);

            var structureId = AllocateStructureId();
            ConfigureMarker(root, structureId, def, confirmed.Tier, tile.Coord);
            ApplyHealth(root, def, confirmed.Tier);

            var record = BuildRecord(structureId, def, confirmed, tile, position);
            PlayerStructureSaveCache.GetOrAddTile(tile.Coord.X, tile.Coord.Z).Structures.Add(record);
            PlayerStructureFixup.ApplySite(record, root, position);
            AdoptByStreamHost(record, root, tile.Coord, tile.WorldRectXZ);

            PostBuildJob(record);
            if (_logCommits)
            {
                Debug.Log("[PlayerPlacementHost] committed " + def.Id + "#" + structureId.Value +
                          " tile=" + tile.Coord, this);
            }

            return true;
        }

        private static void ConfigureMarker(
            GameObject root,
            StructureId structureId,
            BuildPieceDef def,
            int tier,
            WorldTileCoord coord)
        {
            var marker = root.GetComponentInChildren<PlayerStructure>(true);
            if (marker == null)
            {
                marker = root.AddComponent<PlayerStructure>();
            }

            marker.Configure(structureId.Value, def.Id, (byte)tier, coord.X, coord.Z, 0L);
        }

        private static void ApplyHealth(GameObject root, BuildPieceDef def, int tier)
        {
            var health = root.GetComponent<StructureHealth>();
            if (health != null)
            {
                health.SetMaxHealth(def.MaxHpAt(tier), true);
            }
        }

        private static StructureRecord BuildRecord(
            StructureId structureId,
            BuildPieceDef def,
            in PlacementConfirmed confirmed,
            in WorldTileInfo tile,
            Vector3 worldPosition)
        {
            return new StructureRecord(
                structureId,
                def.Id,
                (byte)confirmed.Tier,
                new Vec3(
                    worldPosition.x - tile.WorldRectXZ.xMin,
                    worldPosition.y,
                    worldPosition.z - tile.WorldRectXZ.yMin),
                confirmed.Pose.YawDegrees,
                def.MaxHpAt(confirmed.Tier),
                StructureState.Site,
                0f,
                false,
                def.CostAt(confirmed.Tier),
                null,
                null,
                null,
                false);
        }

        private static StructureId AllocateStructureId()
        {
            var allocator = new StructureIdAllocator();
            allocator.RestoreFromMaxSavedId(PlayerStructureSaveCache.MaxStructureId());
            return allocator.Next();
        }

        /// <summary>
        ///     Hands the site to the tile stream host so a tile reset despawns it, releases its lease and writes
        ///     its health back instead of spawning a second copy. With no host the commit keeps its old
        ///     behaviour and warns once: the site is still saved, but streaming will not own it.
        /// </summary>
        private void AdoptByStreamHost(
            StructureRecord record,
            GameObject root,
            WorldTileCoord coord,
            Rect tileWorldRectXZ)
        {
            var streamHost = StructureTileStreamHost.Instance;
            if (streamHost != null)
            {
                streamHost.TryAdopt(record, root, coord, tileWorldRectXZ);
                return;
            }

            if (_loggedMissingStreamHost) return;

            _loggedMissingStreamHost = true;
            Debug.LogWarning(
                "[PlayerPlacementHost] no StructureTileStreamHost in the session; the committed site is saved " +
                "but not owned by tile streaming, so a tile reset will not despawn it.", this);
        }

        private void PostBuildJob(StructureRecord record)
        {
            var workHost = ConstructionWorkHost.Instance;
            if (workHost == null)
            {
                if (!_loggedMissingWorkHost)
                {
                    _loggedMissingWorkHost = true;
                    Debug.LogWarning(
                        "[PlayerPlacementHost] no ConstructionWorkHost in the session; the site is saved but " +
                        "no build job can be posted.", this);
                }

                return;
            }

            workHost.Track(record);
            workHost.TryPostBuild(record);
        }
    }
}
