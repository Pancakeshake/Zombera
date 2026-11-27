using System.Collections.Generic;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // WorldRegionalSitePlanner partial: a water treatment works on a road near the water at the edge of every city.
    public static partial class WorldRegionalSitePlanner
    {
        private const float WaterWorksSize = 50f;

        private static void AddWaterWorks(in RegionalSiteContext context, List<RegionalSite> sites)
        {
            foreach (var town in context.Sites.CitySites)
            {
                if (town == null || town.SiteType < CitySiteType.City)
                    continue;
                var plot = FindGridPlot(context, sites, town, WaterWorksSize, town.CenterXZ, new GridPlotRule(80f, 1500f, 0f, 0.05f));
                if (plot.Road == null)
                    continue;
                var hash = new StableHash64(unchecked((ulong)context.Seed));
                hash.Append("water-works");
                hash.Append(town.StableId);
                sites.Add(BuildServiceSite(context, RegionalSiteKind.TreatmentPlant, plot, WaterWorksSize,
                    "Treatment building", "Settling basin", "Maintenance apron", hash.Finalize()));
            }
        }
    }
}
