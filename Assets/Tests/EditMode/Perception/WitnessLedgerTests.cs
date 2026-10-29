// Witness ring: fixed capacity, oldest overwritten, monotonic sequence ids, ordered pull and zero allocation.
using System;
using System.Threading;
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class WitnessLedgerTests
    {
        private static WitnessRecord Record(long observer, long target, float time, WitnessKind kind)
        {
            return new WitnessRecord
            {
                ObserverKey = observer,
                TargetKey = target,
                Kind = kind,
                TimeSeconds = time,
                X = time,
                Z = -time
            };
        }

        [Test]
        public void OldestRecordIsOverwrittenWhenFull()
        {
            var ledger = new WitnessLedger(3);
            for (int i = 1; i <= 5; i++) ledger.Add(Record(i, 100, i, WitnessKind.Theft));

            Assert.That(ledger.Count, Is.EqualTo(3));
            Assert.That(ledger.Capacity, Is.EqualTo(3));
            Assert.That(ledger.HasWitnessed(1, 100, 0f), Is.False);
            Assert.That(ledger.HasWitnessed(2, 100, 0f), Is.False);
            Assert.That(ledger.HasWitnessed(3, 100, 0f), Is.True);
            Assert.That(ledger.HasWitnessed(4, 100, 0f), Is.True);
            Assert.That(ledger.HasWitnessed(5, 100, 0f), Is.True);
        }

        [Test]
        public void HasWitnessedHonoursTheSinceTime()
        {
            var ledger = new WitnessLedger(4);
            ledger.Add(Record(1, 2, 1f, WitnessKind.Pickpocket));
            ledger.Add(Record(1, 2, 5f, WitnessKind.Assassination));

            Assert.That(ledger.HasWitnessed(1, 2, 0f), Is.True);
            Assert.That(ledger.HasWitnessed(1, 2, 3f), Is.True);
            Assert.That(ledger.HasWitnessed(1, 2, 6f), Is.False);
            Assert.That(ledger.HasWitnessed(1, 3, 0f), Is.False);
        }

        [Test]
        public void TryGetLatestReturnsTheHighestSequence()
        {
            var ledger = new WitnessLedger(4);
            ledger.Add(Record(1, 2, 1f, WitnessKind.Theft));
            uint second = ledger.Add(Record(1, 2, 2f, WitnessKind.Knockout));

            Assert.That(ledger.TryGetLatest(1, 2, out WitnessRecord latest), Is.True);
            Assert.That(latest.Sequence, Is.EqualTo(second));
            Assert.That(latest.Kind, Is.EqualTo(WitnessKind.Knockout));
            Assert.That(latest.TimeSeconds, Is.EqualTo(2f));
            Assert.That(ledger.TryGetLatest(9, 9, out _), Is.False);
        }

        [Test]
        public void SequenceIsMonotonicAndNeverReusedAfterOverwriteOrClear()
        {
            var ledger = new WitnessLedger(2);
            uint first = ledger.Add(Record(1, 1, 1f, WitnessKind.Theft));
            uint second = ledger.Add(Record(2, 2, 2f, WitnessKind.Theft));
            uint third = ledger.Add(Record(3, 3, 3f, WitnessKind.Theft));
            ledger.Clear();
            uint fourth = ledger.Add(Record(4, 4, 4f, WitnessKind.Theft));

            Assert.That(new[] { first, second, third, fourth }, Is.EqualTo(new uint[] { 1u, 2u, 3u, 4u }));
            Assert.That(ledger.Count, Is.EqualTo(1));
        }

        [Test]
        public void CopySinceReturnsNewerRecordsInOrder()
        {
            var ledger = new WitnessLedger(6);
            for (int i = 1; i <= 5; i++) ledger.Add(Record(i, 9, i, WitnessKind.Theft));
            var destination = new WitnessRecord[8];

            int copied = ledger.CopySince(2u, destination);

            Assert.That(copied, Is.EqualTo(3));
            Assert.That(destination[0].Sequence, Is.EqualTo(3u));
            Assert.That(destination[1].Sequence, Is.EqualTo(4u));
            Assert.That(destination[2].Sequence, Is.EqualTo(5u));
            Assert.That(ledger.CopySince(5u, destination), Is.EqualTo(0));
        }

        [Test]
        public void CopySinceStopsAtTheDestinationLength()
        {
            var ledger = new WitnessLedger(6);
            for (int i = 1; i <= 5; i++) ledger.Add(Record(i, 9, i, WitnessKind.Theft));
            var destination = new WitnessRecord[2];

            Assert.That(ledger.CopySince(0u, destination), Is.EqualTo(2));
            Assert.That(ledger.CopySince(0u, null), Is.EqualTo(0));
        }

        [Test]
        public void OldestSequenceIsZeroWhenEmptyAndTracksTheRing()
        {
            var ledger = new WitnessLedger(3);
            Assert.That(ledger.OldestSequence, Is.EqualTo(0u));

            ledger.Add(Record(1, 1, 1f, WitnessKind.Theft));
            Assert.That(ledger.OldestSequence, Is.EqualTo(1u));

            ledger.Add(Record(2, 2, 2f, WitnessKind.Theft));
            ledger.Add(Record(3, 3, 3f, WitnessKind.Theft));
            Assert.That(ledger.OldestSequence, Is.EqualTo(1u));

            ledger.Add(Record(4, 4, 4f, WitnessKind.Theft));
            ledger.Add(Record(5, 5, 5f, WitnessKind.Theft));
            Assert.That(ledger.OldestSequence, Is.EqualTo(3u), "records 1 and 2 were overwritten");

            ledger.Clear();
            Assert.That(ledger.OldestSequence, Is.EqualTo(0u));
        }

        [Test]
        public void VictimKeyRoundTripsThroughAddAndCopySince()
        {
            var ledger = new WitnessLedger(4);
            var record = Record(1, 2, 1f, WitnessKind.Murder);
            record.VictimKey = PerceptionKeys.Person(77);

            uint sequence = ledger.Add(record);
            var destination = new WitnessRecord[4];
            int copied = ledger.CopySince(0u, destination);

            Assert.That(sequence, Is.EqualTo(1u));
            Assert.That(copied, Is.EqualTo(1));
            Assert.That(destination[0].VictimKey, Is.EqualTo(PerceptionKeys.Person(77)));
            Assert.That(ledger.TryGetLatest(1, 2, out WitnessRecord latest), Is.True);
            Assert.That(latest.VictimKey, Is.EqualTo(PerceptionKeys.Person(77)));
        }

        [Test]
        public void AddQueryAndPullDoNotAllocate()
        {
            long allocated = -1;

            // Measure on a dedicated thread so no test-runner bookkeeping is charged to the loop.
            var worker = new Thread(() => allocated = MeasureAddQueryPullAllocations());
            worker.IsBackground = true;
            worker.Start();
            worker.Join();

            Assert.That(allocated, Is.EqualTo(0L));
        }

        private static long MeasureAddQueryPullAllocations()
        {
            var ledger = new WitnessLedger(8);
            var destination = new WitnessRecord[8];
            WitnessRecord record = Record(1, 2, 1f, WitnessKind.Assassination);

            // Prime the per-thread counter: its very first call lazily allocates runtime state.
            GC.GetAllocatedBytesForCurrentThread();
            RunAddQueryPullBurst(ledger, destination, record);
            RunAddQueryPullBurst(ledger, destination, record);

            long before = GC.GetAllocatedBytesForCurrentThread();
            RunAddQueryPullBurst(ledger, destination, record);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        private static void RunAddQueryPullBurst(WitnessLedger ledger, WitnessRecord[] destination, WitnessRecord record)
        {
            for (int i = 0; i < 200; i++)
            {
                ledger.Add(record);
                ledger.HasWitnessed(1, 2, 0f);
                ledger.TryGetLatest(1, 2, out _);
                ledger.CopySince(0u, destination);
            }
        }
    }
}
