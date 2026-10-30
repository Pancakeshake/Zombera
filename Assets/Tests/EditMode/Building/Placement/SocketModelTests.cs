// SocketModel tests: naming, prefix ordering, yaw-only mating and the socket/grid resolver.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    [TestFixture]
    public sealed class SocketModelTests
    {
        private static SnapSocket Left() => new SnapSocket(SocketNaming.Left, new Vec3(-1.5f, 0f, 0f), 180f);

        private static SnapSocket Right() => new SnapSocket(SocketNaming.Right, new Vec3(1.5f, 0f, 0f), 0f);

        [Test]
        public void NamingConstantsMatchThePrefabConvention()
        {
            Assert.That(SocketNaming.Left, Is.EqualTo("SnapSocket_Left"));
            Assert.That(SocketNaming.Right, Is.EqualTo("SnapSocket_Right"));
            Assert.That(SocketNaming.Back, Is.EqualTo("SnapSocket_Back"));
            Assert.That(SocketNaming.FrontLeft, Is.EqualTo("SnapSocket_FrontLeft"));
            Assert.That(SocketNaming.FrontRight, Is.EqualTo("SnapSocket_FrontRight"));
            Assert.That(SocketNaming.WallLeft, Is.EqualTo("SnapSocket_WallLeft"));
            Assert.That(SocketNaming.WallRight, Is.EqualTo("SnapSocket_WallRight"));
            Assert.That(SocketNaming.Sink, Is.EqualTo("SnapSocket_Sink"));
            Assert.That(SocketNaming.Top, Is.EqualTo("SnapSocket_Top"));
            Assert.That(SocketNaming.Base, Is.EqualTo("SnapSocket_Base"));
            Assert.That(SocketNaming.SeatPrefix, Is.EqualTo("SnapSocket_Seat"));
        }

        [Test]
        public void SeatNamesAreOneBasedAndTwoDigitPadded()
        {
            Assert.That(SocketNaming.Seat(1), Is.EqualTo("SnapSocket_Seat_01"));
            Assert.That(SocketNaming.Seat(4), Is.EqualTo("SnapSocket_Seat_04"));
            Assert.That(SocketNaming.Seat(12), Is.EqualTo("SnapSocket_Seat_12"));
        }

        [Test]
        public void SeatZeroThrows()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => SocketNaming.Seat(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => SocketNaming.Seat(-1));
        }

        [Test]
        public void FindByPrefixSortsByNameSoSeatsKeepTheirOrder()
        {
            var model = new SocketModel(new[]
            {
                new SnapSocket(SocketNaming.Seat(3), Vec3.Zero, 0f),
                new SnapSocket(SocketNaming.Seat(1), Vec3.Zero, 0f),
                new SnapSocket(SocketNaming.Seat(4), Vec3.Zero, 0f),
                new SnapSocket(SocketNaming.Seat(2), Vec3.Zero, 0f),
                new SnapSocket(SocketNaming.Back, Vec3.Zero, 180f)
            });

            var seats = model.FindByPrefix(SocketNaming.SeatPrefix);

            Assert.That(seats.Length, Is.EqualTo(4));
            Assert.That(seats[0].Name, Is.EqualTo(SocketNaming.Seat(1)));
            Assert.That(seats[1].Name, Is.EqualTo(SocketNaming.Seat(2)));
            Assert.That(seats[2].Name, Is.EqualTo(SocketNaming.Seat(3)));
            Assert.That(seats[3].Name, Is.EqualTo(SocketNaming.Seat(4)));
        }

        [Test]
        public void FindByPrefixWithNoMatchIsEmpty()
        {
            var model = new SocketModel(new[] { Left() });

            Assert.That(model.FindByPrefix(SocketNaming.SeatPrefix).Length, Is.EqualTo(0));
            Assert.That(model.FindByPrefix(null).Length, Is.EqualTo(0));
        }

        [Test]
        public void TryGetSocketFindsByNameAndRejectsUnknown()
        {
            var model = new SocketModel(new[] { Left(), Right() });

            Assert.That(model.TryGetSocket(SocketNaming.Right, out var socket), Is.True);
            Assert.That(socket.Name, Is.EqualTo(SocketNaming.Right));
            Assert.That(model.TryGetSocket("SnapSocket_Nope", out _), Is.False);
        }

        [Test]
        public void ConstructorCopiesTheSocketArray()
        {
            var source = new[] { Left() };
            var model = new SocketModel(source);

            source[0] = new SnapSocket(SocketNaming.Top, Vec3.Zero, 0f);

            Assert.That(model.TryGetSocket(SocketNaming.Left, out _), Is.True);
            Assert.That(model.TryGetSocket(SocketNaming.Top, out _), Is.False);
        }

        [Test]
        public void RotateYawMatchesTheForwardConvention()
        {
            var forward = SocketModel.RotateYaw(Vec3.Forward, 0f);
            PlacementTestAssert.Near(0f, forward.X);
            PlacementTestAssert.Near(1f, forward.Z);

            forward = SocketModel.RotateYaw(Vec3.Forward, 90f);
            PlacementTestAssert.Near(1f, forward.X);
            PlacementTestAssert.Near(0f, forward.Z);

            var right = SocketModel.RotateYaw(Vec3.Right, 90f);
            PlacementTestAssert.Near(0f, right.X);
            PlacementTestAssert.Near(-1f, right.Z);
        }

        [Test]
        public void TryMateRoundTripCoincidesSocketsAndFacesOpposite()
        {
            var placed = new SocketModel(new[] { Left() });
            var candidate = new SocketModel(new[] { Right() });
            var placedRoot = new PiecePose(new Vec3(10f, 0f, 5f), 37f);

            Assert.That(
                candidate.TryMateTo(SocketNaming.Right, placed, SocketNaming.Left, placedRoot, out var candidateRoot),
                Is.True);

            Assert.That(placed.TryGetSocket(SocketNaming.Left, out var placedSocket), Is.True);
            Assert.That(candidate.TryGetSocket(SocketNaming.Right, out var candidateSocket), Is.True);
            Assert.That(SocketModel.TryComputeSocketWorldPose(placedRoot, placedSocket, out var placedWorld), Is.True);
            Assert.That(SocketModel.TryComputeSocketWorldPose(candidateRoot, candidateSocket, out var candidateWorld), Is.True);

            Assert.That(Vec3.Distance(placedWorld.Position, candidateWorld.Position), Is.LessThan(1e-4f));
            Assert.That(Vec3.Dot(placedWorld.Forward, candidateWorld.Forward), Is.EqualTo(-1f).Within(1e-4f));
        }

        [Test]
        public void TryMateRoundTripWorksForArbitraryLocalSocketPoses()
        {
            var mover = new SnapSocket("SnapSocket_Mover", new Vec3(0.5f, 0.25f, 0.25f), 30f);
            var targetWorld = new PiecePose(new Vec3(2f, 0.5f, 3f), 200f);

            Assert.That(SocketModel.TryMate(mover, targetWorld, out var candidateRoot), Is.True);
            Assert.That(SocketModel.TryComputeSocketWorldPose(candidateRoot, mover, out var matedWorld), Is.True);

            Assert.That(Vec3.Distance(targetWorld.Position, matedWorld.Position), Is.LessThan(1e-4f));
            Assert.That(Vec3.Dot(targetWorld.Forward, matedWorld.Forward), Is.EqualTo(-1f).Within(1e-4f));
        }

        [Test]
        public void TryMateAtNinetyDegreesUsesTheExpectedRootPose()
        {
            var mover = new SnapSocket("SnapSocket_Mover", new Vec3(1.5f, 0f, 0f), 0f);
            var targetWorld = new PiecePose(new Vec3(10f, 0f, 5f), 90f);

            Assert.That(SocketModel.TryMate(mover, targetWorld, out var root), Is.True);

            PlacementTestAssert.Near(270f, root.YawDegrees);
            PlacementTestAssert.Near(10f, root.Position.X);
            PlacementTestAssert.Near(0f, root.Position.Y);
            PlacementTestAssert.Near(3.5f, root.Position.Z);
        }

        [Test]
        public void TryMateWrapsThreeHundredFiftyNineDegreeTargetYaw()
        {
            var mover = new SnapSocket("SnapSocket_Mover", new Vec3(1f, 0f, 0f), 0f);
            var targetWorld = new PiecePose(Vec3.Zero, 359f);

            Assert.That(SocketModel.TryMate(mover, targetWorld, out var root), Is.True);

            PlacementTestAssert.Near(179f, root.YawDegrees);
        }

        [Test]
        public void TryMateFailsForMissingSocket()
        {
            var candidate = new SocketModel(new[] { Right() });

            Assert.That(candidate.TryMate("SnapSocket_Nope", new PiecePose(Vec3.Zero, 0f), out _), Is.False);
        }

        [Test]
        public void TryComputeSocketWorldPoseAppliesRootThenLocalYaw()
        {
            var socket = new SnapSocket(SocketNaming.Top, new Vec3(0f, 0f, 1f), 0f);
            var root = new PiecePose(new Vec3(10f, 0f, 5f), 90f);

            Assert.That(SocketModel.TryComputeSocketWorldPose(root, socket, out var world), Is.True);

            PlacementTestAssert.Near(11f, world.Position.X);
            PlacementTestAssert.Near(0f, world.Position.Y);
            PlacementTestAssert.Near(5f, world.Position.Z);
            PlacementTestAssert.Near(90f, world.YawDegrees);
        }

        [Test]
        public void TryPlaceSocketAtRoundTripsTheSocketPose()
        {
            var socket = new SnapSocket(SocketNaming.Right, new Vec3(1.5f, 0f, 0f), 0f);
            var model = new SocketModel(new[] { socket });
            var desired = new PiecePose(new Vec3(3f, 4f, 5f), 90f);

            Assert.That(model.TryPlaceSocketAt(SocketNaming.Right, desired, out var root), Is.True);
            Assert.That(SocketModel.TryComputeSocketWorldPose(root, socket, out var actual), Is.True);

            PlacementTestAssert.PoseNear(desired, actual);
            PlacementTestAssert.Near(6.5f, root.Position.Z);
        }

        [Test]
        public void TryGetRunPitchMeasuresTheLocalSocketSpan()
        {
            Assert.That(SocketModel.TryGetRunPitch(Left(), Right(), out var pitch), Is.True);
            PlacementTestAssert.Near(3f, pitch);

            var model = new SocketModel(new[] { Left(), Right() });
            Assert.That(model.TryGetRunPitch(out var modelPitch), Is.True);
            PlacementTestAssert.Near(3f, modelPitch);
        }

        [Test]
        public void TryGetRunPitchFailsWhenASocketIsMissing()
        {
            var model = new SocketModel(new[] { Left() });

            Assert.That(model.TryGetRunPitch(out _), Is.False);
            Assert.That(SocketModel.TryGetRunPitch(Left(), Left(), out _), Is.False);
        }

        [Test]
        public void FitCountAllowsSlackButNeverOverfills()
        {
            Assert.That(SocketModel.FitCount(10f, 3f), Is.EqualTo(3));
            Assert.That(SocketModel.FitCount(9f, 3f), Is.EqualTo(3));
            Assert.That(SocketModel.FitCount(2.9f, 3f), Is.EqualTo(0));
            Assert.That(SocketModel.FitCount(6f, 3f), Is.EqualTo(2));
            Assert.That(SocketModel.FitCount(10f, 0f), Is.EqualTo(0));
            Assert.That(SocketModel.FitCount(0f, 3f), Is.EqualTo(0));
        }

        [Test]
        public void ResolverUsesTheSocketMateAndDoesNotGridSnapIt()
        {
            var def = BuildCatalog.Get("foundation");
            var candidate = new SocketModel(new[] { Right() });
            var placed = new SocketModel(new[] { Left() });
            var placedRoot = new PiecePose(new Vec3(10.4f, 0f, 5.3f), 37f);
            var requested = new PiecePose(new Vec3(1.2f, 0f, 4.7f), 52f);

            var snap = PlacementSnapper.Resolve(
                def,
                requested,
                PlacementGrid.Default,
                candidate,
                SocketNaming.Right,
                placed,
                SocketNaming.Left,
                placedRoot);

            Assert.That(snap.Source, Is.EqualTo(SnapSource.Socket));
            Assert.That(snap.UsedSocket, Is.True);
            Assert.That(
                candidate.TryMateTo(SocketNaming.Right, placed, SocketNaming.Left, placedRoot, out var expected),
                Is.True);
            PlacementTestAssert.PoseNear(expected, snap.Pose);

            var gridPose = PlacementGrid.Default.Snap(def, snap.Pose);
            Assert.That(Vec3.Distance(gridPose.Position, snap.Pose.Position), Is.GreaterThan(1e-3f), "must not be snapped twice");
        }

        [Test]
        public void ResolverFallsBackToTheGridWhenTheNamedSocketIsMissing()
        {
            var def = BuildCatalog.Get("foundation");
            var candidate = new SocketModel(new[] { Right() });
            var placed = new SocketModel(new[] { new SnapSocket(SocketNaming.Back, Vec3.Zero, 180f) });
            var placedRoot = new PiecePose(new Vec3(10.4f, 0f, 5.3f), 37f);
            var requested = new PiecePose(new Vec3(1.2f, 0f, 4.7f), 52f);

            var snap = PlacementSnapper.Resolve(
                def,
                requested,
                PlacementGrid.Default,
                candidate,
                SocketNaming.Right,
                placed,
                SocketNaming.Left,
                placedRoot);

            Assert.That(snap.Source, Is.EqualTo(SnapSource.Grid));
            PlacementTestAssert.PoseNear(new PiecePose(new Vec3(0f, 0f, 6f), 90f), snap.Pose);
        }

        [Test]
        public void ResolverFallsBackToTheGridWhenNoPlacedPieceExists()
        {
            var def = BuildCatalog.Get("wall");
            var candidate = new SocketModel(new[] { Right() });
            var requested = new PiecePose(new Vec3(4.4f, 0f, -1.6f), 100f);

            var snap = PlacementSnapper.Resolve(
                def,
                requested,
                PlacementGrid.Default,
                candidate,
                SocketNaming.Right,
                null,
                SocketNaming.Left,
                new PiecePose(Vec3.Zero, 0f));

            Assert.That(snap.Source, Is.EqualTo(SnapSource.Grid));
            PlacementTestAssert.PoseNear(new PiecePose(new Vec3(3f, 0f, -3f), 90f), snap.Pose);
        }

        [Test]
        public void FreePieceResolverKeepsXZAndSnapsFifteen()
        {
            var def = BuildCatalog.Get("claim_flag");
            var requested = new PiecePose(new Vec3(1.2f, 0f, 4.7f), 52f);

            var snap = PlacementSnapper.Resolve(
                def,
                requested,
                PlacementGrid.Default,
                null,
                null,
                null,
                null,
                new PiecePose(Vec3.Zero, 0f));

            Assert.That(snap.Source, Is.EqualTo(SnapSource.Grid));
            PlacementTestAssert.Near(1.2f, snap.Pose.Position.X);
            PlacementTestAssert.Near(4.7f, snap.Pose.Position.Z);
            PlacementTestAssert.Near(45f, snap.Pose.YawDegrees);
        }
    }
}
