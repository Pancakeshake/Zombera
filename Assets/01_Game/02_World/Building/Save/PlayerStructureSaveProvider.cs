// Per-tile player-structure save (PLAN §8.5/§8.6/§8.7): marker-only capture, legacy migration,
// and a static hand-off so the tile-stream host decides when a tile is instantiated.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.Core;
using Zombera.World;
using Zombera.World.Building;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.Systems
{
    /// <summary>
    ///     Saves every live <see cref="PlayerStructure" /> into one base64 tile-store document on
    ///     <see cref="GameSaveData.playerStructures" />. Load parses the store into
    ///     <see cref="PlayerStructureSaveCache" /> for the tile-stream host; this provider never
    ///     instantiates a piece. When the field is absent (old saves) it migrates
    ///     <c>bases[0].placedPieces</c> once, without touching the legacy list.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerStructureSaveProvider : MonoBehaviour, ISaveProvider
    {
        private const byte DefaultTier = 1;

        private readonly List<PlayerStructure> _liveStructures = new();

        /// <summary>Same slot as the legacy provider: after player state, before loot.</summary>
        public int Priority => 30;

        public void OnSave(GameSaveData saveData)
        {
            if (saveData == null) return;

            var store = BuildStore();
            if (store.Count == 0)
            {
                saveData.playerStructures = string.Empty;
                return;
            }

            saveData.playerStructures = Convert.ToBase64String(store.Serialize());
            Debug.Log(
                "[PlayerStructureSaveProvider] Saved " + CountRecords(store) + " structure(s) across " +
                store.Count + " tile(s).",
                this);
        }

        public void OnLoad(GameSaveData saveData)
        {
            if (saveData == null) return;

            PlayerStructureSaveCache.Clear();

            if (!string.IsNullOrEmpty(saveData.playerStructures) && TryLoadStore(saveData.playerStructures))
            {
                return;
            }

            MigrateLegacyPieces(saveData);
        }

        // ---------------------------------------------------------------- save

        private StructureTileStore BuildStore()
        {
            var worldSeed = ResolveWorldSeed();
            var store = PlayerStructureSaveCache.CreateSnapshotStore();
            RemoveForeignSeedTiles(store, worldSeed);

            if (PlayerStructureSelection.SelectPlayerStructures(_liveStructures) == 0) return store;

            TryGetMapGeometry(out var mapOrigin, out var tileSize);
            var liveStore = new StructureTileStore();
            for (var i = 0; i < _liveStructures.Count; i++)
            {
                var structure = _liveStructures[i];
                var live = BuildLiveRecord(structure, mapOrigin, tileSize);
                if (live == null) continue;

                // The snapshot (`store`) is where the cached job state lives; the live store only
                // receives the merged record. Passing `liveStore` here was the B3b bug.
                StructureTileStoreMerge.AddLiveRecord(
                    store, liveStore, structure.TileX, structure.TileZ, worldSeed, live);
            }

            MergeLiveTiles(store, liveStore);
            return store;
        }

        private static void RemoveForeignSeedTiles(StructureTileStore store, int worldSeed)
        {
            if (store.Count == 0) return;

            var tiles = store.GetTiles();
            for (var i = 0; i < tiles.Length; i++)
            {
                if (tiles[i].WorldSeed != worldSeed) store.Remove(tiles[i].TileX, tiles[i].TileZ);
            }
        }

        private static void MergeLiveTiles(StructureTileStore store, StructureTileStore liveStore) =>
            StructureTileStoreMerge.MergeLiveStructures(store, liveStore);

        private static StructureRecord BuildLiveRecord(
            PlayerStructure structure,
            Vector2 mapOrigin,
            float tileSize)
        {
            if (structure == null) return null;

            var defId = ResolveDefId(structure);
            if (string.IsNullOrEmpty(defId)) return null;

            GetTileOrigin(structure.TileX, structure.TileZ, mapOrigin, tileSize, out var tileOrigin);
            var position = structure.transform.position;
            var tier = structure.Tier is < 1 or > 4 ? DefaultTier : structure.Tier;

            var record = new StructureRecord(
                new StructureId(structure.StructureId),
                defId,
                tier,
                new Vec3(position.x - tileOrigin.x, position.y, position.z - tileOrigin.y),
                structure.transform.eulerAngles.y,
                ResolveHp(structure),
                StructureState.Complete,
                1f,
                true,
                Array.Empty<ItemCost>(),
                null,
                null,
                structure.ToBaseId(),
                false);

            // The live marker only supplies identity/pose/health. StructureTileStoreMerge.AddLiveRecord
            // looks the SNAPSHOT up and carries the cached job state (a half-built Site stays a Site,
            // a Broken piece stays Broken) before this record reaches the live store.
            return record;
        }

        private static string ResolveDefId(PlayerStructure structure)
        {
            if (!string.IsNullOrEmpty(structure.DefId)) return structure.DefId;
            return CleanPrefabName(structure.gameObject.name);
        }

        private static float ResolveHp(PlayerStructure structure)
        {
            var health = structure.Health;
            return health != null ? health.CurrentHealth : 100f;
        }

        // ---------------------------------------------------------------- load

        private bool TryLoadStore(string payload)
        {
            try
            {
                var bytes = Convert.FromBase64String(payload);
                var store = StructureTileStore.Deserialize(bytes);
                if (!IsWorldSeedCompatible(store))
                {
                    Debug.LogWarning(
                        "[PlayerStructureSaveProvider] Ignoring playerStructures from another world seed.",
                        this);
                    return true;
                }

                PlayerStructureSaveCache.SetStore(store);
                Debug.Log(
                    "[PlayerStructureSaveProvider] Loaded " + CountRecords(store) + " structure(s) across " +
                    store.Count + " tile(s) into the stream cache.",
                    this);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[PlayerStructureSaveProvider] Ignoring unreadable playerStructures: " + ex.Message, this);
                return false;
            }
        }

        private static bool IsWorldSeedCompatible(StructureTileStore store)
        {
            if (store.Count == 0) return true;
            if (!ProceduralWorldSession.IsActive || ProceduralWorldSession.WorldSeed == 0) return true;

            var tiles = store.GetTiles();
            for (var i = 0; i < tiles.Length; i++)
            {
                if (tiles[i].WorldSeed != ProceduralWorldSession.WorldSeed) return false;
            }

            return true;
        }

        private void MigrateLegacyPieces(GameSaveData saveData)
        {
            if (saveData.bases == null || saveData.bases.Count == 0) return;

            var baseData = saveData.bases[0];
            var pieces = baseData?.placedPieces;
            if (pieces == null || pieces.Count == 0) return;

            TryGetMapGeometry(out var mapOrigin, out var tileSize);
            var worldSeed = ResolveWorldSeed();
            var store = new StructureTileStore();
            var allocator = new StructureIdAllocator();
            var legacyBaseId = ParseLegacyBaseId(baseData.baseId);
            var migrated = 0;
            var skipped = 0;

            for (var i = 0; i < pieces.Count; i++)
            {
                if (AddLegacyPiece(store, pieces[i], mapOrigin, tileSize, worldSeed, allocator, legacyBaseId))
                {
                    migrated++;
                }
                else
                {
                    skipped++;
                }
            }

            if (store.Count == 0) return;

            PlayerStructureSaveCache.SetStore(store);
            Debug.Log(
                "[PlayerStructureSaveProvider] Migrated " + migrated + " legacy placed piece(s) into " +
                store.Count + " tile(s)" + (skipped > 0 ? "; skipped " + skipped : string.Empty) + ".",
                this);
        }

        private static bool AddLegacyPiece(
            StructureTileStore store,
            PlacedPieceSaveData piece,
            Vector2 mapOrigin,
            float tileSize,
            int worldSeed,
            StructureIdAllocator allocator,
            long baseId)
        {
            if (piece == null) return false;

            var defId = ResolveLegacyDefId(CleanPrefabName(piece.prefabName));
            if (string.IsNullOrEmpty(defId)) return false;

            var tileX = Mathf.FloorToInt((piece.position.x - mapOrigin.x) / tileSize);
            var tileZ = Mathf.FloorToInt((piece.position.z - mapOrigin.y) / tileSize);
            var tileOriginX = mapOrigin.x + tileX * tileSize;
            var tileOriginZ = mapOrigin.y + tileZ * tileSize;
            var hp = piece.health > 0f ? piece.health : 100f;

            BaseId? ownerBase = null;
            if (baseId > 0L) ownerBase = new BaseId(baseId);

            var record = new StructureRecord(
                allocator.Next(),
                defId,
                DefaultTier,
                new Vec3(piece.position.x - tileOriginX, piece.position.y, piece.position.z - tileOriginZ),
                piece.rotation.eulerAngles.y,
                hp,
                StructureState.Complete,
                1f,
                true,
                Array.Empty<ItemCost>(),
                null,
                null,
                ownerBase,
                false);

            store.GetOrAdd(tileX, tileZ, worldSeed).Structures.Add(record);
            return true;
        }

        private static string ResolveLegacyDefId(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return null;

            var registries = Resources.FindObjectsOfTypeAll<BuildingSaveRegistry>();
            for (var i = 0; i < registries.Length; i++)
            {
                var registry = registries[i];
                if (registry == null) continue;

                var prefab = registry.GetPiecePrefab(prefabName);
                if (prefab != null) return prefab.name;
            }

            // No registry in this scene: the legacy prefab name is the best id we have.
            return prefabName;
        }

        private static long ParseLegacyBaseId(string baseId)
        {
            return long.TryParse(baseId, out var parsed) && parsed > 0L ? parsed : 0L;
        }

        // ---------------------------------------------------------------- shared

        private static int CountRecords(StructureTileStore store)
        {
            var total = 0;
            var tiles = store.GetTiles();
            for (var i = 0; i < tiles.Length; i++)
            {
                total += tiles[i].Structures.Count;
            }

            return total;
        }

        private static int ResolveWorldSeed()
        {
            if (ProceduralWorldSession.IsActive && ProceduralWorldSession.WorldSeed != 0)
            {
                return ProceduralWorldSession.WorldSeed;
            }

            return WorldSeedFallback.RegisteredSeed;
        }

        /// <summary>
        ///     World-space origin of the tile grid and its size. Returns false when the finite session is
        ///     not running (editor tests, a menu scene); callers still get the canonical 1000 m fallback.
        /// </summary>
        private static bool TryGetMapGeometry(out Vector2 mapOrigin, out float tileSize)
        {
            var bridge = WorldTileStreamSourceUtility.FindBridge();
            if (bridge != null)
            {
                var session = bridge.Session;
                if (session.TileSizeMeters > 0f)
                {
                    mapOrigin = session.WorldOriginXZ;
                    tileSize = session.TileSizeMeters;
                    return true;
                }
            }

            tileSize = WorldMapSizeSettings.TileSizeMeters;
            if (ProceduralWorldSession.IsActive)
            {
                mapOrigin = new Vector2(
                    ProceduralWorldSession.OriginTileX * tileSize,
                    ProceduralWorldSession.OriginTileZ * tileSize);
                return true;
            }

            mapOrigin = Vector2.zero;
            return false;
        }

        private static void GetTileOrigin(
            int tileX,
            int tileZ,
            Vector2 mapOrigin,
            float tileSize,
            out Vector2 tileOrigin)
        {
            tileOrigin = new Vector2(
                mapOrigin.x + tileX * tileSize,
                mapOrigin.y + tileZ * tileSize);
        }

        private static string CleanPrefabName(string rawName)
        {
            return (rawName ?? string.Empty).Replace("(Clone)", string.Empty).Trim();
        }
    }
}
