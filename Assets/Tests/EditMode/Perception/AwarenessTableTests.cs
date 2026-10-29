// Awareness meter thresholds, hysteresis, alert hold, noise cap, last-known memory and removal.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class AwarenessTableTests
    {
        private static readonly PVec2 Origin = new PVec2(0f, 0f);
        private const float Tolerance = 1e-3f;

        [TestCase(0.29f, AwarenessState.Unaware)]
        [TestCase(0.31f, AwarenessState.Suspicious)]
        [TestCase(0.66f, AwarenessState.Searching)]
        [TestCase(1.01f, AwarenessState.Alerted)]
        public void SightThresholdsRaiseState(float value, AwarenessState expected)
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(2, tuning);

            PerceptionTestKit.SetValue(table, 1, 2, value, Origin, tuning);

            Assert.That(table.StateOf(1, 2), Is.EqualTo(expected));
        }

        [Test]
        public void DecayOnlyStartsAfterTheGracePeriod()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(2, tuning);
            PerceptionTestKit.SetValue(table, 1, 2, 0.66f, Origin, tuning);

            PerceptionTestKit.ApplyUnseen(table, 1, 2, 1.9f, 0.1f, Origin);
            Assert.That(table.At(0).Value, Is.EqualTo(0.66f).Within(0.01f));
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Searching));

            PerceptionTestKit.ApplyUnseen(table, 1, 2, 0.3f, 0.1f, Origin);
            Assert.That(table.At(0).Value, Is.LessThan(0.66f));
            Assert.That(table.At(0).Value, Is.GreaterThan(0.60f));
        }

        [Test]
        public void SearchingDowngradesToSuspiciousOnlyBelowTheHysteresisBand()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(2, tuning);
            PerceptionTestKit.SetValue(table, 1, 2, 0.66f, Origin, tuning);

            PerceptionTestKit.ApplyUnseen(table, 1, 2, 2.6f, 0.1f, Origin);
            Assert.That(table.At(0).Value, Is.EqualTo(0.57f).Within(0.02f));
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Searching));

            PerceptionTestKit.ApplyUnseen(table, 1, 2, 0.4f, 0.1f, Origin);
            Assert.That(table.At(0).Value, Is.EqualTo(0.51f).Within(0.02f));
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Suspicious));
        }

        [Test]
        public void SuspiciousDowngradesToUnawareOnlyBelowTheHysteresisBand()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var suspicious = new AwarenessTable(2, tuning);
            PerceptionTestKit.SetValue(suspicious, 1, 2, 0.31f, Origin, tuning);
            PerceptionTestKit.ApplyUnseen(suspicious, 1, 2, 2.5f, 0.1f, Origin);
            Assert.That(suspicious.At(0).Value, Is.EqualTo(0.235f).Within(0.02f));
            Assert.That(suspicious.StateOf(1, 2), Is.EqualTo(AwarenessState.Suspicious));

            var unaware = new AwarenessTable(2, tuning);
            PerceptionTestKit.SetValue(unaware, 1, 2, 0.31f, Origin, tuning);
            PerceptionTestKit.ApplyUnseen(unaware, 1, 2, 4f, 0.1f, Origin);
            Assert.That(unaware.At(0).Value, Is.LessThan(0.05f));
            Assert.That(unaware.StateOf(1, 2), Is.EqualTo(AwarenessState.Unaware));
        }

        [Test]
        public void AlertedHoldsForEightSecondsThenDropsToSearching()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(2, tuning);
            PerceptionTestKit.SetValue(table, 1, 2, 1.01f, Origin, tuning);
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Alerted));

            PerceptionTestKit.ApplyUnseen(table, 1, 2, 7.9f, 0.1f, Origin);
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Alerted));
            Assert.That(table.At(0).Value, Is.EqualTo(1f).Within(Tolerance));

            PerceptionTestKit.ApplyUnseen(table, 1, 2, 0.2f, 0.1f, Origin);
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Searching));
            Assert.That(table.At(0).Value, Is.LessThan(1f));
        }

        [Test]
        public void NoiseRaisesAwarenessButNeverReachesAlerted()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(2, tuning);

            for (int i = 0; i < 100; i++)
            {
                table.ApplyNoise(1, 2, 1f, 1f, Origin);
            }

            Assert.That(table.At(0).Value, Is.EqualTo(tuning.NoiseOnlyCap).Within(Tolerance));
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Searching));
            Assert.That(table.WorstStateForTarget(2), Is.Not.EqualTo(AwarenessState.Alerted));
        }

        [Test]
        public void NoiseUsesTheNoisePositionAsLastKnownAndSightOverridesIt()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(2, tuning);

            table.ApplyNoise(1, 2, 0.5f, 1f, new PVec2(9f, 9f));
            Assert.That(table.TryGetLastKnown(1, 2, out PVec2 noisePoint), Is.True);
            Assert.That(noisePoint.X, Is.EqualTo(9f).Within(Tolerance));

            table.ApplySight(1, 2, 1f, new PVec2(3f, 4f), 0.1f);
            Assert.That(table.TryGetLastKnown(1, 2, out PVec2 sightPoint), Is.True);
            Assert.That(sightPoint.X, Is.EqualTo(3f).Within(Tolerance));
            Assert.That(sightPoint.Z, Is.EqualTo(4f).Within(Tolerance));
        }

        [Test]
        public void SilentNoiseDoesNotCreateAPair()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(2, tuning);

            table.ApplyNoise(1, 2, 0f, 1f, Origin);

            Assert.That(table.Count, Is.EqualTo(0));
            Assert.That(table.TryGetLastKnown(1, 2, out _), Is.False);
        }

        [Test]
        public void FullTableReturnsMinusOneButKeepsExistingPairs()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(2, tuning);

            Assert.That(table.GetOrAdd(1, 1), Is.EqualTo(0));
            Assert.That(table.GetOrAdd(1, 2), Is.EqualTo(1));
            Assert.That(table.GetOrAdd(1, 3), Is.EqualTo(-1));
            Assert.That(table.Count, Is.EqualTo(2));
            Assert.That(table.Capacity, Is.EqualTo(2));
            Assert.That(table.GetOrAdd(1, 2), Is.EqualTo(1));
        }

        [Test]
        public void ApplySightOnAFullTableDoesNotEvictAnything()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(1, tuning);
            PerceptionTestKit.SetValue(table, 1, 2, 0.5f, Origin, tuning);

            table.ApplySight(3, 4, 1f, Origin, 1f);

            Assert.That(table.Count, Is.EqualTo(1));
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Suspicious));
            Assert.That(table.StateOf(3, 4), Is.EqualTo(AwarenessState.Unaware));
        }

        [Test]
        public void RemoveObserverSwapRemovesAndKeepsTheOthersIntact()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(3, tuning);
            table.ApplyNoise(1, 9, 0.2f, 1f, Origin);
            table.ApplyNoise(2, 9, 0.4f, 1f, Origin);
            table.ApplyNoise(3, 9, 0.6f, 1f, Origin);

            table.RemoveObserver(2);

            Assert.That(table.Count, Is.EqualTo(2));
            Assert.That(table.Find(2, 9), Is.EqualTo(-1));
            Assert.That(table.Find(1, 9), Is.GreaterThanOrEqualTo(0));
            Assert.That(table.Find(3, 9), Is.GreaterThanOrEqualTo(0));
            Assert.That(table.MaxValueForTarget(9), Is.EqualTo(0.48f).Within(0.01f));
            Assert.That(table.WorstStateForTarget(9), Is.EqualTo(AwarenessState.Suspicious));
        }

        [Test]
        public void RemoveTargetDropsOnlyThatTarget()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(3, tuning);
            table.ApplyNoise(1, 9, 0.2f, 1f, Origin);
            table.ApplyNoise(2, 9, 0.2f, 1f, Origin);
            table.ApplyNoise(1, 8, 0.2f, 1f, Origin);

            table.RemoveTarget(9);

            Assert.That(table.Count, Is.EqualTo(1));
            Assert.That(table.Find(1, 9), Is.EqualTo(-1));
            Assert.That(table.Find(2, 9), Is.EqualTo(-1));
            Assert.That(table.Find(1, 8), Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void ClearEmptiesTheTable()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(2, tuning);
            table.ApplyNoise(1, 2, 0.5f, 1f, Origin);

            table.Clear();

            Assert.That(table.Count, Is.EqualTo(0));
            Assert.That(table.StateOf(1, 2), Is.EqualTo(AwarenessState.Unaware));
            Assert.That(table.MaxValueForTarget(2), Is.EqualTo(0f));
        }

        [Test]
        public void AbsentPairsReadAsUnawareWithoutLastKnown()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            var table = new AwarenessTable(2, tuning);

            Assert.That(table.StateOf(7, 8), Is.EqualTo(AwarenessState.Unaware));
            Assert.That(table.WorstStateForTarget(8), Is.EqualTo(AwarenessState.Unaware));
            Assert.That(table.MaxValueForTarget(8), Is.EqualTo(0f));
            Assert.That(table.TryGetLastKnown(7, 8, out _), Is.False);
            Assert.That(table.Find(7, 8), Is.EqualTo(-1));
        }
    }
}
