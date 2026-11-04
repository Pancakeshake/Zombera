using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Stamps road corridors into Unity terrains via RoadTerrainStamper + mutation commit.</summary>
    public sealed class StampInfrastructureTerrainStage : WorldBuildStageBase
    {
        private readonly List<WorldTileCoord> _tiles = new(64);
        private readonly List<Terrain> _changedTerrains = new(64);

        public StampInfrastructureTerrainStage() : base(WorldBuildStageId.StampInfrastructureTerrain)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context?.Artifacts?.Roads == null)
                throw new WorldBuildStageException(Descriptor.Id, "RoadNetworkRuntime is required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.05f, "Stamping infrastructure terrain");

            var settings = context.Profile?.RoadNetworkSettings;
            var catalog = context.WorldBuilder?.TileCatalog;
            if (catalog == null || settings == null)
            {
                context.Progress?.Report(Descriptor.Id, 1f, "Stamp skipped (missing catalog/settings)");
                yield break;
            }

            WorldBuildScopeUtility.CollectTiles(context.Scope, context.Session, _tiles);
            InstallWaterProtection(context);

            // PROOF THE RAMP WRITES CAN HAPPEN. v3.2's ramp block was unreachable for every highway and nothing
            // counted the ramp heights, so a zero could pass as a result. Reset, then log what actually ran.
            RampStampCounters.Reset();
            CountRampEnds(context.Artifacts.Crossings);

            // The claims the embankment may not run into. Built per run from the same artifacts the stamp reads;
            // nothing here is a static mask that a replay or a domain reload could leave stale.
            var rampGuard = new RampEmbankmentGuard(
                context.Artifacts.CityPads,
                context.Artifacts.Roads,
                context.Artifacts.Tunnels,
                context.Artifacts.Hydrology,
                capStepMeters: settings.RampCapStepMeters);

            var stampPass = StampScopedTiles(context, catalog, settings, rampGuard);
            while (stampPass.MoveNext())
                yield return stampPass.Current;

            Debug.Log("[RoadTerrainStamper] highway ramp stamp: " + RampStampCounters.Describe());

            context.WorldBuilder?.TerrainMutation?.StampRoads(
                context.Artifacts.Roads,
                context.Artifacts.Crossings,
                _changedTerrains);

            if (context.WorldBuilder?.TerrainMutation is WorldTerrainMutationService mutation)
            {
                var commit = mutation.CommitDirtyTiles();
                while (commit.MoveNext())
                    yield return commit.Current;
            }

            var roadSettings = context.Profile?.RoadNetworkSettings;
            if (roadSettings != null && roadSettings.tunnelEnterable)
                TunnelTerrainHoleApplicator.ApplyMouthHoles(context.Artifacts.Tunnels, roadSettings);

            WorldTerrainNeighborUtility.StitchAndLink(catalog);
            AdvanceInfrastructureReady(catalog);

            ClearWaterProtection(context);
            context.Progress?.Report(Descriptor.Id, 1f, "Infrastructure stamped");
        }

        private IEnumerator StampScopedTiles(
            WorldBuildContext context,
            WorldTileCatalog catalog,
            RoadNetworkSettings settings,
            RampEmbankmentGuard rampGuard)
        {
            var roads = context.Artifacts.Roads.Roads;
            var crossings = context.Artifacts.Crossings;
            _changedTerrains.Clear();

            for (var t = 0; t < _tiles.Count; t++)
            {
                context.Cancellation.ThrowIfRequested();
                if (!catalog.TryGetTile(_tiles[t], out var info) || info.Terrain == null)
                    continue;

                if (RoadTerrainStamper.StampRoadsIntoTerrain(
                        info.Terrain, roads, settings, info.WorldRectXZ, crossings,
                        alphamapOnlyForHighways: true, embankmentGuard: rampGuard))
                    _changedTerrains.Add(info.Terrain);

                if (t % 2 != 0)
                    continue;

                context.Progress?.Report(
                    Descriptor.Id,
                    0.1f + 0.7f * ((t + 1f) / _tiles.Count),
                    $"Stamped {t + 1}/{_tiles.Count}");
                yield return null;
            }
        }

        /// <summary>
        ///     One count per stored ramp end, before any tile is stamped. v3.5 makes "walked" mean "the rule found a
        ///     length at or under the cap", and an infeasible end is not walked, so these are the counts the brief
        ///     asks for (good / infeasible / bore-blocked) rather than a guess from the write totals.
        /// </summary>
        private static void CountRampEnds(System.Collections.Generic.IReadOnlyList<WaterCrossing> crossings)
        {
            if (crossings == null)
                return;

            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                NoteEnd(crossing.EntryRampProfile);
                NoteEnd(crossing.ExitRampProfile);
            }
        }

        private static void NoteEnd(BridgeRampProfile profile)
        {
            if (profile == null)
                return;
            RampStampCounters.NoteRampEnd(
                profile.Walked, profile.Infeasible, !profile.Walked && !profile.Infeasible);
        }

        private void AdvanceInfrastructureReady(WorldTileCatalog catalog)
        {            for (var i = 0; i < _tiles.Count; i++)
            {
                if (!catalog.TryGetTile(_tiles[i], out var info)) continue;
                if (info.State == WorldTileState.TerrainReady)
                    catalog.TryTransition(_tiles[i], WorldTileState.TerrainReady, WorldTileState.InfrastructureReady);
            }
        }

        private static void InstallWaterProtection(WorldBuildContext context)
        {
            var footprint = context.Artifacts?.Hydrology?.FootprintPlan;
            if (footprint == null)
                return;
            var clearance = context.Profile?.Water != null
                ? context.Profile.Water.MinimumBedClearance
                : 0.5f;
            context.CityBuilder?.SetWaterFootprintPlan(footprint, clearance);
        }

        private static void ClearWaterProtection(WorldBuildContext context) =>
            context.CityBuilder?.SetWaterFootprintPlan(null);
    }
}
