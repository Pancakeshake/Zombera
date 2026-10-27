// Partial scope: the per-frame op drain under a Stopwatch budget, terrain adoption after an actual
// SetActive(true), and the one-shot NavMesh rebake hook when a tile's content activation completes.
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder.LiveEdit;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class WorldTileContentStreamer
    {
        private void DrainOps()
        {
            _frameOpMs = 0f;

            if (IsDrained())
            {
                ResetDrainQueues();
                TryLogReady();
                SweepOnDrainFinished(_frameOpMs);
                return;
            }

            RunDrainLoop();
            if (!IsDrained())
            {
                SweepOnDrainFinished(_frameOpMs);
                return;
            }

            ResetDrainQueues();
            TryLogReady();
            SweepOnDrainFinished(_frameOpMs);
        }

        /// <summary>LoadingWorld gets the large budget; Playing uses settle-then-steady budgets.</summary>
        private float ResolveDrainBudgetMs()
        {
            if (_gateState == GameState.LoadingWorld)
                return Mathf.Max(0.05f, _loadingFrameBudgetMs);
            return Mathf.Max(0.05f, _readyLogged ? _frameBudgetMs : _settleFrameBudgetMs);
        }

        private void RunDrainLoop()
        {
            _drainWatch.Restart();
            var budgetMs = ResolveDrainBudgetMs();
            var done = 0;

            // Always at least one op, even when the budget is already blown on entry.
            while (done == 0 || _drainWatch.Elapsed.TotalMilliseconds < budgetMs)
            {
                if (!TryTakeOp(out var op)) break;
                ApplyOp(op);
                done++;
            }

            var totalMs = (float)_drainWatch.Elapsed.TotalMilliseconds;
            if (totalMs > _burstLogMs)
                Debug.Log(LogPrefix + "burst ops=" + done +
                          " totalMs=" + totalMs.ToString("F2") +
                          " maxOpMs=" + _maxOpMs.ToString("F2"));
        }

        private bool IsDrained()
        {
            return _activationHead >= _activationQueue.Count && _deactivationHead >= _deactivationQueue.Count;
        }

        private void ResetDrainQueues()
        {
            if (_activationQueue.Count > 0)
            {
                _activationQueue.Clear();
                _activationHead = 0;
            }

            if (_deactivationQueue.Count > 0)
            {
                _deactivationQueue.Clear();
                _deactivationHead = 0;
            }
        }

        /// <summary>Activations first, then deactivations, each queue consumed by head index.</summary>
        private bool TryTakeOp(out QueuedOp op)
        {
            if (_activationHead < _activationQueue.Count)
            {
                op = _activationQueue[_activationHead++];
                return true;
            }

            if (_deactivationHead < _deactivationQueue.Count)
            {
                op = _deactivationQueue[_deactivationHead++];
                return true;
            }

            op = default;
            return false;
        }

        /// <summary>
        ///     True when a newer tick has already flipped this target's tracked desired state, so applying the
        ///     op would fight the latest decision. A skipped activation requests no rebake.
        /// </summary>
        private bool IsStale(in QueuedOp op)
        {
            if (op.IsSpanning)
            {
                return !_spanningStates.TryGetValue(op.SpanningEntry, out var spanningActive) ||
                       spanningActive != op.Activate;
            }

            if (!_tileStates.TryGetValue(op.Coord, out var state)) return true;
            var desired = op.IsTerrain ? state.TerrainActive : state.ContentActive;
            return op.Activate != desired;
        }

        private void ApplyOp(in QueuedOp op)
        {
            if (IsStale(op))
            {
                _staleOpsSkipped++;
                return;
            }

            var target = op.Target;
            if (target == null)
            {
                if (op.RebakeAfter) RequestRebake(op.Coord);
                return;
            }

            var changed = target.activeSelf != op.Activate;
            if (changed)
            {
                _opWatch.Restart();
                target.SetActive(op.Activate);
                RecordAppliedOp(op.Activate, (float)_opWatch.Elapsed.TotalMilliseconds);
            }

            if (!op.Activate) return;

            if (op.IsTerrain && changed) AdoptTerrainIfNeeded(op.Coord, target);
            if (op.RebakeAfter) RequestRebake(op.Coord);
        }

        private void RecordAppliedOp(bool activate, float elapsedMs)
        {
            _frameOpMs += elapsedMs;
            if (elapsedMs > _maxOpMs) _maxOpMs = elapsedMs;
            SweepRecordOpMs(elapsedMs);

            _opsDone++;
            if (activate)
            {
                _activations++;
                SweepRecordActivation();
                return;
            }

            _deactivations++;
            SweepRecordDeactivation();
        }

        /// <summary>
        ///     A terrain that just became active is registered with the catalog one legal transition at a
        ///     time, to TerrainReady only - the same level RuntimeSession adopts standing terrains to, so
        ///     this does not trigger a road rebuild / TileAppliedForGameplay storm.
        /// </summary>
        private void AdoptTerrainIfNeeded(WorldTileCoord coord, GameObject target)
        {
            if (_catalog == null) return;
            if (_catalog.TryGetTile(coord, out var info) && info.Terrain != null) return;

            var terrain = target.GetComponent<Terrain>();
            if (terrain == null) return;

            TerrainAdoption.AdoptOne(_catalog, coord, terrain, WorldTileState.TerrainReady, out _);
        }

        /// <summary>
        ///     The pipeline bakes NavMesh with every tile active (blockers included) and caches it, so
        ///     activation only needs to make sure that cached data is registered for the tile. A cached tile
        ///     is never removed and rebuilt under standing agents. Deactivation deliberately requests
        ///     nothing: the cached NavMesh stays available; the next bake replaces it.
        /// </summary>
        private void RequestRebake(WorldTileCoord coord)
        {
            if (_navMeshService == null) return;
            if (!_navMeshService.EnsureTileNavMesh(coord)) return;
            _rebakesRequested++;
            SweepRecordRebake();
        }

        /// <summary>
        ///     The first settled moment is the session's once-only ready marker: it replaces the old
        ///     'settled' line and is what the play-test harness gates its measurements on.
        /// </summary>
        private void TryLogReady()
        {
            if (_readyLogged || !_tickRan || _index == null || !IsDrained()) return;
            if (_focusPoints.Count == 0) return;
            _readyLogged = true;
            _readyAtUnscaled = Time.unscaledTime;

            Debug.Log(LogPrefix + "ready state=" + _gateState +
                      " contentTiles=" + _activeContentTiles + "/" + _index.TileEntryCount +
                      " terrains=" + _activeTerrainTiles + "/" + _index.TileEntryCount +
                      " ops=" + _opsDone +
                      " activations=" + _activations +
                      " deactivations=" + _deactivations +
                      " maxOpMs=" + _maxOpMs.ToString("F2") +
                      " elapsedMs=" + _sessionWatch.Elapsed.TotalMilliseconds.ToString("F1"));
        }
    }
}
