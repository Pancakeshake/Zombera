using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     The offline half of the zombie despawn contract: a live T2 zombie that leaves the zone keeps its slot
    ///     until the host writes the despawn back, and the write-back does not change its Turned record.
    /// </summary>
    [TestFixture]
    public sealed class ZombieDespawnContractTests
    {
        private const int BodyCount = 16;
        private const int Person = 0;

        [Test]
        public void LeavingZoneEmitsOneDespawnAndKeepsTheSlotUntilWriteBack()
        {
            var live = LiveZombieOutOfZone();

            Assert.That(CountOf(live.Planner, MaterializationCommandKind.DespawnZombie), Is.EqualTo(1));
            Assert.That(FirstOf(live.Planner, MaterializationCommandKind.DespawnZombie), Is.EqualTo(Person));
            Assert.That(live.Planner.T2Zombies, Is.EqualTo(1),
                "the slot stays counted while the record is Despawning");

            live.Planner.Plan(1.0, live.Tiers, live.Store.X[Person], live.Store.Z[Person], true, false);
            Assert.That(CountOf(live.Planner, MaterializationCommandKind.DespawnZombie), Is.Zero,
                "a Despawning record must not emit the same command every step");
            Assert.That(live.Planner.T2Zombies, Is.EqualTo(1));
        }

        [Test]
        public void WriteBackAliveFreesTheSlotAndKeepsTheTurnedRecordAtTheGivenPosition()
        {
            var live = LiveZombieOutOfZone();
            var expectedX = live.Store.X[Person] + 3f;
            var expectedZ = live.Store.Z[Person] - 2f;

            live.Planner.NotifyDespawned(Person, 1.0, expectedX, expectedZ, true);

            Assert.That(live.Planner.T2Zombies, Is.Zero, "the slot must be free after the write-back");
            Assert.That(live.Store.X[Person], Is.EqualTo(expectedX).Within(0.0001f));
            Assert.That(live.Store.Z[Person], Is.EqualTo(expectedZ).Within(0.0001f));
            Assert.That(live.Store.State[Person], Is.EqualTo((int)PersonState.Turned));
            Assert.That(live.Planner.DespawnWriteBacks, Is.EqualTo(1));
        }

        [Test]
        public void DespawnedPersonCanBePromotedAgain()
        {
            var live = LiveZombieOutOfZone();
            live.Planner.NotifyDespawned(Person, 1.0, live.Store.X[Person], live.Store.Z[Person], true);
            live.Tiers[live.Store.CellId[Person]] = 2;

            live.Planner.Plan(1.5, live.Tiers, live.Store.X[Person], live.Store.Z[Person], true, false);

            Assert.That(FirstOf(live.Planner, MaterializationCommandKind.SpawnZombie), Is.EqualTo(Person));
            Assert.That(live.Planner.T2Zombies, Is.EqualTo(1));
        }

        private static LiveZombieContext LiveZombieOutOfZone()
        {
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            for (var person = 0; person < store.PersonCount; person++)
                store.State[person] = (int)PersonState.Dead;
            store.State[Person] = (int)PersonState.Turned;

            var planner = new MaterializationPlanner(store, new TestBodyCatalog(), PopulationTestFixture.Seed);
            var tiers = AllTier(store, 2);
            planner.Plan(0.0, tiers, store.X[Person], store.Z[Person], true, false);
            Assert.That(FirstOf(planner, MaterializationCommandKind.SpawnZombie), Is.EqualTo(Person),
                "the fixture must request the one Turned record as a T2 zombie");
            planner.NotifySpawned(Person);
            Assert.That(planner.T2Zombies, Is.EqualTo(1));

            tiers[store.CellId[Person]] = 0;
            planner.Plan(0.5, tiers, store.X[Person], store.Z[Person], true, false);
            return new LiveZombieContext(store, planner, tiers);
        }

        private static byte[] AllTier(PopulationStore store, byte tier)
        {
            var tiers = new byte[PopulationTestFixture.Field().CellCount];
            for (var i = 0; i < tiers.Length; i++) tiers[i] = tier;
            return tiers;
        }

        private static int FirstOf(MaterializationPlanner planner, MaterializationCommandKind kind)
        {
            for (var i = 0; i < planner.CommandCount; i++)
                if (planner.CommandAt(i).Kind == kind) return planner.CommandAt(i).Person;
            return -1;
        }

        private static int CountOf(MaterializationPlanner planner, MaterializationCommandKind kind)
        {
            var count = 0;
            for (var i = 0; i < planner.CommandCount; i++)
                if (planner.CommandAt(i).Kind == kind) count++;
            return count;
        }

        private sealed class LiveZombieContext
        {
            public readonly PopulationStore Store;
            public readonly MaterializationPlanner Planner;
            public readonly byte[] Tiers;

            public LiveZombieContext(PopulationStore store, MaterializationPlanner planner, byte[] tiers)
            {
                Store = store;
                Planner = planner;
                Tiers = tiers;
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
