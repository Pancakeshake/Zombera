// Unit/person keys and the forced-awareness entry point used by alarms and found bodies.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class PerceptionKeysAndRaiseTests
    {
        [Test]
        public void UnitAndPersonKeysDoNotCollide()
        {
            for (int id = 1; id <= 32; id++)
            {
                Assert.That(PerceptionKeys.Unit(id), Is.Not.EqualTo(PerceptionKeys.Person(id)));
                Assert.That(PerceptionKeys.Unit(id), Is.EqualTo((long)(uint)id));
                Assert.That(PerceptionKeys.Person(id), Is.EqualTo((1L << 32) | (uint)id));
            }
            Assert.That(PerceptionKeys.Unit(-1), Is.Not.EqualTo(PerceptionKeys.Person(-1)));
        }

        [Test]
        public void HouseKeysUseTheirOwnKindAndNeverCollide()
        {
            for (int id = 1; id <= 32; id++)
            {
                long house = PerceptionKeys.House(id);
                Assert.That(house, Is.Not.EqualTo(PerceptionKeys.Unit(id)));
                Assert.That(house, Is.Not.EqualTo(PerceptionKeys.Person(id)));
                Assert.That(house, Is.EqualTo((2L << 32) | (uint)id));
            }

            Assert.That(PerceptionKeys.House(7), Is.Not.EqualTo(PerceptionKeys.House(8)));
            Assert.That(PerceptionKeys.House(-1), Is.Not.EqualTo(PerceptionKeys.Unit(-1)));
        }

        [Test]
        public void RaiseToSetsValueStateAndLastKnown()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(4, tuning);
            var spot = new PVec2(3f, 4f);

            table.RaiseTo(1, 2, tuning.SearchingThreshold, spot);

            Assert.That(table.At(table.Find(1, 2)).Value,
                Is.EqualTo(tuning.SearchingThreshold).Within(PerceptionTestKit.Epsilon));
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Searching));
            Assert.That(table.TryGetLastKnown(1, 2, out PVec2 known), Is.True);
            Assert.That(PVec2.Distance(known, spot), Is.EqualTo(0f).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void RaiseToNeverLowersAValueAndReachesAlerted()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(4, tuning);

            table.RaiseTo(1, 2, 1f, new PVec2(1f, 1f));
            table.RaiseTo(1, 2, tuning.SuspiciousThreshold, new PVec2(2f, 2f));

            Assert.That(table.At(table.Find(1, 2)).Value, Is.EqualTo(1f));
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Alerted));
        }

        [Test]
        public void RaiseToCreatesAPairThatWasAbsent()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(4, tuning);

            Assert.That(table.Find(5, 6), Is.EqualTo(-1));
            table.RaiseTo(5, 6, tuning.SuspiciousThreshold, new PVec2(0f, 0f));

            Assert.That(table.Count, Is.EqualTo(1));
            Assert.That(table.StateOf(5, 6), Is.EqualTo(AwarenessState.Suspicious));
        }
    }
}
