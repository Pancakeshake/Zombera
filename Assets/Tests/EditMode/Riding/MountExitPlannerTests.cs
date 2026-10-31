// MountExitPlanner tests: left side first, then right, then behind, rotated by the horse yaw.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class MountExitPlannerTests
    {
        private const float HalfWidth = 0.5f;
        private const float HalfLength = 1.2f;
        private const float Clearance = 0.4f;

        [Test]
        public void YawZero_OrdersLeftRightThenBehind()
        {
            var points = new float[6];

            var count = MountExitPlanner.Plan(10f, 20f, 0f, HalfWidth, HalfLength, Clearance, points);

            Assert.That(count, Is.EqualTo(3));
            AssertPoint(points, 0, 9.1f, 20f);
            AssertPoint(points, 1, 10.9f, 20f);
            AssertPoint(points, 2, 10f, 18.4f);
        }

        [Test]
        public void YawNinety_RotatesTheCandidatesWithTheHorse()
        {
            var points = new float[6];

            var count = MountExitPlanner.Plan(10f, 20f, 90f, HalfWidth, HalfLength, Clearance, points);

            Assert.That(count, Is.EqualTo(3));
            AssertPoint(points, 0, 10f, 20.9f);
            AssertPoint(points, 1, 10f, 19.1f);
            AssertPoint(points, 2, 8.4f, 20f);
        }

        [Test]
        public void ShortSpan_WritesOnlyCompletePairs()
        {
            var points = new float[4];

            var count = MountExitPlanner.Plan(0f, 0f, 0f, HalfWidth, HalfLength, Clearance, points);

            Assert.That(count, Is.EqualTo(2));
            AssertPoint(points, 1, 0.9f, 0f);
        }

        [Test]
        public void ZeroSpan_WritesNothing()
        {
            var points = new float[0];

            var count = MountExitPlanner.Plan(0f, 0f, 0f, HalfWidth, HalfLength, Clearance, points);

            Assert.That(count, Is.EqualTo(0));
        }

        private static void AssertPoint(float[] points, int index, float expectedX, float expectedZ)
        {
            Assert.That(points[index * 2], Is.EqualTo(expectedX).Within(1e-4f));
            Assert.That(points[(index * 2) + 1], Is.EqualTo(expectedZ).Within(1e-4f));
        }
    }
}
