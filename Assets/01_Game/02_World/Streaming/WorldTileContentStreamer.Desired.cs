// Partial scope: per-tile and per-spanning desired state with hysteresis. Builds the op queue
// (activations sorted nearest-first at enqueue time) and the one-off state dictionary.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class WorldTileContentStreamer
    {
        private void TickDesired()
        {
            EnsureStateBuilt();
            GatherFocusPoints();
            if (_focusPoints.Count == 0)
            {
                TryLogReady();
                return;
            }

            RecomputeSquaredRadii();
            _pendingActivations.Clear();
            _pendingDeactivations.Clear();
            _pendingBlocks.Clear();

            for (var entry = 0; entry < _index.TileEntryCount; entry++) EvaluateTile(entry);
            for (var entry = 0; entry < _index.SpanningEntryCount; entry++) EvaluateSpanning(entry);

            CommitPendingOps();
        }

        private void RecomputeSquaredRadii()
        {
            _contentActivateSqr = _contentActivateMeters * _contentActivateMeters;
            _contentDeactivateSqr = _contentDeactivateMeters * _contentDeactivateMeters;
            _terrainActivateSqr = _terrainActivateMeters * _terrainActivateMeters;
            _terrainDeactivateSqr = _terrainDeactivateMeters * _terrainDeactivateMeters;
        }

        /// <summary>
        ///     Builds the tracked state once: a tile is "active" when at least one of its members is
        ///     active. From then on the dictionary is the source of truth so a mixed bucket cannot flap.
        /// </summary>
        private void EnsureStateBuilt()
        {
            if (_stateBuilt) return;
            _stateBuilt = true;

            _tileStates.Clear();
            _spanningStates.Clear();
            _activeContentTiles = 0;
            _activeTerrainTiles = 0;
            _activeSpanning = 0;

            for (var entry = 0; entry < _index.TileEntryCount; entry++)
            {
                _index.CopyTerrains(entry, _terrainBuffer);
                _index.CopyContent(entry, _contentBuffer);

                var terrainActive = HasActiveMember(_terrainBuffer);
                var contentActive = HasActiveMember(_contentBuffer);
                _tileStates[_index.GetTileCoord(entry)] = new TileState(contentActive, terrainActive);

                if (contentActive) _activeContentTiles++;
                if (terrainActive) _activeTerrainTiles++;
            }

            for (var entry = 0; entry < _index.SpanningEntryCount; entry++)
            {
                var target = _index.GetSpanning(entry, out _);
                var active = target != null && target.activeSelf;
                _spanningStates[entry] = active;
                if (active) _activeSpanning++;
            }
        }

        private void EvaluateTile(int entry)
        {
            var coord = _index.GetTileCoord(entry);
            _index.CopyTerrains(entry, _terrainBuffer);
            _index.CopyContent(entry, _contentBuffer);

            if (!_tileStates.TryGetValue(coord, out var state))
                state = new TileState(HasActiveMember(_contentBuffer), HasActiveMember(_terrainBuffer));

            var distance = SqrDistanceToRect(_index.TileRect(coord));
            var wantContent = Hysteresis(state.ContentActive, distance, _contentActivateSqr, _contentDeactivateSqr);
            var wantTerrain = Hysteresis(state.TerrainActive, distance, _terrainActivateSqr, _terrainDeactivateSqr);

            // An entry with no live members cannot actually toggle; keep its tracked state unchanged.
            if (_contentBuffer.Count == 0) wantContent = state.ContentActive;
            if (_terrainBuffer.Count == 0) wantTerrain = state.TerrainActive;

            var activateContent = wantContent && !state.ContentActive;
            var activateTerrain = wantTerrain && !state.TerrainActive;
            var deactivateContent = !wantContent && state.ContentActive;
            var deactivateTerrain = !wantTerrain && state.TerrainActive;

            if (activateContent || activateTerrain)
                EnqueueActivationBlock(coord, activateContent, activateTerrain, distance);
            if (deactivateContent || deactivateTerrain)
                EnqueueDeactivation(coord, deactivateContent, deactivateTerrain);

            UpdateActiveCounters(activateContent, deactivateContent, activateTerrain, deactivateTerrain);
            _tileStates[coord] = new TileState(wantContent, wantTerrain);
        }

        private void UpdateActiveCounters(bool activateContent, bool deactivateContent, bool activateTerrain,
            bool deactivateTerrain)
        {
            if (activateContent) _activeContentTiles++;
            else if (deactivateContent) _activeContentTiles--;

            if (activateTerrain) _activeTerrainTiles++;
            else if (deactivateTerrain) _activeTerrainTiles--;
        }

        /// <summary>
        ///     Queues all members of one tile in a single distance-ordered block. Terrain ops come first so
        ///     the rebake flagged on the block's last op sees an adopted, active terrain.
        /// </summary>
        private void EnqueueActivationBlock(WorldTileCoord coord, bool activateContent, bool activateTerrain,
            float sqrDistance)
        {
            var start = _pendingActivations.Count;

            if (activateTerrain) AppendTerrainOps(coord, true);
            if (activateContent) AppendContentOps(coord, true);

            var count = _pendingActivations.Count - start;
            if (count == 0) return;

            // Terrain-only blocks need this too, otherwise their cached NavMesh is never registered.
            _pendingActivations[_pendingActivations.Count - 1] =
                _pendingActivations[_pendingActivations.Count - 1].AsRebakeAfter();

            _pendingBlocks.Add(new ActivationBlock(start, count, sqrDistance));
        }

        private void EnqueueDeactivation(WorldTileCoord coord, bool deactivateContent, bool deactivateTerrain)
        {
            if (deactivateContent) AppendContentOps(coord, false);
            if (deactivateTerrain) AppendTerrainOps(coord, false);
        }

        private int AppendContentOps(WorldTileCoord coord, bool activate)
        {
            var queue = activate ? _pendingActivations : _pendingDeactivations;
            var appended = 0;
            for (var i = 0; i < _contentBuffer.Count; i++)
            {
                var member = _contentBuffer[i];
                if (member == null) continue;
                queue.Add(new QueuedOp(member, activate, false, coord, false));
                appended++;
            }

            return appended;
        }

        private int AppendTerrainOps(WorldTileCoord coord, bool activate)
        {
            var queue = activate ? _pendingActivations : _pendingDeactivations;
            var appended = 0;
            for (var i = 0; i < _terrainBuffer.Count; i++)
            {
                var member = _terrainBuffer[i];
                if (member == null) continue;
                queue.Add(new QueuedOp(member, activate, true, coord, false));
                appended++;
            }

            return appended;
        }

        private void EvaluateSpanning(int entry)
        {
            var target = _index.GetSpanning(entry, out var bounds);
            if (target == null) return;

            _spanningStates.TryGetValue(entry, out var active);
            var distance = SqrDistanceToRect(bounds);
            var wanted = Hysteresis(active, distance, _contentActivateSqr, _contentDeactivateSqr);
            if (wanted == active) return;

            _spanningStates[entry] = wanted;
            if (wanted)
            {
                var start = _pendingActivations.Count;
                _pendingActivations.Add(new QueuedOp(target, true, false, default, false, true, entry));
                _pendingBlocks.Add(new ActivationBlock(start, 1, distance));
                _activeSpanning++;
                return;
            }

            _pendingDeactivations.Add(new QueuedOp(target, false, false, default, false, true, entry));
            _activeSpanning--;
        }

        private void CommitPendingOps()
        {
            if (_pendingActivations.Count > 0) CommitActivations();
            if (_pendingDeactivations.Count > 0) CommitDeactivations();
            TryLogReady();
        }

        private void CommitActivations()
        {
            _pendingBlocks.Sort(CompareActivationBlocks);

            if (_activationHead >= _activationQueue.Count)
            {
                _activationQueue.Clear();
                _activationHead = 0;
            }

            for (var blockIndex = 0; blockIndex < _pendingBlocks.Count; blockIndex++)
            {
                var block = _pendingBlocks[blockIndex];
                for (var i = 0; i < block.Count; i++)
                    _activationQueue.Add(_pendingActivations[block.Start + i]);
            }
        }

        private void CommitDeactivations()
        {
            if (_deactivationHead >= _deactivationQueue.Count)
            {
                _deactivationQueue.Clear();
                _deactivationHead = 0;
            }

            _deactivationQueue.AddRange(_pendingDeactivations);
        }

        private static int CompareActivationBlocksStatic(ActivationBlock left, ActivationBlock right)
        {
            return left.SqrDistance.CompareTo(right.SqrDistance);
        }

        /// <summary>Desired active flag for one hysteresis pair. No sqrt anywhere.</summary>
        private static bool Hysteresis(bool active, float sqrDistance, float activateSqr, float deactivateSqr)
        {
            if (!active) return sqrDistance < activateSqr;
            return !(sqrDistance > deactivateSqr);
        }

        private bool HasActiveMember(List<GameObject> members)
        {
            for (var i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member != null && member.activeSelf) return true;
            }

            return false;
        }

        /// <summary>Squared XZ distance from the nearest focus point to the rect (0 inside).</summary>
        private float SqrDistanceToRect(Rect rect)
        {
            var best = float.MaxValue;
            for (var i = 0; i < _focusPoints.Count; i++)
            {
                var point = _focusPoints[i];
                var dx = Mathf.Max(rect.xMin - point.x, Mathf.Max(0f, point.x - rect.xMax));
                var dz = Mathf.Max(rect.yMin - point.z, Mathf.Max(0f, point.z - rect.yMax));
                var sqr = dx * dx + dz * dz;
                if (sqr < best) best = sqr;
            }

            return best;
        }
    }
}
