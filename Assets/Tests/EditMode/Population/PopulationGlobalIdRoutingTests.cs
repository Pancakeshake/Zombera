using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     Two cities whose local index 5 is live at the same time. Every seam event carries the global id, so a
    ///     despawn/death/turn for one city may never write to the other city's record.
    /// </summary>
    [TestFixture]
    public sealed class PopulationGlobalIdRoutingTests
    {
        private const int CollidingLocalIndex = 5;

        [Test]
        public void CitiesWithTheSameLocalIndexGetDistinctGlobalIds()
        {
            var cities = TwoCities();
            var first = cities.A.Store.PersonId[CollidingLocalIndex];
            var second = cities.B.Store.PersonId[CollidingLocalIndex];

            Assert.That(first, Is.Not.EqualTo(second));
            Assert.That(PopulationIds.CityOrdinalOf(first), Is.EqualTo(0));
            Assert.That(PopulationIds.LocalIndexOf(first), Is.EqualTo(CollidingLocalIndex));
            Assert.That(PopulationIds.CityOrdinalOf(second), Is.EqualTo(1));
            Assert.That(PopulationIds.LocalIndexOf(second), Is.EqualTo(CollidingLocalIndex));
        }

        [Test]
        public void DespawnRoutesToTheCityThatOwnsTheGlobalId()
        {
            var cities = TwoCities();
            var planners = Planners(cities);
            var otherX = cities.B.Store.X[CollidingLocalIndex];
            var otherZ = cities.B.Store.Z[CollidingLocalIndex];
            var otherState = cities.B.Store.State[CollidingLocalIndex];

            RouteDespawn(planners, cities.A.Store.PersonId[CollidingLocalIndex], 7.5f, -8.25f);

            Assert.That(cities.A.Store.X[CollidingLocalIndex], Is.EqualTo(7.5f).Within(0.0001f));
            Assert.That(cities.A.Store.Z[CollidingLocalIndex], Is.EqualTo(-8.25f).Within(0.0001f));
            Assert.That(cities.B.Store.X[CollidingLocalIndex], Is.EqualTo(otherX).Within(0.0001f));
            Assert.That(cities.B.Store.Z[CollidingLocalIndex], Is.EqualTo(otherZ).Within(0.0001f));
            Assert.That(cities.B.Store.State[CollidingLocalIndex], Is.EqualTo(otherState));
        }

        [Test]
        public void DeathAndTurnRouteToTheCityThatOwnsTheGlobalId()
        {
            var cities = TwoCities();
            var planners = Planners(cities);

            Reset(cities.A.Store);
            Route(planners, cities.A.Store.PersonId[CollidingLocalIndex], PopulationZombieEventKind.Death);
            Assert.That(cities.A.Store.State[CollidingLocalIndex], Is.EqualTo((int)PersonState.Dead));
            Assert.That(cities.B.Store.State[CollidingLocalIndex],
                Is.Not.EqualTo((int)PersonState.Dead), "city B's local 5 must be untouched");

            Reset(cities.A.Store);
            Route(planners, cities.A.Store.PersonId[CollidingLocalIndex], PopulationZombieEventKind.Turned);
            Assert.That(cities.A.Store.State[CollidingLocalIndex], Is.EqualTo((int)PersonState.Turned));
            Assert.That(cities.B.Store.State[CollidingLocalIndex],
                Is.Not.EqualTo((int)PersonState.Turned), "city B's local 5 must be untouched");

            Reset(cities.B.Store);
            Route(planners, cities.B.Store.PersonId[CollidingLocalIndex], PopulationZombieEventKind.Death);
            Assert.That(cities.B.Store.State[CollidingLocalIndex], Is.EqualTo((int)PersonState.Dead));
            Assert.That(cities.A.Store.State[CollidingLocalIndex],
                Is.Not.EqualTo((int)PersonState.Dead), "city A's local 5 must be untouched");
        }

        private static SettlementRecord Settlement(string id, string name)
        {
            var settlement = PopulationTestFixture.Settlement();
            settlement.Id = id;
            settlement.Name = name;
            return settlement;
        }

        private static (PopulationStore Store, int Ordinal) Generate(int ordinal, string id, string name)
        {
            var settlement = Settlement(id, name);
            var field = DensityField.Build(settlement);
            var generation = PopulationGenerator.Generate(PopulationTestFixture.Seed, settlement,
                PopulationTestFixture.Houses(), field, null, ordinal);
            Assert.That(generation.IdOverflow, Is.False);
            return (generation.Store, ordinal);
        }

        private sealed class CityPair
        {
            public (PopulationStore Store, int Ordinal) A;
            public (PopulationStore Store, int Ordinal) B;
        }

        private static CityPair TwoCities()
        {
            var first = Generate(0, "city-a", "City A");
            var second = Generate(1, "city-b", "City B");
            Assert.That(first.Store.PersonCount, Is.GreaterThan(CollidingLocalIndex));
            Assert.That(second.Store.PersonCount, Is.GreaterThan(CollidingLocalIndex));
            return new CityPair { A = first, B = second };
        }

        private static MaterializationPlanner[] Planners(CityPair cities)
        {
            return new[]
            {
                new MaterializationPlanner(cities.A.Store, null, PopulationTestFixture.Seed + 7919),
                new MaterializationPlanner(cities.B.Store, null, PopulationTestFixture.Seed + 2 * 7919)
            };
        }

        private static void Reset(PopulationStore store)
        {
            store.State[CollidingLocalIndex] = (int)PersonState.Alive;
        }

        private static void Route(MaterializationPlanner[] planners, int personId, PopulationZombieEventKind kind)
        {
            var ordinal = PopulationIds.CityOrdinalOf(personId);
            var local = PopulationIds.LocalIndexOf(personId);
            Assert.That(ordinal, Is.InRange(0, planners.Length - 1));
            if (kind == PopulationZombieEventKind.Turned) planners[ordinal].NotifyTurned(local, 1.0);
            else if (kind == PopulationZombieEventKind.Collapsed) planners[ordinal].NotifyCollapsed(local, 1.0);
            else planners[ordinal].NotifyDead(local, 1.0);
        }

        private static void RouteDespawn(MaterializationPlanner[] planners, int personId, float x, float z)
        {
            var ordinal = PopulationIds.CityOrdinalOf(personId);
            var local = PopulationIds.LocalIndexOf(personId);
            Assert.That(ordinal, Is.InRange(0, planners.Length - 1));
            planners[ordinal].NotifyDespawned(local, 1.0, x, z, true);
        }
    }
}
