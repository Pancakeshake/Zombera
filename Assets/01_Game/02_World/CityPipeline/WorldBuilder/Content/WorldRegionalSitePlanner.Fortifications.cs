using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Adds continuous perimeter walls with a gate on the verified approach.
    public static partial class WorldRegionalSitePlanner
    {
        private const float FactionGateWidth = 5f;
        private const float FactionWallWidth = 1.2f;

        private static void AddFortifiedFactionSite(in RegionalSiteContext context, List<RegionalSite> sites,
            RegionalSiteKind kind, float size)
        {
            var plot = FindServicePlot(in context, sites, kind, size);
            if (plot.Road == null)
            {
                size = 34f;
                plot = FindServicePlot(in context, sites, kind, size);
            }
            if (plot.Road == null)
                return;

            var parts = BuildFactionWalls(plot, size);
            parts.Add(new RegionalSitePart("Building", "Crew shelter",
                FortPart(plot, -size * 0.20f, size * 0.19f, size * 0.27f, size * 0.21f)));
            parts.Add(new RegionalSitePart("Building", "Supply room",
                FortPart(plot, size * 0.20f, size * 0.19f, size * 0.22f, size * 0.21f)));
            parts.Add(new RegionalSitePart("Yard", "Internal turnaround",
                FortPart(plot, 0f, -size * 0.15f, size * 0.47f, size * 0.27f)));
            var access = new RegionalAccess("Driveway", plot.Road.id,
                new[] { plot.Frontage, ResolveServiceAccessEnd(plot, size) });
            sites.Add(new RegionalSite(CreateSiteId(context.Seed, kind, plot.Road.id), kind, plot.Center,
                GroundOutline(plot.Center, plot.Outward, size, size), parts.AsReadOnly(), new[] { access }));
        }

        private static List<RegionalSitePart> BuildFactionWalls(ServicePlot plot, float size)
        {
            var rim = size * 0.5f - 1.5f;
            var halfGate = FactionGateWidth * 0.5f;
            var frontWidth = rim - halfGate;
            var frontWall = halfGate + frontWidth * 0.5f;
            return new List<RegionalSitePart>
            {
                new("Wall", "Rear barricade", FortPart(plot, 0f, rim, rim * 2f, FactionWallWidth)),
                new("Wall", "Left barricade", FortPart(plot, -rim, 0f, FactionWallWidth, rim * 2f)),
                new("Wall", "Right barricade", FortPart(plot, rim, 0f, FactionWallWidth, rim * 2f)),
                new("Wall", "Left entrance barricade", FortPart(plot, -frontWall, -rim, frontWidth, FactionWallWidth)),
                new("Wall", "Right entrance barricade", FortPart(plot, frontWall, -rim, frontWidth, FactionWallWidth)),
                new("Gate", "Main vehicle gate", FortPart(plot, 0f, -rim, FactionGateWidth, FactionWallWidth)),
                new("Watchtower", "Front watchtower", FortPart(plot, -rim + 3f, -rim + 3f, 4f, 4f)),
                new("Watchtower", "Rear watchtower", FortPart(plot, rim - 3f, rim - 3f, 4f, 4f))
            };
        }

        private static Vector2[] FortPart(ServicePlot plot, float offset, float depth, float width, float length) =>
            GroundOutline(plot.Center + SideOf(plot.Outward) * offset + plot.Outward * depth,
                plot.Outward, width, length);
    }
}
