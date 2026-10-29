// Yaw and signed-angle conventions for the XZ ground plane.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class PVec2Tests
    {
        [Test]
        public void FromYaw_ZeroPointsToPositiveZ()
        {
            PVec2 direction = PVec2.FromYawDegrees(0f);

            Assert.That(direction.X, Is.EqualTo(0f).Within(PerceptionTestKit.Epsilon));
            Assert.That(direction.Z, Is.EqualTo(1f).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void FromYaw_NinetyPointsToPositiveX()
        {
            PVec2 direction = PVec2.FromYawDegrees(90f);

            Assert.That(direction.X, Is.EqualTo(1f).Within(PerceptionTestKit.Epsilon));
            Assert.That(direction.Z, Is.EqualTo(0f).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void SignedAngle_PositiveIsClockwiseSeenFromAbove()
        {
            float yaw = PVec2.SignedAngleDegrees(PVec2.FromYawDegrees(0f), PVec2.FromYawDegrees(90f));

            Assert.That(yaw, Is.EqualTo(90f).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void SignedAngle_NegativeForCounterClockwise()
        {
            float yaw = PVec2.SignedAngleDegrees(PVec2.FromYawDegrees(90f), PVec2.FromYawDegrees(0f));

            Assert.That(yaw, Is.EqualTo(-90f).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void SignedAngle_WrapsAcrossHalfTurn()
        {
            // yaw 170 -> yaw -170 is +20 degrees clockwise, not -340.
            float yaw = PVec2.SignedAngleDegrees(PVec2.FromYawDegrees(170f), PVec2.FromYawDegrees(-170f));

            Assert.That(yaw, Is.EqualTo(20f).Within(1e-3f));
        }

        [Test]
        public void SignedAngle_ZeroTargetIsZero()
        {
            float yaw = PVec2.SignedAngleDegrees(PVec2.FromYawDegrees(45f), new PVec2(0f, 0f));

            Assert.That(yaw, Is.EqualTo(0f));
        }

        [Test]
        public void ArithmeticLengthAndNormalisation()
        {
            var a = new PVec2(3f, 4f);
            PVec2 b = a * 2f;
            PVec2 c = 2f * a;

            Assert.That(a.Length(), Is.EqualTo(5f).Within(PerceptionTestKit.Epsilon));
            Assert.That(a.LengthSq(), Is.EqualTo(25f).Within(PerceptionTestKit.Epsilon));
            Assert.That(b.X, Is.EqualTo(6f).Within(PerceptionTestKit.Epsilon));
            Assert.That(c.Z, Is.EqualTo(8f).Within(PerceptionTestKit.Epsilon));
            Assert.That(PVec2.Dot(a, a), Is.EqualTo(25f).Within(PerceptionTestKit.Epsilon));
            Assert.That(PVec2.Distance(new PVec2(1f, 1f), new PVec2(4f, 5f)), Is.EqualTo(5f).Within(PerceptionTestKit.Epsilon));
            Assert.That(a.Normalized().Length(), Is.EqualTo(1f).Within(PerceptionTestKit.Epsilon));
            Assert.That(((a + b) - b).X, Is.EqualTo(a.X).Within(PerceptionTestKit.Epsilon));
        }
    }
}
