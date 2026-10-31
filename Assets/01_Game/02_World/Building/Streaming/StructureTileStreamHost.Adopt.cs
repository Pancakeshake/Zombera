// StructureTileStreamHost.Adopt.cs
// Scope: take ownership of a piece another route already instantiated. The placement commit creates the site
// itself (so it can apply its carve lease through PlayerStructureFixup before the build job exists), and
// without this the stream host never learns of it: a tile reset would not despawn it, release its lease or
// write its health back, and the returning tile would spawn a second copy of the same record.
//
// THREE NON-OBVIOUS POINTS.
//   1. This is NOT a second spawn. The caller already ran PlayerStructureFixup.ApplySite, so the footprint is
//      resolved here exactly as ApplyNavState does, but ApplyRestored is deliberately not called again: it
//      would re-register the carve lease / registry entry a second time. Lifecycle is not raised either; the
//      route that instantiated the piece owns that event.
//   2. HP must write back on the next tile reset, which only happens when HpRestored is true. It is claimed
//      only when the live health really equals the record's saved HP, so a prefab default can never overwrite
//      saved health.
//   3. A tile that had no saved pieces never entered _contentFinalTiles (SpawnTile returns before its spawn
//      path when there are no records), and IsTileContentFinal reads the cache live. Adopting a record into
//      such a tile therefore has to mark it final and notify the NavMesh content provider, or every later
//      bake for that tile waits for a final signal that never comes. A tile already final is not notified again.
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.World.Building.Navigation;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Building.Streaming
{
    public sealed partial class StructureTileStreamHost
    {
        /// <summary>
        ///     Adopts an already-instantiated piece into its tile. Returns true when this call adopted it or the
        ///     id was already adopted (idempotent by StructureId); false when the piece cannot be tracked.
        /// </summary>
        public bool TryAdopt(StructureRecord record, GameObject root, WorldTileCoord coord, Rect rect)
        {
            var structureId = record != null ? record.StructureId.Value : 0L;
            var alreadyAdopted = structureId != 0L && _piecesById.ContainsKey(structureId);
            var outcome = StructureAdoptRules.Decide(record, root != null, alreadyAdopted);

            if (outcome == StructureAdoptOutcome.AlreadyAdopted) return true;
            if (outcome != StructureAdoptOutcome.Adopt) return false;
            if (rect.width <= 0f || rect.height <= 0f) return false;

            var content = GetOrCreateTileContent(coord, rect);
            root.transform.SetParent(content.Root, true);

            var marker = root.GetComponentInChildren<PlayerStructure>(true);
            if (marker == null) marker = root.AddComponent<PlayerStructure>();
            marker.Configure(
                structureId,
                record.DefId,
                record.Tier,
                coord.X,
                coord.Z,
                record.BaseId?.Value ?? 0L);

            var piece = new SpawnedPiece
            {
                StructureId = structureId,
                Record = record,
                Root = root,
                Marker = marker,
                Gate = StructureFootprint.IsGateDef(record.DefId)
                    ? root.GetComponentInChildren<IStructureGateState>(true)
                    : null,
            };

            content.Pieces.Add(piece);
            _piecesById[structureId] = piece;

            var health = marker.Health;
            piece.HpRestored = health != null &&
                               StructureAdoptRules.HpMatchesRecord(health.CurrentHealth, record.Hp);

            ResolveAdoptedFootprint(piece, record);
            SubscribeBreak(piece);
            MarkTileContentFinal(content);

            if (_logSpawns)
                Debug.Log("[StructureStream] adopted piece#" + structureId + " tile=" + coord +
                          " hpRestored=" + piece.HpRestored, this);

            return true;
        }

        private TileContent GetOrCreateTileContent(WorldTileCoord coord, Rect rect)
        {
            if (_tiles.TryGetValue(coord, out var content)) return content;

            var root = new GameObject("PlayerStructures_" + coord.X + "_" + coord.Z);
            root.transform.SetParent(_spawnRoot != null ? _spawnRoot : transform, false);
            content = new TileContent { Coord = coord, Rect = rect, Root = root.transform };
            _tiles.Add(coord, content);
            return content;
        }

        /// <summary>
        ///     ApplyNavState's rule without its ApplyRestored call: this piece's lease and registry entry were
        ///     already applied by the route that instantiated it.
        /// </summary>
        private void ResolveAdoptedFootprint(SpawnedPiece piece, StructureRecord record)
        {
            var position = piece.Root.transform.position;
            if (!PlayerStructureFixup.TryResolveFootprint(record, piece.Root, position, out var footprint)) return;

            piece.Footprint = footprint;
            piece.HasFootprint = true;
        }

        private void MarkTileContentFinal(TileContent content)
        {
            if (!_contentFinalTiles.Add(content.Coord)) return;
            NotifyTileContentFinal(content.Rect);
        }
    }
}
