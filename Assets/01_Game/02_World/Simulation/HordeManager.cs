#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Regions;
using Random = UnityEngine.Random;

#endregion

namespace Zombera.World.Simulation
{
    // ReSharper disable LoopCanBeConvertedToQuery
    // ReSharper disable ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
    // ReSharper disable ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
    // ReSharper disable MergeIntoPattern
    // ReSharper disable MergeIntoLogicalPattern
    // ReSharper disable UseNullPropagation
    // ReSharper disable ConvertIfStatementToSwitchStatement
    // ReSharper disable InvertIf
    // ReSharper disable ForCanBeConvertedToForeach
    /// <summary>
    ///     Abstract distant simulation for zombie hordes.
    ///     Keeps horde data alive while regions are not fully materialized.
    /// </summary>
    public sealed partial class HordeManager : MonoBehaviour
    {
        [Header("Seeding")] [SerializeField] private bool autoSeedFromRegions = true;

        [SerializeField] private Vector2Int initialHordesPerRegion = new(1, 3);
        [SerializeField] private Vector2Int initialHordePopulation = new(6, 24);

        [Header("Simulation")] [SerializeField] [Range(0f, 1f)]
        private float migrationChancePerTick = 0.2f;

        [SerializeField] [Range(0f, 1f)] private float attritionFactor = 0.05f;
        [SerializeField] [Range(0f, 2f)] private float growthFactor = 0.1f;

        /// <summary>
        ///     Hard ceiling on the ABSTRACT zombie population of a single region.
        /// </summary>
        /// <remarks>
        ///     WHY 120, and why it is not the number the materialiser already has.
        ///     <list type="bullet">
        ///         <item>
        ///             The seed range is 1-3 hordes of 6-24 members (<see cref="initialHordesPerRegion" />,
        ///             <see cref="initialHordePopulation" />), so the largest a region can START at is 72. 120 is
        ///             1.67x that, so no region begins clamped - the ceiling binds through simulation, never by
        ///             truncating the seed, which would have made the fix look like it worked on tick 0.
        ///         </item>
        ///         <item>
        ///             A region is <c>220 m</c> square (<c>RegionManager.regionSizeMeters</c>) = 48,400 m2, so 120
        ///             is one abstract zombie per ~403 m2. Dense, but a plausible distant-simulation density for a
        ///             district, and 2.7x the seed mean so the growth model still has room to act.
        ///         </item>
        ///         <item>
        ///             It keeps the whole 4x4 grid under 1,920 abstract zombies - a number the abstract path can
        ///             carry with no entity cost, because abstract hordes are plain objects.
        ///         </item>
        ///         <item>
        ///             IT IS DELIBERATELY NOT <c>RegionZombieMaterializer.maxRuntimeZombiesPerRegion</c> (64).
        ///             That is the ENTITY budget for one materialised region; this is the population the abstract
        ///             simulation may hold. Collapsing the two would mean a region can never model more zombies
        ///             than it can simultaneously render, which is the opposite of what a distant simulation is
        ///             for. The materialiser stays the sole owner of how many become real.
        ///         </item>
        ///     </list>
        /// </remarks>
        [Header("Limits")] [SerializeField] [Min(1)]
        private int maxPopulationPerRegion = 120;

        [Header("Debug")] [SerializeField] private bool drawHordeGizmos = true;

        [SerializeField] private bool logHordeEvents;

        private readonly List<ZombieHorde> _hordes = new();
        private int _nextHordeId = 1;
        private bool _seeded;

        public IReadOnlyList<ZombieHorde> Hordes => _hordes;

        private void OnDrawGizmosSelected()
        {
            if (!drawHordeGizmos) return;

            foreach (var horde in _hordes)
            {
                if (horde is not { population: > 0 }) continue;

                var size = Mathf.Lerp(1f, 5f, Mathf.Clamp01(horde.population / 60f));
                Gizmos.color = new Color(0.8f, 0.1f, 0.1f, 0.9f);
                Gizmos.DrawSphere(horde.worldPosition, size);
            }
        }

