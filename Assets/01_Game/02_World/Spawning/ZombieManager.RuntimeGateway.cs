#region

using System.Collections;
using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.AI;
using Zombera.AI;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Data;
using Zombera.Debugging;
using Zombera.World;
using Random = UnityEngine.Random;
using ZombieCap = Zombera.World.Population.ZombieCap;

#endregion

namespace Zombera.Systems
{
    public sealed partial class ZombieManager
    {
        private DeathTurnService _deathTurnService;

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

        /// <summary>O5: how many of <paramref name="wanted"/> new bodies another route (region top-ups) may add now.
        /// It shares this manager's budget and the 260 cap, so no route fills a budget of its own.</summary>
        public int GrantSpawns(int wanted) => ZombieCap.Grant(ActiveZombieCount, wanted, ResolveCurrentZombieBudget());

        private ZombieHordeManager GetRuntimeHordeManager()
        {
            EnsureRuntimeDependenciesResolved();
            return hordeManager;
        }

        private ZombieSpawner ResolveZombieSpawnerDependency()
        {
            if (zombieSpawner != null)
            {
                ForwardUmaBodyCatalog(zombieSpawner);
                EnsureDeathTurnService(zombieSpawner);
                return zombieSpawner;
            }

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

            ForwardUmaBodyCatalog(zombieSpawner);
            EnsureDeathTurnService(zombieSpawner);

            return zombieSpawner;
        }

        /// <summary>
        ///     Hands this manager's UMA catalogue to the spawner it resolved or auto-created. An auto-created
        ///     spawner has no serialized catalogue, which is the one path that would otherwise stay on retopo.
        ///     The spawner owns the rule (its own serialized catalogue wins) and treats a repeat as a no-op.
        /// </summary>
        private void ForwardUmaBodyCatalog(ZombieSpawner spawner)
        {
            if (spawner == null || _umaBodyCatalog == null) return;

            // A catalogue that lands after the loading-screen plan was built must re-plan the prewarm.
            if (spawner.SetUmaBodyCatalog(_umaBodyCatalog) && _wavePrewarmPlanBuilt) ResetWavePrewarmPlan();
        }

        /// <summary>
        ///     Ensures the death-to-turn service exists without a prefab edit. Idempotent: an existing
        ///     component is reused, and the resolved spawner is (re)wired on every resolve so a turned
        ///     zombie spawns through the same body catalogue as the ambient waves.
        /// </summary>
        private void EnsureDeathTurnService(ZombieSpawner spawner)
        {
            if (spawner == null) return;

            if (_deathTurnService == null) _deathTurnService = GetComponent<DeathTurnService>();

            if (_deathTurnService == null)
            {
                _deathTurnService = gameObject.AddComponent<DeathTurnService>();
                Debug.Log("[ZombieManager] Added DeathTurnService at runtime; wired to the resolved " +
                          "ZombieSpawner.", this);
            }

            _deathTurnService.SetSpawner(spawner);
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

            // ZombieHordeManager registers itself in OnEnable, so no scene scan runs for it.
            hordeManager = ZombieHordeManager.Active;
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
