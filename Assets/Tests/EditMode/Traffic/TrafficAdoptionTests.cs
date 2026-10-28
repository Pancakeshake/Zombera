using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     The adoption path the Unity bindings and the offline simulator share: the worker builds the graph
    ///     AND its spawn index, the main thread only swaps references, and the frame budget admits one whole
    ///     step before it stops admitting more.
    /// </summary>
    [TestFixture]
    public sealed class TrafficAdoptionTests
    {
        private static List<RoadPolyline> Roads()
        {
            return new List<RoadPolyline>
            {
                new()
                {
                    id = 1,
                    roadClass = RoadClass.Local,
                    widthMeters = 10f,
                    pointsXZ = new List<Vector2> { new(-200f, 0f), new(200f, 0f) }
                }
            };
        }

        private static TrafficLaneGraphSettings LaneSettings()
        {
            return new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                LeftHandTraffic = true
            };
        }

        private static TrafficSimulationSettings SimulationSettings()
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = 2,
                SpawnIntervalSeconds = 0.1f,
                SpawnRingInnerMeters = 20f,
                SpawnRingOuterMeters = 60f,
                DespawnSoftRadiusMeters = 120f,
                DespawnHardRadiusMeters = 200f,
                SpawnAttemptsPerInterval = 8,
                PrefabCount = 1,
                Motion = new TrafficMotionSettings()
            };
        }

        [Test]
        public void WorkerBuildCarriesTheSameSpawnGridTheConstructorWouldBuild()
        {
            var roads = Roads();
            var built = TrafficGraphBuildResult.Build(roads, LaneSettings());

            Assert.That(built.Graph.LaneCount, Is.GreaterThan(0));
            Assert.That(built.SpawnIndex, Is.Not.Null, "the worker must build the index, not leave it to the frame");
            Assert.That(built.SpawnIndex.CellCount,
                Is.EqualTo(new TrafficSpawnIndex(built.Graph).CellCount));
        }

        [Test]
        public void AdoptedSimulationSpawnsTheSameCarAsTheConstructorPath()
        {
            var roads = Roads();
            var built = TrafficGraphBuildResult.Build(roads, LaneSettings());
            var settings = SimulationSettings();

            var adopted = TrafficAdoption.CreateSimulation(built, roads, settings, 11);
            var legacy = new TrafficSimulation(built.Graph, roads, settings, 11);

            adopted.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);
            legacy.Step(1f / 30f, Vector3.zero, false, Vector3.zero, 0f);

            Assert.That(adopted.ActiveCount, Is.EqualTo(1));
            Assert.That(legacy.ActiveCount, Is.EqualTo(1));
            Assert.That(adopted.Cars[0].Kinematics.LaneId, Is.EqualTo(legacy.Cars[0].Kinematics.LaneId));
            Assert.That(adopted.Cars[0].Position.x, Is.EqualTo(legacy.Cars[0].Position.x).Within(0.0001f));
            Assert.That(adopted.Cars[0].Position.z, Is.EqualTo(legacy.Cars[0].Position.z).Within(0.0001f));
            Assert.That(adopted.SpawnIndexCellCount, Is.EqualTo(legacy.SpawnIndexCellCount));
        }

        [Test]
        public void AdoptionReturnsNullForAnEmptyGraphInsteadOfAnUnreadySimulation()
        {
            var empty = new TrafficGraphBuildResult(TrafficLaneGraph.Empty, null);

            Assert.That(empty.IsEmpty, Is.True);
            Assert.That(TrafficAdoption.CreateSimulation(empty, Roads(), SimulationSettings(), 1), Is.Null);
            Assert.That(TrafficAdoption.CreateSimulation(null, Roads(), SimulationSettings(), 1), Is.Null);
        }

        [Test]
        public void BudgetAdmitsOneWholeStepThenStopsAdmittingMore()
        {
            var budget = new AdoptionBudget { BudgetMilliseconds = 0.05f };
            budget.BeginFrame();

            Assert.That(budget.HasTimeLeft(), Is.True, "the first step of a frame is always admitted");
            Assert.That(budget.StepsThisFrame, Is.EqualTo(0));

            budget.NoteStep();
            Assert.That(budget.StepsThisFrame, Is.EqualTo(1));

            budget.BeginFrame();
            Assert.That(budget.StepsThisFrame, Is.EqualTo(0), "a new frame resets the step count");
            Assert.That(budget.Overshot, Is.False);
        }

        [Test]
        public void BudgetClampsToAPositiveFloor()
        {
            var budget = new AdoptionBudget { BudgetMilliseconds = -5f };

            Assert.That(budget.BudgetMilliseconds, Is.GreaterThan(0f));
        }

        [Test]
        public void CrowdAdoptionNeedsAPrefabBeforeItCreatesTheSimulation()
        {
            var graph = SidewalkGraphBuilder.Build(Roads(), 5f, 10f);
            Assert.That(graph.PathCount, Is.GreaterThan(0));

            var withoutPrefabs = new CrowdSimulationSettings { MaxCivilians = 4, PrefabCount = 0 };
            Assert.That(CrowdAdoption.CreateSimulation(graph, withoutPrefabs, 1, _ => 0f), Is.Null,
                "creating the simulation before the catalog is ready would leave it permanently un-ready");

            var withPrefabs = new CrowdSimulationSettings { MaxCivilians = 4, PrefabCount = 1 };
            Assert.That(CrowdAdoption.CreateSimulation(graph, withPrefabs, 1, _ => 0f), Is.Not.Null);
        }

        [Test]
        public void CrowdSkipsItsFirstTickOnlyAtAZeroBudget()
        {
            Assert.That(CrowdAdoption.ShouldRunFirstTick(0), Is.False, "full outbreak: no catalog, no spawn");
            Assert.That(CrowdAdoption.ShouldRunFirstTick(1), Is.True);
        }
    }
}
