#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Data;
using Zombera.Systems;
using Zombera.World.Regions;
using Zombera.World.Simulation;
using ZombieCap = Zombera.World.Population.ZombieCap;

#endregion

namespace Zombera.World.Spawning
{
    /// <summary>
    ///     Region materialization bridge for zombies.
    ///     Converts abstract region data into runtime zombie entities and back.
    ///     (Renamed from the colliding Zombera.World.Spawning.ZombieSpawner; the
    ///     runtime pool is Zombera.AI.ZombieSpawner.)
    /// </summary>
    public sealed class RegionZombieMaterializer : MonoBehaviour
    {
        [Header("Runtime Spawn Source")] [SerializeField]
        private AI.ZombieSpawner runtimeZombieSpawner;

        [SerializeField] private ZombieType defaultZombieType;
        [SerializeField] private ZombieController zombiePrefabFallback;
        [SerializeField] private Transform runtimeParent;

        [Header("Limits")] [SerializeField] private int maxRuntimeZombiesPerRegion = 64;

        [Tooltip("The raw-prefab fallback refuses a point inside an owned house grown by this margin.")]
        [SerializeField] private float _playerHomeExclusionMargin = 3f;

        [Header("Debug")] [SerializeField] private bool logSpawnActions;

        // Earliest time the next region-bucket ask is allowed. Set only after a denial, so a granted ask
        // cannot delay the next region that still needs topping up.
        private float _nextRegionBudgetAttemptTime;

        // Region bodies alive while no ZombieManager exists to count them, shared by every region.
        private static int _unmanagedLive;

        // Enter Play Mode with domain reload off keeps statics, so a stale count would shrink the next session's cap.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _unmanagedLive = 0;

        /// <summary>
        ///     Binds the prefab used when no pooled <c>runtimeZombieSpawner</c> is available.
        /// </summary>
        /// <remarks>
        ///     WITHOUT THIS THE MATERIALIZER IS SILENTLY INERT. <see cref="SpawnSingle" /> returns null when the
        ///     pool spawner is unbound AND the fallback prefab is null, and nothing logs. The field is a private
        ///     <c>[SerializeField]</c>, so runtime provisioning needs this entry point - the same reason
        ///     <see cref="RegionManager.BindMaterializers" /> and <c>SurvivorSpawner.BindPrefab</c> exist.
        /// </remarks>
        public void BindFallbackPrefab(ZombieController prefab)
        {
            if (prefab != null) zombiePrefabFallback = prefab;
        }

        /// <summary>
        ///     Binds the pooled <see cref="AI.ZombieSpawner" /> region zombies should spawn through.
        /// </summary>
        /// <remarks>
        ///     WITHOUT THIS THE REGION WAS A SECOND, INVISIBLE SPAWN PATH. It used to raw-instantiate the prefab
        ///     below and publish no event, so <see cref="ZombieManager" /> never counted those zombies and its
        ///     budget and hard cap were blind to the largest population in the scene. Binding the spawner routes
        ///     every region spawn through <c>ZombieSpawner.SpawnZombie</c>, the sole pooled publisher of
        ///     <c>ZombieSpawnedEvent</c>, which registers the zombie with the manager (and pools/type-tunes it).
        ///     The raw fallback still exists for when no spawner is wired; it now publishes the event itself.
        ///     <para>
        ///     IDEMPOTENT AND LOGS ONCE. Provisioning can run once per world session on the same component; a
        ///     repeat bind with the same spawner is a no-op and does not log again.
        ///     </para>
        /// </remarks>
        public void BindRuntimeSpawner(AI.ZombieSpawner spawner)
        {
            if (spawner == null || runtimeZombieSpawner == spawner) return;

            runtimeZombieSpawner = spawner;

            Debug.Log("[RegionZombieMaterializer] Region zombies now spawn through pooled ZombieSpawner '" +
                      spawner.name + "' (tracked by ZombieManager).", this);
        }

        /// <summary>
        ///     The pooled spawner region zombies spawn and return through. The serialized field is null on
        ///     <c>[GameManager].prefab</c>, so this falls back to <see cref="ZombieManager.Instance" />'s
        ///     spawner once and caches it - never a per-call scene scan, and never the raw-prefab fallback when
        ///     a manager exists. A null result (no manager at all) keeps that raw fallback alive.
        /// </summary>
        private AI.ZombieSpawner ResolveRuntimeSpawner()
        {
            if (runtimeZombieSpawner != null) return runtimeZombieSpawner;

            var manager = ZombieManager.Instance;
            runtimeZombieSpawner = manager != null ? manager.RuntimeSpawner : null;

            return runtimeZombieSpawner;
        }

