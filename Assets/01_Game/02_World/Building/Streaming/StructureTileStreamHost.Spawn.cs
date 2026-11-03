// StructureTileStreamHost.Spawn.cs
// Scope: spawn one tile's saved pieces, restore their health/gate state, and write the live state back
// before despawning. Split from the event wiring so the "what a saved piece becomes" rules stay readable.
//
// TWO NON-OBVIOUS POINTS.
//   1. Health restore uses two SetMaxHealth calls, because StructureHealth has no SetCurrentHealth: raise the
//      max to the saved value with a refill (current := saved), then set the real max without a refill. The
//      record's Hp is only written back when that restore ran, so a piece this host could not restore can
//      never overwrite good saved health with a prefab default.
//   2. The write-back MUTATES the cached StructureRecord on purpose: PlayerStructureSaveCache hands out the
//      record the save provider will later serialize, so that object is the cache entry.

using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.World.Building.Construction;
using Zombera.World.Building.Navigation;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Building.Streaming
{
    public sealed partial class StructureTileStreamHost
    {
        private void SpawnTile(WorldTileInfo tile)
        {
            var coord = tile.Coord;
            var rect = tile.WorldRectXZ;

            _recordBuffer.Clear();
            var hasRecords = PlayerStructureSaveCache.TryGetRecords(coord.X, coord.Z, _recordBuffer);
            if (!hasRecords || _recordBuffer.Count == 0)
            {
                _recordBuffer.Clear();
                // Nothing saved: the provider already answers final for this tile, so there is no deferral
                // to release and nothing to spawn.
                return;
            }

            var content = new TileContent { Coord = coord, Rect = rect };
            var root = new GameObject("PlayerStructures_" + coord.X + "_" + coord.Z);
            root.transform.SetParent(_spawnRoot != null ? _spawnRoot : transform, false);
            content.Root = root.transform;

            for (var i = 0; i < _recordBuffer.Count; i++)
                SpawnRecord(content, _recordBuffer[i]);

            _recordBuffer.Clear();

            if (content.Pieces.Count > 0)
            {
                _tiles.Add(coord, content);
            }
            else
            {
                // Every record was skipped (ghost row or missing prefab): no tile state to keep, but the
                // content IS final - otherwise a missing prefab would defer this tile on every load.
                Destroy(root);
            }

            _contentFinalTiles.Add(coord);
            NotifyTileContentFinal(rect);

            if (_logSpawns)
                Debug.Log("[StructureStream] tile " + coord + " spawned pieces=" + content.Pieces.Count, this);
        }

        private void SpawnRecord(TileContent content, StructureRecord record)
        {
            if (record == null) return;
            if (record.State == StructureState.Ghost) return;

            var structureId = record.StructureId.Value;
            if (structureId == 0L) return;
            if (_piecesById.ContainsKey(structureId)) return;

            var resolver = _prefabResolverOverride ?? _prefabResolver;
            if (resolver == null || !resolver.TryResolve(record.DefId, record.Tier, out var prefab) ||
                prefab == null)
            {
                LogMissingPrefab(record.DefId, record.Tier);
                return;
            }

            var position = TileLocalToWorld(content.Rect, record.LocalPos);
            var rotation = Quaternion.Euler(0f, record.YawDeg, 0f);
            var instance = Instantiate(prefab, position, rotation, content.Root);
            instance.name = record.DefId + "#" + structureId;
            BuildVfxHooks.EnsureSurfaceMarker(instance, record.DefId);

            var marker = instance.GetComponentInChildren<PlayerStructure>(true);
            if (marker == null) marker = instance.AddComponent<PlayerStructure>();
            marker.Configure(
                structureId,
                record.DefId,
                record.Tier,
                content.Coord.X,
                content.Coord.Z,
                record.BaseId?.Value ?? 0L);

            var piece = new SpawnedPiece
            {
                StructureId = structureId,
                Record = record,
                Root = instance,
                Marker = marker,
                Gate = StructureFootprint.IsGateDef(record.DefId)
                    ? instance.GetComponentInChildren<IStructureGateState>(true)
                    : null,
            };

            content.Pieces.Add(piece);
            _piecesById[structureId] = piece;

            RestoreHealth(piece);
            ApplyNavState(piece, record, position);
            SubscribeBreak(piece);

            // A saved site comes back with progress but its board job is memory-only and may be gone
            // (it was posted while no host existed, or a solo hold cancelled it). Re-post it now,
            // idempotently by StructureId; the resumed post keeps progress/consumed.
            if (record.State == StructureState.Site || record.State == StructureState.Building)
            {
                ConstructionWorkHost.NoteSpawnedSite(record);
            }
        }

        /// <summary>Restores saved HP without a SetCurrentHealth API and only claims the value it actually set.</summary>
        private static void RestoreHealth(SpawnedPiece piece)
        {
            if (piece.Marker == null) return;

            var health = piece.Marker.Health;
            var record = piece.Record;
            if (health == null || record == null || record.Hp <= 0.01f) return;

            var catalogueMax = record.Hp;
            if (BuildCatalog.TryGet(record.DefId, out var def) && def != null && def.SupportsTier(record.Tier))
                catalogueMax = def.MaxHpByTier[record.Tier];

            var savedHp = record.Hp;
            health.SetMaxHealth(Mathf.Max(1f, savedHp), true);
            health.SetMaxHealth(Mathf.Max(Mathf.Max(1f, savedHp), catalogueMax), false);
            piece.HpRestored = true;
        }

        private void ApplyNavState(SpawnedPiece piece, StructureRecord record, Vector3 position)
        {
            if (!PlayerStructureFixup.TryResolveFootprint(record, piece.Root, position, out var footprint))
            {
                return;
            }

            piece.Footprint = footprint;
            piece.HasFootprint = true;

            // The fixup owns the §5.4/§5.7 mechanics (site carve, complete layer-7 + rebake, passable rows)
            // and feeds the session's StructureRegistryHost on the way through.
            PlayerStructureFixup.ApplyRestored(record, piece.Root, position, footprint);

            // Load registration: a Complete record that becomes a live piece raises Placed, exactly as a build
            // completion does. Streaming OUT is not a removal, so the cache record changes nothing here.
            if (record.State == StructureState.Complete)
            {
                StructureLifecycle.RaisePlaced(record.StructureId, record.DefId);
            }
        }

        // ------------------------------------------------------------------ despawn

        private void DespawnTile(WorldTileCoord coord)
        {
            _contentFinalTiles.Remove(coord);

            if (!_tiles.TryGetValue(coord, out var content)) return;

            _tiles.Remove(coord);
            WriteBackAndRelease(content);
        }

        private void DespawnAllTiles()
        {
            if (_tiles.Count == 0)
            {
                _contentFinalTiles.Clear();
                return;
            }

            _tileBuffer.Clear();
            foreach (var coord in _tiles.Keys) _tileBuffer.Add(coord);

            for (var i = 0; i < _tileBuffer.Count; i++) DespawnTile(_tileBuffer[i]);
            _tileBuffer.Clear();
            _contentFinalTiles.Clear();
        }

        private void WriteBackAndRelease(TileContent content)
        {
            for (var i = 0; i < content.Pieces.Count; i++)
            {
                var piece = content.Pieces[i];
                _piecesById.Remove(piece.StructureId);

                UnsubscribeBreak(piece);

                // Released even when the GameObject is already gone: a lease left behind would keep a
                // pending rebake (and its retry sweep) alive for a piece that no longer exists. The release
                // also drops the registry entry - streaming out is NOT a lifecycle Removed event.
                PlayerStructureFixup.Release(piece.Record.StructureId);

                if (piece.Root == null)
                {
                    StructureBreakRules.ApplyReleasedWithoutRoot(piece.Record, piece.Killed);
                    continue;
                }

                WriteBackRecord(content, piece);
            }

            content.Pieces.Clear();
            if (content.Root != null) Destroy(content.Root.gameObject);
        }

        private void WriteBackRecord(TileContent content, SpawnedPiece piece)
        {
            var record = piece.Record;
            if (record == null) return;

            var marker = piece.Marker;
            if (marker != null && !string.IsNullOrEmpty(marker.DefId))
            {
                record.DefId = marker.DefId;
                record.Tier = marker.Tier;
            }

            if (piece.Gate != null) record.Opened = piece.Gate.IsOpen;

            if (piece.HpRestored && marker != null && marker.Health != null)
            {
                var health = marker.Health;
                record.Hp = health.IsDestroyed ? 0f : health.CurrentHealth;
                if (health.IsDestroyed) record.State = StructureState.Broken;
            }

            var position = piece.Root != null ? piece.Root.transform.position : Vector3.zero;
            record.LocalPos = new Vec3(
                position.x - content.Rect.xMin,
                position.y,
                position.z - content.Rect.yMin);

            if (_logSpawns)
                Debug.Log("[StructureStream] wrote back piece#" + piece.StructureId + " hp=" + record.Hp +
                          " state=" + record.State + " opened=" + record.Opened, this);
        }
    }
}