        public void SimulateHordes(
            float deltaTime,
            IReadOnlyList<Region> regions,
            SurvivorManager survivorManager,
            bool logFromCaller)
        {
            if (regions == null || regions.Count == 0) return;

            EnsureSeeded(regions);

            for (var i = _hordes.Count - 1; i >= 0; i--)
            {
                var horde = _hordes[i];

                if (horde is not { population: > 0 })
                {
                    _hordes.RemoveAt(i);
                    continue;
                }

                var region = FindRegionById(regions, horde.regionId);

                if (region == null)
                {
                    var fallback = FindClosestRegion(regions, horde.worldPosition);

                    if (fallback != null)
                    {
                        horde.regionId = fallback.regionId;
                        region = fallback;
                    }
                }

                if (region == null) continue;

                SimulateSingleHorde(horde, region, deltaTime);

                if (survivorManager?.TryResolveHordeEncounter(horde, out var encounterSummary) == true &&
                    ShouldLog(logFromCaller))
                    Debug.Log($"[HordeManager] {encounterSummary}", this);

                if (Random.value < migrationChancePerTick) AttemptMigration(horde, region, regions, logFromCaller);

                if (horde.population <= 0) _hordes.RemoveAt(i);
            }

            EnforceRegionCeilings(regions);
            SyncHordesToRegions(regions);
        }

        /// <summary>
        ///     Seeds hordes from the region list ONCE and projects them back onto the regions, without stepping.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS PUBLIC. Region conversion reads <c>region.zombieHordes</c> / <c>region.zombiePopulation</c>,
        ///     and a region can be converted on the chunk-streaming tick (0.25 s) long before the first simulation
        ///     tick (10 s) reaches <see cref="SimulateHordes" />. Converting before the hordes exist materialises
        ///     whatever the bare grid seed said and then latches <c>RuntimeMaterialized</c>.
        ///     <para>
        ///         THE SYNC IS NOT OPTIONAL. <see cref="EnsureSeeded" /> fills this manager's private <c>_hordes</c>
        ///         list; the REGION list is only repopulated by <see cref="SyncHordesToRegions" />, which normally
        ///         runs at the end of a simulated tick. Seeding without syncing leaves the regions empty and looks
        ///         exactly like not seeding at all - which is what the first attempt at this measured.
        ///     </para>
        ///     Both halves guard on <c>_seeded</c> / are idempotent, so calling this and then simulating never seeds
        ///     twice.
        /// </remarks>
        public void EnsureSeededForRegions(IReadOnlyList<Region> regions)
        {
            if (regions == null || regions.Count == 0) return;

            EnsureSeeded(regions);
            SyncHordesToRegions(regions);
        }

        public int CountPopulationInRegion(string regionId)
        {
            if (string.IsNullOrWhiteSpace(regionId)) return 0;

            var count = 0;

            foreach (var horde in _hordes)
            {
                if (horde != null && string.Equals(horde.regionId, regionId, StringComparison.Ordinal))
                    count += Mathf.Max(0, horde.population);
            }

            return count;
        }

        // ReSharper disable once UnusedMember.Global
        public void RegisterOrUpdateRegionHorde(string regionId, int population, Vector3 worldPosition)
        {
            if (string.IsNullOrWhiteSpace(regionId) || population <= 0) return;

            var existing = FindLargestHordeInRegion(regionId);

            if (existing == null)
            {
                _hordes.Add(new ZombieHorde
                {
                    hordeId = _nextHordeId++,
                    regionId = regionId,
                    population = population,
                    aggression = Random.Range(0.45f, 1f),
                    worldPosition = worldPosition
                });

                return;
            }

            existing.population = Mathf.Max(existing.population, population);
            existing.worldPosition = worldPosition;
        }

        private void EnsureSeeded(IReadOnlyList<Region> regions)
        {
            if (_seeded) return;

            if (!autoSeedFromRegions)
            {
                _seeded = true;
                return;
            }

            foreach (var region in regions)
            {
                if (region == null) continue;

                if (region is { zombieHordes: { Count: > 0 } })
                {
                    foreach (var source in region.zombieHordes)
                    {
                        if (source is not { population: > 0 }) continue;

                        source.hordeId = source.hordeId <= 0 ? _nextHordeId++ : source.hordeId;
                        source.regionId = string.IsNullOrWhiteSpace(source.regionId)
                            ? region.regionId
                            : source.regionId;
                        _hordes.Add(source);
                        _nextHordeId = Mathf.Max(_nextHordeId, source.hordeId + 1);
                    }

                    continue;
                }

                var hordeCount = Random.Range(
                    Mathf.Min(initialHordesPerRegion.x, initialHordesPerRegion.y),
                    Mathf.Max(initialHordesPerRegion.x, initialHordesPerRegion.y) + 1);

                for (var h = 0; h < hordeCount; h++)
                {
                    var population = Random.Range(
                        Mathf.Min(initialHordePopulation.x, initialHordePopulation.y),
                        Mathf.Max(initialHordePopulation.x, initialHordePopulation.y) + 1);

                    var spawnPosition = GetRandomPointInBounds(region.bounds);

                    _hordes.Add(new ZombieHorde
                    {
                        hordeId = _nextHordeId++,
                        regionId = region.regionId,
                        population = population,
                        aggression = Random.Range(0.35f, 1f),
                        worldPosition = spawnPosition
                    });
                }
            }

            _seeded = true;
        }

