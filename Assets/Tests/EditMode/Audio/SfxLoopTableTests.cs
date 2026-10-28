using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxLoopTableTests
    {
        private static readonly int[] NoIds = new int[0];

        [Test]
        public void FirstPoll_StartsEveryPickedId()
        {
            var table = new SfxLoopTable(16);
            var starts = new int[8];
            var stops = new int[8];
            table.BeginPoll();
            table.Diff(new[] { 4, 9 }, 2, starts, out var startCount, stops, out var stopCount);

            Assert.That(startCount, Is.EqualTo(2));
            Assert.That(starts[0], Is.EqualTo(4));
            Assert.That(starts[1], Is.EqualTo(9));
            Assert.That(stopCount, Is.EqualTo(0));
            Assert.That(table.Count, Is.EqualTo(0), "Diff never inserts; the tracker starts and then Sets");
        }

        [Test]
        public void UnchangedSet_StartsAndStopsNothing()
        {
            var table = BuildTable(11, 1);
            table.BeginPoll();
            var starts = new int[8];
            var stops = new int[8];
            table.Diff(new[] { 1 }, 1, starts, out var startCount, stops, out var stopCount);

            Assert.That(startCount, Is.EqualTo(0));
            Assert.That(stopCount, Is.EqualTo(0));
            Assert.That(table.TryGetHandle(1, out var handle), Is.True);
            Assert.That(handle, Is.EqualTo(11));
        }

        [Test]
        public void DroppedId_AppearsInStopListAndKeepsHandleUntilRemoved()
        {
            var table = BuildTable(11, 1, 12, 2);
            table.BeginPoll();
            var starts = new int[8];
            var stops = new int[8];
            table.Diff(new[] { 1 }, 1, starts, out var startCount, stops, out var stopCount);

            Assert.That(startCount, Is.EqualTo(0));
            Assert.That(stopCount, Is.EqualTo(1));
            Assert.That(stops[0], Is.EqualTo(2));
            Assert.That(table.TryGetHandle(2, out var handle), Is.True);
            Assert.That(handle, Is.EqualTo(12));

            Assert.That(table.Remove(2), Is.True);
            Assert.That(table.TryGetHandle(2, out _), Is.False);
            Assert.That(table.Count, Is.EqualTo(1));
        }

        [Test]
        public void RemovedId_IsStartedAgainWhenPickedAgain()
        {
            var table = BuildTable(11, 1, 12, 2);
            table.BeginPoll();
            table.Diff(new[] { 1 }, 1, new int[8], out _, new int[8], out _);
            table.Remove(2);

            table.BeginPoll();
            var starts = new int[8];
            table.Diff(new[] { 1, 2 }, 2, starts, out var startCount, new int[8], out var stopCount);

            Assert.That(startCount, Is.EqualTo(1));
            Assert.That(starts[0], Is.EqualTo(2));
            Assert.That(stopCount, Is.EqualTo(0));
        }

        [Test]
        public void EmptyPick_StopsEveryEntry()
        {
            var table = BuildTable(11, 1, 12, 2);
            table.BeginPoll();
            var stops = new int[8];
            table.Diff(NoIds, 0, new int[8], out var startCount, stops, out var stopCount);

            Assert.That(startCount, Is.EqualTo(0));
            Assert.That(stopCount, Is.EqualTo(2));
        }

        [Test]
        public void Drain_ReturnsEveryHandleAndClears()
        {
            var table = BuildTable(11, 1, 12, 2);
            var handles = new int[8];
            var count = table.Drain(handles);

            Assert.That(count, Is.EqualTo(2));
            Assert.That(handles[0] + handles[1], Is.EqualTo(23));
            Assert.That(table.Count, Is.EqualTo(0));
            Assert.That(table.Drain(handles), Is.EqualTo(0));
        }

        [Test]
        public void NegativeZeroAndExtremeIds_AreAcceptedBySet()
        {
            var table = new SfxLoopTable(8);
            table.Set(0, 5);
            table.Set(-1, 6);
            table.Set(int.MinValue, 7);
            table.Set(int.MaxValue, 8);
            table.Set(1, 0);

            Assert.That(table.Count, Is.EqualTo(4));
            Assert.That(table.TryGetHandle(0, out var zero), Is.True);
            Assert.That(zero, Is.EqualTo(5));
            Assert.That(table.TryGetHandle(-1, out var negative), Is.True);
            Assert.That(negative, Is.EqualTo(6));
            Assert.That(table.TryGetHandle(int.MinValue, out var min), Is.True);
            Assert.That(min, Is.EqualTo(7));
            Assert.That(table.TryGetHandle(int.MaxValue, out var max), Is.True);
            Assert.That(max, Is.EqualTo(8));
            Assert.That(table.TryGetHandle(1, out _), Is.False, "a zero handle is still not a live loop");
        }

        [Test]
        public void Diff_StartsNegativeAndZeroIds()
        {
            var table = new SfxLoopTable(8);
            table.BeginPoll();
            table.Diff(new[] { 0, -2, int.MinValue }, 3, new int[8], out var startCount, new int[8], out _);

            Assert.That(startCount, Is.EqualTo(3));
        }

        [Test]
        public void DroppedNegativeId_StopsAndReinserts()
        {
            var table = new SfxLoopTable(8);
            table.BeginPoll();
            table.Set(-2, 12);
            table.BeginPoll();
            var stops = new int[8];
            table.Diff(new[] { -3 }, 1, new int[8], out var startCount, stops, out var stopCount);

            Assert.That(startCount, Is.EqualTo(1));
            Assert.That(stopCount, Is.EqualTo(1));
            Assert.That(stops[0], Is.EqualTo(-2));
            table.Set(-3, 13);
            Assert.That(table.Remove(-2), Is.True);

            table.BeginPoll();
            var starts = new int[8];
            table.Diff(new[] { -3, -2 }, 2, starts, out startCount, new int[8], out stopCount);
            Assert.That(startCount, Is.EqualTo(1));
            Assert.That(starts[0], Is.EqualTo(-2));
        }

        [Test]
        public void MixedSignsCollidingInSameBucket_ResolveIndependently()
        {
            const int capacity = 8;
            const int positive = 5151;
            var negative = FindNegativeInBucket(positive, capacity);
            Assert.That(Bucket(negative, capacity), Is.EqualTo(Bucket(positive, capacity)));

            var table = new SfxLoopTable(capacity);
            table.BeginPoll();
            table.Set(positive, 31);
            table.Set(negative, 32);

            Assert.That(table.Count, Is.EqualTo(2));
            Assert.That(table.TryGetHandle(positive, out var positiveHandle), Is.True);
            Assert.That(positiveHandle, Is.EqualTo(31));
            Assert.That(table.TryGetHandle(negative, out var negativeHandle), Is.True);
            Assert.That(negativeHandle, Is.EqualTo(32));

            Assert.That(table.Remove(positive), Is.True);
            Assert.That(table.TryGetHandle(negative, out _), Is.True, "collision must survive a removal");
        }

        [Test]
        public void CapacityFull_EvictsOneAndKeepsCountBounded()
        {
            var table = new SfxLoopTable(4);
            table.BeginPoll();
            for (var id = -3; id <= 20; id++) table.Set(id, id + 100);

            Assert.That(table.Count, Is.EqualTo(table.Capacity));
            Assert.That(table.TryGetHandle(20, out var handle), Is.True, "the newest key must be stored");
            Assert.That(handle, Is.EqualTo(120));
        }

        [Test]
        public void Clear_EmptiesTable()
        {
            var table = new SfxLoopTable(4);
            table.Set(-1, 5);
            table.Clear();
            Assert.That(table.Count, Is.EqualTo(0));
            Assert.That(table.TryGetHandle(-1, out _), Is.False);
        }

        private static SfxLoopTable BuildTable(int handle1, int id1, int handle2 = 0, int id2 = 0)
        {
            var table = new SfxLoopTable(16);
            table.BeginPoll();
            table.Set(id1, handle1);
            if (id2 != 0) table.Set(id2, handle2);
            return table;
        }

        private static int FindNegativeInBucket(int positive, int capacity)
        {
            var bucket = Bucket(positive, capacity);
            for (var key = -2; key > -100000; key--)
                if (Bucket(key, capacity) == bucket) return key;

            Assert.Fail("no negative key found for bucket " + bucket);
            return 0;
        }

        private static int Bucket(int key, int capacity)
        {
            unchecked
            {
                var hash = (uint)key;
                hash ^= hash >> 16;
                hash *= 0x7FEB352D;
                hash ^= hash >> 15;
                return (int)(hash & 0x7FFFFFFF) & (capacity - 1);
            }
        }
    }
}