        /// <summary>
        ///     Moves the region's runtime zombie buffer toward <paramref name="desiredPopulation" />, spawning at
        ///     most <paramref name="maxSpawnsThisTick" /> new zombies in this call.
        /// </summary>
        /// <remarks>
        ///     THE BUDGET IS THE BURST FIX. The caller recomputes the ramp target every layer evaluation; this
        ///     method must never close a 20-35 zombie gap in one frame. Trimming an over-full buffer is not a
        ///     spawn and is deliberately not budgeted - it can only ever run when the target fell.
        /// </remarks>
        public void SpawnForRegion(Region region, int desiredPopulation, List<ZombieController> runtimeBuffer,
            int maxSpawnsThisTick)
        {
            // Mandatory top guard: when no manager exists at all, SpawnSingle falls back to
            // Instantiate(zombiePrefabFallback), and that fallback IS wired on [GameManager].prefab and Boot.
            if (!OutbreakGate.AllowsSpawning)
            {
                OutbreakGate.LogResolvedStateOnce(this);
                return;
            }

            if (region == null || runtimeBuffer == null) return;

            var targetCount = Mathf.Clamp(desiredPopulation, 0, Mathf.Max(0, maxRuntimeZombiesPerRegion));

            if (targetCount <= 0) return;

            var spawnBudget = Mathf.Max(0, maxSpawnsThisTick);
            // O5: the region bucket alone used to bound this, so region bodies stacked on ZombieManager's own
            // waves (the same population spawned twice) and the total passed 260. Now both share one budget.
            var wanted = GrantGlobal(Mathf.Min(spawnBudget, Mathf.Max(0, targetCount - runtimeBuffer.Count)));

            // Budget BEFORE any spawn attempt: SpawnSingle owns the raw-prefab fallback, so a denial must
            // stop here instead of reading as "the pooled spawner failed" and instantiating anyway.
            // REGION bucket, not the wave bucket: region top-ups must not drain the credit waves need.
            //
            // BACK OFF ON A DENIAL. Every layer evaluation calls this, and an empty region bucket used to
            // produce a denied ask per call (~18/s in the round-7 player log). A denied ask now waits the
            // gate's fixed back-off before the next one, which bounds denials to 2/s; a granted ask clears
            // the wait so the next region is not delayed.
            spawnBudget = AskRegionBucket(wanted);

            var spawnedThisTick = 0;

            while (runtimeBuffer.Count < targetCount && spawnedThisTick < spawnBudget)
            {
                var spawnPosition = GetRandomPointInBounds(region.bounds);
                var zombie = SpawnSingle(spawnPosition);

                if (zombie == null) break;

                runtimeBuffer.Add(zombie);
                spawnedThisTick++;
                if (ZombieManager.Instance == null) _unmanagedLive++;
            }

            if (spawnedThisTick < spawnBudget)
                OutbreakGate.RefundRegionSpawnBudget(spawnBudget - spawnedThisTick);

            for (var i = runtimeBuffer.Count - 1; i >= targetCount; i--)
            {
                ReturnRuntimeZombie(runtimeBuffer[i]);
                runtimeBuffer.RemoveAt(i);
            }

            if (logSpawnActions)
                Debug.Log($"[WorldZombieSpawner] Region {region.regionId} materialized {runtimeBuffer.Count} zombies " +
                          $"({spawnedThisTick} this tick).", this);
        }

        public void ConvertRegionRuntimeToData(Region region)
        {
            if (region == null) return;

            // While the gate is closed nothing was materialized, so this conversion would count a buffer of
            // zero and overwrite the region's abstract population with 0 - permanently emptying it before the
            // outbreak ever opens. The runtime zombies are still returned below; only the abstract rewrite is
            // skipped until spawning is allowed again.
            var outbreakOpen = OutbreakGate.AllowsSpawning;
            var aliveCount = 0;
            var weightedCenter = Vector3.zero;

            for (var i = region.RuntimeZombies.Count - 1; i >= 0; i--)
            {
                var zombie = region.RuntimeZombies[i];

                if (zombie == null) continue;

                var alive = true;
                var health = zombie.GetComponent<UnitHealth>();

                if (health != null) alive = !health.IsDead;

                if (alive)
                {
                    aliveCount++;
                    weightedCenter += zombie.transform.position;
                }

                ReturnRuntimeZombie(zombie);
            }

            if (!outbreakOpen)
            {
                if (logSpawnActions)
                    Debug.Log(
                        $"[WorldZombieSpawner] Region {region.regionId} de-materialized while the outbreak gate " +
                        $"is closed; abstract population kept at {region.zombiePopulation}.",
                        this);
                return;
            }

            region.zombiePopulation = aliveCount;
            region.zombieHordes.Clear();

            if (aliveCount > 0)
            {
                var center = weightedCenter / aliveCount;

                region.zombieHordes.Add(new ZombieHorde
                {
                    hordeId = 0,
                    regionId = region.regionId,
                    population = aliveCount,
                    aggression = Mathf.Clamp01(region.dangerLevel + 0.2f),
                    worldPosition = center
                });
            }

            if (logSpawnActions)
                Debug.Log(
                    $"[WorldZombieSpawner] Region {region.regionId} de-materialized to {aliveCount} abstract zombies.",
                    this);
        }

