using NUnit.Framework;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>Outbreak-tick invariants: conservation, the day gate, and a round-trip through the delta save.</summary>
    [TestFixture]
    public sealed class OutbreakStepTests
    {
        private const int TicksPerDay = 120;

        private int _previousStartDay;

        [SetUp]
        public void SetUp()
        {
            _previousStartDay = OutbreakGate.OutbreakStartDay;
            OutbreakGate.OutbreakStartDay = OutbreakStep.DefaultStartDay;
        }

        [TearDown]
        public void TearDown()
        {
            OutbreakGate.OutbreakStartDay = _previousStartDay;
        }

        [Test]
        public void PopulationIsConservedOverOutbreakTicks()
        {
            var houses = PopulationTestFixture.Houses();
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(houses).Store;
            var step = new OutbreakStep(store, field, 99);
            var counts = new int[PopulationStates.Count];

            var now = 0f;
            for (var tick = 0; tick < TicksPerDay * 3; tick++)
            {
                now += OutbreakStep.TickSeconds;
                step.Step(1 + tick / TicksPerDay, tick % TicksPerDay / (float)TicksPerDay, now);
                var total = store.CollectStateCounts(counts);
                Assert.That(total, Is.EqualTo(store.PersonCount), "people lost at tick " + tick);
            }

            Assert.That(step.SeededTotal, Is.GreaterThan(0), "the outbreak must actually seed by day 3");
        }

        [Test]
        public void NoOneIsInfectedBeforeTheOutbreakDay()
        {
            var houses = PopulationTestFixture.Houses();
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(houses).Store;
            var step = new OutbreakStep(store, field, 7);
            var counts = new int[PopulationStates.Count];

            var now = 0f;
            for (var tick = 0; tick < TicksPerDay; tick++)
            {
                now += OutbreakStep.TickSeconds;
                step.Step(1, tick / (float)TicksPerDay, now);
                store.CollectStateCounts(counts);
                var infected = counts[(int)PersonState.Infected] + counts[(int)PersonState.Collapsed]
                               + counts[(int)PersonState.Turned] + counts[(int)PersonState.Dead];
                Assert.That(infected, Is.Zero, "infection on day 1 at tick " + tick);
            }

            Assert.That(step.SeededTotal, Is.Zero);
            Assert.That(step.LastProgress, Is.Zero);

            // Control: the same city does seed once the gate opens, so the zero above is not vacuous.
            step.Step(2, 0.5f, now + 600f);
            Assert.That(step.SeededTotal, Is.GreaterThan(0));
        }

        [Test]
        public void RebuildPendingResumesSavedInfectedPeople()
        {
            var houses = PopulationTestFixture.Houses();
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(houses).Store;
            store.State[0] = (int)PersonState.Infected;
            store.RiseAt[0] = 0f;
            store.State[1] = (int)PersonState.Collapsed;
            store.RiseAt[1] = 0f;

            var step = new OutbreakStep(store, field, 5);
            step.RebuildPendingFromStore();
            step.Step(2, 0.5f, 100f);

            Assert.That(store.State[0], Is.EqualTo((int)PersonState.Collapsed),
                "a saved infection must move on instead of staying frozen");
            Assert.That(store.State[1] == (int)PersonState.Turned || store.State[1] == (int)PersonState.Dead, Is.True,
                "a saved collapse must rise or die");
        }

        [Test]
        public void DeltaSaveLoadRoundTripsBitForBit()
        {
            var houses = PopulationTestFixture.Houses();
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(houses).Store;
            var baseline = PopulationTestFixture.Generate(houses).Store;
            var step = new OutbreakStep(store, field, 123);
            PopulationTestFixture.RunTicks(step, TicksPerDay * 3, TicksPerDay);

            var json = PopulationDeltaCodec.Save(store, baseline, PopulationTestFixture.Seed,
                PopulationTestFixture.SettlementId);
            var reloaded = PopulationTestFixture.Generate(houses).Store;
            var applied = PopulationDeltaCodec.Load(json, reloaded);
            reloaded.BuildPeopleByCell(field.CellCount);

            var mismatches = PopulationDeltaCodec.Compare(store, reloaded, out var firstDifference);
            Assert.That(applied, Is.GreaterThan(0));
            Assert.That(mismatches, Is.Zero, firstDifference);
        }
    }
}
