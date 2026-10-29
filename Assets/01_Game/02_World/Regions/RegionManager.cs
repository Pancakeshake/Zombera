#region

using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;
using Zombera.World.Simulation;
using Zombera.World.Spawning;

#endregion

// ReSharper disable ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator

namespace Zombera.World.Regions
{
    /// <summary>
    ///     Coordinates region-level simulation ownership.
    ///     Responsibilities:
    ///     - map world positions to region data
    ///     - convert regions between Full/Reduced/Abstract layers
    ///     - spawn/despawn runtime entities from abstract region data
    /// </summary>
    public sealed class RegionManager : MonoBehaviour
    {
        [Header("Region Layout")] [SerializeField]
        private bool autoGenerateRegionGrid = true;

        [SerializeField] private Vector2Int gridSize = new(4, 4);
        [SerializeField] private float regionSizeMeters = 220f;
        [SerializeField] private Vector3 regionGridOrigin;

        /// <summary>
        ///     When on, <see cref="AnchorRegionGrid" /> replaces <see cref="regionGridOrigin" /> with an origin
        ///     derived from the player's position the first time a real player position is available.
        /// </summary>
        /// <remarks>
        ///     WHY THIS EXISTS. <see cref="regionGridOrigin" /> was read here and assigned NOWHERE, so the grid was
        ///     pinned to whatever the scene authored - (0,0,0), spanning 0-880 m - while the player spawns around
        ///     (9760, 31, 7990). Every region was therefore ~12 km away and judged Abstract, which meant no
        ///     materialisation ever happened and "near the player" was not a predicate the layer system could
        ///     express. A hard-coded world coordinate would be wrong for every session; the player position is the
        ///     one input that survives a reseed, a new game and a loaded save.
        ///     <para>
        ///         Turned OFF, the grid falls back to the serialized <c>regionGridOrigin</c> - which is still the
        ///         authored value and still settable in the Inspector, so nothing about the old behaviour is lost.
        ///     </para>
        /// </remarks>
        [SerializeField] private bool anchorGridToPlayerOnSessionStart = true;

        [SerializeField] private List<Region> regions = new();

        [Header("Runtime Conversion")] [SerializeField]
        private RegionZombieMaterializer zombieSpawner;

        [SerializeField] private SurvivorSpawner survivorSpawner;
        [SerializeField] private float reducedLayerBrainTickInterval = 1f;

        [Tooltip("Region zombies a region may add per layer evaluation while topping up to the outbreak target.")]
        [SerializeField] [Min(1)]
        private int maxRegionZombieSpawnsPerEvaluation = 4;

        [Header("Debug")] [SerializeField] private bool drawRegionBoundaries = true;

        private readonly Dictionary<ZombieController, float> _baselineBrainTicks = new();
        private readonly HashSet<Region> _zombieMaterializedRegions = new();

        private bool _gridAnchored;

        public IReadOnlyList<Region> Regions => regions;

        /// <summary>
        ///     Binds the two materialisers this manager drives.
        /// </summary>
        /// <remarks>
        ///     THIS EXISTS BECAUSE THE FIELDS ARE PRIVATE <c>[SerializeField]</c> AND CANNOT BE WIRED FROM
        ///     RUNTIME CODE. <c>SerializedObject</c> is editor-only, so a runtime provisioner has no way to
        ///     fill them - which is exactly why <see cref="WorldRuntimeProvisioner" /> deliberately skipped
        ///     creating this component: created alone via <c>AddComponent</c>, both references stay null and
        ///     every hop below is null-conditional, so the whole region path silently does nothing.
        ///     <para>
        ///     The hazard was never creating this component at runtime; it was creating it ALONE. Created
        ///     together with its dependencies and bound here, it is safe.
        ///     </para>
        /// </remarks>
        public void BindMaterializers(RegionZombieMaterializer zombieMaterializer, SurvivorSpawner survivors)
        {
            zombieSpawner = zombieMaterializer;
            survivorSpawner = survivors;
        }