        private ZombieController SpawnSingle(Vector3 spawnPosition)
        {
            // Mandatory top guard, repeated here and not only in SpawnForRegion: this method is the sink
            // that owns the Instantiate(zombiePrefabFallback, ...) null-cascade, so a second or future
            // caller must not be able to reach that fallback through a gated, null-returning spawn.
            if (!OutbreakGate.AllowsSpawning)
            {
                OutbreakGate.LogResolvedStateOnce(this);
                return null;
            }

            var spawner = ResolveRuntimeSpawner();

            if (spawner != null)
            {
                var spawned = spawner.SpawnZombie(defaultZombieType, spawnPosition);

                if (spawned != null) return spawned;

                // The pooled spawner is authoritative once it exists. Falling through to the raw prefab here
                // would spawn an unpooled, unpicked (retopo) body; the spawner's own empty-catalogue
                // fallback already keeps zombies flowing.
                return null;
            }

            if (zombiePrefabFallback == null) return null;

            // Same home guard as the pooled path. Without it this no-manager fallback would be the one
            // route that can still put a zombie in the player's house (F11).
            if (HomeSpawnExclusion.IsExcluded(spawnPosition, _playerHomeExclusionMargin)) return null;

            var parent = runtimeParent != null ? runtimeParent : transform;
            var fallback = Instantiate(zombiePrefabFallback, spawnPosition, Quaternion.identity, parent);
            fallback.Initialize();

            // The pooled spawner is the only other publisher of ZombieSpawnedEvent, so this last-resort path
            // has to publish it itself: otherwise the zombie exists in the scene but not in ZombieManager's
            // registry, and neither the budget nor the hard cap can see it.
            CoreEventBus.PublishGlobal(new ZombieSpawnedEvent
            {
                ZombieTypeId = defaultZombieType != null ? defaultZombieType.name : null,
                Position = fallback.transform.position,
                Zombie = fallback.gameObject
            });

            return fallback;
        }

        private void ReturnRuntimeZombie(ZombieController zombie)
        {
            if (zombie == null) return;
            if (ZombieManager.Instance == null && _unmanagedLive > 0) _unmanagedLive--;

            var spawner = ResolveRuntimeSpawner();

            if (spawner != null)
            {
                spawner.ReturnToPool(zombie);
                return;
            }

            Destroy(zombie.gameObject);
        }

        /// <summary>Asks the region bucket for <paramref name="wanted"/> spawns; a denial starts the gate's back-off.</summary>
        private int AskRegionBucket(int wanted)
        {
            var now = Time.time;
            if (wanted <= 0 || now < _nextRegionBudgetAttemptTime) return 0;

            if (OutbreakGate.TryConsumeRegionSpawnBudget(wanted, out var granted))
            {
                _nextRegionBudgetAttemptTime = 0f;
                return granted;
            }
            _nextRegionBudgetAttemptTime = now + OutbreakGate.DefaultRegionDeniedBackoffSeconds;
            return 0;
        }

        /// <summary>Region top-ups ask the manager that owns the 260 cap; with no manager the cap still holds.</summary>
        private static int GrantGlobal(int wanted)
        {
            var manager = ZombieManager.Instance;
            return manager != null ? manager.GrantSpawns(wanted) : ZombieCap.Grant(_unmanagedLive, wanted, ZombieCap.HardCap);
        }

        private static Vector3 GetRandomPointInBounds(Bounds bounds)
        {
            return new Vector3(
                Random.Range(bounds.min.x, bounds.max.x),
                bounds.center.y,
                Random.Range(bounds.min.z, bounds.max.z));
        }
    }
}