// Scope: offline tests for stealth light share ordering and capacity.
using System;
using NUnit.Framework;

namespace Zombera.Fire.Tests
{
    [TestFixture]
    public sealed class FireStealthShareTests
    {
        private static FireLightCandidate Base(int id, float distanceSq)
        {
            return new FireLightCandidate(id, true, distanceSq);
        }

        private static FireLightCandidate Ambient(int id, float distanceSq)
        {
            return new FireLightCandidate(id, false, distanceSq);
        }

        [Test]
        public void Select_BaseFiresFirstInInputOrder()
        {
            var candidates = new[]
            {
                Ambient(5, 1f),
                Base(2, 100f),
                Ambient(9, 2f),
                Base(1, 200f),
            };
            var selected = new int[FireStealthShare.DefaultCapacity];

            var count = FireStealthShare.Select(candidates, FireStealthShare.DefaultCapacity, selected);

            Assert.That(count, Is.EqualTo(4));
            Assert.That(selected[0], Is.EqualTo(2));
            Assert.That(selected[1], Is.EqualTo(1));
            Assert.That(selected[2], Is.EqualTo(5));
            Assert.That(selected[3], Is.EqualTo(9));
        }

        [Test]
        public void Select_SortsRestByDistance()
        {
            var candidates = new[]
            {
                Ambient(4, 9f),
                Ambient(5, 1f),
                Ambient(6, 4f),
            };
            var selected = new int[8];

            var count = FireStealthShare.Select(candidates, 8, selected);

            Assert.That(count, Is.EqualTo(3));
            Assert.That(selected[0], Is.EqualTo(5));
            Assert.That(selected[1], Is.EqualTo(6));
            Assert.That(selected[2], Is.EqualTo(4));
        }

        [Test]
        public void Select_TiesUseLowerId()
        {
            var candidates = new[]
            {
                Ambient(9, 4f),
                Ambient(3, 4f),
                Ambient(5, 4f),
            };
            var selected = new int[8];

            var count = FireStealthShare.Select(candidates, 8, selected);

            Assert.That(count, Is.EqualTo(3));
            Assert.That(selected[0], Is.EqualTo(3));
            Assert.That(selected[1], Is.EqualTo(5));
            Assert.That(selected[2], Is.EqualTo(9));
        }

        [Test]
        public void Select_RespectsCapacity()
        {
            var candidates = new[]
            {
                Base(1, 50f),
                Ambient(2, 1f),
                Ambient(3, 2f),
                Ambient(4, 3f),
            };
            var selected = new int[4];

            var count = FireStealthShare.Select(candidates, 3, selected);

            Assert.That(count, Is.EqualTo(3));
            Assert.That(selected[0], Is.EqualTo(1));
            Assert.That(selected[1], Is.EqualTo(2));
            Assert.That(selected[2], Is.EqualTo(3));
        }

        [Test]
        public void Select_CapacityCountsBaseFires()
        {
            var candidates = new[]
            {
                Base(1, 50f),
                Base(2, 60f),
                Ambient(3, 1f),
            };
            var selected = new int[4];

            var count = FireStealthShare.Select(candidates, 2, selected);

            Assert.That(count, Is.EqualTo(2));
            Assert.That(selected[0], Is.EqualTo(1));
            Assert.That(selected[1], Is.EqualTo(2));
        }

        [Test]
        public void Select_FarBaseBeforeNearAmbient()
        {
            var candidates = new[]
            {
                Ambient(1, 0.1f),
                Base(2, 9999f),
            };
            var selected = new int[4];

            var count = FireStealthShare.Select(candidates, 2, selected);

            Assert.That(count, Is.EqualTo(2));
            Assert.That(selected[0], Is.EqualTo(2));
            Assert.That(selected[1], Is.EqualTo(1));
        }

        [Test]
        public void Select_ZeroCapacity_ReturnsZero()
        {
            var candidates = new[]
            {
                Base(1, 1f),
                Ambient(2, 2f),
            };
            var selected = new int[4];

            var count = FireStealthShare.Select(candidates, 0, selected);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void Select_ShortSpanUsesSpanLength()
        {
            var candidates = new[]
            {
                Base(1, 1f),
                Ambient(2, 2f),
                Ambient(3, 3f),
            };
            var selected = new int[2];

            var count = FireStealthShare.Select(candidates, 16, selected);

            Assert.That(count, Is.EqualTo(2));
        }

        [Test]
        public void Select_NoCandidates_ReturnsZero()
        {
            ReadOnlySpan<FireLightCandidate> candidates = ReadOnlySpan<FireLightCandidate>.Empty;
            var selected = new int[4];

            var count = FireStealthShare.Select(candidates, 16, selected);

            Assert.That(count, Is.EqualTo(0));
        }
    }
}