        private void OnDrawGizmosSelected()
        {
            if (!drawRegionBoundaries) return;

            regions.Where(region => region != null).ToList().ForEach(region =>
            {
                Gizmos.color = GetLayerColor(region.ActiveLayer);
                Gizmos.DrawWireCube(region.bounds.center, region.bounds.size);
            });
        }

        public void InitializeRegions()
        {
            if (!autoGenerateRegionGrid || regions.Count > 0) return;

            GenerateRegionGrid();
        }

        /// <summary>
        ///     Places the whole grid so the player stands at the CENTRE of one region, then regenerates it there.
        /// </summary>
        /// <returns>True only on the call that actually anchored, so a repeat call is free and silent.</returns>
        /// <remarks>
        ///     CALLED ONCE PER SESSION, FROM <c>WorldSimulationManager.RefreshSimulationLayers</c> - the point in the
        ///     tick where the player position is known and where the order is enforced: anchor, then seed the
        ///     abstract simulation, then convert regions.
        ///     <see cref="WorldSimulationManager.InitializeSimulation" /> runs during the world load, before the
        ///     player exists, so its tracked transform is normally null; the first
        ///     <c>RefreshSimulationLayers</c> is the earliest moment this can be anchored. The latch makes every
        ///     later call a single bool compare - the refresh runs four times a second from the chunk-streaming
        ///     tick, not per frame, and it does not regenerate anything after the first one.
        ///     <para>
        ///         WHY THE PLAYER LANDS ON A CENTRE RATHER THAN THE GRID SIMPLY COVERING THEM.
        ///         <c>WorldSimulationLayerUtility.GetLayer</c> compares the distance from the player to each region's
        ///         CENTRE against 80 m (Full) and 250 m (Reduced). A 220 m cell's centre can be up to 155.6 m from a
        ///         player standing inside it, so a grid merely centred on the player would put their OWN cell in the
        ///         Reduced band, and a grid snapped to a world lattice would do the same roughly half the time. The
        ///         only origin for which "Full" means "the cell you are standing in" is one that puts a centre under
        ///         the player. The cost is that region identity follows the player rather than the world; that is
        ///         the trade, and making the layer predicate mean something is worth it.
        ///     </para>
        /// </remarks>
        public bool AnchorRegionGrid(Vector3 playerPosition)
        {
            if (!autoGenerateRegionGrid || !anchorGridToPlayerOnSessionStart || _gridAnchored) return false;

            _gridAnchored = true;

            var authored = regionGridOrigin;
            regionGridOrigin = ComputeAnchoredGridOrigin(playerPosition);
            GenerateRegionGrid();

            Debug.Log("[RegionManager] Region grid anchored to the player: origin " + authored + " -> " +
                      regionGridOrigin + "; grid " + gridSize.x + "x" + gridSize.y + " of " + regionSizeMeters +
                      " m cells, player at " + playerPosition + ".", this);

            return true;
        }

        /// <summary>
        ///     The origin that puts <paramref name="playerPosition" /> at the centre of the middle region.
        /// </summary>
        /// <remarks>
        ///     <see cref="GenerateRegionGrid" /> centres region (x,y) at <c>origin + (x + 0.5, 0, y + 0.5) *
        ///     regionSizeMeters</c>, so solving for centre index <c>gridSize / 2</c> gives this. The player's Y is
        ///     carried into the origin on purpose: region <c>bounds</c> are 120 m tall and every abstract seed and
        ///     runtime spawn uses <c>bounds.center.y</c>, so anchoring at the player's altitude at least puts that
        ///     plane at the height the player is actually at instead of at 0. It is still NOT a terrain or NavMesh
        ///     projection - spawned entities can and do sit off the ground, which is a separate, known defect.
        /// </remarks>
        private Vector3 ComputeAnchoredGridOrigin(Vector3 playerPosition)
        {
            var size = Mathf.Max(1f, regionSizeMeters);
            var centreX = Mathf.Max(1, gridSize.x) / 2;
            var centreY = Mathf.Max(1, gridSize.y) / 2;

            return new Vector3(
                playerPosition.x - (centreX + 0.5f) * size,
                playerPosition.y,
                playerPosition.z - (centreY + 0.5f) * size);
        }

