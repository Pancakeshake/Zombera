#region

using System.Collections;
using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.AI;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Data;
using Zombera.Debugging;
using Zombera.World;
using Random = UnityEngine.Random;

#endregion

namespace Zombera.Systems
{
    public sealed partial class ZombieManager
    {
        private bool _hordeManagerLookupFailed;
        private float _nextHordeManagerLookupTime;

        private void EnsureRuntimeDependenciesResolved()
        {
            var runtimeSpawner = ResolveZombieSpawnerDependency();
            QueueRuntimeSpawnerPrewarmIfNeeded(runtimeSpawner);
            ResolveHordeManagerDependency();
        }

        private ZombieSpawner GetRuntimeZombieSpawner()
        {
            EnsureRuntimeDependenciesResolved();
            return zombieSpawner;
        }

        private ZombieHordeManager GetRuntimeHordeManager()
        {
            EnsureRuntimeDependenciesResolved();
            return hordeManager;
        }

        private ZombieSpawner ResolveZombieSpawnerDependency()
        {
            if (zombieSpawner != null)
                return zombieSpawner;

            // A scene-wide scan over a 2 GB world scene. It only runs while the field is unset, but that is
            // exactly the state a runtime-created spawner starts in, so it is worth its own attribution.
            using (PerfTrace.Measure("Zombie: resolve spawner dependency", this, log: false))
            {
                zombieSpawner = FindFirstObjectByType<ZombieSpawner>();
                if (zombieSpawner == null && autoCreateSpawnerWhenMissing)
                {
                    var runtimeSpawner = new GameObject("RuntimeZombieSpawner");
                    runtimeSpawner.transform.SetParent(transform, false);
                    zombieSpawner = runtimeSpawner.AddComponent<ZombieSpawner>();
                }
            }

            return zombieSpawner;
        }

        private void QueueRuntimeSpawnerPrewarmIfNeeded(ZombieSpawner resolvedSpawner)
        {
            if (resolvedSpawner == null)
                return;

            if (defaultZombiePrefab != null)
                resolvedSpawner.SetZombiePrefab(defaultZombiePrefab);

            // Starting the coroutine while gated would only exit immediately; the gate-open hook
            // (EnsureRuntimePrewarmAfterOutbreakOpens) queues it once spawning is allowed.
            if (!OutbreakGate.AllowsSpawning) return;

            if (!prewarmRuntimeSpawnerPool || _runtimeSpawnerPrewarmed || _runtimeSpawnerPrewarmQueued ||
                runtimeSpawnerPrewarmCount <= 0 || !CanQueueRuntimePrewarm())
                return;

            _runtimeSpawnerPrewarmQueued = true;
            StartCoroutine(PrewarmZombieSpawnerPoolDeferred());
        }

        private void ResolveHordeManagerDependency()
        {
            if (hordeManager != null) return;

            // NEGATIVE CACHE. The field stays null when no ZombieHordeManager exists, so this scan used to run
            // on EVERY GetRuntimeZombieSpawner / GetRuntimeHordeManager call - 53-80 ms across the ~2 GB scene.
            // A null result is remembered until the retry deadline; an assigned reference returns above at once,
            // and a manager created later is picked up by the next retry. Scoped around the scan itself.
            if (_hordeManagerLookupFailed && Time.unscaledTime < _nextHordeManagerLookupTime) return;

            using (PerfTrace.Measure("Zombie: resolve horde dependency", this, log: false))
            {
                hordeManager = FindFirstObjectByType<ZombieHordeManager>();
            }

            if (hordeManager != null)
            {
                _hordeManagerLookupFailed = false;
                return;
            }

            _hordeManagerLookupFailed = true;
            _nextHordeManagerLookupTime = Time.unscaledTime + Mathf.Max(0f, hordeManagerRetrySeconds);
        }

        /// <summary>
        ///     Drops the failed-lookup deadline so a new session scans immediately instead of inheriting the
        ///     previous session's negative cache.
        /// </summary>
        private void ResetRuntimeDependencyLookupRetry()
        {
            _hordeManagerLookupFailed = false;
            _nextHordeManagerLookupTime = 0f;
        }

        private IEnumerator PrewarmZombieSpawnerPoolDeferred()
        {
            // A gated PrewarmPoolStep reports done (so no loop spins), but that "done" must not become the
            // one-way _runtimeSpawnerPrewarmed latch: the gate opens later and this coroutine is requeued then.
            if (!OutbreakGate.AllowsSpawning)
            {
                _runtimeSpawnerPrewarmQueued = false;
                yield break;
            }

            if (zombieSpawner == null)
            {
                _runtimeSpawnerPrewarmQueued = false;
                yield break;
            }

            var target = Mathf.Max(0, runtimeSpawnerPrewarmCount);
            if (target <= 0)
            {
                _runtimeSpawnerPrewarmed = true;
                _runtimeSpawnerPrewarmQueued = false;
                yield break;
            }

            var perFrame = Mathf.Clamp(runtimeSpawnerPrewarmPerFrame, 1, 64);
            var prewarmTarget = ResolvePoolPrewarmTarget();

            while (!_runtimeSpawnerPrewarmed)
            {
                if (ShouldStopPrewarmLoop()) break;

                // The gate can also close mid-warmup when a save restores an earlier day.
                if (!OutbreakGate.AllowsSpawning) break;

                _runtimeSpawnerPrewarmed = TryRunRuntimePrewarmStep(prewarmTarget, perFrame);
                if (_runtimeSpawnerPrewarmed) break;

                yield return null;
            }

            if (_runtimeSpawnerPrewarmed && zombieSpawner != null) LogWavePrewarmOnce(zombieSpawner);

            _runtimeSpawnerPrewarmQueued = false;
        }

        private bool ShouldStopPrewarmLoop()
        {
            return !IsInitialized || zombieSpawner == null;
        }

        private bool CanQueueRuntimePrewarm()
        {
            if (!IsInitialized) return false;

            if (Time.time - _initializationTime < Mathf.Max(0f, runtimeSpawnerPrewarmStartDelaySeconds))
                return false;

            if (!prewarmOnlyDuringGameplayState) return true;

            if (GameManager.Instance is not { CurrentState: var state }) return true;

            return state is GameState.Playing or GameState.Paused;
        }
    }
}
