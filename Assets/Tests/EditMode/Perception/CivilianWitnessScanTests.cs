// Civilian witness scan core: the nearest-first pick behind the per-act cap, its allocation, anonymous victims, and
// the trespass throttle driven against a real ledger. The host loop around these needs Unity and is proved in a slot.
using System;
using System.Threading;
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class CivilianWitnessScanTests
    {
        private const float TrespassWindowSeconds = 10f;

        [Test]
        public void TheCapKeepsTheNearestOfACrowd()
        {
            var pick = new CivilianWitnessPick(64);
            for (var i = 0; i < 40; i++)
            {
                pick.Add(i, 100 + i, (i * 17) % 40);
            }

            pick.SortNearestFirst();

            for (var rank = 0; rank < CivilianWitnessRules.MaxRecordsPerAct; rank++)
            {
                Assert.That((pick.ProbeIndexAt(rank) * 17) % 40, Is.EqualTo(rank));
            }
        }

        [Test]
        public void AnAnonymousCivilianIsNeverACandidate()
        {
            var pick = new CivilianWitnessPick(4);

            Assert.That(pick.Add(0, -1, 1f), Is.False);
            Assert.That(pick.Count, Is.EqualTo(0));
        }

        [Test]
        public void AFailedPickOnAnAnonymousVictimCannotForceARecord()
        {
            // An anonymous victim has victim key 0 and is dropped as a candidate, so Noticed has nothing to match.
            Assert.That(
                CivilianWitnessRules.IsNoticingVictim(PerceptionKeys.Person(1), 0L, VictimAwareness.Noticed),
                Is.False);
            Assert.That(CivilianWitnessRules.CanWitness(-1), Is.False);
        }

        [Test]
        public void AFullPickRejectsMoreCandidates()
        {
            var pick = new CivilianWitnessPick(1);

            Assert.That(pick.Add(0, 1, 1f), Is.True);
            Assert.That(pick.Add(1, 2, 0.5f), Is.False);
            Assert.That(pick.Count, Is.EqualTo(1));
        }

        [Test]
        public void TheScanCoreDoesNotAllocateAfterConstruction()
        {
            long allocated = -1;
            // A private thread, so the runner's own work cannot land in the count (see AwarenessTableAllocationTests).
            var worker = new Thread(() => allocated = MeasureScanAllocations());
            worker.Start();
            worker.Join();

            Assert.That(allocated, Is.EqualTo(0L));
        }

        private static long MeasureScanAllocations()
        {
            var pick = new CivilianWitnessPick(64);
            RunScan(pick);
            GC.GetAllocatedBytesForCurrentThread();

            var before = GC.GetAllocatedBytesForCurrentThread();
            RunScan(pick);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        private static void RunScan(CivilianWitnessPick pick)
        {
            pick.Clear();
            for (var i = 0; i < 64; i++) pick.Add(i, i, 64 - i);
            pick.SortNearestFirst();
        }

        [Test]
        public void TrespassWritesOneRecordPerWitnessPerWindow()
        {
            var throttle = new CivilianTrespassThrottle(TrespassWindowSeconds);
            var ledger = new WitnessLedger(64);

            // A 25 s stay on the 0.5 s refresh, three civilians watching: reports at 0, 10 and 20 s.
            for (var tick = 0; tick <= 50; tick++)
            {
                ScanOnce(throttle, ledger, tick * 0.5f, 3);
            }

            Assert.That(ledger.Count, Is.EqualTo(9));
        }

        [Test]
        public void AScanNobodySawDoesNotArmTheThrottle()
        {
            var throttle = new CivilianTrespassThrottle(TrespassWindowSeconds);
            var ledger = new WitnessLedger(16);

            ScanOnce(throttle, ledger, 1f, 0);
            ScanOnce(throttle, ledger, 1.5f, 2);

            Assert.That(ledger.Count, Is.EqualTo(2));
        }

        [Test]
        public void AnotherHouseIsNotThrottledByTheLastOne()
        {
            var throttle = new CivilianTrespassThrottle(TrespassWindowSeconds);
            throttle.MarkReported(1, 5, 2f);

            Assert.That(throttle.MayScan(1, 5, 3f), Is.False);
            Assert.That(throttle.MayScan(1, 6, 3f), Is.True);
        }

        [Test]
        public void AClockThatWentBackScansAgain()
        {
            var throttle = new CivilianTrespassThrottle(TrespassWindowSeconds);
            throttle.MarkReported(1, 5, 50f);

            Assert.That(throttle.MayScan(1, 5, 2f), Is.True);
        }

        // Mirrors TickCivilianTrespass: ask the throttle, record the witnesses, arm only when one was written.
        private static void ScanOnce(CivilianTrespassThrottle throttle, WitnessLedger ledger, float now, int witnesses)
        {
            if (!throttle.MayScan(1, 5, now)) return;

            for (var i = 0; i < witnesses; i++)
            {
                ledger.Add(new WitnessRecord
                {
                    ObserverKey = PerceptionKeys.Person(i),
                    TargetKey = PerceptionKeys.Unit(1),
                    Kind = WitnessKind.Trespass,
                    TimeSeconds = now,
                    VictimKey = PerceptionKeys.House(5)
                });
            }

            if (witnesses > 0) throttle.MarkReported(1, 5, now);
        }
    }
}
