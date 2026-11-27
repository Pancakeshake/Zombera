using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    internal static partial class RegionalSiteScene
    {
        private static void InstallRailTunnelMouths(WorldBuildContext context, Transform root)
        {
            var settings = context.Profile?.RoadNetworkSettings ?? context.CityBuilder?.HubRoadNetworkSettings;
            var services = context.Artifacts.RegionalRailServices;
            if (settings == null || services == null)
                return;

            var all = new List<MountainTunnel>();
            for (var i = 0; i < services.Count; i++)
            {
                var service = services[i];
                if (!service.HasPhysicalVehicle)
                    continue;
                var mask = RegionalRailTunnelMask.Build(service.TrackCenterline, service.Tunnels, service.Id);
                if (mask == null)
                    continue;
                var mouths = mask.MouthTunnels;
                for (var m = 0; m < mouths.Count; m++)
                    all.Add(mouths[m]);
            }

            if (all.Count > 0)
            {
                TunnelTerrainHoleApplicator.ApplyRailMouthHoles(all, settings);
                new TunnelMeshPlacer().PlaceAdditional(all, root, settings);
            }
            Debug.Log($"[W11] rail tunnels: {all.Count} long tunnels, holes+portals placed");
        }
    }
}
