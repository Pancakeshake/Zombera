using NUnit.Framework;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     The frame-sliced outbreak tick must be bit-identical to the one-call tick, and the scheduler must
    ///     never spend more than its person budget in one frame.
    /// </summary>
    [TestFixture]
    public sealed class PopulationTickSchedulerTests
    {
        private const int TicksPerDay = 120;
        private const int Budget = 96;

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
        public void SlicedTickMatchesTheWholeTickBitForBit()
        {
            var houses = PopulationTestFixture.Houses();
            var field = PopulationTestFixture.Field();
            var whole = PopulationTestFixture.Generate(houses).Store;
            var sliced = PopulationTestFixture.Generate(houses).Store;
            var wholeStep = new OutbreakStep(whole, field, 99);
            var slicedStep = new OutbreakStep(sliced, field, 99);
            var scheduler = new PopulationTickScheduler { MaxPersonsPerFrame = Budget };

            var now = 0f;
            for (var tick = 0; tick < TicksPerDay * 3; tick++)
            {
                var day = 1 + tick / TicksPerDay;
                var fraction = tick % TicksPerDay / (float)TicksPerDay;
                now += OutbreakStep.TickSeconds;
                wholeStep.Step(day, fraction, now);

                scheduler.Request(slicedStep, day, fraction, now);
                Drain(scheduler, slicedStep);
            }

            var mismatches = PopulationDeltaCodec.Compare(whole, sliced, out var firstDifference);
            Assert.That(mismatches, Is.Zero, firstDifference);
            Assert.That(scheduler.PendingCount, Is.Zero);
        }

        [Test]
        public void EveryFrameSpendsAtMostThePersonBudget()
        {
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var step = new OutbreakStep(store, field, 7);
            var scheduler = new PopulationTickScheduler { MaxPersonsPerFrame = Budget };

            for (var tick = 0; tick < 20; tick++)
            {
                scheduler.Request(step, 2, 0.5f, tick * OutbreakStep.TickSeconds);
                while (scheduler.PendingCount > 0)
                {
                    var spent = scheduler.Advance();
                    Assert.That(spent, Is.LessThanOrEqualTo(Budget), "frame budget at tick " + tick);
                    Assert.That(step.LastSlicePersons, Is.LessThanOrEqualTo(Budget));
                }
            }
        }

        [Test]
        public void OneCityCannotQueueTwoTicks()
        {
            var field = PopulationTestFixture.Field();
            var store = PopulationTestFixture.Generate(PopulationTestFixture.Houses()).Store;
            var step = new OutbreakStep(store, field, 3);
            var scheduler = new PopulationTickScheduler();

            Assert.That(scheduler.Request(step, 2, 0.5f, 0f), Is.True);
            Assert.That(scheduler.Request(step, 2, 0.6f, 1f), Is.False);
            Assert.That(scheduler.IsPending(step), Is.True);
            Drain(scheduler, step);
            Assert.That(scheduler.IsPending(step), Is.False);
        }

        private static void Drain(PopulationTickScheduler scheduler, OutbreakStep step)
        {
            var guard = 0;
            while (scheduler.PendingCount > 0)
            {
                scheduler.Advance();
                Assert.That(step.TickInProgress || scheduler.PendingCount == 0, Is.True,
                    "a drained tick must not stay in progress");
                guard++;
                Assert.That(guard, Is.LessThan(10000), "scheduler did not drain");
            }
        }
    }
}
