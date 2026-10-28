using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxInstanceTimerTableTests
    {
        [Test]
        public void SetThenTryGet_ReturnsValue()
        {
            var table = new SfxInstanceTimerTable(8);
            table.Set(7, 12.5f);
            Assert.That(table.TryGet(7, out var value), Is.True);
            Assert.That(value, Is.EqualTo(12.5f));
            Assert.That(table.Count, Is.EqualTo(1));
        }

        [Test]
        public void TryTouch_MarksSeen_SoEvictKeepsIt()
        {
            var table = new SfxInstanceTimerTable(8);
            table.BeginPoll();
            table.Set(7, 1f);
            table.BeginPoll();
            Assert.That(table.TryTouch(7, out var value), Is.True);
            Assert.That(value, Is.EqualTo(1f));
            Assert.That(table.EvictUnseen(), Is.EqualTo(0));
            Assert.That(table.TryGet(7, out _), Is.True);
        }

        [Test]
        public void TryTouch_MarksNegativeEntrySeen()
        {
            var table = new SfxInstanceTimerTable(8);
            table.BeginPoll();
            table.Set(-7, 2f);
            table.BeginPoll();
            Assert.That(table.TryTouch(-7, out var value), Is.True);
            Assert.That(value, Is.EqualTo(2f));
            Assert.That(table.EvictUnseen(), Is.EqualTo(0));
            Assert.That(table.TryGet(-7, out _), Is.True);
        }

        [Test]
        public void EvictUnseen_RemovesStaleEntry()
        {
            var table = new SfxInstanceTimerTable(8);
            table.BeginPoll();
            table.Set(7, 1f);
            table.BeginPoll();
            Assert.That(table.EvictUnseen(), Is.EqualTo(1));
            Assert.That(table.TryGet(7, out _), Is.False);
            Assert.That(table.Count, Is.EqualTo(0));
        }

        [Test]
        public void EvictUnseen_RemovesStaleNegativeEntry()
        {
            var table = new SfxInstanceTimerTable(8);
            table.BeginPoll();
            table.Set(-7, 1f);
            table.BeginPoll();
            Assert.That(table.EvictUnseen(), Is.EqualTo(1));
            Assert.That(table.TryGet(-7, out _), Is.False);
            Assert.That(table.Count, Is.EqualTo(0));
        }

        [Test]
        public void PooledReuse_SameIdLeavesAndReturns_StartsFresh()
        {
            var table = new SfxInstanceTimerTable(8);
            table.BeginPoll();
            table.Set(42, 100f);
            table.BeginPoll();
            table.EvictUnseen();
            Assert.That(table.TryGet(42, out _), Is.False, "left the active set");

            table.BeginPoll();
            table.Set(42, 5f);
            Assert.That(table.TryGet(42, out var value), Is.True, "returned with the same pooled id");
            Assert.That(value, Is.EqualTo(5f), "the old due time must not survive");
        }

        [Test]
        public void PooledReuse_NegativeIdLeavesAndReturns_StartsFresh()
        {
            var table = new SfxInstanceTimerTable(8);
            table.BeginPoll();
            table.Set(-42, 100f);
            table.BeginPoll();
            Assert.That(table.EvictUnseen(), Is.EqualTo(1));
            Assert.That(table.TryGet(-42, out _), Is.False, "left the active set");

            table.BeginPoll();
            table.Set(-42, 5f);
            Assert.That(table.TryGet(-42, out var value), Is.True, "returned with the same pooled id");
            Assert.That(value, Is.EqualTo(5f), "the old due time must not survive");
        }

        [Test]
        public void Remove_DeletesEntry()
        {
            var table = new SfxInstanceTimerTable(8);
            table.Set(3, 1f);
            Assert.That(table.Remove(3), Is.True);
            Assert.That(table.Remove(3), Is.False);
            Assert.That(table.TryGet(3, out _), Is.False);
        }

        [Test]
        public void Remove_ReinsertNegativeId_StoresNewValue()
        {
            var table = new SfxInstanceTimerTable(8);
            table.Set(-3, 1f);
            Assert.That(table.Remove(-3), Is.True);
            Assert.That(table.Remove(-3), Is.False);
            table.Set(-3, 9f);
            Assert.That(table.TryGet(-3, out var value), Is.True);
            Assert.That(value, Is.EqualTo(9f));
        }

        [Test]
        public void CapacityIsPowerOfTwo_AndCountNeverExceedsIt()
        {
            var table = new SfxInstanceTimerTable(3);
            Assert.That(table.Capacity, Is.EqualTo(4));
            table.BeginPoll();
            for (var id = 1; id <= 20; id++) table.Set(id, id);
            Assert.That(table.Count, Is.LessThanOrEqualTo(table.Capacity));
        }

        [Test]
        public void Set_AcceptsZeroNegativeAndExtremeIds()
        {
            var table = new SfxInstanceTimerTable(8);
            table.Set(0, 1f);
            table.Set(-5, 2f);
            table.Set(int.MinValue, 3f);
            table.Set(int.MaxValue, 4f);

            Assert.That(table.Count, Is.EqualTo(4));
            Assert.That(table.TryGet(0, out var zero), Is.True);
            Assert.That(zero, Is.EqualTo(1f));
            Assert.That(table.TryGet(-5, out var negative), Is.True);
            Assert.That(negative, Is.EqualTo(2f));
            Assert.That(table.TryGet(int.MinValue, out var min), Is.True);
            Assert.That(min, Is.EqualTo(3f));
            Assert.That(table.TryGet(int.MaxValue, out var max), Is.True);
            Assert.That(max, Is.EqualTo(4f));
        }

        [Test]
        public void MixedSignsCollidingInSameBucket_ResolveIndependently()
        {
            const int capacity = 8;
            const int positive = 4242;
            var negative = FindNegativeInBucket(positive, capacity);
            Assert.That(Bucket(negative, capacity), Is.EqualTo(Bucket(positive, capacity)));

            var table = new SfxInstanceTimerTable(capacity);
            table.Set(positive, 11f);
            table.Set(negative, 22f);

            Assert.That(table.Count, Is.EqualTo(2));
            Assert.That(table.TryGet(positive, out var positiveValue), Is.True);
            Assert.That(positiveValue, Is.EqualTo(11f));
            Assert.That(table.TryGet(negative, out var negativeValue), Is.True);
            Assert.That(negativeValue, Is.EqualTo(22f));

            Assert.That(table.Remove(positive), Is.True);
            Assert.That(table.TryGet(negative, out _), Is.True, "collision must survive a removal");
        }

        [Test]
        public void CapacityFull_EvictsOneAndKeepsCountBounded()
        {
            var table = new SfxInstanceTimerTable(4);
            table.BeginPoll();
            for (var id = -3; id <= 20; id++) table.Set(id, id);

            Assert.That(table.Count, Is.EqualTo(table.Capacity));
            Assert.That(table.TryGet(20, out var value), Is.True, "the newest key must be stored");
            Assert.That(value, Is.EqualTo(20f));
        }

        [Test]
        public void Clear_EmptiesTable()
        {
            var table = new SfxInstanceTimerTable(4);
            table.Set(1, 1f);
            table.Set(-1, 2f);
            table.Clear();
            Assert.That(table.Count, Is.EqualTo(0));
            Assert.That(table.TryGet(1, out _), Is.False);
            Assert.That(table.TryGet(-1, out _), Is.False);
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
