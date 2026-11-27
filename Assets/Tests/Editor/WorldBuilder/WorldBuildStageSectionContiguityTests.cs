#if UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class WorldBuildStageSectionContiguityTests
    {
        [Test]
        public void DependencyBandSections_AreEachOneContiguousSpan()
        {
            var stages = WorldBuildStageRegistry.Default.Stages;
            AssertContiguous(stages, "Planning Field");
            AssertContiguous(stages, "Environment");
            AssertContiguous(stages, "Sites");
            AssertContiguous(stages, "Layout");
            AssertContiguous(stages, "Roads");
            AssertContiguous(stages, "Infrastructure");
            AssertContiguous(stages, "Wilderness");
            AssertContiguous(stages, "City");
            AssertContiguous(stages, "StreetDressing");
        }

        [Test]
        public void Environment_FollowsPlanningField_BeforeWater()
        {
            var stages = WorldBuildStageRegistry.Default.Stages;
            var planningLast = LastIndexOf(stages, "Planning Field");
            var environmentFirst = FirstIndexOf(stages, "Environment");
            var environmentLast = LastIndexOf(stages, "Environment");
            var waterFirst = FirstIndexOf(stages, "Water");

            Assert.GreaterOrEqual(planningLast, 0);
            Assert.AreEqual(planningLast + 1, environmentFirst);
            Assert.AreEqual(environmentLast + 1, waterFirst);

            var environment = CollectSection(stages, "Environment");
            Assert.AreEqual(3, environment.Count);
            Assert.AreEqual(WorldBuildStageId.ConfigureSkyAndWeather, environment[0]);
            Assert.AreEqual(WorldBuildStageId.InitializeEnvironmentState, environment[1]);
            Assert.AreEqual(WorldBuildStageId.BindWeatherConsumers, environment[2]);
        }

        [Test]
        public void Layout_IsNamedAreasThenDistrictLots()
        {
            // The footpath stage is gone: footpaths are no longer built by the World Builder graph, and
            // GenerateDistrictLots now hard-depends on GenerateNamedAreas directly. Three stages became two.
            var layout = CollectSection(WorldBuildStageRegistry.Default.Stages, "Layout");
            Assert.AreEqual(2, layout.Count);
            Assert.AreEqual(WorldBuildStageId.GenerateNamedAreas, layout[0]);
            Assert.AreEqual(WorldBuildStageId.GenerateDistrictLots, layout[1]);
        }

        [Test]
        public void City_IsFiveVolumeStagesBeforeStreetDressing()
        {
            var city = CollectSection(WorldBuildStageRegistry.Default.Stages, "City");
            CollectionAssert.AreEqual(new[]
            {
                WorldBuildStageId.EnsureHouseInteriorChunks, WorldBuildStageId.EnsureBuildingProxies,
                WorldBuildStageId.PlaceBuildings, WorldBuildStageId.GenerateLotTerrain,
                WorldBuildStageId.BuildStreetPlacementGrid, WorldBuildStageId.GenerateFences,
                WorldBuildStageId.BuildParks, WorldBuildStageId.PlaceCityTrees,
            }, city);
        }

        [Test]
        public void PlanningField_ReservesCityPadsBeforeErosionAndHydrology()
        {
            var planning = CollectSection(WorldBuildStageRegistry.Default.Stages, "Planning Field");
            var gen = planning.IndexOf(WorldBuildStageId.GenerateBaseLandforms);
            var reserve = planning.IndexOf(WorldBuildStageId.ReserveCityPads);
            var erode = planning.IndexOf(WorldBuildStageId.ErodeLandforms);
            var solve = planning.IndexOf(WorldBuildStageId.SolveHydrology);
            var carve = planning.IndexOf(WorldBuildStageId.CarveWaterFeatures);
            var classify = planning.IndexOf(WorldBuildStageId.ClassifyBiomesAndBuildability);
            Assert.GreaterOrEqual(gen, 0);
            Assert.AreEqual(gen + 1, reserve);
            var passes = planning.IndexOf(WorldBuildStageId.CarveCityPasses);
            Assert.AreEqual(reserve + 1, passes);
            Assert.AreEqual(passes + 1, erode);
            Assert.AreEqual(erode + 1, solve);
            Assert.AreEqual(solve + 1, carve);
            Assert.AreEqual(carve + 1, classify);
        }

        [Test]
        public void PlanningField_ReservedPadsAreAHardPrerequisiteOfErosionHydrologyAndCarve()
        {
            // Order alone is not the contract: erosion's freeze mask, the hydrology solve and the
            // post-carve core re-assert all read Artifacts.CityPads, so each must hard-depend on the
            // reserve stage or a scoped run can execute them with no pads.
            AssertPrerequisite(WorldBuildStageId.ErodeLandforms, WorldBuildStageId.ReserveCityPads);
            AssertPrerequisite(WorldBuildStageId.SolveHydrology, WorldBuildStageId.ReserveCityPads);
            AssertPrerequisite(WorldBuildStageId.CarveWaterFeatures, WorldBuildStageId.ReserveCityPads);
        }

        [Test]
        public void Sites_EndsAtApplyCityPads_BeforeLayout()
        {
            var sites = CollectSection(WorldBuildStageRegistry.Default.Stages, "Sites");
            Assert.AreEqual(3, sites.Count);
            Assert.AreEqual(WorldBuildStageId.SelectCitySitesAndLandmarks, sites[0]);
            Assert.AreEqual(WorldBuildStageId.PlanInterCityHighways, sites[1]);
            Assert.AreEqual(WorldBuildStageId.ApplyCityPads, sites[2]);
        }

        [Test]
        public void Wilderness_FollowsRoads_BeforeCity()
        {
            var stages = WorldBuildStageRegistry.Default.Stages;
            var roadsLast = LastIndexOf(stages, "Infrastructure");
            var wildernessFirst = FirstIndexOf(stages, "Wilderness");
            var wildernessLast = LastIndexOf(stages, "Wilderness");
            var cityFirst = FirstIndexOf(stages, "City");

            Assert.GreaterOrEqual(roadsLast, 0);
            Assert.AreEqual(roadsLast + 1, wildernessFirst);
            Assert.AreEqual(wildernessLast + 1, cityFirst);

            var wilderness = CollectSection(stages, "Wilderness");
            Assert.AreEqual(3, wilderness.Count);
            Assert.AreEqual(WorldBuildStageId.PlaceWildernessPois, wilderness[0]);
            Assert.AreEqual(WorldBuildStageId.PlanSeaLanes, wilderness[1]);
            Assert.AreEqual(WorldBuildStageId.PlaceWildernessNature, wilderness[2]);
        }

        private static int FirstIndexOf(IReadOnlyList<WorldBuildStageDescriptor> stages, string section)
        {
            for (var i = 0; i < stages.Count; i++)
            {
                if (stages[i].Section == section)
                    return i;
            }

            return -1;
        }

        private static int LastIndexOf(IReadOnlyList<WorldBuildStageDescriptor> stages, string section)
        {
            for (var i = stages.Count - 1; i >= 0; i--)
            {
                if (stages[i].Section == section)
                    return i;
            }

            return -1;
        }

        private static void AssertContiguous(
            IReadOnlyList<WorldBuildStageDescriptor> stages,
            string section)
        {
            var first = -1;
            var last = -1;
            for (var i = 0; i < stages.Count; i++)
            {
                if (stages[i].Section != section)
                    continue;
                if (first < 0)
                    first = i;
                last = i;
            }

            Assert.GreaterOrEqual(first, 0, section + " missing from registry");
            for (var i = first; i <= last; i++)
                Assert.AreEqual(section, stages[i].Section, section + " must be contiguous");
        }

        private static void AssertPrerequisite(WorldBuildStageId stage, WorldBuildStageId prerequisite)
        {
            var prereqs = WorldBuildStageRegistry.Describe(stage).HardPrerequisites;
            for (var i = 0; i < prereqs.Count; i++)
            {
                if (prereqs[i] == prerequisite)
                    return;
            }

            Assert.Fail($"{stage} must hard-depend on {prerequisite}.");
        }

        private static List<WorldBuildStageId> CollectSection(
            IReadOnlyList<WorldBuildStageDescriptor> stages,
            string section)
        {
            var ids = new List<WorldBuildStageId>();
            for (var i = 0; i < stages.Count; i++)
            {
                if (stages[i].Section == section)
                    ids.Add(stages[i].Id);
            }

            return ids;
        }
    }
}
#endif