        private void SimulateSingleHorde(ZombieHorde horde, Region region, float deltaTime)
        {
            ApplyPopulationStep(horde, region, deltaTime);
            DriftHorde(horde, region, deltaTime);
        }

        /// <summary>
        ///     Applies ONE logistic population step, damped by the region's remaining headroom under
        ///     <see cref="maxPopulationPerRegion" />.
        /// </summary>
        /// <remarks>
        ///     WHAT WAS HERE, AND WHY IT COULD NOT STOP. The previous body was
        ///     <c>population += RoundToInt(growth * population) - RoundToInt(attrition * population)</c> with
        ///     <c>growth = dangerLevel * growthFactor * deltaTime</c>. The caller passes <c>deltaTime</c> as the
        ///     10 s simulation interval and <c>growthFactor</c> is 0.1, so <c>growth</c> evaluates to exactly
        ///     <c>dangerLevel</c> - up to 1.0, i.e. ONE EXTRA FULL POPULATION PER TICK. And <c>dangerLevel</c> is
        ///     itself derived from this population: <c>RegionManager.UpdateRegionStatsFromSimulation</c> computes
        ///     <c>zombies / (zombies + survivors)</c>, which is exactly 1.0 for any region holding zombies and no
        ///     survivors. The loop therefore fed itself - danger 1.0 -> attrition 0 -> growth +100% -> danger 1.0 -
        ///     and the Phase 1 run measured 8-34 becoming 410 in a couple of ticks. That expression has no fixed
        ///     point, so no clamp bolted onto a consumer could have stabilised it: the growth LAW was wrong.
        ///     <para>
        ///         THE REPLACEMENT. Net rate = growth - attrition as a fraction of population per tick, with the
        ///         POSITIVE part multiplied by the remaining headroom <c>1 - regionTotal / ceiling</c>. That factor
        ///         is exactly 0 at the ceiling, so the step is 0 there and the population is a FIXED POINT of the
        ///         tick: running the tick again with unchanged inputs cannot move it. Attrition is deliberately
        ///         NOT damped - a horde in a safe region should still die off however empty that region is.
        ///     </para>
        ///     <para>
        ///         WHY THE POSITIVE RATE IS CLAMPED TO 1, and why headroom is also an explicit bound below. The
        ///         step is discrete, so a rate above 1 overshoots the ceiling and a rate of 2 or more leaves the
        ///         population circling it in a 2-cycle (the classic logistic-map instability), which at a distance
        ///         reads exactly like "still inflating". And a region holds one to three hordes, each of which
        ///         steps against the total, so a per-horde damped rate is not by itself a proof about their sum.
        ///         Clamping the rate keeps the approach monotone; clamping the step to the headroom is what makes
        ///         the ceiling an INVARIANT rather than a tendency.
        ///     </para>
        /// </remarks>
        private void ApplyPopulationStep(ZombieHorde horde, Region region, float deltaTime)
        {
            var ceiling = Mathf.Max(1, maxPopulationPerRegion);
            var regionTotal = CountPopulationInRegion(region.regionId);
            var headroom = ceiling - regionTotal;

            if (headroom <= 0) return;

            var netRate = (region.dangerLevel * growthFactor - (1f - region.dangerLevel) * attritionFactor) *
                          Mathf.Max(0f, deltaTime);

            var growthRate = Mathf.Clamp(netRate * (1f - (float)regionTotal / ceiling), 0f, 1f);
            var attritionRate = Mathf.Max(0f, -netRate);

            var step = Mathf.RoundToInt(growthRate * horde.population) -
                       Mathf.RoundToInt(attritionRate * horde.population);

            horde.population += Mathf.Clamp(step, -horde.population, headroom);
        }

        private static void DriftHorde(ZombieHorde horde, Region region, float deltaTime)
        {
            var drift = Random.insideUnitCircle;
            var driftDistance = Mathf.Lerp(2f, 10f, horde.aggression) * Mathf.Max(0.1f, deltaTime * 0.2f);
            var nextPosition = horde.worldPosition + new Vector3(drift.x, 0f, drift.y) * driftDistance;

            horde.worldPosition = ClampToBounds(region.bounds, nextPosition);
        }

