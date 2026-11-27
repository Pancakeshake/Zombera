using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Plans and publishes wilderness POIs through <see cref="IWorldPoiSink"/>.</summary>
    public sealed class PlaceWildernessPoisStage : WorldBuildStageBase
    {
        public PlaceWildernessPoisStage() : base(WorldBuildStageId.PlaceWildernessPois)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.1f, "Placing wilderness POIs");

            if (context.Profile?.Pois == null)
                throw new WorldBuildStageException(Descriptor.Id, "WorldPoiProfile is required.");

            var artifacts = context.Artifacts;
            var regional = PlanRegionalSites(context);
            var construction = RegionalSiteScene.Install(context, regional);
            while (construction.MoveNext())
                yield return construction.Current;

            var poiSeed = WorldSubsystemSeeds.Derive(
                context.Session.Seed, context.Session.ProfileVersion, WorldSubsystemSeeds.Pois);
            var planner = new WorldPoiPlanner();
            var records = planner.Plan(
                context.Session,
                context.Profile,
                context.WorldBuilder?.TerrainQuery,
                new DeterministicRng(poiSeed),
                context.Artifacts?.Sites);
            yield return null;

            var all = new List<WorldPoiRecord>(records);
            all.AddRange(WorldRegionalSitePlanner.CreatePoiRecords(regional));
            PublishPois(context, all);
            var sink = context.WorldBuilder?.PoiSink;
            if (sink == null)
            {
                Debug.LogWarning(
                    "[PlaceWildernessPoisStage] IWorldPoiSink not bound; planned " + all.Count + " POIs.",
                    context.WorldBuilder);
            }
            else
            {
                sink.Clear(context.Scope);
                sink.Publish(all);
            }

            context.Progress?.Report(Descriptor.Id, 1f, $"POIs: {records.Count}, regional sites: {regional.Count}");
        }

        private static IReadOnlyList<RegionalSite> PlanRegionalSites(WorldBuildContext context)
        {
            var artifacts = context.Artifacts;
            var railway = artifacts.Railway;
            var conventional = railway?.IsInterchangePlan == true ? null : railway;
            var sites = WorldRegionalSitePlanner.Plan(context.Session.Seed, artifacts.Landforms,
                artifacts.Hydrology, artifacts.Sites, artifacts.Roads?.Roads, conventional, artifacts.Biomes,
                artifacts.RegionalJourneyCityStreets, artifacts.Tunnels, artifacts.Crossings);
            if (railway != null && (conventional == null || conventional.Links.Count == 0))
            {
                railway = WorldRailPlanner.PlanInterchange(artifacts.Sites, artifacts.Landforms,
                    artifacts.Hydrology, artifacts.Roads?.Roads, context.Profile.RoadNetworkSettings, sites,
                    artifacts.CityGeneratedRoads);
                artifacts.SetRailway(railway);
            }
            artifacts.SetRegionalSites(sites, context.Profile.Hydrology.SeaLevelWorldY);
            artifacts.SetPowerGrid(WorldRegionalSitePlanner.PlanPowerGrid(context.Session.Seed, artifacts.Landforms,
                artifacts.Hydrology, artifacts.Sites, artifacts.Roads?.Roads, railway, artifacts.RegionalSites));
            return artifacts.RegionalSites;
        }

        private void PublishPois(WorldBuildContext context, IReadOnlyList<WorldPoiRecord> records)
        {
            if (!WorldStateStageCaptureUtility.TryGetActiveStage(context, Descriptor.Id, out var stage))
                return;

            stage.ReplacePois(PoiStateGenerationProjection.CreatePois(context.Session, records));
            stage.SetRegionalLayout(RegionalLayoutState.Capture(context.Artifacts));
        }

    }
}
