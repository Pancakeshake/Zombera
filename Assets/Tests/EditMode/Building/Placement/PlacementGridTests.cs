// PlacementGrid tests: 3 m cell centres, 90/15 yaw steps, negatives and the 359° wrap.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    [TestFixture]
    public sealed class PlacementGridTests
    {
        private static readonly PlacementGrid Grid = PlacementGrid.Default;

        [Test]
        public void CellCentresSitOnMultiplesOfThree()
        {
            PlacementTestAssert.Near(0f, Grid.SnapCoordinate(0f));
            PlacementTestAssert.Near(3f, Grid.SnapCoordinate(3f));
            PlacementTestAssert.Near(-3f, Grid.SnapCoordinate(-3f));
            PlacementTestAssert.Near(12f, Grid.SnapCoordinate(12f));
        }

        [Test]
        public void RoundsToNearestCellCentre()
        {
            PlacementTestAssert.Near(0f, Grid.SnapCoordinate(1.4f));
            PlacementTestAssert.Near(3f, Grid.SnapCoordinate(1.6f));
            PlacementTestAssert.Near(6f, Grid.SnapCoordinate(7.4f));
        }

        [Test]
        public void HalfStepRoundsAwayFromZero()
        {
            PlacementTestAssert.Near(3f, Grid.SnapCoordinate(1.5f));
            PlacementTestAssert.Near(-3f, Grid.SnapCoordinate(-1.5f));
            PlacementTestAssert.Near(6f, Grid.SnapCoordinate(4.5f));
            PlacementTestAssert.Near(-6f, Grid.SnapCoordinate(-4.5f));
        }

        [Test]
        public void NegativeCoordinatesSnapToNegativeCells()
        {
            PlacementTestAssert.Near(-3f, Grid.SnapCoordinate(-1.6f));
            PlacementTestAssert.Near(0f, Grid.SnapCoordinate(-1.4f));
            PlacementTestAssert.Near(-6f, Grid.SnapCoordinate(-4.6f));
            PlacementTestAssert.Near(-9f, Grid.SnapCoordinate(-7.6f));
        }

        [Test]
        public void SnapXZPreservesTerrainY()
        {
            var snapped = Grid.SnapXZ(new Vec3(4.4f, 7.25f, -1.6f));

            PlacementTestAssert.Near(3f, snapped.X);
            PlacementTestAssert.Near(7.25f, snapped.Y);
            PlacementTestAssert.Near(-3f, snapped.Z);
        }

        [Test]
        public void StructuralYawSnapsToNinety()
        {
            PlacementTestAssert.Near(0f, Grid.SnapYaw(44f, 90f));
            PlacementTestAssert.Near(90f, Grid.SnapYaw(46f, 90f));
            PlacementTestAssert.Near(90f, Grid.SnapYaw(134f, 90f));
            PlacementTestAssert.Near(180f, Grid.SnapYaw(136f, 90f));
            PlacementTestAssert.Near(270f, Grid.SnapYaw(226f, 90f));
        }

        [Test]
        public void ThreeHundredFiftyNineSnapsToZeroAtNinety()
        {
            PlacementTestAssert.Near(0f, Grid.SnapYaw(359f, 90f));
            PlacementTestAssert.Near(0f, Grid.SnapYaw(-1f, 90f));
            PlacementTestAssert.Near(0f, Grid.SnapYaw(360f, 90f));
        }

        [Test]
        public void ThreeHundredFiftyNineSnapsToZeroAtFifteen()
        {
            PlacementTestAssert.Near(0f, Grid.SnapYaw(359f, 15f));
            PlacementTestAssert.Near(0f, Grid.SnapYaw(352.6f, 15f));
        }

        [Test]
        public void FreeYawSnapsToFifteen()
        {
            PlacementTestAssert.Near(0f, Grid.SnapYaw(7f, 15f));
            PlacementTestAssert.Near(15f, Grid.SnapYaw(8f, 15f));
            PlacementTestAssert.Near(15f, Grid.SnapYaw(22f, 15f));
            PlacementTestAssert.Near(30f, Grid.SnapYaw(23f, 15f));
            PlacementTestAssert.Near(45f, Grid.SnapYaw(44f, 15f));
        }

        [Test]
        public void NegativeYawWrapsIntoRange()
        {
            PlacementTestAssert.Near(315f, Grid.SnapYaw(-44f, 15f));
            PlacementTestAssert.Near(270f, Grid.SnapYaw(-90f, 90f));
            PlacementTestAssert.Near(345f, Grid.SnapYaw(-15f, 15f));
        }

        [Test]
        public void YawStepFollowsSnapKind()
        {
            PlacementTestAssert.Near(90f, Grid.YawStepFor(SnapKind.Grid3m));
            PlacementTestAssert.Near(90f, Grid.YawStepFor(SnapKind.Socket));
            PlacementTestAssert.Near(15f, Grid.YawStepFor(SnapKind.Free15));
            PlacementTestAssert.Near(15f, Grid.YawStepFor(SnapKind.HouseFace));
            PlacementTestAssert.Near(15f, Grid.YawStepFor(SnapKind.HouseOpening));
        }

        [Test]
        public void FreePieceKeepsXZAndSnapsYawOnly()
        {
            var pose = new PiecePose(new Vec3(1.2f, 4f, 4.7f), 52f);

            var snapped = Grid.Snap(pose, SnapKind.Free15);

            PlacementTestAssert.Near(1.2f, snapped.Position.X);
            PlacementTestAssert.Near(4f, snapped.Position.Y);
            PlacementTestAssert.Near(4.7f, snapped.Position.Z);
            PlacementTestAssert.Near(45f, snapped.YawDegrees);
        }

        [Test]
        public void StructuralPieceSnapsXZAndYaw()
        {
            var pose = new PiecePose(new Vec3(1.4f, 2f, 4.6f), 80f);

            var snapped = Grid.Snap(pose, SnapKind.Grid3m);

            PlacementTestAssert.PoseNear(new PiecePose(new Vec3(0f, 2f, 6f), 90f), snapped);
        }

        [Test]
        public void SocketPieceUsesTheSameGridFallbackAsGrid3m()
        {
            var pose = new PiecePose(new Vec3(1.6f, 4f, 4.6f), 100f);

            var snapped = Grid.Snap(pose, SnapKind.Socket);

            PlacementTestAssert.PoseNear(new PiecePose(new Vec3(3f, 4f, 6f), 90f), snapped);
        }

        [Test]
        public void CustomTuningChangesCellSize()
        {
            var grid = new PlacementGrid(new PlacementGridTuning(2f, 90f, 15f));

            PlacementTestAssert.Near(2f, grid.SnapCoordinate(1.2f));
            PlacementTestAssert.Near(4f, grid.SnapCoordinate(3.1f));
            PlacementTestAssert.Near(-2f, grid.SnapCoordinate(-1.2f));
        }

        [Test]
        public void InvalidTuningThrows()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new PlacementGridTuning(0f, 90f, 15f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PlacementGridTuning(3f, 0f, 15f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PlacementGridTuning(3f, 90f, 0f));
        }

        [Test]
        public void InvalidYawStepThrows()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Grid.SnapYaw(0f, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => Grid.SnapYaw(0f, 361f));
        }

        [Test]
        public void NormalizeYawKeepsZeroAndWrapsBothWays()
        {
            PlacementTestAssert.Near(0f, PlacementGrid.NormalizeYaw(0f));
            PlacementTestAssert.Near(0f, PlacementGrid.NormalizeYaw(360f));
            PlacementTestAssert.Near(350f, PlacementGrid.NormalizeYaw(-10f));
            PlacementTestAssert.Near(10f, PlacementGrid.NormalizeYaw(370f));
        }
    }
}
