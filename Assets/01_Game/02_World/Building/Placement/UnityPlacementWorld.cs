// Unity implementation of the core IPlacementWorld port (PLAN §5.3). Every check the pure
// PlacementValidator asks for is answered here from live Unity data; nothing about the ORDER of the
// checks lives in this file.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Building;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Placement
{
    /// <summary>Tuning the host hands the adapter; a struct so the constructor stays short and allocation-free.</summary>
    public readonly struct UnityPlacementWorldSettings
    {
        /// <summary>Layers whose colliders count as units/props/houses for the overlap test (#4).</summary>
        public readonly LayerMask BlockingMask;

        /// <summary>Vertical lift applied to the overlap box so a piece on the ground does not hit it.</summary>
        public readonly float OverlapLiftMeters;

        /// <summary>Overlap-box height used when the catalogue row declares no Y extent.</summary>
        public readonly float DefaultOverlapHeightMeters;

        /// <summary>Ring radius sampled around the piece centre for builder reachability (#6).</summary>
        public readonly float NavMeshSampleRadiusMeters;

        /// <summary>How far a NavMesh sample may snap to count as reachable (#6).</summary>
        public readonly float NavMeshMaxDistanceMeters;

        /// <summary>Distance outside a house door that is tested for "blocks the only entrance" (#7).</summary>
        public readonly float EntranceBlockRadiusMeters;

        public UnityPlacementWorldSettings(
            LayerMask blockingMask,
            float overlapLiftMeters,
            float defaultOverlapHeightMeters,
            float navMeshSampleRadiusMeters,
            float navMeshMaxDistanceMeters,
            float entranceBlockRadiusMeters)
        {
            BlockingMask = blockingMask;
            OverlapLiftMeters = Mathf.Max(0f, overlapLiftMeters);
            DefaultOverlapHeightMeters = Mathf.Max(0.1f, defaultOverlapHeightMeters);
            NavMeshSampleRadiusMeters = Mathf.Max(0f, navMeshSampleRadiusMeters);
            NavMeshMaxDistanceMeters = Mathf.Max(0.01f, navMeshMaxDistanceMeters);
            EntranceBlockRadiusMeters = Mathf.Max(0f, entranceBlockRadiusMeters);
        }
    }

    /// <summary>
    /// Answers <see cref="IPlacementWorld"/> from the live scene. One instance is reused for the whole
    /// session: <see cref="Bind"/> repoints the candidate pose and ground collider each validation, so no
    /// per-frame scene lookups or allocations happen after warm-up.
    /// </summary>
    public sealed class UnityPlacementWorld : IPlacementWorld
    {
        /// <summary>Reused overlap buffer; a tile-sized prop cluster fits comfortably.</summary>
        public const int MaxOverlapHits = 64;

        private const int HouseBufferSize = 8;

        /// <summary>
        /// How far past the footprint a house may have its CENTRE and still be relevant to #7. The door of a
        /// large house can sit near the piece while the house centre is many metres away, so the radius is
        /// the footprint plus a house-sized margin rather than the footprint alone.
        /// </summary>
        private const float HouseSearchMarginMeters = 30f;

        private readonly WorldTileCatalog _catalog;
        private readonly UnityPlacementWorldSettings _settings;
        private readonly PlacementTerrainProbe _terrain = new();
        private readonly Collider[] _overlapHits = new Collider[MaxOverlapHits];
        private readonly HouseHandle[] _houses = new HouseHandle[HouseBufferSize];
        private readonly Dictionary<int, int> _occupantCounts = new();

        private PiecePose _pose;
        private float _pieceHeightMeters;
        private Collider _groundCollider;
        private Transform _placementRoot;
        private bool _occupancyAttached;

        public UnityPlacementWorld(WorldTileCatalog catalog, in UnityPlacementWorldSettings settings)
        {
            _catalog = catalog;
            _settings = settings;
        }

        /// <summary>#1 LoadingWorld / Playing / Paused only - never MainMenu (AGENTS.md §3).</summary>
        public bool GameStatePlaying =>
            GameManager.HasInstance && IsStateAllowed(GameManager.Instance.CurrentState);

        /// <summary>The one place the allowed world states are written down for placement.</summary>
        public static bool IsStateAllowed(GameState state) =>
            state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;

        /// <summary>
        ///     #2 A tile at the point exists and is ready for player structures. Readiness is the one pure rule
        ///     (TerrainReady and above), because a loaded world stops at TerrainReady by design.
        /// </summary>
        public bool TileReady(Vec3 position) =>
            TryResolveTile(position, out var info) &&
            StructureTileStateRule.IsReadyForStructures((int)info.State);

        /// <summary>#3 Terrain slope, read from TerrainData's interpolated normal.</summary>
        public float SlopeDegreesAt(float x, float z) =>
            _terrain.SlopeDegreesAt(x, z, ResolveTerrainHint(x, z));

        /// <summary>#5 Largest height error under the footprint (pad rule).</summary>
        public float FootprintHeightError(Footprint2D footprint) =>
            _terrain.HeightError(footprint, ResolveTerrainHint(footprint.Center.X, footprint.Center.Y));

        /// <summary>#10 Inside the resolved tile's own rect.</summary>
        public bool InsideResolvedTile(Vec3 position) =>
            TryResolveTile(position, out var info)
            && info.WorldRectXZ.Contains(new Vector2(position.X, position.Z));

        /// <summary>The terrain Y at a snapped XZ; <paramref name="fallbackY"/> when no terrain covers it.</summary>
        public float WorldHeightAt(float x, float z, float fallbackY) =>
            _terrain.WorldHeightAt(x, z, ResolveTerrainHint(x, z), fallbackY);

        /// <summary>#4 Overlap against units/props/houses, skipping the ghost, terrain and fortify anchor.</summary>
        public bool OverlapsBlocking(Footprint2D footprint, int excludeAnchorId)
        {
            var height = _pieceHeightMeters > 0f ? _pieceHeightMeters : _settings.DefaultOverlapHeightMeters;
            var halfHeight = height * 0.5f;
            var center = new Vector3(
                footprint.Center.X,
                _pose.Position.Y + halfHeight + _settings.OverlapLiftMeters,
                footprint.Center.Y);
            var halfExtents = new Vector3(footprint.HalfExtents.X, halfHeight, footprint.HalfExtents.Y);
            var rotation = Quaternion.Euler(0f, footprint.YawDegrees, 0f);

            var count = Physics.OverlapBoxNonAlloc(
                center,
                halfExtents,
                _overlapHits,
                rotation,
                _settings.BlockingMask,
                QueryTriggerInteraction.Ignore);

            for (var i = 0; i < count; i++)
            {
                var hit = _overlapHits[i];
                _overlapHits[i] = null;
                if (hit == null || IsIgnored(hit, excludeAnchorId))
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        /// <summary>#6 At least one builder can stand at the centre or on its 0.5 m ring.</summary>
        public bool ReachableByBuilder(Vec3 position)
        {
            var center = new Vector3(position.X, position.Y, position.Z);
            if (TrySampleNavMesh(center))
            {
                return true;
            }

            var radius = _settings.NavMeshSampleRadiusMeters;
            if (radius <= 0f)
            {
                return false;
            }

            return TrySampleNavMesh(center + new Vector3(radius, 0f, 0f))
                || TrySampleNavMesh(center + new Vector3(-radius, 0f, 0f))
                || TrySampleNavMesh(center + new Vector3(0f, 0f, radius))
                || TrySampleNavMesh(center + new Vector3(0f, 0f, -radius));
        }

        /// <summary>#7 Blocks the front door (or its approach) of a house that currently has an occupant.</summary>
        public bool BlocksOnlyOccupiedEntrance(Footprint2D footprint)
        {
            if (_occupantCounts.Count == 0)
            {
                return false;
            }

            var reach = footprint.HalfExtents.Length + HouseSearchMarginMeters;
            var center = new Vector3(footprint.Center.X, _pose.Position.Y, footprint.Center.Y);
            var count = HouseRegistry.FindHousesNear(center, reach, _houses);
            for (var i = 0; i < count; i++)
            {
                if (!_occupantCounts.ContainsKey(_houses[i].Id))
                {
                    continue;
                }

                if (BlocksDoorOf(_houses[i], footprint))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>#8 A house footprint whose owner is not the player - a WARNING, never a failure.</summary>
        public bool OwnedByOther(Vec3 position, out int houseId)
        {
            houseId = 0;
            var point = new Vector3(position.X, position.Y, position.Z);
            if (!HouseRegistry.TryGetHouseAt(point, out var house))
            {
                return false;
            }

            houseId = house.Id;
            return HouseRegistry.GetOwner(house.Id) != HouseOwner.Player;
        }

        /// <summary>Points the adapter at the pose being validated and the collider the ray hit.</summary>
        public void Bind(in PiecePose pose, float pieceHeightMeters, Collider groundCollider)
        {
            _pose = pose;
            _pieceHeightMeters = pieceHeightMeters;
            _groundCollider = groundCollider;
        }

        /// <summary>The ghost root; any collider under it is never counted as a blocker.</summary>
        public void SetPlacementRoot(Transform placementRoot) => _placementRoot = placementRoot;

        /// <summary>Drops the cached terrain, e.g. after a world-session change or a tile reload.</summary>
        public void InvalidateTerrain() => _terrain.Invalidate();

        /// <summary>
        /// Starts tracking house occupancy for #7. Idempotent and safe to call again after
        /// <c>HouseRegistry.ResetForNewSession</c> clears the static events, which is why the host calls it
        /// on every world-state edge rather than once.
        /// </summary>
        public void AttachOccupancyTracking()
        {
            if (_occupancyAttached)
            {
                DetachOccupancyTracking();
            }

            _occupantCounts.Clear();
            HouseRegistry.OccupantEntered += OnOccupantEntered;
            HouseRegistry.OccupantExited += OnOccupantExited;
            HouseRegistry.HouseUnregistered += OnHouseUnregistered;
            _occupancyAttached = true;
        }

        public void DetachOccupancyTracking()
        {
            HouseRegistry.OccupantEntered -= OnOccupantEntered;
            HouseRegistry.OccupantExited -= OnOccupantExited;
            HouseRegistry.HouseUnregistered -= OnHouseUnregistered;
            _occupancyAttached = false;
            _occupantCounts.Clear();
        }

        /// <summary>Resolves the tile containing a point; false when no catalog/session or outside the grid.</summary>
        public bool TryResolveTile(Vec3 position, out WorldTileInfo info)
        {
            info = default;
            if (_catalog == null)
            {
                return false;
            }

            var session = _catalog.Session;
            if (session.TilesPerSide <= 0 || session.TileSizeMeters <= 0f)
            {
                return false;
            }

            var x = Mathf.FloorToInt((position.X - session.WorldOriginXZ.x) / session.TileSizeMeters);
            var z = Mathf.FloorToInt((position.Z - session.WorldOriginXZ.y) / session.TileSizeMeters);
            if (x < 0 || z < 0 || x >= session.TilesPerSide || z >= session.TilesPerSide)
            {
                return false;
            }

            return _catalog.TryGetTile(new WorldTileCoord(x, z), out info);
        }

        private bool IsIgnored(Collider hit, int excludeAnchorId)
        {
            if (hit is TerrainCollider)
            {
                return true;
            }

            if (_groundCollider != null && hit == _groundCollider)
            {
                return true;
            }

            if (_placementRoot != null && hit.transform.IsChildOf(_placementRoot))
            {
                return true;
            }

            return excludeAnchorId != 0 && HasAncestorInstanceId(hit.transform, excludeAnchorId);
        }

        /// <summary>
        /// A fortify anchor id is a <see cref="Object.GetInstanceID"/> of the anchor's GameObject; the
        /// anchor and everything under it are skipped so the piece it is being attached to never blocks itself.
        /// </summary>
        private static bool HasAncestorInstanceId(Transform start, int instanceId)
        {
            var current = start;
            while (current != null)
            {
                if (current.gameObject.GetInstanceID() == instanceId)
                {
                    return true;
                }

                current = current.parent;
            }

            return false;
        }

        private bool TrySampleNavMesh(Vector3 point) =>
            NavMesh.SamplePosition(point, out _, _settings.NavMeshMaxDistanceMeters, NavMesh.AllAreas);

        private bool BlocksDoorOf(in HouseHandle house, in Footprint2D footprint)
        {
            var door = house.FrontDoorWorld;
            if (footprint.Contains(new Vec2(door.x, door.z)))
            {
                return true;
            }

            var outward = house.FrontDoorOutward;
            var approach = door + outward * _settings.EntranceBlockRadiusMeters;
            return footprint.Contains(new Vec2(approach.x, approach.z));
        }

        private Terrain ResolveTerrainHint(float x, float z) =>
            TryResolveTile(new Vec3(x, _pose.Position.Y, z), out var info) ? info.Terrain : null;

        private void OnOccupantEntered(HouseOccupancyEvent e)
        {
            if (!e.Entered)
            {
                return;
            }

            _occupantCounts.TryGetValue(e.HouseId, out var current);
            _occupantCounts[e.HouseId] = current + 1;
        }

        private void OnOccupantExited(HouseOccupancyEvent e)
        {
            if (e.Entered || !_occupantCounts.TryGetValue(e.HouseId, out var current))
            {
                return;
            }

            if (current <= 1)
            {
                _occupantCounts.Remove(e.HouseId);
                return;
            }

            _occupantCounts[e.HouseId] = current - 1;
        }

        private void OnHouseUnregistered(int houseId) => _occupantCounts.Remove(houseId);
    }
}
