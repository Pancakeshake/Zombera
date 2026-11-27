// ChunkLoader - second streaming focus (free camera) without changing the no-focus path.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class ChunkLoader
    {
        private Vector2Int _requiredChunkSortCenterSecondary;
        private System.Comparison<Vector2Int> _compareToNearest;

        private void FillAndAppendRequiredChunks(
            HashSet<Vector2Int> required,
            Vector2Int playerChunk,
            Vector2Int? secondaryChunk,
            WorldTileStreamSource bridge)
        {
            FillRequiredChunkCoordinates(required, playerChunk);
            if (secondaryChunk.HasValue)
                AddRequiredChunkCoordinates(required, secondaryChunk.Value);

            if (bridge == null) return;

            bridge.AppendChunksCoveringTilesAtOrAbove(
                WorldTileState.TerrainReady,
                required,
                chunkSize,
                mapMagicGameplayChunkMargin,
                playerChunk,
                Mathf.Max(0, maxMapMagicChunkDistanceFromPlayer));

            if (!secondaryChunk.HasValue) return;

            bridge.AppendChunksCoveringTilesAtOrAbove(
                WorldTileState.TerrainReady,
                required,
                chunkSize,
                mapMagicGameplayChunkMargin,
                secondaryChunk.Value,
                Mathf.Max(0, maxMapMagicChunkDistanceFromPlayer));
        }

        private Vector2Int? ResolveSecondaryChunk(Vector3? focus, Vector2Int playerChunk)
        {
            if (!focus.HasValue) return null;

            var chunk = WorldToChunk(focus.Value);
            return chunk == playerChunk ? (Vector2Int?)null : chunk;
        }

        private void AddRequiredChunkCoordinates(HashSet<Vector2Int> required, Vector2Int center)
        {
            for (var x = -loadRadiusInChunks; x <= loadRadiusInChunks; x++)
            {
                for (var y = -loadRadiusInChunks; y <= loadRadiusInChunks; y++)
                    required.Add(new Vector2Int(center.x + x, center.y + y));
            }
        }

        private int TrimRequiredChunksByDistanceToEither(
            HashSet<Vector2Int> required,
            Vector2Int playerChunk,
            Vector2Int secondaryChunk,
            int distanceClamp)
        {
            _requiredChunkTrimBuffer.Clear();

            foreach (var coord in required)
            {
                if (OutsideDistanceClamp(coord, playerChunk, distanceClamp) &&
                    OutsideDistanceClamp(coord, secondaryChunk, distanceClamp))
                    _requiredChunkTrimBuffer.Add(coord);
            }

            foreach (var coord in _requiredChunkTrimBuffer)
                required.Remove(coord);

            return _requiredChunkTrimBuffer.Count;
        }

        private int TrimRequiredChunksByCapToNearest(
            HashSet<Vector2Int> required,
            Vector2Int playerChunk,
            Vector2Int secondaryChunk,
            int requiredSetCap)
        {
            _requiredChunkTrimBuffer.Clear();
            foreach (var coord in required) _requiredChunkTrimBuffer.Add(coord);

            _requiredChunkSortCenter = playerChunk;
            _requiredChunkSortCenterSecondary = secondaryChunk;
            _compareToNearest ??= CompareRequiredChunkDistanceToNearest; // cached: a method group allocates a delegate per call
            _requiredChunkTrimBuffer.Sort(_compareToNearest);

            var removedCount = 0;
            for (var i = requiredSetCap; i < _requiredChunkTrimBuffer.Count; i++)
            {
                required.Remove(_requiredChunkTrimBuffer[i]);
                removedCount++;
            }

            return removedCount;
        }

        private int CompareRequiredChunkDistanceToNearest(Vector2Int a, Vector2Int b)
        {
            var aDistanceSq = NearestChunkDistanceSq(a);
            var bDistanceSq = NearestChunkDistanceSq(b);
            if (aDistanceSq != bDistanceSq) return aDistanceSq.CompareTo(bDistanceSq);

            if (a.x != b.x) return a.x.CompareTo(b.x);
            return a.y.CompareTo(b.y);
        }

        private int NearestChunkDistanceSq(Vector2Int coord)
        {
            var playerDistanceSq = ChunkDistanceSq(coord, _requiredChunkSortCenter);
            var secondaryDistanceSq = ChunkDistanceSq(coord, _requiredChunkSortCenterSecondary);
            return Mathf.Min(playerDistanceSq, secondaryDistanceSq);
        }

        private static int ChunkDistanceSq(Vector2Int coord, Vector2Int center)
        {
            var dx = coord.x - center.x;
            var dz = coord.y - center.y;
            return dx * dx + dz * dz;
        }

        private static bool OutsideDistanceClamp(Vector2Int coord, Vector2Int center, int distanceClamp)
        {
            var dx = Mathf.Abs(coord.x - center.x);
            var dz = Mathf.Abs(coord.y - center.y);
            return dx > distanceClamp || dz > distanceClamp;
        }
    }
}
