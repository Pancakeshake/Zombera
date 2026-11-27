using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Brief 32 T2: two-pass tunnels - scan, then convert the envelope cut spans into tunnels - then carve/bake highways
    ///     with tunnel core skip + portal daylighting.
    /// </summary>
    public sealed class ResolveMountainTunnelsStage : WorldBuildStageBase
    {
        public ResolveMountainTunnelsStage() : base(WorldBuildStageId.ResolveMountainTunnels)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context?.Artifacts?.Roads == null)
                throw new WorldBuildStageException(Descriptor.Id, "RoadNetworkRuntime is required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.1f, "Scanning mountain tunnels");

            var settings = context.Profile?.RoadNetworkSettings;
            var hydrology = context.Profile?.Hydrology;
            if (settings == null || !settings.enableMountainTunnels || hydrology == null)
            {
                context.Artifacts.SetTunnels(null);
            }
            else
            {
                // Safety net: chord-rewrite any remaining ridge winders before scan/bake.
                HighwayTunnelChordRewriter.Rewrite(
                    context.Artifacts.Roads,
                    context.Artifacts.Landforms,
                    settings,
                    context.Artifacts.CityPads,
                    context.Artifacts.Crossings,
                    hydrology.SeaLevelWorldY);

                var pads = context.Artifacts.CityPads ?? BuildPadScratch(context.Artifacts.Sites);
                var tunnels = MountainTunnelScanner.ScanWithEnvelope(
                    context.Artifacts.Roads,
                    context.Artifacts.Landforms,
                    settings,
                    pads,
                    context.Artifacts.Crossings,
                    hydrology.SeaLevelWorldY,
                    orogen: context.Artifacts.Orogen);
                context.Artifacts.SetTunnels(tunnels);
                Debug.Log($"Mountain tunnel stage: {tunnels.Count} tunnel(s) from scan.");
                if (WorldFeatureExport.Enabled)
                    System.Console.WriteLine($"[W9] ResolveMountainTunnelsStage: {tunnels.Count} tunnel(s)");
            }

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.55f, "Baking highway corridors (tunnel-aware)");
            var carved = HighwayCorridorTerrainBake.CarveAndBake(
                context,
                detailSeedXor: unchecked((int)0x8EF1BE01));
            yield return null;

            if (settings != null && settings.tunnelEnterable)
            {
                context.Progress?.Report(Descriptor.Id, 0.85f, "Applying tunnel mouth holes");
                TunnelTerrainHoleApplicator.ApplyMouthHoles(context.Artifacts.Tunnels, settings);
                yield return null;
            }

            // THE RAMPS ARE MEASURED ON THE GROUND THE CARVE LEFT. This stage owns the carve, so it is also the
            // first place the post-carve height exists; it is the last stage before StampInfrastructureTerrain
            // consumes the ramp lengths, and it is where tunnel portals become available to cap a run.
            var reconciled = ReResolveBridgeRamps(context, settings, hydrology);
            if (reconciled.HasValue)
                context.Progress?.Report(Descriptor.Id, 0.9f, reconciled.Value.Describe());

            var oceanRenderer = context.WorldBuilder?.OceanWaterRenderer;
            if (oceanRenderer != null && context.Profile.Hydrology != null)
            {
                oceanRenderer.ResyncOceanToBounds(
                    context.Session.WorldBoundsXZ,
                    context.Profile.Hydrology.SeaLevelWorldY);
            }

            var tunnelCount = context.Artifacts.Tunnels?.Count ?? 0;
            context.Progress?.Report(
                Descriptor.Id,
                1f,
                $"Tunnels={tunnelCount}; carved {carved} highway corridor(s)");
        }

        /// <summary>
        ///     Replaces the crossings with the same deck ends and re-resolved ramp lengths. Returns null when
        ///     there is nothing to re-resolve (no crossings, no terrain query or no hydrology profile).
        /// </summary>
        private static BridgeRampReconcileResult? ReResolveBridgeRamps(
            WorldBuildContext context,
            RoadNetworkSettings settings,
            HydrologyProfile hydrology)
        {
            var crossings = context.Artifacts.Crossings;
            var terrainQuery = context.WorldBuilder?.TerrainQuery;
            if (crossings == null || crossings.Count == 0 || terrainQuery == null || hydrology == null)
                return null;

            var result = BridgeRampReconciler.ReResolve(
                crossings,
                context.Artifacts.Roads,
                context.Artifacts.CityPads,
                context.Artifacts.Tunnels,
                terrainQuery,
                settings != null ? settings.bridgeBankExtensionMeters : 0f,
                hydrology.BridgeDeckMaxGrade);

            context.Artifacts.SetCrossings(result.Crossings);
            context.Artifacts.Hydrology?.SetCrossings(result.Crossings);
            Debug.Log(result.Describe());
            return result;
        }

        private static List<CityFlattenPad> BuildPadScratch(WorldSitePlan sites)
        {
            var pads = new List<CityFlattenPad>(16);
            if (sites?.CitySites == null)
                return pads;

            for (var i = 0; i < sites.CitySites.Count; i++)
            {
                var site = sites.CitySites[i];
                if (site == null)
                    continue;
                var halfW = Mathf.Max(40f, site.HalfWidthMeters);
                var halfD = Mathf.Max(40f, site.HalfDepthMeters);
                var bounds = Rect.MinMaxRect(
                    site.CenterXZ.x - halfW,
                    site.CenterXZ.y - halfD,
                    site.CenterXZ.x + halfW,
                    site.CenterXZ.y + halfD);
                var pad = new CityFlattenPad(bounds, site.PadHeightWorldY, falloffMeters: 32f);
                CityPadLookup.BindSite(pad, site, i);
                pads.Add(pad);
            }

            return pads;
        }
    }
}
