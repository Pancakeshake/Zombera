// Structure id and allocator tests (PLAN §8.2).
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class StructureIdTests
    {
        [Test]
        public void FirstAllocatedIdIsOne()
        {
            var allocator = new StructureIdAllocator();
            Assert.That(allocator.Next().Value, Is.EqualTo(1L));
        }

        [Test]
        public void NextIsMonotonicAndNeverReused()
        {
            var allocator = new StructureIdAllocator();
            var first = allocator.Next();
            var second = allocator.Next();
            var third = allocator.Next();

            Assert.That(second.Value, Is.EqualTo(first.Value + 1L));
            Assert.That(third.Value, Is.EqualTo(second.Value + 1L));
            Assert.That(third.Value, Is.GreaterThan(second.Value));
        }

        [Test]
        public void PeekNextDoesNotConsume()
        {
            var allocator = new StructureIdAllocator();
            Assert.That(allocator.PeekNext().Value, Is.EqualTo(1L));
            Assert.That(allocator.Next().Value, Is.EqualTo(1L));
            Assert.That(allocator.PeekNext().Value, Is.EqualTo(2L));
        }

        [Test]
        public void RestoreFromMaxSavedIdContinuesAfterMax()
        {
            var allocator = StructureIdAllocator.FromMaxSavedId(40L);
            Assert.That(allocator.Next().Value, Is.EqualTo(41L));
            Assert.That(allocator.Next().Value, Is.EqualTo(42L));
        }

        [Test]
        public void RestoreFromZeroStartsAtOne()
        {
            var allocator = new StructureIdAllocator();
            allocator.RestoreFromMaxSavedId(0L);
            Assert.That(allocator.Next().Value, Is.EqualTo(1L));
        }

        [Test]
        public void RestoreLowerAfterIssuingNeverReusesAnId()
        {
            var allocator = new StructureIdAllocator();
            allocator.Next();
            allocator.Next();
            allocator.Next();

            allocator.RestoreFromMaxSavedId(1L);

            Assert.That(allocator.Next().Value, Is.EqualTo(4L));
        }

        [Test]
        public void RestoreNegativeMaxThrows()
        {
            var allocator = new StructureIdAllocator();
            Assert.Throws<ArgumentOutOfRangeException>(() => allocator.RestoreFromMaxSavedId(-1L));
        }

        [Test]
        public void NegativeIdThrows()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new StructureId(-5L));
        }

        [Test]
        public void NoneIsZeroAndComparesLessThanAnyAssignedId()
        {
            Assert.That(StructureId.None.Value, Is.EqualTo(0L));
            Assert.That(StructureId.None.IsNone, Is.True);
            Assert.That(new StructureId(1L).IsNone, Is.False);
            Assert.That(StructureId.None < new StructureId(1L), Is.True);
            Assert.That(new StructureId(7L) == new StructureId(7L), Is.True);
            Assert.That(new StructureId(7L) != new StructureId(8L), Is.True);
        }

        [Test]
        public void ExplicitConversionsRoundTrip()
        {
            var id = new StructureId(123L);
            Assert.That((long)id, Is.EqualTo(123L));
            Assert.That(((StructureId)123L).Value, Is.EqualTo(123L));
        }
    }
}
