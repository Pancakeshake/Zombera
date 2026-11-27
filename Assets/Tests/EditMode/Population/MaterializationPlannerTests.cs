using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>The pure materialisation lifecycle: bounded commands, back-off, write-back and the body twin.</summary>
    [TestFixture]
    public sealed class MaterializationPlannerTests
    {
        private const int BodyCount = 16;

        [Test]
        public void FirstStepRequestsAtMostTwoCivilians()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var planner = Planner(store);
            var tiers = AllTier(store, 2);

            planner.Plan(0.0, tiers, 0f, 0f, true, true);

            Assert.That(planner.CommandCount, Is.GreaterThan(0));
            Assert.That(planner.T2Civilians, Is.InRange(1, MaterializationZones.T2SpawnsPerUpdate));
            Assert.That(planner.MaxSpawnsT2PerStep, Is.LessThanOrEqualTo(MaterializationZones.T2SpawnsPerUpdate));
        }

        [TestCase(1, MaterializationCommandKind.AddProxy)]
        [TestCase(2, MaterializationCommandKind.SpawnCrowd)]
        public void ShelteringResidentIsSkippedByOutdoorPlanner(byte tier, MaterializationCommandKind kind)
        {
            var store = new PopulationStore();
            var sheltered = store.AddPerson(0, -1, -1, 0, (int)PersonState.Sheltering, 0, 0f, 0f, 0f, 0);
            var outside = store.AddPerson(1, -1, -1, 0, (int)PersonState.Alive, 0, 1f, 0f, 0f, 0);
            store.BuildPeopleByCell(1);
            var planner = Planner(store);

            planner.Plan(0.0, new[] { tier }, 0f, 0f, false, false);

            AssertNoKindFor(planner, sheltered, kind);
            Assert.That(FirstOf(planner, kind), Is.EqualTo(outside));
            Assert.That(PopulationStates.IsExposed(store.State[sheltered]), Is.True);
        }

        [Test]
        public void SpawnedPersonIsNeverRequestedTwice()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var planner = Planner(store);
            var tiers = AllTier(store, 2);
            planner.Plan(0.0, tiers, store.X[0], store.Z[0], true, true);
            var person = FirstOf(planner, MaterializationCommandKind.SpawnCrowd);
            Assert.That(person, Is.GreaterThanOrEqualTo(0));

            planner.NotifySpawned(person);
            planner.Plan(0.5, tiers, store.X[0], store.Z[0], true, true);
            AssertNoKindFor(planner, person, MaterializationCommandKind.SpawnCrowd);
            Assert.That(planner.DoubleMaterialisations, Is.Zero);
        }

        [Test]
        public void RefusalKeepsRecordAndRetriesAfterBackoff()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var planner = Planner(store);
            var tiers = AllTier(store, 2);
            var focusX = store.X[0];
            var focusZ = store.Z[0];
            var stateBefore = store.State[0];
            planner.Plan(0.0, tiers, focusX, focusZ, true, true);
            var person = FirstOf(planner, MaterializationCommandKind.SpawnCrowd);
            Assert.That(person, Is.GreaterThanOrEqualTo(0));

            planner.NotifyRefused(person, 0.0);
            Assert.That(store.State[person], Is.EqualTo(stateBefore));
            Assert.That(planner.T2Civilians, Is.EqualTo(1), "the second request of the same step is still queued");

            planner.Plan(1.0, tiers, focusX, focusZ, true, true);
            AssertNoKindFor(planner, person, MaterializationCommandKind.SpawnCrowd);

            planner.Plan(2.1, tiers, focusX, focusZ, true, true);
            Assert.That(planner.CommandCount, Is.GreaterThan(0));
            Assert.That(planner.BackoffRetries, Is.GreaterThan(0));
        }

        [Test]
        public void CancelledRequestReturnsToDataAndRetries()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var planner = Planner(store);
            var tiers = AllTier(store, 2);
            planner.Plan(0.0, tiers, store.X[0], store.Z[0], true, true);
            var person = FirstOf(planner, MaterializationCommandKind.SpawnCrowd);
            planner.NotifyCancelled(person, 0.0);
            Assert.That(planner.T2Civilians, Is.EqualTo(1), "the second request of the same step is still queued");
            Assert.That(planner.Cancellations, Is.EqualTo(1));

            planner.Plan(2.1, tiers, store.X[0], store.Z[0], true, true);
            Assert.That(planner.T2Civilians, Is.GreaterThan(0));
        }

        [Test]
        public void DespawnWritesPositionAndDeadState()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var planner = Planner(store);
            var tiers = AllTier(store, 2);
            planner.Plan(0.0, tiers, store.X[0], store.Z[0], true, true);
            var person = FirstOf(planner, MaterializationCommandKind.SpawnCrowd);
            planner.NotifySpawned(person);
            var expectedX = store.X[person] + 3f;
            var expectedZ = store.Z[person] - 2f;
            planner.NotifyDespawned(person, 1.0, expectedX, expectedZ, false);

            Assert.That(store.X[person], Is.EqualTo(expectedX).Within(0.0001f));
            Assert.That(store.Z[person], Is.EqualTo(expectedZ).Within(0.0001f));
            Assert.That(store.State[person], Is.EqualTo((int)PersonState.Dead));
            Assert.That(planner.T2Civilians, Is.EqualTo(1), "the second request of the same step is still queued");
            Assert.That(planner.DespawnWriteBacks, Is.EqualTo(1));
        }

        [Test]
        public void T1PromotionsRespectTheirCapAndBudget()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var planner = Planner(store);
            var tiers = AllTier(store, 1);
            for (var step = 0; step < 80; step++)
                planner.Plan(step * 0.5, tiers, 0f, 0f, true, false);

            Assert.That(planner.PeakT1Proxies, Is.InRange(1, MaterializationZones.T1Cap));
            Assert.That(planner.MaxPromotionsT1PerStep,
                Is.LessThanOrEqualTo(MaterializationZones.T1PromotionsPerUpdate));
        }

        [Test]
        public void BodyIdIsDeterministicAndSharedByTheZombieTwin()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var first = Planner(store);
            var second = Planner(store);
            for (var person = 0; person < 20 && person < store.PersonCount; person++)
            {
                Assert.That(first.BodyIdFor(person), Is.EqualTo(second.BodyIdFor(person)),
                    "body id must be seeded, not random");
                Assert.That(first.BodyIdFor(person), Is.Not.Null);
            }

            for (var person = 0; person < store.PersonCount; person++)
                store.State[person] = (int)PersonState.Turned;
            var zombiePlanner = Planner(store);
            zombiePlanner.Plan(0.0, AllTier(store, 2), store.X[0], store.Z[0], true, true);
            var zombie = FirstOf(zombiePlanner, MaterializationCommandKind.SpawnZombie);
            Assert.That(zombie, Is.GreaterThanOrEqualTo(0));
            Assert.That(zombiePlanner.BodyIdFor(zombie), Is.EqualTo(first.BodyIdFor(zombie)));
        }

        private static MaterializationPlanner Planner(PopulationStore store)
        {
            return new MaterializationPlanner(store, new TestBodyCatalog(), PopulationTestFixture.Seed);
        }

        private static byte[] AllTier(PopulationStore store, byte tier)
        {
            var field = PopulationTestFixture.Field();
            var tiers = new byte[field.CellCount];
            for (var i = 0; i < tiers.Length; i++) tiers[i] = tier;
            return tiers;
        }

        private static int FirstOf(MaterializationPlanner planner, MaterializationCommandKind kind)
        {
            for (var i = 0; i < planner.CommandCount; i++)
                if (planner.CommandAt(i).Kind == kind) return planner.CommandAt(i).Person;
            return -1;
        }

        private static void AssertNoKindFor(MaterializationPlanner planner, int person, MaterializationCommandKind kind)
        {
            for (var i = 0; i < planner.CommandCount; i++)
            {
                var command = planner.CommandAt(i);
                Assert.That(command.Kind != kind || command.Person != person,
                    "person " + person + " was commanded " + kind + " while already materialised");
            }
        }

        private sealed class TestBodyCatalog : IPopulationBodyCatalog
        {
            public int Count => BodyCount;

            public string BodyIdAt(int index) => index >= 0 && index < BodyCount ? "Civilian_" + index : null;

            public int IndexOfBodyId(string bodyId)
            {
                for (var i = 0; i < BodyCount; i++)
                    if (BodyIdAt(i) == bodyId) return i;
                return -1;
            }
        }
    }
}