        public void RefreshRegionLayers(Vector3 playerPosition, float fullRange, float reducedRange)
        {
            RefreshRegionLayers(playerPosition, fullRange, reducedRange, int.MaxValue);
        }

        /// <summary>
        ///     Updates region simulation layers with a per-call cap to spread layer transitions across ticks (streaming budgets).
        /// </summary>
        public void RefreshRegionLayers(Vector3 playerPosition, float fullRange, float reducedRange,
            int maxLayerTransitions)
        {
            if (regions.Count == 0) return;

            if (maxLayerTransitions <= 0) return;

            if (maxLayerTransitions >= regions.Count)
            {
                foreach (var region in regions)
                {
                    if (region == null) continue;

                    var distance = Vector3.Distance(playerPosition, region.Center);
                    var targetLayer = WorldSimulationLayerUtility.GetLayer(distance, fullRange, reducedRange);
                    SetRegionLayer(region, targetLayer);
                }

                return;
            }

            var pending = new List<(Region region, WorldSimulationLayer targetLayer, float distance)>();
            foreach (var region in regions)
            {
                if (region == null) continue;

                var distance = Vector3.Distance(playerPosition, region.Center);
                var targetLayer = WorldSimulationLayerUtility.GetLayer(distance, fullRange, reducedRange);
                if (region.ActiveLayer == targetLayer)
                {
                    TryMaterializeZombies(region, targetLayer);
                    continue;
                }

                pending.Add((region, targetLayer, distance));
            }

            if (pending.Count == 0) return;

            pending.Sort((a, b) => a.distance.CompareTo(b.distance));

            var limit = Mathf.Min(maxLayerTransitions, pending.Count);
            for (var i = 0; i < limit; i++)
            {
                var entry = pending[i];
                SetRegionLayer(entry.region, entry.targetLayer);
            }
        }

        public void UpdateRegionStatsFromSimulation(HordeManager hordeManager, SurvivorManager survivorManager)
        {
            foreach (var region in regions)
            {
                if (region == null) continue;

                var hordePopulation = hordeManager != null ? hordeManager.CountPopulationInRegion(region.regionId) : 0;
                var survivorPopulation =
                    survivorManager != null ? survivorManager.CountMembersInRegion(region.regionId) : 0;

                region.zombiePopulation = Mathf.Max(0, hordePopulation);

                var denominator = Mathf.Max(1f, survivorPopulation + region.zombiePopulation);
                region.dangerLevel = Mathf.Clamp01(region.zombiePopulation / denominator);

                // Blend in scarcity, weather, and active event modifiers when available.
                if (CoreEventBus.Instance != null)
                {
                    // Additional pressure sources can be polled through published world state events.
                    // For now dangerLevel alone drives the simulation layer decisions.
                }
            }
        }

        private void SetRegionLayer(Region region, WorldSimulationLayer targetLayer)
        {
            if (region.ActiveLayer == targetLayer)
            {
                // The outbreak gate can open while the region is already materialized, and no layer change
                // will ever revisit it. Re-check the zombie half on every evaluation so those regions catch up.
                TryMaterializeZombies(region, targetLayer);
                return;
            }

            switch (targetLayer)
            {
                case WorldSimulationLayer.Full:
                    EnsureRuntimeEntities(region);
                    ApplyFullSimulation(region);
                    break;

                case WorldSimulationLayer.Reduced:
                    EnsureRuntimeEntities(region);
                    ApplyReducedSimulation(region);
                    break;

                case WorldSimulationLayer.Abstract:
                default:
                    ConvertRuntimeToAbstract(region);
                    break;
            }

            region.ActiveLayer = targetLayer;
        }

