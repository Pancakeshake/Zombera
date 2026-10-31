// TreeGrid tests: cell boundaries, negative coordinates, rebuild, skips and allocation-free queries.
using System;
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class TreeGridTests
    {
        [Test]
        public void EmptyGrid_FindsNothing()
        {
            var grid = new TreeGrid();

            Assert.That(grid.Count, Is.Zero);
            Assert.That(grid.AnyWithin(0f, 0f, 1f), Is.False);
        }

        [Test]
        public void BuildFromParallelArrays_FindsEachTrunk()
        {
            var grid = new TreeGrid();
            grid.Build(new[] { 0f, 10f }, new[] { 0f, 0f }, 2, 2f);

            Assert.That(grid.Count, Is.EqualTo(2));
            Assert.That(grid.AnyWithin(0.5f, 0f, 0.6f), Is.True);
            Assert.That(grid.AnyWithin(10.5f, 0f, 0.6f), Is.True);
            Assert.That(grid.AnyWithin(5f, 0f, 0.6f), Is.False);
        }

        [Test]
        public void PointOnACellBoundary_IsFoundFromEitherSide()
        {
            var grid = new TreeGrid();
            grid.Build(new[] { 2f }, new[] { 0f }, 1, 2f);

            Assert.That(grid.AnyWithin(1.6f, 0f, 0.5f), Is.True);
            Assert.That(grid.AnyWithin(2.4f, 0f, 0.5f), Is.True);
            Assert.That(grid.AnyWithin(1.5f, 0f, 0.4f), Is.False);
        }

        [Test]
        public void NegativeCoordinates_AreIndexed()
        {
            var grid = new TreeGrid();
            grid.Build(new[] { -3.5f }, new[] { -7.25f }, 1, 2f);

            Assert.That(grid.AnyWithin(-3.5f, -7.25f, 0f), Is.True);
            Assert.That(grid.AnyWithin(-3.5f, -7.25f, 0.01f), Is.True);
            Assert.That(grid.AnyWithin(-3.5f, -6.25f, 0.9f), Is.False);
        }

        [Test]
        public void ZeroRadius_RequiresAnExactPoint()
        {
            var grid = new TreeGrid();
            grid.Build(new[] { 3f }, new[] { 4f }, 1, 1f);

            Assert.That(grid.AnyWithin(3f, 4f, 0f), Is.True);
            Assert.That(grid.AnyWithin(3.001f, 4f, 0f), Is.False);
        }

        [Test]
        public void CountLimitsHowManyPointsAreRead()
        {
            var grid = new TreeGrid();
            grid.Build(new[] { 0f, 50f }, new[] { 0f, 0f }, 1, 2f);

            Assert.That(grid.Count, Is.EqualTo(1));
            Assert.That(grid.AnyWithin(0f, 0f, 0f), Is.True);
            Assert.That(grid.AnyWithin(50f, 0f, 0f), Is.False);
        }

        [Test]
        public void EmptyArrays_LeaveAnEmptyGrid()
        {
            var grid = new TreeGrid();
            grid.Build(Array.Empty<float>(), Array.Empty<float>(), 0, 2f);

            Assert.That(grid.Count, Is.Zero);
            Assert.That(grid.AnyWithin(0f, 0f, 10f), Is.False);
        }

        [Test]
        public void NullArrays_AreIgnored()
        {
            var grid = new TreeGrid();
            grid.Build(null, null, 5, 2f);

            Assert.That(grid.Count, Is.Zero);
        }

        [Test]
        public void NonFinitePoint_IsSkippedWithoutBreakingTheOthers()
        {
            var grid = new TreeGrid();
            grid.Build(new[] { float.NaN, 4f }, new[] { 1f, 4f }, 2, 2f);

            Assert.That(grid.AnyWithin(4f, 4f, 0f), Is.True);
            Assert.That(grid.AnyWithin(1f, 1f, 1f), Is.False);
        }

        [Test]
        public void HugeSpread_FallsBackToOneCellAndStillFindsPoints()
        {
            var grid = new TreeGrid();
            grid.Build(new[] { 0f, 1e9f }, new[] { 0f, 1e9f }, 2, 0.001f);

            Assert.That(grid.AnyWithin(0f, 0f, 0.1f), Is.True);
            Assert.That(grid.AnyWithin(1e9f, 1e9f, 0.1f), Is.True);
            Assert.That(grid.AnyWithin(5e8f, 5e8f, 0.1f), Is.False);
        }

        [Test]
        public void Rebuild_ForgetsThePreviousPoints()
        {
            var grid = new TreeGrid();
            grid.Build(new[] { 0f }, new[] { 0f }, 1, 2f);
            grid.Build(new[] { 20f }, new[] { 20f }, 1, 2f);

            Assert.That(grid.AnyWithin(0f, 0f, 0f), Is.False);
            Assert.That(grid.AnyWithin(20f, 20f, 0f), Is.True);
        }

        [Test]
        public void Query_DoesNotAllocate()
        {
            var grid = new TreeGrid();
            grid.Build(new[] { 0f, 10f, 20f }, new[] { 0f, 0f, 0f }, 3, 2f);
            for (var warmup = 0; warmup < 100; warmup++) grid.AnyWithin(10f, 0f, 4f);

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 10000; i++)
            {
                grid.AnyWithin(i % 30, 0f, 3f);
            }

            var after = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(after - before, Is.Zero);
        }
    }
}
