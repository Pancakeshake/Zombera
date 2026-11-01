// Vec2/Vec3/PiecePose/ItemCost value-type behaviour.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataVecMathTests
    {
        [Test]
        public void Vec2_AddSubtractScale_AreComponentWise()
        {
            var a = new Vec2(1f, 2f);
            var b = new Vec2(3f, -4f);

            Assert.That((a + b).X, Is.EqualTo(4f));
            Assert.That((a + b).Y, Is.EqualTo(-2f));
            Assert.That((a - b).X, Is.EqualTo(-2f));
            Assert.That((a - b).Y, Is.EqualTo(6f));
            Assert.That((2f * a).X, Is.EqualTo(2f));
            Assert.That((a * 2f).Y, Is.EqualTo(4f));
            Assert.That((-a).X, Is.EqualTo(-1f));
        }

        [Test]
        public void Vec2_DotLengthDistance_AreExactForTriangle()
        {
            var a = new Vec2(3f, 0f);
            var b = new Vec2(0f, 4f);

            Assert.That(Vec2.Dot(a, b), Is.EqualTo(0f));
            DataTestAssert.Near(3f, a.Length);
            DataTestAssert.Near(5f, Vec2.Distance(a, b));
            DataTestAssert.Near(5f, a.DistanceTo(b));
            Assert.That(a.LengthSquared, Is.EqualTo(9f));
        }

        [Test]
        public void Vec2_Normalized_OfZero_IsZero()
        {
            Assert.That(Vec2.Zero.Normalized, Is.EqualTo(Vec2.Zero));
            DataTestAssert.Near(1f, new Vec2(0f, 7f).Normalized.Length);
        }

        [Test]
        public void Vec3_AddSubtractScale_AreComponentWise()
        {
            var a = new Vec3(1f, 2f, 3f);
            var b = new Vec3(-1f, 4f, 0.5f);
            var sum = a + b;

            Assert.That(sum.X, Is.EqualTo(0f));
            Assert.That(sum.Y, Is.EqualTo(6f));
            Assert.That(sum.Z, Is.EqualTo(3.5f));
            Assert.That((a - b).Z, Is.EqualTo(2.5f));
            Assert.That((a * 3f).X, Is.EqualTo(3f));
        }

        [Test]
        public void Vec3_DotLengthDistance_AreExactForTriangle()
        {
            var a = new Vec3(3f, 0f, 0f);
            var b = new Vec3(0f, 0f, 4f);

            Assert.That(Vec3.Dot(a, b), Is.EqualTo(0f));
            DataTestAssert.Near(3f, a.Length);
            DataTestAssert.Near(5f, Vec3.Distance(a, b));
            DataTestAssert.Near(1f, new Vec3(0.6f, 0f, 0.8f).Length);
        }

        [Test]
        public void Vec3_Cross_IsRightHandedAndPerpendicular()
        {
            var cross = Vec3.Cross(Vec3.Right, Vec3.Forward);

            Assert.That(cross.X, Is.EqualTo(0f));
            Assert.That(cross.Y, Is.EqualTo(-1f), "right x forward = down");
            Assert.That(cross.Z, Is.EqualTo(0f));
        }

        [Test]
        public void Vec3_XZProjection_DropsY()
        {
            Assert.That(new Vec3(2f, 9f, -3f).XZ, Is.EqualTo(new Vec2(2f, -3f)));
            DataTestAssert.Near(5f, new Vec3(3f, 100f, 4f).LengthXZ);
        }

        [TestCase(0f, 0f, 1f)]
        [TestCase(90f, 1f, 0f)]
        [TestCase(180f, 0f, -1f)]
        [TestCase(270f, -1f, 0f)]
        public void PiecePose_Forward_UsesUnityYawConvention(float yaw, float expectedX, float expectedZ)
        {
            var pose = new PiecePose(Vec3.Zero, yaw);

            DataTestAssert.Near(expectedX, pose.Forward.X);
            DataTestAssert.Near(expectedZ, pose.Forward.Z);
            DataTestAssert.Near(0f, pose.Forward.Y);
        }

        [Test]
        public void PiecePose_Right_IsForwardTurnedClockwise()
        {
            var pose = new PiecePose(Vec3.Zero, 90f);

            DataTestAssert.Near(0f, pose.Right.X);
            DataTestAssert.Near(-1f, pose.Right.Z);
        }

        [TestCase(-90f, 270f)]
        [TestCase(450f, 90f)]
        [TestCase(360f, 0f)]
        public void PiecePose_NormalizedYaw_WrapsIntoZeroTo360(float yaw, float expected)
        {
            Assert.That(new PiecePose(Vec3.Zero, yaw).NormalizedYawDegrees, Is.EqualTo(expected).Within(1e-4f));
        }

        [Test]
        public void ItemCost_Equality_ComparesIdAndCount()
        {
            var a = new ItemCost("mat_wood", 2);
            var b = new ItemCost("mat_wood", 2);
            var c = new ItemCost("mat_wood", 3);

            Assert.That(a, Is.EqualTo(b));
            Assert.That(a == b, Is.True);
            Assert.That(a != c, Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
        }
    }
}