        private void EnsureRuntimeEntities(Region region)
        {
            if (region == null) return;

            // RuntimeMaterialized covers everything this pass can materialize (survivors and any future
            // non-zombie entity). Zombies are tracked separately because the outbreak gate may be closed
            // now and open later, and a gated pass must not latch them as done.
            if (!region.RuntimeMaterialized)
            {
                survivorSpawner?.SpawnForRegion(region, region.survivorGroups, region.RuntimeSurvivors);
                region.RuntimeMaterialized = true;
            }

            EnsureZombieEntities(region);

            // Sub-cell staggering: if the region is large, break materialization into
            // smaller batches in future streaming passes to avoid a single-frame spike.
            // The regionSizeMeters field on RegionManager controls granularity.
        }

        /// <summary>
        ///     Tops the region up toward the outbreak-ramped target, adding at most
        ///     <see cref="maxRegionZombieSpawnsPerEvaluation" /> zombies per evaluation.
        /// </summary>
        /// <remarks>
        ///     WHY THE TARGET IS RE-COMPUTED HERE RATHER THAN LATCHED. The gate can open while a region is
        ///     already materialised - no layer change will ever revisit it - and the multiplier rises every day
        ///     after that. A one-way "materialised" latch therefore either releases the whole population on the
        ///     opening frame (the day-2 burst) or never lets the population grow with the ramp. The latch is now
        ///     written only once the runtime count actually reaches the target; until then each evaluation adds
        ///     at most the per-region budget. De-materialisation is untouched: it still stores the observed
        ///     population in <see cref="RegionZombieMaterializer.ConvertRegionRuntimeToData" />.
        /// </remarks>
        private void EnsureZombieEntities(Region region)
        {
            if (region == null || zombieSpawner == null) return;

            if (!OutbreakGate.AllowsSpawning)
            {
                OutbreakGate.LogResolvedStateOnce(this);
                return;
            }

            var target = OutbreakGate.ResolveRegionZombieTarget(region.zombiePopulation,
                OutbreakGate.SpawnRateMultiplier);

            if (target <= 0) return;

            if (region.RuntimeZombies.Count == target)
            {
                _zombieMaterializedRegions.Add(region);
                return;
            }

            var budget = Mathf.Max(1, maxRegionZombieSpawnsPerEvaluation);
            zombieSpawner.SpawnForRegion(region, target, region.RuntimeZombies, budget);

            if (region.RuntimeZombies.Count >= target) _zombieMaterializedRegions.Add(region);
            else _zombieMaterializedRegions.Remove(region);
        }

        private void TryMaterializeZombies(Region region, WorldSimulationLayer targetLayer)
        {
            if (region == null || targetLayer == WorldSimulationLayer.Abstract) return;
            if (!region.RuntimeMaterialized) return;

            EnsureZombieEntities(region);
        }

        private void ConvertRuntimeToAbstract(Region region)
        {
            if (!region.RuntimeMaterialized) return;

            zombieSpawner?.ConvertRegionRuntimeToData(region);

            // A main-character-only world start materialises nothing to convert, and the conversion's first act is
            // to CLEAR region.survivorGroups - which would erase abstract population that was never materialised.
            // Any runtime survivor (e.g. from a later recruitment) makes the conversion meaningful again.
            if (!WorldStartPopulation.ShouldPreserveAbstractSurvivors(
                    WorldStartPopulation.OnlyMainCharacter, region.RuntimeSurvivors.Count))
                survivorSpawner?.ConvertRegionRuntimeToData(region);

            region.RuntimeZombies.Clear();
            region.RuntimeSurvivors.Clear();
            region.RuntimeMaterialized = false;
            _zombieMaterializedRegions.Remove(region);
        }

        private void ApplyFullSimulation(Region region)
        {
            foreach (var runtimeZombie in region.RuntimeZombies)
                ConfigureRuntimeEntity(runtimeZombie != null ? runtimeZombie.gameObject : null, false);

            foreach (var runtimeSurvivor in region.RuntimeSurvivors)
                ConfigureRuntimeEntity(runtimeSurvivor != null ? runtimeSurvivor.gameObject : null, false);
        }

