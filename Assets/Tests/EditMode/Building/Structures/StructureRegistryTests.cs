// StructureRegistryModel tests (PLAN §10.2): exact FindNear set, buffer reuse and footprint overlap.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class StructureRegistryTests
    {
        [Test]
        public void AddTryGetAndRemove()
        {
            var registry = new StructureRegistryModel();
            var id = new StructureId(1L);
            registry.Add(id, Vec3.Zero, Footprint(0f, 0f));

            Assert.That(registry.Count, Is.EqualTo(1));
            Assert.That(registry.TryGet(id, out var entry), Is.True);
            Assert.That(entry.Id, Is.EqualTo(id));
            Assert.That(registry.Remove(id), Is.True);
            Assert.That(registry.TryGet(id, out _), Is.False);
            Assert.That(registry.Remove(id), Is.False);
        }

        [Test]
        public void DuplicateAndNoneIdsAreRejected()
        {
            var registry = new StructureRegistryModel();
            registry.Add(new StructureId(1L), Vec3.Zero, Footprint(0f, 0f));

            Assert.Throws<InvalidOperationException>(
                () => registry.Add(new StructureId(1L), Vec3.Zero, Footprint(0f, 0f)));
            Assert.Throws<ArgumentException>(
                () => registry.Add(StructureId.None, Vec3.Zero, Footprint(0f, 0f)));
            Assert.That(registry.TryAdd(new StructureId(1L), Vec3.Zero, Footprint(0f, 0f)), Is.False);
        }

        [Test]
        public void FindNearReturnsTheExactSetInsideTheRadius()
        {
            var registry = new StructureRegistryModel();
            var a = new StructureId(1L);
            var b = new StructureId(2L);
            var c = new StructureId(3L);
            registry.Add(a, new Vec3(0f, 0f, 0f), Footprint(0f, 0f));
            registry.Add(b, new Vec3(3f, 0f, 0f), Footprint(3f, 0f));
            registry.Add(c, new Vec3(10f, 0f, 0f), Footprint(10f, 0f));

            var buffer = new List<StructureId>();
            registry.FindNear(Vec3.Zero, 5f, buffer);

            CollectionAssert.AreEquivalent(new[] { a, b }, buffer);
            Assert.That(buffer.Count, Is.EqualTo(2));
        }

        [Test]
        public void FindNearIncludesTheRadiusBoundary()
        {
            var registry = new StructureRegistryModel();
            var id = new StructureId(1L);
            registry.Add(id, new Vec3(5f, 0f, 0f), Footprint(5f, 0f));

            var buffer = new List<StructureId>();
            registry.FindNear(Vec3.Zero, 5f, buffer);

            CollectionAssert.AreEqual(new[] { id }, buffer);
        }

        [Test]
        public void FindNearClearsTheCallerBufferFirst()
        {
            var registry = new StructureRegistryModel();
            var id = new StructureId(1L);
            registry.Add(id, Vec3.Zero, Footprint(0f, 0f));

            var buffer = new List<StructureId> { new StructureId(99L) };
            registry.FindNear(Vec3.Zero, 1f, buffer);

            CollectionAssert.AreEqual(new[] { id }, buffer);
        }

        [Test]
        public void FindNearDoesNotGrowTheBufferAfterWarmUp()
        {
            var registry = new StructureRegistryModel();
            registry.Add(new StructureId(1L), new Vec3(0f, 0f, 0f), Footprint(0f, 0f));
            registry.Add(new StructureId(2L), new Vec3(1f, 0f, 0f), Footprint(1f, 0f));
            registry.Add(new StructureId(3L), new Vec3(2f, 0f, 0f), Footprint(2f, 0f));

            var buffer = new List<StructureId>(64);
            registry.FindNear(Vec3.Zero, 100f, buffer);
            var warmCapacity = buffer.Capacity;

            for (var i = 0; i < 250; i++)
            {
                registry.FindNear(Vec3.Zero, 100f, buffer);
            }

            Assert.That(buffer.Capacity, Is.EqualTo(warmCapacity));
            Assert.That(buffer.Count, Is.EqualTo(3));
        }

        [Test]
        public void FindNearValidatesArguments()
        {
            var registry = new StructureRegistryModel();
            Assert.Throws<ArgumentNullException>(() => registry.FindNear(Vec3.Zero, 1f, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => registry.FindNear(Vec3.Zero, -1f, new List<StructureId>()));
        }

        [Test]
        public void OverlapsDetectsAnIntersectingFootprint()
        {
            var registry = new StructureRegistryModel();
            registry.Add(new StructureId(1L), Vec3.Zero, Footprint(0f, 0f));

            Assert.That(registry.Overlaps(Footprint(1f, 0f), StructureId.None), Is.True);
            Assert.That(registry.Overlaps(Footprint(10f, 0f), StructureId.None), Is.False);
        }

        [Test]
        public void OverlapsExcludesTheRequestedId()
        {
            var registry = new StructureRegistryModel();
            var id = new StructureId(1L);
            registry.Add(id, Vec3.Zero, Footprint(0f, 0f));

            Assert.That(registry.Overlaps(Footprint(1f, 0f), id), Is.False);
        }

        [Test]
        public void TouchingFootprintsDoNotOverlap()
        {
            var registry = new StructureRegistryModel();
            registry.Add(new StructureId(1L), Vec3.Zero, Footprint(0f, 0f));

            // Both are 3 m wide; centres 3 m apart share exactly one face.
            Assert.That(registry.Overlaps(Footprint(3f, 0f), StructureId.None), Is.False);
        }

        [Test]
        public void RemoveKeepsOtherEntriesQueryable()
        {
            var registry = new StructureRegistryModel();
            var a = new StructureId(1L);
            var b = new StructureId(2L);
            var c = new StructureId(3L);
            registry.Add(a, new Vec3(0f, 0f, 0f), Footprint(0f, 0f));
            registry.Add(b, new Vec3(1f, 0f, 0f), Footprint(1f, 0f));
            registry.Add(c, new Vec3(2f, 0f, 0f), Footprint(2f, 0f));

            registry.Remove(b);

            var buffer = new List<StructureId>();
            registry.FindNear(Vec3.Zero, 10f, buffer);
            CollectionAssert.AreEquivalent(new[] { a, c }, buffer);
        }

        [Test]
        public void ImplementsTheLandscapingFootprintPort()
        {
            IStructureFootprints footprints = new StructureRegistryModel();
            Assert.That(footprints.Overlaps(Footprint(0f, 0f), StructureId.None), Is.False);
        }

        [Test]
        public void ClearEmptiesTheRegistry()
        {
            var registry = new StructureRegistryModel();
            registry.Add(new StructureId(1L), Vec3.Zero, Footprint(0f, 0f));
            registry.Clear();

            Assert.That(registry.Count, Is.EqualTo(0));
            Assert.That(registry.Overlaps(Footprint(0f, 0f), StructureId.None), Is.False);
        }

        private static Footprint2D Footprint(float centerX, float centerZ) =>
            new Footprint2D(new Vec2(centerX, centerZ), 1.5f, 1.5f, 0f);
    }
}
