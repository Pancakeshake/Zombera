using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxStrideAccumulatorTests
    {
        [Test]
        public void Accumulate_EmitsWhenStrideIsCrossed()
        {
            var accumulator = new SfxStrideAccumulator(4);
            accumulator.BeginPoll();
            Assert.That(accumulator.Accumulate(1, 0.3f, 0.75f), Is.False);
            Assert.That(accumulator.Accumulate(1, 0.3f, 0.75f), Is.False);
            Assert.That(accumulator.Accumulate(1, 0.3f, 0.75f), Is.True);
        }

        [Test]
        public void Accumulate_CarriesOvershoot()
        {
            var accumulator = new SfxStrideAccumulator(4);
            accumulator.BeginPoll();
            Assert.That(accumulator.Accumulate(1, 1f, 0.75f), Is.True);
            Assert.That(accumulator.TryGet(1, out var remaining), Is.True);
            Assert.That(remaining, Is.EqualTo(0.25f).Within(0.0001f));
        }

        [Test]
        public void Accumulate_NonPositiveDistanceOrStrideDoesNothing()
        {
            var accumulator = new SfxStrideAccumulator(4);
            accumulator.BeginPoll();
            Assert.That(accumulator.Accumulate(1, 0f, 0.75f), Is.False);
            Assert.That(accumulator.Accumulate(1, -1f, 0.75f), Is.False);
            Assert.That(accumulator.Accumulate(0, 1f, 0f), Is.False);
            Assert.That(accumulator.Count, Is.EqualTo(0));
        }

        [Test]
        public void EvictUnseen_ResetsReusedInstance()
        {
            var accumulator = new SfxStrideAccumulator(8);
            accumulator.BeginPoll();
            Assert.That(accumulator.Accumulate(9, 0.5f, 0.75f), Is.False);
            accumulator.BeginPoll();
            accumulator.EvictUnseen();
            Assert.That(accumulator.TryGet(9, out _), Is.False, "instance left the active set");

            accumulator.BeginPoll();
            Assert.That(accumulator.Accumulate(9, 0.5f, 0.75f), Is.False,
                "half a stride must not be inherited from the previous life");
            Assert.That(accumulator.TryGet(9, out var value), Is.True);
            Assert.That(value, Is.EqualTo(0.5f).Within(0.0001f));
        }

        [Test]
        public void EvictUnseen_ResetsReusedNegativeInstance()
        {
            var accumulator = new SfxStrideAccumulator(8);
            accumulator.BeginPoll();
            Assert.That(accumulator.Accumulate(-9, 0.5f, 0.75f), Is.False);
            accumulator.BeginPoll();
            Assert.That(accumulator.EvictUnseen(), Is.EqualTo(1));

            accumulator.BeginPoll();
            Assert.That(accumulator.Accumulate(-9, 0.5f, 0.75f), Is.False,
                "the reused negative id must start a fresh stride");
            Assert.That(accumulator.TryGet(-9, out var value), Is.True);
            Assert.That(value, Is.EqualTo(0.5f).Within(0.0001f));
        }

        [Test]
        public void Reset_ZeroesVisibleButStationaryInstance()
        {
            var accumulator = new SfxStrideAccumulator(4);
            accumulator.BeginPoll();
            accumulator.Accumulate(2, 0.5f, 0.75f);
            accumulator.Reset(2);
            Assert.That(accumulator.TryGet(2, out var value), Is.True);
            Assert.That(value, Is.EqualTo(0f));
        }

        [Test]
        public void Reset_ZeroesNegativeInstance()
        {
            var accumulator = new SfxStrideAccumulator(4);
            accumulator.BeginPoll();
            accumulator.Accumulate(-2, 0.5f, 0.75f);
            accumulator.Reset(-2);
            Assert.That(accumulator.TryGet(-2, out var value), Is.True);
            Assert.That(value, Is.EqualTo(0f));
        }

        [Test]
        public void Remove_DeletesEntry()
        {
            var accumulator = new SfxStrideAccumulator(4);
            accumulator.BeginPoll();
            accumulator.Accumulate(2, 0.5f, 0.75f);
            Assert.That(accumulator.Remove(2), Is.True);
            Assert.That(accumulator.Remove(2), Is.False);
            Assert.That(accumulator.TryGet(2, out _), Is.False);
        }

        [Test]
        public void Remove_ReinsertNegativeId_StartsFromZero()
        {
            var accumulator = new SfxStrideAccumulator(4);
            accumulator.BeginPoll();
            accumulator.Accumulate(-42, 0.5f, 0.75f);
            Assert.That(accumulator.Remove(-42), Is.True);
            Assert.That(accumulator.Remove(-42), Is.False);
            Assert.That(accumulator.Accumulate(-42, 0.25f, 0.75f), Is.False);
            Assert.That(accumulator.TryGet(-42, out var value), Is.True);
            Assert.That(value, Is.EqualTo(0.25f).Within(0.0001f));
        }

        [Test]
        public void AnyIntIsAValidKey()
        {
            var accumulator = new SfxStrideAccumulator(8);
            accumulator.BeginPoll();
            accumulator.Accumulate(-7, 0.5f, 0.75f);
            accumulator.Accumulate(0, 0.4f, 0.75f);
            accumulator.Accumulate(int.MinValue, 0.3f, 0.75f);
            accumulator.Accumulate(int.MaxValue, 0.2f, 0.75f);

            Assert.That(accumulator.Count, Is.EqualTo(4));
            Assert.That(accumulator.TryGet(-7, out var negative), Is.True);
            Assert.That(negative, Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(accumulator.TryGet(0, out var zero), Is.True);
            Assert.That(zero, Is.EqualTo(0.4f).Within(0.0001f));
            Assert.That(accumulator.TryGet(int.MinValue, out var min), Is.True);
            Assert.That(min, Is.EqualTo(0.3f).Within(0.0001f));
            Assert.That(accumulator.TryGet(int.MaxValue, out var max), Is.True);
            Assert.That(max, Is.EqualTo(0.2f).Within(0.0001f));
        }

        [Test]
        public void MixedSignsCollidingInSameBucket_ResolveIndependently()
        {
            const int capacity = 4;
            const int positive = 777;
            var negative = FindNegativeInBucket(positive, capacity);
            Assert.That(Bucket(negative, capacity), Is.EqualTo(Bucket(positive, capacity)));

            var accumulator = new SfxStrideAccumulator(capacity);
            accumulator.BeginPoll();
            accumulator.Accumulate(positive, 0.5f, 0.75f);
            accumulator.Accumulate(negative, 0.25f, 0.75f);

            Assert.That(accumulator.Count, Is.EqualTo(2));
            Assert.That(accumulator.TryGet(positive, out var positiveValue), Is.True);
            Assert.That(positiveValue, Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(accumulator.TryGet(negative, out var negativeValue), Is.True);
            Assert.That(negativeValue, Is.EqualTo(0.25f).Within(0.0001f));

            Assert.That(accumulator.Remove(positive), Is.True);
            Assert.That(accumulator.TryGet(negative, out _), Is.True, "collision must survive a removal");
        }

        [Test]
        public void CapacityFull_EvictsOneAndAcceptsNewKey()
        {
            var accumulator = new SfxStrideAccumulator(4);
            accumulator.BeginPoll();
            for (var id = 1; id <= 4; id++) accumulator.Accumulate(id, 0.1f, 0.75f);
            Assert.That(accumulator.Count, Is.EqualTo(4));

            Assert.That(accumulator.Accumulate(5, 0.1f, 0.75f), Is.False);
            Assert.That(accumulator.Count, Is.LessThanOrEqualTo(accumulator.Capacity));
            Assert.That(accumulator.TryGet(5, out var value), Is.True);
            Assert.That(value, Is.EqualTo(0.1f).Within(0.0001f));
        }

        [Test]
        public void TrackerStylePoll_NegativeInstanceId_EmitsNineStepsInSixSeconds()
        {
            // Mirrors SfxFootstepTracker.EvaluateCandidate: BeginPoll, Accumulate(speed * dt), EvictUnseen.
            const float speed = 1.2f;
            const float pollInterval = 1f / 20f;
            const float stride = 0.75f;
            const int polls = 120;
            var accumulator = new SfxStrideAccumulator(16);
            var steps = 0;

            for (var poll = 0; poll < polls; poll++)
            {
                accumulator.BeginPoll();
                if (accumulator.Accumulate(-2147483, speed * pollInterval, stride)) steps++;
                accumulator.EvictUnseen();
            }

            Assert.That(steps, Is.EqualTo(9), "6 s at 1.2 m/s over a 0.75 m stride");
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
