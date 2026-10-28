#region

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.AI;
using Zombera.Data;
using Zombera.Debugging.DebugLogging;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     Loading-screen wave-pool warming and the per-session diagnostic for it.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. Only the spawner's default prefab was prewarmed, so a wave that resolved through
    ///     <see cref="ResolveAmbientZombieType" /> to a type with its own authored prefab started from an empty
    ///     pool and Instantiated every zombie - measured as ~300 ms hitches on wave frames. The ambient roll draws
    ///     from the weighted type list, and every one of those types resolves to a different prefab, so the split
    ///     is computed from the same weights the roll uses (plus the fallback ambient type and the default).
    ///
    ///     The step is still one budgeted iteration per call, driven by the existing loading coroutine, so no
    ///     Instantiate cost moves into gameplay.
    /// </remarks>
    public sealed partial class ZombieManager
    {
        /// <summary>The resolved runtime spawner, or null when none is wired and auto-create is off.</summary>
        public ZombieSpawner RuntimeSpawner => GetRuntimeZombieSpawner();

        private readonly List<ZombieController> _wavePrewarmPrefabBuffer = new();
        private readonly List<float> _wavePrewarmWeightBuffer = new();
        private readonly List<ZombieController> _wavePrewarmUmaBuffer = new();

        private ZombieController[] _wavePrewarmPrefabs;
        private int[] _wavePrewarmTargets;
        private int _wavePrewarmIndex;
        private bool _wavePrewarmPlanBuilt;
        private bool _wavePrewarmLogged;

        /// <summary>
        /// Clears the plan so a new world session rebuilds it against the current ambient type wiring.
        /// </summary>
        private void ResetWavePrewarmPlan()
        {
            _wavePrewarmPrefabs = null;
            _wavePrewarmTargets = null;
            _wavePrewarmIndex = 0;
            _wavePrewarmPlanBuilt = false;
            _wavePrewarmLogged = false;
            _wavePrewarmPrefabBuffer.Clear();
            _wavePrewarmWeightBuffer.Clear();
            _wavePrewarmUmaBuffer.Clear();
        }

        /// <summary>
        /// Total pool size to warm: the same target the loading and deferred runtime prewarms already used.
        /// </summary>
        private int ResolvePoolPrewarmTarget()
        {
            var loadingTarget = Mathf.Max(0, loadingScreenPrewarmTargetCount);

            return prewarmRuntimeSpawnerPool
                ? Mathf.Max(loadingTarget, Mathf.Max(0, runtimeSpawnerPrewarmCount))
                : loadingTarget;
        }

        /// <summary>
        /// Builds the prefab-to-target plan once per session. Returns false when no ambient type resolves to a
        /// prefab, which leaves the caller on the original default-prefab-only prewarm.
        /// </summary>
        private bool EnsureWavePrewarmPlan(ZombieSpawner spawner, int totalTarget)
        {
            if (_wavePrewarmPlanBuilt) return _wavePrewarmPrefabs is { Length: > 0 };

            _wavePrewarmPlanBuilt = true;
            _wavePrewarmPrefabBuffer.Clear();
            _wavePrewarmWeightBuffer.Clear();

            AccumulateWeightedAmbientPrefabs(spawner);

            // The roll falls back to ambientZombieType when no weighted entry qualifies, and null types fall back
            // to the spawner default (region materialisation and typeless spawns use it too).
            AccumulateResolvedPrefabWeight(spawner, ambientZombieType, 1f);
            AccumulateResolvedPrefabWeight(spawner, null, 1f);

            if (_wavePrewarmPrefabBuffer.Count == 0) return false;

            _wavePrewarmPrefabs = _wavePrewarmPrefabBuffer.ToArray();
            _wavePrewarmTargets = BuildWavePrewarmTargets(totalTarget);
            return true;
        }

        private void AccumulateWeightedAmbientPrefabs(ZombieSpawner spawner)
        {
            if (weightedAmbientZombieTypes == null) return;

            for (var i = 0; i < weightedAmbientZombieTypes.Count; i++)
            {
                var entry = weightedAmbientZombieTypes[i];

                if (entry?.zombieType == null || entry.weight <= 0f) continue;

                AccumulateResolvedPrefabWeight(spawner, entry.zombieType, entry.weight);
            }
        }

        /// <summary>
        /// Adds the prefabs an ambient type can resolve to. With UMA bodies on, that is every prefab in the
        /// session subset, each taking an equal share of the type's weight; otherwise it is the single
        /// prefab the authored resolution chain returns, exactly as before.
        /// </summary>
        private void AccumulateResolvedPrefabWeight(ZombieSpawner spawner, ZombieType zombieType, float weight)
        {
            if (!spawner.UsesUmaBodies)
            {
                AccumulatePrefabWeight(spawner.ResolvePrefabForType(zombieType), weight);
                return;
            }

            _wavePrewarmUmaBuffer.Clear();
            var count = spawner.CopyUmaSessionPrefabs(_wavePrewarmUmaBuffer);

            if (count == 0)
            {
                AccumulatePrefabWeight(spawner.ResolvePrefabForType(zombieType), weight);
                return;
            }

            var share = weight / count;

            for (var i = 0; i < count; i++) AccumulatePrefabWeight(_wavePrewarmUmaBuffer[i], share);
        }

        private void AccumulatePrefabWeight(ZombieController prefab, float weight)
        {
            if (prefab == null || weight <= 0f) return;

            var index = _wavePrewarmPrefabBuffer.IndexOf(prefab);

            if (index >= 0)
            {
                _wavePrewarmWeightBuffer[index] += weight;
                return;
            }

            _wavePrewarmPrefabBuffer.Add(prefab);
            _wavePrewarmWeightBuffer.Add(weight);
        }

        /// <summary>
        /// Splits <paramref name="totalTarget" /> proportionally to each prefab's ambient weight, with a small
        /// minimum per prefab so a low-weight variant is not left at zero.
        /// </summary>
        private int[] BuildWavePrewarmTargets(int totalTarget)
        {
            var count = _wavePrewarmPrefabBuffer.Count;
            var targets = new int[count];
            var totalWeight = 0f;

            for (var i = 0; i < count; i++) totalWeight += _wavePrewarmWeightBuffer[i];

            if (totalWeight <= 0f) totalWeight = count;

            var target = Mathf.Max(0, totalTarget);
            var minimumPerPrefab = target >= count * 2 ? 2 : 1;

            for (var i = 0; i < count; i++)
            {
                var share = _wavePrewarmWeightBuffer[i] / totalWeight;
                targets[i] = Mathf.Max(minimumPerPrefab, Mathf.RoundToInt(target * share));
            }

            return targets;
        }

        /// <summary>
        /// True when the catch-up or horde-pulse step already spawned this tick, so the ambient wave roll waits
        /// for the next evaluation tick.
        /// </summary>
        /// <remarks>
        ///     Frame 401 measured catchup 167.5 ms + wave roll 137.4 ms in the SAME frame, each paying its own
        ///     SpawnZombieWave. Skipping the roll here defers it rather than dropping it: the next tick already
        ///     re-evaluates and re-rolls.
        /// </remarks>
        private static bool ShouldDeferAmbientWaveRoll(bool spawnedAny)
        {
            return spawnedAny;
        }

        /// <summary>
        /// Advances at most <paramref name="stepCount" /> Instantiate calls across the plan. Returns true when
        /// every prefab in the plan holds its target.
        /// </summary>
        private bool TryStepWavePrewarm(ZombieSpawner spawner, int stepCount)
        {
            // The per-prefab step is the spawn path the wave-spreading fix added, so gate it where it actually
            // instantiates rather than relying on the caller. Returning false (not complete) leaves the one-way
            // prewarm latch unset, like the gated TryRunLoadingScreenPrewarmStep path.
            if (!OutbreakGate.AllowsSpawning)
            {
                OutbreakGate.LogResolvedStateOnce(this);
                return false;
            }

            var stepsLeft = Mathf.Max(1, stepCount);

            while (stepsLeft > 0 && _wavePrewarmIndex < _wavePrewarmPrefabs.Length)
            {
                var prefab = _wavePrewarmPrefabs[_wavePrewarmIndex];
                var target = _wavePrewarmTargets[_wavePrewarmIndex];
                var pooledBefore = spawner.GetPooledCount(prefab);

                var done = spawner.PrewarmPrefabPoolStep(prefab, target, stepsLeft);
                stepsLeft -= Mathf.Max(0, spawner.GetPooledCount(prefab) - pooledBefore);

                if (!done) break;

                _wavePrewarmIndex++;
            }

            return _wavePrewarmIndex >= _wavePrewarmPrefabs.Length;
        }

        /// <summary>
        /// One deferred-runtime prewarm iteration. Used by the spawner bootstrap coroutine so a loading prewarm
        /// cut short by its frame guard continues into the same plan instead of re-warming the default prefab.
        /// </summary>
        private bool TryRunRuntimePrewarmStep(int target, int stepCount)
        {
            var spawner = zombieSpawner;

            if (spawner == null) return true;

            if (!EnsureWavePrewarmPlan(spawner, target)) return spawner.PrewarmPoolStep(target, stepCount);

            return TryStepWavePrewarm(spawner, stepCount);
        }

        /// <summary>
        /// Logs the completed plan once per session: prefab count and the pooled instance count per prefab.
        /// </summary>
        private void LogWavePrewarmOnce(ZombieSpawner spawner)
        {
            if (_wavePrewarmLogged || _wavePrewarmPrefabs == null) return;

            _wavePrewarmLogged = true;

            var pooled = new StringBuilder();

            for (var i = 0; i < _wavePrewarmPrefabs.Length; i++)
            {
                var prefab = _wavePrewarmPrefabs[i];

                if (prefab == null) continue;
                if (pooled.Length > 0) pooled.Append(", ");

                pooled.Append(prefab.name).Append('x').Append(spawner.GetPooledCount(prefab));
            }

            DebugLogger.Log(
                LogCategory.World,
                "[ZombieManager] wave prewarm prefabs=" + _wavePrewarmPrefabs.Length + " pooled=" + pooled,
                this);
        }
    }
}
