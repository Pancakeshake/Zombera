// Scope: the ADOPTED-session reapply trigger. In the shipped world the scene already holds every
// terrain and the catalog only reaches TerrainReady, so TileAppliedForGameplay never fires and a loaded
// save's deltas would never reach the ground. The main file owns the one-shot flag and both event
// subscriptions; this partial decides which record-bearing tiles to write and releases the NavMesh.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Landscaping;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Landscaping
{
    public sealed partial class LandscapingRuntime
    {
        private readonly AdoptedTileReapplyPlan _adoptedPlan = new();
        private readonly List<LandscapeTileKey> _adoptedTiles = new(64);
        private readonly List<LandscapeTileKey> _adoptedPlanBuffer = new(16);
        private readonly List<LandscapeTileKey> _recordTiles = new(16);
        private readonly List<WorldAabb> _dirtyRegions = new(32);
        private bool _adoptedReapplyPending;
        private int _lastAdoptedReapplyCount;
        private int _lastAdoptedRebakeRequests;
        private string _lastReapplyTrigger = "none";
        private static bool _adoptedReapplyLogged;

        public const float SupportedOriginToleranceM = 0.01f;
        private bool _originResolved;
        private bool _writesAllowed = true;

        /// <summary>Landscaping maps metres to tiles absolutely, so the session frame must start at XZ 0,0.</summary>
        public static bool IsSupportedOrigin(float x, float z) =>
            Math.Abs(x) <= SupportedOriginToleranceM && Math.Abs(z) <= SupportedOriginToleranceM;

        /// <summary>
        ///     Resolved once, when the stream session first exists. A non-zero origin would put a dig on a
        ///     different tile than the catalog, so every write is refused for that session - never thrown.
        /// </summary>
        private bool WritesAllowedForSession()
        {
            if (_originResolved)
                return _writesAllowed;

            // Cached reference only: this runs from Update, so it must never search the scene per frame.
            WorldTileStreamSource stream = _stream;
            if (stream == null || stream.Session.TilesPerSide <= 0)
                return true; // no frame yet; re-checked on the next pass that has one

            _originResolved = true;
            Vector2 origin = stream.Session.WorldOriginXZ;
            _writesAllowed = IsSupportedOrigin(origin.x, origin.y);
            if (!_writesAllowed)
                Debug.LogError("[LandscapingRuntime] world origin non-zero; landscaping frame assumes 0,0 " +
                               "(origin=" + origin.x + "," + origin.y + "); landscaping writes are " +
                               "disabled for this session.", this);
            return _writesAllowed;
        }

        /// <summary>Which trigger last ran: "catalog" (TileAppliedForGameplay) or "adopted".</summary>
        public string LastReapplyTrigger => _lastReapplyTrigger;

        /// <summary>Tiles the last adopted reapply pass wrote back.</summary>
        public int LastAdoptedReapplyCount => _lastAdoptedReapplyCount;

        /// <summary>
        ///     Merged region-rebake requests the last adopted reapply pass handed to the NavMesh port.
        ///     One per reapplied tile at most, never one per dug chunk.
        /// </summary>
        public int LastAdoptedRebakeRequests => _lastAdoptedRebakeRequests;

        /// <summary>
        ///     Second reapply trigger, for ADOPTED sessions. Writes back every saved record whose terrain is
        ///     standing in the scene, then releases the NavMesh deferral. Called from the one-shot Update pass,
        ///     and directly by the L3 probe so the slot exercises this path and not OnTileApplied.
        /// </summary>
        public int ReapplyAdoptedTiles()
        {
            _lastAdoptedRebakeRequests = 0;
            if (!WorldSessionGate.IsAllowed || !WritesAllowedForSession())
            {
                _lastAdoptedReapplyCount = 0;
                return 0;
            }

            EnsureInitialized();
            _lastReapplyTrigger = "adopted";
            if (_stream == null)
            {
                _stream = WorldTileStreamSourceUtility.FindBridge();
            }

            TryRegisterTileContentProvider();
            CollectAdoptedTiles();
            _adoptedPlanBuffer.Clear();
            _adoptedPlan.Build(_registry, _adoptedTiles, _adoptedPlanBuffer);
            int reapplied = ApplyAdoptedPlan();
            _lastAdoptedReapplyCount = reapplied;
            PublishTerrainResetNotice();
            if (reapplied > 0 && !_adoptedReapplyLogged)
            {
                _adoptedReapplyLogged = true;
                Debug.Log("[LandscapingRuntime] Reapplied saved deltas on " + reapplied +
                          " adopted tile(s); the catalog path never fires in this world.", this);
            }

            return reapplied;
        }

        private int ApplyAdoptedPlan()
        {
            int reapplied = 0;
            for (int i = 0; i < _adoptedPlanBuffer.Count; i++)
            {
                LandscapeTileKey key = _adoptedPlanBuffer[i];
                if (!_surfaces.TryGetTerrain(key.X, key.Z, out Terrain terrain) || terrain == null)
                {
                    continue;
                }

                TerrainTileSurface surface = _surfaces.Register(key.X, key.Z, terrain);
                _registry.OnTileApplied(key.X, key.Z, BuildFingerprint(key.X, key.Z, terrain), surface);
                surface.SyncHeightmap();
                _adoptedPlan.MarkApplied(key.X, key.Z);
                NotifyTileContentFinal(terrain);

                // Only the ADOPTED pass asks for this. The catalog path applies the record from
                // OnTileApplied BEFORE the service registers that tile, and registration already pulls
                // CopyDirtyRegions (StreamingNavMeshTileService.OnTileRegisteredForRegionRebake), so a
                // request there would bake the same patch twice.
                if (RequestTileDirtyRegionRebake(key.X, key.Z))
                {
                    _lastAdoptedRebakeRequests++;
                }

                reapplied++;
            }

            return reapplied;
        }

        /// <summary>
        ///     Asks the existing NavMesh port for one patch rebake over the tile's dirty area. The
        ///     registry's chunk boxes are merged into one union and clamped to the tile, so a tile with
        ///     many dug chunks still costs exactly one request; the list is reused, not allocated.
        /// </summary>
        private bool RequestTileDirtyRegionRebake(int tileX, int tileZ)
        {
            _dirtyRegions.Clear();
            _registry.CopyDirtyRegions(tileX, tileZ, _dirtyRegions);
            if (!LandscapeDirtyRegionUnion.TryMerge(_dirtyRegions, tileX, tileZ, out WorldAabb union) ||
                _navPort == null)
            {
                return false;
            }

            _navPort.RequestRegionRebake(union);
            return true;
        }

        /// <summary>
        ///     One active-terrain pass, plus whatever the cache already holds. The terrain under a record's
        ///     tile is registered here so TerrainSurfaceCache resolves adopted terrains too.
        /// </summary>
        private void CollectAdoptedTiles()
        {
            _adoptedTiles.Clear();
            AddRegisteredRecordTerrains();
            AddActiveTerrains();
            _surfaces.CopyTiles(_adoptedTiles);
        }

        /// <summary>
        ///     Record coord -> the terrain the catalog registered for it. This is the restore-time path and it
        ///     deliberately does not require the terrain to be ACTIVE: a dug tile the streamer switched off
        ///     still holds its saved heights, so it is ready when it comes back - and the NavMesh never sees a
        ///     not-final tile, which is what would otherwise burn its 10 s deferral.
        /// </summary>
        private void AddRegisteredRecordTerrains()
        {
            if (_stream == null)
            {
                return;
            }

            _recordTiles.Clear();
            _registry.CopyRecordTiles(_recordTiles);
            for (int i = 0; i < _recordTiles.Count; i++)
            {
                LandscapeTileKey key = _recordTiles[i];
                if (!_stream.TryGetTile(new WorldTileCoord(key.X, key.Z), out WorldTileInfo info))
                {
                    continue;
                }

                Terrain terrain = info.Terrain;
                if (terrain == null)
                {
                    continue;
                }

                _surfaces.Register(key.X, key.Z, terrain);
                _adoptedTiles.Add(key);
            }
        }

        private void AddActiveTerrains()
        {
            if (_stream == null)
            {
                return;
            }

            WorldMapSession session = _stream.Session;
            if (session.TilesPerSide <= 0)
            {
                return;
            }

            float tileSize = session.TileSizeMeters > 0f
                ? session.TileSizeMeters
                : LandscapeConstants.TileSizeMeters;
            Vector2 origin = session.WorldOriginXZ;
            Terrain[] terrains = Terrain.activeTerrains;
            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain terrain = terrains[i];
                if (terrain == null || terrain.terrainData == null)
                {
                    continue;
                }

                Vector3 position = terrain.transform.position;
                Vector3 size = terrain.terrainData.size;
                if (!session.WorldBoundsXZ.Contains(new Vector2(position.x + size.x * 0.5f,
                                                               position.z + size.z * 0.5f)))
                {
                    continue;
                }

                LandscapeTileMapping.FromTerrainOrigin(position.x, position.z, origin.x, origin.y, tileSize,
                                                      out int tileX, out int tileZ);
                if (tileX < 0 || tileZ < 0 || tileX >= session.TilesPerSide || tileZ >= session.TilesPerSide)
                {
                    continue;
                }

                _surfaces.Register(tileX, tileZ, terrain);
                _adoptedTiles.Add(new LandscapeTileKey(tileX, tileZ));
            }
        }

        private void NotifyTileContentFinal(Terrain terrain)
        {
            if (!_contentProviderRegistered || _navService == null)
            {
                return;
            }

            TerrainData data = terrain.terrainData;
            if (data == null)
            {
                return;
            }

            Vector3 position = terrain.transform.position;
            Vector3 size = data.size;
            _navService.NotifyTileContentFinal(new Rect(position.x, position.z, size.x, size.z));
        }
    }
}