        private void ApplyReducedSimulation(Region region)
        {
            // Apply reduced simulation: animate at lower tick rate via SetTickIntervalExternal.
            foreach (var runtimeZombie in region.RuntimeZombies)
                ConfigureRuntimeEntity(runtimeZombie != null ? runtimeZombie.gameObject : null, true);

            foreach (var runtimeSurvivor in region.RuntimeSurvivors)
                ConfigureRuntimeEntity(runtimeSurvivor != null ? runtimeSurvivor.gameObject : null, true);

            // Reduced entities use only transform/velocity updates; heavy physics and
            // complex utility scoring are skipped until the region enters Full layer.
        }

        private void ConfigureRuntimeEntity(GameObject entity, bool reduced)
        {
            if (entity == null) return;

            var animators = entity.GetComponentsInChildren<Animator>(true);

            foreach (var animator in animators) animator.enabled = !reduced;

            var bodies = entity.GetComponentsInChildren<Rigidbody>(true);

            foreach (var body in bodies) body.isKinematic = reduced;

            var brain = entity.GetComponent<ZombieController>();

            if (brain == null) return;

            if (!_baselineBrainTicks.ContainsKey(brain)) _baselineBrainTicks.Add(brain, brain.AITickInterval);

            var baselineTick = _baselineBrainTicks[brain];
            var targetTick = reduced ? Mathf.Max(baselineTick, reducedLayerBrainTickInterval) : baselineTick;
            brain.SetAITickInterval(targetTick);

            // When switching to reduced mode disable NavMesh agent steering;
            // the entity is repositioned using direct transform moves each slow tick.
            var agent = entity.GetComponent<NavMeshAgent>();

            if (agent == null) return;

            // The opposite transition switches the agent on, and an agent enabled with no NavMesh under it
            // only logs "Failed to create agent" and leaves the unit off-mesh until Update catches it a
            // frame later. Re-assert the same hold the spawners use before activation instead; a baked or
            // local NavMesh keeps today's immediate enable.
            if (!reduced && !RuntimeNavMeshReadiness.Ready
                && !UnitNavUtils.IsNavMeshReadyAt(entity.transform.position))
            {
                var controller = brain.Controller;

                if (controller != null)
                {
                    controller.HoldAgentBeforeActivation();
                    return;
                }
            }

            agent.enabled = !reduced;
        }

        private void GenerateRegionGrid()
        {
            regions.Clear();
            _zombieMaterializedRegions.Clear();

            foreach (var y in Enumerable.Range(0, Mathf.Max(1, gridSize.y)))
            {
                foreach (var x in Enumerable.Range(0, Mathf.Max(1, gridSize.x)))
                {
                    var center = regionGridOrigin +
                                 new Vector3((x + 0.5f) * regionSizeMeters, 0f, (y + 0.5f) * regionSizeMeters);

                    var region = new Region
                    {
                        regionId = $"Region_{x}_{y}",
                        bounds = new Bounds(center, new Vector3(regionSizeMeters, 120f, regionSizeMeters)),
                        zombiePopulation = Random.Range(8, 35),
                        lootLevel = Random.Range(0.25f, 0.85f),
                        dangerLevel = Random.Range(0.2f, 0.8f)
                    };

                    regions.Add(region);
                }
            }
        }

        private static Color GetLayerColor(WorldSimulationLayer layer)
        {
            switch (layer)
            {
                case WorldSimulationLayer.Full:
                    return new Color(0.2f, 1f, 0.2f, 1f);
                case WorldSimulationLayer.Reduced:
                    return new Color(1f, 0.75f, 0.2f, 1f);
                case WorldSimulationLayer.Abstract:
                default:
                    return new Color(0.7f, 0.7f, 1f, 1f);
            }
        }
    }
}