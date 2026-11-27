using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Systems;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.State;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    /// Builds city road meshes via <see cref="CityPrefabRoadNetworkBuilder"/> procedural mesh path.
    /// EasyRoads authoring is not used; the stage fails if no city builder is present.
    /// </summary>
    public sealed class BuildEasyRoadsMeshesStage : WorldBuildStageBase
    {
        private readonly List<RoadPolyline> _cityPolylines = new(256);

        public BuildEasyRoadsMeshesStage() : base(WorldBuildStageId.BuildEasyRoadsMeshes)
        {
        }

        /// <summary>
        ///     This stage's input contract, evaluated by the runner BEFORE the stage is allowed to run.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         WHY THIS EXISTS. This stage CLEARS the generated road network and then rebuilds it, so
        ///         one that cannot finish leaves less behind than it found. Measured: invoked against a
        ///         session whose upstream artifacts were absent, it deleted the 342 asphalt strips, the
        ///         473 named areas, the tunnels, the bridges and every street prop, rebuilt 43,124 verts
        ///         of asphalt where the world had far more, and only then failed in the world-state commit
        ///         on dangling region references. Refusing up front costs nothing; that cost a world.
        ///     </para>
        ///     <para>
        ///         The checks are the ones whose absence genuinely means "this session was never built as
        ///         far as the Roads block". <see cref="WorldBuildArtifacts.HighwayCorridorsBakedPostRefine"/>
        ///         is the same flag the fast-iteration fallback keys on, and it was the one that was false
        ///         in the run above - it is the sharpest single signal that Refine has not run here.
        ///     </para>
        /// </remarks>
        public static string CheckReadiness(WorldBuildContext context)
        {
            if (context == null)
                return "no build context was supplied.";

            if (context.CityBuilder == null)
                return "CityPrefabRoadNetworkBuilder is missing from the open scene(s).";

            var artifacts = context.Artifacts;
            if (artifacts == null)
                return "the build context carries no artifact bag.";

            if (artifacts.Landforms == null)
                return "the Landforms artifact is missing - this session has not been built as far as the " +
                       "Roads block. Run GenerateBaseLandforms onward first.";

            if (artifacts.Sites == null)
                return "the Sites artifact is missing - run SelectCitySitesAndLandmarks first.";

            if (artifacts.Roads?.Roads == null || artifacts.Roads.Roads.Count == 0)
                return "the Roads artifact is empty - run PlanRoadsAndHighways and " +
                       "RefineRoadsAgainstTerrain first.";

            if (!artifacts.HighwayCorridorsBakedPostRefine)
                return "HighwayCorridorsBakedPostRefine is false, so highway corridors were never carved " +
                       "and baked to the heightmaps - RefineRoadsAgainstTerrain has not run in this " +
                       "session. Rebuilding roads now would clear the existing network and rebuild it " +
                       "against unbaked corridors.";

            return null;
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context == null)
                throw new WorldBuildStageException(Descriptor.Id, "Context is null.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.05f, "Building procedural city road meshes");

            var cityBuilder = context.CityBuilder;
            if (cityBuilder == null)
            {
                throw new WorldBuildStageException(
                    Descriptor.Id,
                    "CityPrefabRoadNetworkBuilder is required for procedural road meshes (EasyRoads fallback removed).");
            }

            var build = RunCityRoadBuild(context, cityBuilder);
            while (build.MoveNext())
                yield return build.Current;
        }

        private IEnumerator RunCityRoadBuild(WorldBuildContext context, CityPrefabRoadNetworkBuilder cityBuilder)
        {
            var previousRecordUndo = cityBuilder.RecordTerrainUndo;
            var previousWriteHeights = cityBuilder.WriteRoadTerrainHeightmaps;
            var previousFastQuality = cityBuilder.UseFastRoadBuildQuality;
            cityBuilder.RecordTerrainUndo = context.Options != null && context.Options.RecordTerrainUndo;
            cityBuilder.WriteRoadTerrainHeightmaps = ResolveWriteRoadTerrainHeightmaps(context);
            cityBuilder.UseFastRoadBuildQuality = context.Options != null &&
                                                context.Options.RoadBuildQuality == RoadBuildQualityMode.FastIteration;
            cityBuilder.ConfigureFinalRoadInfrastructure(
                context.Artifacts,
                context.WorldBuilder?.TerrainQuery,
                context.WorldBuilder?.HydrologyQuery,
                context.Profile?.Hydrology);
            cityBuilder.SetWaterFootprintPlan(
                context.Artifacts?.Hydrology?.FootprintPlan,
                context.Profile?.Water != null
                    ? context.Profile.Water.MinimumBedClearance
                    : 0.5f);

            // World highway chords / tunnels must reach Combined_* asphalt — never reuse stale meshes.
            InvalidateStaleRoadCache(context, cityBuilder);

            ProceduralRoadSystem roadSystem = null;
            var previousDefer = false;

            try
            {
                cityBuilder.AlignLayoutToWorldSession(
                    context.Session,
                    context.Artifacts?.Sites,
                    context.WorldBuilder?.TileCatalog);
                cityBuilder.FinalizeRegionSitesForWorldBuild(
                    context.Session,
                    context.WorldBuilder?.TileCatalog);

                // Legacy EasyRoads purge on clear may still run; defer it during generation.
                roadSystem = cityBuilder.GetComponentInChildren<ProceduralRoadSystem>();
                previousDefer = roadSystem != null && roadSystem.DeferEasyRoadsPurgeOnClear;
                if (roadSystem != null)
                    roadSystem.DeferEasyRoadsPurgeOnClear = true;

                var fast = context.Options != null && context.Options.FastRoads;
                if (fast)
                {
                    RunFastRoadGeneration(cityBuilder);
                }
                else
                {
                    var routine = cityBuilder.GenerateCityRoadNetworkRoutine();
                    while (routine.MoveNext())
                    {
                        context.Cancellation.ThrowIfRequested();
                        yield return routine.Current;
                    }
                }
            }
            finally
            {
                if (roadSystem != null)
                    roadSystem.DeferEasyRoadsPurgeOnClear = previousDefer;
                cityBuilder.RecordTerrainUndo = previousRecordUndo;
                cityBuilder.WriteRoadTerrainHeightmaps = previousWriteHeights;
                cityBuilder.UseFastRoadBuildQuality = previousFastQuality;
                cityBuilder.ClearFinalRoadInfrastructureConfiguration();
                cityBuilder.ClearPipelineWorldBounds();
            }

            if (!cityBuilder.HasGeneratedRoadNetwork)
            {
                cityBuilder.ClearGeneratedRoads();
                throw new WorldBuildStageException(
                    Descriptor.Id,
                    "City road generation finished without a published road network.");
            }

            cityBuilder.CopyGeneratedRoadPolylines(_cityPolylines);
            var placeSw = System.Diagnostics.Stopwatch.StartNew();
            PlaceMountainTunnels(context, cityBuilder, _cityPolylines);
            cityBuilder.LastTunnelPlaceMs = placeSw.ElapsedMilliseconds;

            placeSw.Restart();
            PlaceWaterCrossingBridges(context, cityBuilder, _cityPolylines);
            cityBuilder.LastBridgePlaceMs = placeSw.ElapsedMilliseconds;

            context.Artifacts.SetCityGeneratedRoads(new List<RoadPolyline>(_cityPolylines));
            PublishCityRoads(context);
            SyncPolylineRoadGraph(cityBuilder);
            Debug.Log(
                "[BuildEasyRoadsMeshesStage] Infrastructure place: tunnels=" +
                cityBuilder.LastTunnelPlaceMs + "ms bridges=" + cityBuilder.LastBridgePlaceMs + "ms.",
                cityBuilder);

            context.Progress?.Report(
                Descriptor.Id,
                1f,
                $"Procedural city roads built (polylines={_cityPolylines.Count}, regionSeed={cityBuilder.LastBuiltRegionSeed})");
        }

        /// <summary>Drops cached road meshes when world highways/tunnels would be overlaid on stale asphalt.</summary>
        private static void InvalidateStaleRoadCache(WorldBuildContext context, CityPrefabRoadNetworkBuilder cityBuilder)
        {
            var artifacts = context.Artifacts;
            if (artifacts?.Roads == null && (artifacts?.Tunnels == null || artifacts.Tunnels.Count == 0))
                return;
            cityBuilder.InvalidateRoadCache("world highways / tunnels present");
        }

        private static void RunFastRoadGeneration(CityPrefabRoadNetworkBuilder cityBuilder)
        {
            if (!cityBuilder.CanReuseCachedRoadsForCurrentBuild())
                cityBuilder.ClearGeneratedRoads();
            cityBuilder.GenerateCityRoadNetwork();
        }

        private static void PlaceMountainTunnels(
            WorldBuildContext context,
            CityPrefabRoadNetworkBuilder cityBuilder,
            IReadOnlyList<RoadPolyline> completeRoads)
        {
            var settings = context.Profile?.RoadNetworkSettings
                           ?? cityBuilder.HubRoadNetworkSettings;
            var tunnels = context.Artifacts?.Tunnels;
            if (settings == null || tunnels == null || tunnels.Count == 0)
                return;

            if (settings.tunnelMidPrefab == null)
            {
                throw new WorldBuildStageException(
                    WorldBuildStageId.BuildEasyRoadsMeshes,
                    "missing_tunnel_mid: Mountain tunnels require tunnelMidPrefab " +
                    $"({tunnels.Count} tunnel span(s) present).");
            }

            var snapped = new System.Collections.Generic.List<MountainTunnel>(tunnels.Count);
            for (var i = 0; i < tunnels.Count; i++)
                snapped.Add(tunnels[i]);
            TunnelMouthMarkerUtility.ApplySceneMarkersInPlace(snapped);
            context.Artifacts.SetTunnels(snapped);
            MountainTunnelBuildCache.Set(snapped);

            var artifactRoads = context.Artifacts.Roads?.Roads;
            var artifactLinks = artifactRoads != null
                ? HighwayTunnelApproachLinker.SnapHighwaysToTunnelMouths(artifactRoads, snapped)
                : 0;
            var meshLinks = completeRoads != null
                ? HighwayTunnelApproachLinker.SnapHighwaysToTunnelMouths(completeRoads, snapped)
                : 0;

            if (completeRoads != null && completeRoads.Count > 0)
            {
                if (BridgeStepWillRebuildAsphalt(context, settings, completeRoads))
                {
                    // The bridge step below rebuilds the SAME completeRoads, and RebuildAsphalt starts by
                    // clearing the asphalt folder: this tunnel-step output is destroyed unread. Skip it.
                    Debug.Log(
                        $"[BuildEasyRoadsMeshesStage] Tunnel approach link: tunnels={snapped.Count} " +
                        $"artifactHighwaysLinked={artifactLinks} meshHighwaysLinked={meshLinks} " +
                        "asphalt rebuild deferred to bridge step.");
                }
                else
                {
                    var strips = RebuildApproachAsphalt(cityBuilder, completeRoads, settings);
                    Debug.Log(
                        $"[BuildEasyRoadsMeshesStage] Tunnel approach link: tunnels={snapped.Count} " +
                        $"artifactHighwaysLinked={artifactLinks} meshHighwaysLinked={meshLinks} " +
                        $"asphaltStrips={strips}.");
                }
            }

            try
            {
                var placer = new TunnelMeshPlacer();
                placer.Place(snapped, cityBuilder.transform, settings);
            }
            catch (System.Exception ex) when (ex is not WorldBuildStageException)
            {
                throw new WorldBuildStageException(
                    WorldBuildStageId.BuildEasyRoadsMeshes,
                    "Failed placing mountain tunnel kits.",
                    ex);
            }

            Debug.Log(
                $"[BuildEasyRoadsMeshesStage] Placed {snapped.Count} mountain tunnel bore(s) " +
                $"(enterable={settings.tunnelEnterable}; stretched bore entry→exit).");

            if (settings.tunnelEnterable)
            {
                TunnelTerrainHoleApplicator.ApplyMouthHoles(snapped, settings);
                TunnelNavMeshBakeHooks.EnqueueOverlappingFloorsIfPresent();
            }
        }

        private static float SampleTerrainHeight(Vector2 xz)
        {
            return CityTerrainFootprintFlattener.TrySampleTerrainHeightmap(xz, out var height)
                ? height
                : 0f;
        }

        /// <summary>
        ///     One asphalt rebuild for the stage's approach-link path. The sampler is created per rebuild, so
        ///     it reads <c>Terrain.activeTerrains</c> once instead of once per sample, and its arithmetic
        ///     lookup returns the same tiles (and bits) the linear scan returned.
        /// </summary>
        private static int RebuildApproachAsphalt(
            CityPrefabRoadNetworkBuilder cityBuilder,
            IReadOnlyList<RoadPolyline> completeRoads,
            RoadNetworkSettings settings)
        {
            var sampler = new ActiveTerrainHeightSampler();
            var options = RebuildGroundClampOptions(settings, sampler);
            options.CityHeightProfiles = cityBuilder.PartialRoadHeightProfiles;
            if (options.CityHeightProfiles != null)
                options.JunctionHeight = point => cityBuilder.SamplePartialRoadHeight(
                    point, sampler.Sample(point), Mathf.Max(0f, settings.roadSurfaceLiftMeters));
            return ProceduralCityRoadBuilder.RebuildAsphalt(
                cityBuilder.transform,
                completeRoads,
                settings,
                sampler.Sample,
                options);
        }

        /// <summary>
        ///     Rebuild options for a corridor whose terrain is already final: the RAW terrain as the ground reference,
        ///     so each rebuilt vertex is lifted clear of ground that rises above it.
        /// </summary>
        /// <remarks>
        ///     The rebuilds already apply the network's own <c>roadSurfaceLiftMeters</c> inside
        ///     <c>ProceduralCityRoadBuilder</c>, so this must hand over the BARE ground. Adding the lift here as well
        ///     would float every rebuilt strip by one lift above the rest of the network.
        /// </remarks>
        private static ProceduralCityRoadBuildOptions RebuildGroundClampOptions(RoadNetworkSettings settings) =>
            new()
            {
                GroundHeight = SampleTerrainHeight,
                GroundClearanceMeters = settings != null ? settings.roadGroundClearanceMeters : 0f
            };

        /// <summary>Clamp options over the cached sampler: same closed-rect first-wins result, no per-sample scan.</summary>
        private static ProceduralCityRoadBuildOptions RebuildGroundClampOptions(
            RoadNetworkSettings settings,
            ActiveTerrainHeightSampler sampler) =>
            new()
            {
                GroundHeight = sampler.Sample,
                GroundClearanceMeters = settings != null ? settings.roadGroundClearanceMeters : 0f
            };

        /// <summary>
        ///     True when <see cref="PlaceWaterCrossingBridges" /> will run its own asphalt rebuild over the same
        ///     <paramref name="completeRoads" /> list, so this tunnel-step rebuild can only be destroyed unread.
        /// </summary>
        private static bool BridgeStepWillRebuildAsphalt(
            WorldBuildContext context,
            RoadNetworkSettings settings,
            IReadOnlyList<RoadPolyline> completeRoads)
        {
            var crossings = context?.Artifacts?.Crossings;
            return settings != null &&
                   crossings != null && crossings.Count > 0 &&
                   completeRoads != null && completeRoads.Count > 0;
        }

        private static void PlaceWaterCrossingBridges(
            WorldBuildContext context,
            CityPrefabRoadNetworkBuilder cityBuilder,
            IReadOnlyList<RoadPolyline> completeRoads)
        {
            var settings = context.Profile?.RoadNetworkSettings
                           ?? cityBuilder.HubRoadNetworkSettings;
            var crossings = context.Artifacts?.Crossings;
            if (settings == null || crossings == null || crossings.Count == 0)
                return;

            if (HasBridgeSpans(crossings) && settings.bridgeMidPrefab == null)
            {
                throw new WorldBuildStageException(
                    WorldBuildStageId.BuildEasyRoadsMeshes,
                    "missing_bridge_mid: Bridge/Causeway crossings require bridgeMidPrefab.");
            }

            IReadOnlyList<ResolvedBridgeApproach> approaches;
            try
            {
                var placer = new BridgeMeshPlacer();
                approaches = placer.Place(crossings, cityBuilder.transform, settings);
            }
            catch (System.Exception ex) when (ex is not WorldBuildStageException)
            {
                throw new WorldBuildStageException(
                    WorldBuildStageId.BuildEasyRoadsMeshes,
                    "Failed placing water-crossing bridge kits: " + ex.Message,
                    ex);
            }

            var resolved = new List<ResolvedBridgeApproach>(approaches);
            WaterCrossingBuildCache.SetResolvedApproaches(resolved);
            var artifactRoads = context.Artifacts.Roads?.Roads;
            var artifactLinks = HighwayInfrastructurePolylineUtility.InsertResolvedBridgeApproaches(
                artifactRoads,
                resolved);
            var meshLinks = HighwayInfrastructurePolylineUtility.InsertResolvedBridgeApproaches(
                completeRoads,
                resolved);

            if (completeRoads != null && completeRoads.Count > 0)
            {
                var strips = RebuildApproachAsphalt(cityBuilder, completeRoads, settings);
                Debug.Log(
                    $"[BuildEasyRoadsMeshesStage] Bridge approach link: bridges={resolved.Count} " +
                    $"artifactRoadsLinked={artifactLinks} meshRoadsLinked={meshLinks} " +
                    $"asphaltStrips={strips}.");
            }
        }

        private static bool HasBridgeSpans(IReadOnlyList<WaterCrossing> crossings)
        {
            for (var i = 0; i < crossings.Count; i++)
            {
                var policy = crossings[i].Policy;
                if (policy == WaterCrossingPolicy.Bridge || policy == WaterCrossingPolicy.Causeway)
                    return true;
            }

            return false;
        }

        private static bool ResolveWriteRoadTerrainHeightmaps(WorldBuildContext context)
        {
            if (PartialCityGrading.HasPartialPad(context?.Artifacts?.CityPads))
                return true;

            var options = context?.Options;
            if (options == null || options.RoadBuildQuality != RoadBuildQualityMode.FastIteration)
                return true;

            if (!CanUseFastIterationTerrainContract(context))
            {
                Debug.LogWarning(
                    "[BuildEasyRoadsMeshesStage] Fast road iteration requested but " +
                    "city-pad or post-refine highway-corridor bake prerequisites are missing; " +
                    "falling back to Full Fidelity terrain writes.");
                return true;
            }

            Debug.Log(
                "[BuildEasyRoadsMeshesStage] Fast road iteration: using pre-baked city pads and " +
                "highway corridors; road-stage terrain mutation is disabled.");
            return false;
        }

        private static bool CanUseFastIterationTerrainContract(WorldBuildContext context)
        {
            var artifacts = context?.Artifacts;
            return artifacts?.Landforms != null &&
                   artifacts.Sites != null &&
                   artifacts.Roads != null &&
                   artifacts.HighwayCorridorsBakedPostRefine;
        }

        private static void SyncPolylineRoadGraph(CityPrefabRoadNetworkBuilder cityBuilder)
        {
            var gameplay = Object.FindFirstObjectByType<RoadGameplayService>();
            if (gameplay == null || gameplay.RoadGraph == null)
                return;

            var settings = cityBuilder.HubRoadNetworkSettings
                           ?? Resources.Load<RoadNetworkSettings>("RoadNetworkSettings");
            PolylineRoadGraphBuilder.PopulateGraph(
                gameplay.RoadGraph,
                cityBuilder.CachedPolylines,
                settings);
            gameplay.RebuildRuntimeCache();
        }

        private void PublishCityRoads(WorldBuildContext context)
        {
            if (!WorldStateStageCaptureUtility.TryGetActiveStage(context, Descriptor.Id, out var stage))
                return;

            stage.ReplaceRoads(
                RoadSourceKind.CityGenerated,
                RoadStateGenerationProjection.CreateCityGeneratedRoads(
                    context.Session,
                    context.Artifacts?.Sites,
                    _cityPolylines));
        }
    }
}
