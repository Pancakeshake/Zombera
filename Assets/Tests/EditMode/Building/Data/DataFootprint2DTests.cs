// Footprint2D containment and separating-axis overlap, including 45-degree rotations and touching edges.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataFootprint2DTests
    {
        private static Footprint2D Square(float x, float z, float half, float yaw)
        {
            return new Footprint2D(new Vec2(x, z), half, half, yaw);
        }

        [Test]
        public void Contains_CenterAndBoundary_AreInside()
        {
            var rect = Square(0f, 0f, 1f, 0f);

            Assert.That(rect.Contains(new Vec2(0f, 0f)), Is.True);
            Assert.That(rect.Contains(new Vec2(1f, 1f)), Is.True, "corner is on the boundary");
            Assert.That(rect.Contains(new Vec2(1.2f, 0f)), Is.False);
        }

        [Test]
        public void Contains_Rotated45_AcceptsCornerDirectionAndRejectsAxisDirection()
        {
            var rect = Square(0f, 0f, 1f, 45f);

            Assert.That(rect.Contains(new Vec2(1.3f, 0f)), Is.True, "rotated square reaches further on X");
            Assert.That(rect.Contains(new Vec2(0f, 1.5f)), Is.False, "rotated square is thinner on Z");
        }

        [Test]
        public void Contains_RespectsCenterOffset()
        {
            var rect = Square(10f, -4f, 1f, 0f);

            Assert.That(rect.Contains(new Vec2(10.5f, -4.5f)), Is.True);
            Assert.That(rect.Contains(new Vec2(0f, 0f)), Is.False);
        }

        [Test]
        public void Overlaps_AxisAligned_DetectsOverlapNestingAndGap()
        {
            var a = Square(0f, 0f, 1f, 0f);

            Assert.That(a.Overlaps(Square(1.5f, 0f, 1f, 0f)), Is.True);
            Assert.That(a.Overlaps(Square(0.5f, 0.5f, 0.25f, 0f)), Is.True, "nested");
            Assert.That(a.Overlaps(Square(2.5f, 0f, 1f, 0f)), Is.False, "gap");
        }

        [Test]
        public void Overlaps_TouchingEdges_AreNotOverlap()
        {
            var a = Square(0f, 0f, 1f, 0f);

            Assert.That(a.Overlaps(Square(2f, 0f, 1f, 0f)), Is.False, "shared face");
            Assert.That(a.Overlaps(Square(0f, 2f, 1f, 0f)), Is.False, "shared face on Z");
        }

        [Test]
        public void Overlaps_Rotated45Squares_TouchAtDiagonalAndOverlapJustInside()
        {
            var a = Square(0f, 0f, 1f, 45f);
            var touchDistance = 2f * MathF.Sqrt(2f);

            Assert.That(a.Overlaps(Square(touchDistance, 0f, 1f, 45f)), Is.False, "corners just touch");
            Assert.That(a.Overlaps(Square(2.7f, 0f, 1f, 45f)), Is.True);
        }

        [Test]
        public void Overlaps_RotatedAgainstAxisAligned_DetectsIntersection()
        {
            var rotated = Square(0f, 0f, 1f, 45f);

            Assert.That(rotated.Overlaps(Square(1.2f, 1.2f, 0.5f, 0f)), Is.True);
            Assert.That(rotated.Overlaps(Square(2.2f, 0f, 0.5f, 0f)), Is.False);
        }

        [Test]
        public void Overlaps_ThinWallCrossingBarricade_DetectsCrossShape()
        {
            var wall = new Footprint2D(new Vec2(0f, 0f), 1.5f, 0.125f, 90f);
            var barricade = new Footprint2D(new Vec2(0f, 0f), 1.5f, 0.3f, 0f);

            Assert.That(wall.Overlaps(barricade), Is.True);
            Assert.That(barricade.Overlaps(wall), Is.True, "symmetric");
        }

        [Test]
        public void FromDef_WallAtYaw90_RotatesItsLengthOntoZ()
        {
            var wall = BuildCatalog.Get("wall");
            var footprint = Footprint2D.FromDef(wall, new PiecePose(Vec3.Zero, 90f));

            Assert.That(footprint.Contains(new Vec2(0f, 1.4f)), Is.True);
            Assert.That(footprint.Contains(new Vec2(1.4f, 0f)), Is.False);
        }

        [Test]
        public void FromDef_UsesHalfOfFootprintXandZ()
        {
            var footprint = Footprint2D.FromDef(BuildCatalog.Get("window_boards"), new PiecePose(Vec3.Zero, 0f));

            DataTestAssert.Near(0.6f, footprint.HalfExtents.X);
            DataTestAssert.Near(0.05f, footprint.HalfExtents.Y);
        }

        [Test]
        public void Footprint2D_NegativeHalfExtents_AreNormalized()
        {
            var rect = new Footprint2D(Vec2.Zero, new Vec2(-2f, -1f), 0f);

            DataTestAssert.Near(2f, rect.HalfExtents.X);
            DataTestAssert.Near(1f, rect.HalfExtents.Y);
        }

        [Test]
        public void FromDef_Null_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => Footprint2D.FromDef(null, new PiecePose(Vec3.Zero, 0f)));
        }
    }
}
