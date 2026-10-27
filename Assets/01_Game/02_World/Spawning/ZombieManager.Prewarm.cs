#region

using UnityEngine;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     ZombieManager pool prewarming. Both the loading-screen step and the deferred runtime step are
    ///     bounded and stepped; while the outbreak is gated they report done without latching either step
    ///     complete, and the gate-open hook queues the runtime step once spawning is allowed.
    /// </summary>
    public sealed partial class ZombieManager
    {
        private bool _outbreakOpenPrewarmHandled;

        public bool TryRunLoadingScreenPrewarmStep()
        {
            // Gated: report DONE (true) so the loading-screen and runtime prewarm loops exit instead of
            // spinning until their frame/time budget runs out. The one-way latch is deliberately NOT set:
            // the gate can open later in the session, and EnsureRuntimePrewarmAfterOutbreakOpens queues
            // the same bounded prewarm then.
            if (!OutbreakGate.AllowsSpawning)
            {
                OutbreakGate.LogResolvedStateOnce(this);
                return true;
            }

            if (!preloadSpawnerPoolDuringLoadingScreen || loadingScreenPrewarmTargetCount <= 0) return true;

            var runtimeSpawner = GetRuntimeZombieSpawner();

            if (_loadingScreenPrewarmComplete) return true;
            if (runtimeSpawner == null) return true;

            // Warm the pool to the size the RUNTIME prewarm is going to ask for anyway, not just to the smaller
            // loading-screen number. Filling to loadingScreenPrewarmTargetCount here and topping up during play
            // is what put the remainder of the pool - 28 zombie Instantiate calls, 6.6 MB, about 80% of ALL
            // allocation in the first seconds after joining - into gameplay. Nothing about that work is
            // gameplay-specific; it is pure warming, and this coroutine already runs it under a per-frame
            // millisecond budget (loadingScreenPrewarmBudgetMs) for up to 600 frames behind the loading overlay.
            // Once the pool reaches the runtime target, the deferred runtime prewarm finds its target already
            // met and becomes a no-op.
            var target = prewarmRuntimeSpawnerPool
                ? Mathf.Max(0, Mathf.Max(loadingScreenPrewarmTargetCount, runtimeSpawnerPrewarmCount))
                : Mathf.Max(0, loadingScreenPrewarmTargetCount);

            var perStep = Mathf.Clamp(loadingScreenPrewarmPerStep, 1, 32);
            _loadingScreenPrewarmComplete = runtimeSpawner.PrewarmPoolStep(target, perStep);
            return _loadingScreenPrewarmComplete;
        }

        /// <summary>
        ///     Called from the ambient tick: the first time the gate reads open in a session, log the transition
        ///     and queue the bounded runtime prewarm that the gated loading-screen step skipped.
        /// </summary>
        private void EnsureRuntimePrewarmAfterOutbreakOpens()
        {
            if (_outbreakOpenPrewarmHandled) return;
            if (!IsInitialized) return;
            if (!OutbreakGate.AllowsSpawning) return;

            // Every gated call site only logs while blocked; this is the open half of the transition.
            OutbreakGate.LogResolvedStateOnce(this);

            if (!prewarmRuntimeSpawnerPool || runtimeSpawnerPrewarmCount <= 0 || _runtimeSpawnerPrewarmed)
            {
                _outbreakOpenPrewarmHandled = true;
                return;
            }

            if (!CanQueueRuntimePrewarm()) return;

            _outbreakOpenPrewarmHandled = true;
            QueueRuntimeSpawnerPrewarmIfNeeded(ResolveZombieSpawnerDependency());
        }
    }
}
