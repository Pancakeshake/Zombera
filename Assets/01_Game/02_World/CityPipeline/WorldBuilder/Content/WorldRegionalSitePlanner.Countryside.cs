using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Groups working agricultural buildings, fields, and services on separate roadside plots.
    public static partial class WorldRegionalSitePlanner
    {
        private static void AddWorkingCountryside(in RegionalSiteContext context, List<RegionalSite> sites)
        {
            AddRoadsideProgram(context, sites, new RoadsideProgram
            {
                Kind = RegionalSiteKind.Farmstead, Width = 96f, Depth = 81f, MaximumRise = 10f,
                TargetTownDistance = 750f, MinimumSpacing = 375f, AccessLength = 18f,
                Parts = new[]
                {
                    ("Farmhouse", "Farmhouse", -29f, 6f, 17f, 13f),
                    ("Barn", "Livestock and equipment barn", 23f, 7f, 25f, 19f),
                    ("Farmyard", "Farm turnaround and work yard", -1f, 2f, 19f, 26f),
                    ("Orchard", "Orchard rows", 0f, 35f, 82f, 39f)
                }
            });
            AddRoadsideProgram(context, sites, new RoadsideProgram
            {
                Kind = RegionalSiteKind.RoadsideMarket, Width = 65f, Depth = 49f, MaximumRise = 7f,
                TargetTownDistance = 360f, MinimumSpacing = 285f, AccessLength = 10f,
                Parts = new[]
                {
                    ("Market", "Covered roadside market", -12f, 22f, 30f, 17f),
                    ("FeedStore", "Country feed store", 18f, 21f, 20f, 17f),
                    ("Parking", "Market parking", 0f, 3f, 56f, 12f)
                }
            });
            AddRoadsideProgram(context, sites, new RoadsideProgram
            {
                Kind = RegionalSiteKind.Mill, Width = 60f, Depth = 46f, MaximumRise = 7f,
                TargetTownDistance = 500f, MinimumSpacing = 210f, AccessLength = 10f,
                Parts = new[]
                {
                    ("Mill", "Grain mill", -17f, 21f, 18f, 18f),
                    ("GrainSilo", "Grain silo", -4f, 36f, 6f, 6f),
                    ("GrainSilo", "Grain silo", 4f, 36f, 6f, 6f),
                    ("Warehouse", "Farm goods warehouse", 18f, 20f, 19f, 22f),
                    ("LoadingYard", "Loading and turning yard", 0f, 0f, 49f, 16f)
                }
            });
            AddRoadsideProgram(context, sites, new RoadsideProgram
            {
                Kind = RegionalSiteKind.Hamlet, Width = 65f, Depth = 49f, MaximumRise = 9f,
                TargetTownDistance = 750f, MinimumSpacing = 260f, AccessLength = 10f,
                Parts = new[]
                {
                    ("Cottage", "Roadside cottage", -20f, 5f, 14f, 11f),
                    ("Cottage", "Roadside cottage", 20f, 5f, 14f, 11f),
                    ("Cottage", "Back lane cottage", -20f, 30f, 16f, 12f),
                    ("Cottage", "Back lane cottage", 22f, 32f, 14f, 11f),
                    ("HamletLane", "Shared lane", 0f, 0f, 6f, 41f),
                    ("VillageGreen", "Village green", 11f, 18f, 13f, 12f)
                }
            });
        }
    }
}
