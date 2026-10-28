// HomeSpawnExclusionTests.cs
// Offline checks for the pure bounds-plus-margin maths behind the F11 no-spawn-in-owned-house guard.
// The registry-backed IsExcluded path is a Unity/Core integration and is not exercised here.

#region

using NUnit.Framework;
using UnityEngine;
using Zombera.AI;

#endregion

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class HomeSpawnExclusionTests
    {
        private static readonly Bounds House = new(new Vector3(10f, 2f, -5f), new Vector3(8f, 4f, 6f));

        [Test]
        public void PointInsideBounds_IsExcluded()
        {
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(10f, 2f, -5f), 3f));
        }

        [Test]
        public void PointExactlyOnTheGrownFace_IsExcluded()
        {
            // X face at 10 + 4 = 14, grown by 3 on each side.
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(17f, 2f, -5f), 3f));
        }

        [Test]
        public void PointJustOutsideEachAxis_WithinMargin_IsExcluded()
        {
            var min = House.min;
            var max = House.max;
            var margin = 3f;
            var step = margin - 0.01f;

            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(min.x - step, 2f, -5f), margin));
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(max.x + step, 2f, -5f), margin));
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(10f, min.y - step, -5f), margin));
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(10f, max.y + step, -5f), margin));
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(10f, 2f, min.z - step), margin));
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(10f, 2f, max.z + step), margin));
        }

        [Test]
        public void PointJustOutsideEachAxis_BeyondMargin_IsNotExcluded()
        {
            var min = House.min;
            var max = House.max;
            var margin = 3f;
            var step = margin + 0.01f;

            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(min.x - step, 2f, -5f), margin), Is.False);
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(max.x + step, 2f, -5f), margin), Is.False);
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(10f, min.y - step, -5f), margin), Is.False);
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(10f, max.y + step, -5f), margin), Is.False);
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(10f, 2f, min.z - step), margin), Is.False);
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(10f, 2f, max.z + step), margin), Is.False);
        }

        [Test]
        public void ZeroMargin_RequiresThePointToBeInsideOrOnTheBounds()
        {
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(14f, 2f, -5f), 0f));
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(14.01f, 2f, -5f), 0f), Is.False);
        }

        [Test]
        public void NegativeMargin_ClampsToZero()
        {
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(14f, 2f, -5f), -2f));
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(House, new Vector3(14.01f, 2f, -5f), -2f), Is.False);
        }

        [Test]
        public void ZeroSizeBounds_ContainsItsOwnPointWithinMargin()
        {
            var point = new Bounds(new Vector3(-3f, 1f, 7f), Vector3.zero);

            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(point, new Vector3(-3f, 1f, 7f), 3f));
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(point, new Vector3(-6f, 1f, 7f), 3f));
            Assert.That(HomeSpawnExclusion.IsWithinExpandedBounds(point, new Vector3(-6.1f, 1f, 7f), 3f), Is.False);
        }
    }
}