        private void AttemptMigration(ZombieHorde horde, Region currentRegion, IReadOnlyList<Region> regions,
            bool logFromCaller)
        {
            var target = FindMigrationTarget(horde, currentRegion, regions);

            if (target == null) return;

            horde.regionId = target.regionId;
            horde.worldPosition = ClampToBounds(target.bounds, horde.worldPosition);

            if (ShouldLog(logFromCaller))
                Debug.Log(
                    $"[HordeManager] Horde {horde.hordeId} migrated {currentRegion.regionId} -> {target.regionId}",
                    this);
        }

        /// <summary>
        ///     Picks a neighbouring region that has enough headroom to ABSORB this horde.
        /// </summary>
        /// <remarks>
        ///     THE HEADROOM TEST BELONGS TO THE CEILING, NOT TO A SECOND CLAMP. Without it a horde migrates into a
        ///     region that is already full and <see cref="EnforceRegionCeilings" /> then deletes the overflow. That
        ///     is correct as an invariant but wrong as conservation: measured over 14 driven ticks it destroyed up
        ///     to a hundred zombies in one tick and left regions flipping 120 -> 0 between ticks. Refusing the move
        ///     instead keeps every member where it was, so the ceiling binds WITHOUT annihilating anything, and the
        ///     only thing a full neighbourhood costs is that a horde stays put.
        /// </remarks>
        private Region FindMigrationTarget(ZombieHorde horde, Region currentRegion, IReadOnlyList<Region> regions)
        {
            var ceiling = Mathf.Max(1, maxPopulationPerRegion);
            var migrating = Mathf.Max(0, horde.population);

            Region best = null;
            var bestScore = float.NegativeInfinity;

            for (var i = 0; i < regions.Count; i++)
            {
                var candidate = regions[i];

                if (candidate == null || candidate == currentRegion) continue;

                var centerDistance = Vector3.Distance(currentRegion.Center, candidate.Center);
                var maxNeighborDistance = Mathf.Max(currentRegion.bounds.size.x, currentRegion.bounds.size.z) * 1.6f;

                if (centerDistance > maxNeighborDistance) continue;

                if (CountPopulationInRegion(candidate.regionId) + migrating > ceiling) continue;

                var score = candidate.dangerLevel - centerDistance * 0.0015f;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }

            return best;
        }

        private void SyncHordesToRegions(IReadOnlyList<Region> regions)
        {
            foreach (var region in regions)
            {
                if (region != null) region.zombieHordes.Clear();
            }

            foreach (var horde in _hordes)
            {
                if (horde is not { population: > 0 }) continue;

                var region = FindRegionById(regions, horde.regionId);

                if (region != null) region.zombieHordes.Add(horde);
            }
        }

        private ZombieHorde FindLargestHordeInRegion(string regionId)
        {
            ZombieHorde largest = null;

            foreach (var horde in _hordes)
            {
                if (horde == null || !string.Equals(horde.regionId, regionId, StringComparison.Ordinal)) continue;

                if (largest == null || horde.population > largest.population) largest = horde;
            }

            return largest;
        }

        private static Region FindRegionById(IReadOnlyList<Region> regions, string regionId)
        {
            if (string.IsNullOrWhiteSpace(regionId) || regions == null) return null;

            for (var i = 0; i < regions.Count; i++)
            {
                var region = regions[i];

                if (region != null && string.Equals(region.regionId, regionId, StringComparison.Ordinal)) return region;
            }

            return null;
        }

        private static Region FindClosestRegion(IReadOnlyList<Region> regions, Vector3 worldPosition)
        {
            Region closest = null;
            var bestDistance = float.PositiveInfinity;

            for (var i = 0; i < regions.Count; i++)
            {
                var region = regions[i];

                if (region == null) continue;

                var distance = Vector3.Distance(worldPosition, region.Center);

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    closest = region;
                }
            }

            return closest;
        }

        private static Vector3 ClampToBounds(Bounds bounds, Vector3 worldPosition)
        {
            return new Vector3(
                Mathf.Clamp(worldPosition.x, bounds.min.x, bounds.max.x),
                bounds.center.y,
                Mathf.Clamp(worldPosition.z, bounds.min.z, bounds.max.z));
        }

        private static Vector3 GetRandomPointInBounds(Bounds bounds)
        {
            return new Vector3(
                Random.Range(bounds.min.x, bounds.max.x),
                bounds.center.y,
                Random.Range(bounds.min.z, bounds.max.z));
        }

        private bool ShouldLog(bool logFromCaller)
        {
            return logHordeEvents || logFromCaller;
        }
    }
}