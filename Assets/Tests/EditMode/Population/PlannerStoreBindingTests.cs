using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     A load replaces a city's store. The planner must follow that store, so a person index from the old
    ///     records is never used to spawn or write back on the new ones.
    /// </summary>
    [TestFixture]
    public sealed class PlannerStoreBindingTests
    {
        private const int BodyCount = 16;

        [Test]
        public void PlannerBoundToStoreAIsNotBoundToStoreB()
        {
            var storeA = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var storeB = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var planner = Planner(storeA);

            Assert.That(planner.IsBoundTo(storeA), Is.True);
            Assert.That(planner.Store, Is.SameAs(storeA));
            Assert.That(planner.IsBoundTo(storeB), Is.False);
        }

        [Test]
        public void RebuiltPlannerSkipsDeadPersonAndWritesDeathToTheNewStore()
        {
            var storeA = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var plannerA = Planner(storeA);
            plannerA.Plan(0.0, AllTier(storeA, 2), storeA.X[0], storeA.Z[0], true, true);
            var person = FirstOf(plannerA, MaterializationCommandKind.SpawnCrowd);
            Assert.That(person, Is.GreaterThanOrEqualTo(0), "the seeded store must request a civilian");

            var storeB = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            Assert.That(storeB.PersonCount, Is.EqualTo(storeA.PersonCount),
                "the fixture regenerates the same city, so the person index is comparable");
            storeB.State[person] = (int)PersonState.Dead;

            var plannerB = new MaterializationPlanner(storeB, new TestBodyCatalog(), PopulationTestFixture.Seed);
            Assert.That(plannerB.IsBoundTo(storeB), Is.True);
            Assert.That(plannerB.IsBoundTo(storeA), Is.False);

            plannerB.Plan(0.0, AllTier(storeB, 2), storeB.X[person], storeB.Z[person], true, true);
            AssertNoSpawnFor(plannerB, person);

            // Prove the lifecycle write goes to B, not to the pre-load store the old planner still holds.
            storeB.State[person] = (int)PersonState.Alive;
            plannerB.NotifyDead(person, 0.0);

            Assert.That(storeB.State[person], Is.EqualTo((int)PersonState.Dead));
            Assert.That(storeA.State[person], Is.Not.EqualTo((int)PersonState.Dead),
                "NotifyDead must not reach the store the planner was built against before the load");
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

        private static void AssertNoSpawnFor(MaterializationPlanner planner, int person)
        {
            for (var i = 0; i < planner.CommandCount; i++)
            {
                var command = planner.CommandAt(i);
                if (command.Person != person) continue;
                Assert.That(command.Kind, Is.Not.EqualTo(MaterializationCommandKind.SpawnCrowd));
                Assert.That(command.Kind, Is.Not.EqualTo(MaterializationCommandKind.SpawnZombie));
                Assert.That(command.Kind, Is.Not.EqualTo(MaterializationCommandKind.SpawnDormant));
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
