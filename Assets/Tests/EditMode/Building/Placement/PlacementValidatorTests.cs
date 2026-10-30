// PlacementValidator tests: every reason, exact check order, Vandalism warning, pad bands and ports.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    [TestFixture]
    public sealed class PlacementValidatorTests
    {
        private FakePlacementWorld _world;
        private FakeMaterialQuery _materials;
        private BuildPieceDef _wall;
        private PiecePose _pose;

        [SetUp]
        public void SetUp()
        {
            _world = new FakePlacementWorld();
            _materials = new FakeMaterialQuery();
            _wall = BuildCatalog.Get("wall");
            _pose = new PiecePose(new Vec3(0f, 0f, 0f), 0f);
        }

        private PlacementResult Validate(BuildPieceDef def = null, int tier = 1)
        {
            return PlacementValidator.Validate(def ?? _wall, tier, _pose, _world, _materials);
        }

        [Test]
        public void ValidPlacementReportsOkAndRunsEveryCheckInOrder()
        {
            var result = Validate();

            Assert.That(result.Ok, Is.True);
            Assert.That(result.Reason, Is.EqualTo(PlacementReason.None));
            Assert.That(result.Warning, Is.EqualTo(PlacementWarning.None));
            Assert.That(_materials.Calls, Is.EqualTo(1));
            PlacementTestAssert.Calls(
                _world,
                "state", "tile", "slope", "overlap", "height",
                "reachable", "entrance", "owned", "inside");
        }

        [Test]
        public void NotPlayingIsTheFirstFailureAndShortCircuitsEverything()
        {
            _world.GameStatePlayingValue = false;
            _world.TileReadyValue = false;
            _world.SlopeDegrees = 90f;
            _world.OverlapValue = true;
            _world.HeightErrorValue = 5f;
            _world.ReachableValue = false;
            _world.BlocksEntranceValue = true;
            _materials.HasValue = false;
            _world.InsideTileValue = false;

            var result = Validate();

            Assert.That(result.Reason, Is.EqualTo(PlacementReason.NotPlaying));
            PlacementTestAssert.Calls(_world, "state");
        }

        [Test]
        public void TileNotReadyBeatsSlope()
        {
            _world.TileReadyValue = false;
            _world.SlopeDegrees = 90f;

            Assert.That(Validate().Reason, Is.EqualTo(PlacementReason.TileNotReady));
            PlacementTestAssert.Calls(_world, "state", "tile");
        }

        [Test]
        public void SlopeBeatsOverlap()
        {
            _world.SlopeDegrees = 20.01f;
            _world.OverlapValue = true;

            Assert.That(Validate().Reason, Is.EqualTo(PlacementReason.Slope));
            PlacementTestAssert.Calls(_world, "state", "tile", "slope");
        }

        [Test]
        public void OverlapBeatsNeedsPad()
        {
            _world.OverlapValue = true;
            _world.HeightErrorValue = 5f;

            Assert.That(Validate().Reason, Is.EqualTo(PlacementReason.Overlap));
            PlacementTestAssert.Calls(_world, "state", "tile", "slope", "overlap");
        }

        [Test]
        public void NeedsPadBeatsUnreachable()
        {
            _world.HeightErrorValue = 1.01f;
            _world.ReachableValue = false;

            Assert.That(Validate().Reason, Is.EqualTo(PlacementReason.NeedsPad));
            PlacementTestAssert.Calls(_world, "state", "tile", "slope", "overlap", "height");
        }

        [Test]
        public void UnreachableBeatsBlocksEntrance()
        {
            _world.ReachableValue = false;
            _world.BlocksEntranceValue = true;

            Assert.That(Validate().Reason, Is.EqualTo(PlacementReason.Unreachable));
            PlacementTestAssert.Calls(_world, "state", "tile", "slope", "overlap", "height", "reachable");
        }

        [Test]
        public void BlocksEntranceBeatsNoMaterials()
        {
            _world.BlocksEntranceValue = true;
            _materials.HasValue = false;

            Assert.That(Validate().Reason, Is.EqualTo(PlacementReason.BlocksEntrance));
            PlacementTestAssert.Calls(
                _world, "state", "tile", "slope", "overlap", "height", "reachable", "entrance");
        }

        [Test]
        public void NoMaterialsBeatsOutOfTile()
        {
            _materials.HasValue = false;
            _world.InsideTileValue = false;

            Assert.That(Validate().Reason, Is.EqualTo(PlacementReason.NoMaterials));
            Assert.That(_materials.Calls, Is.EqualTo(1));
            PlacementTestAssert.Calls(
                _world, "state", "tile", "slope", "overlap", "height", "reachable", "entrance", "owned");
        }

        [Test]
        public void WallSlopeAtTwentyDegreesPassesAndAboveFails()
        {
            _world.SlopeDegrees = 20f;
            Assert.That(Validate().Ok, Is.True);

            _world.SlopeDegrees = 20.01f;
            Assert.That(Validate().Reason, Is.EqualTo(PlacementReason.Slope));
        }

        [Test]
        public void FoundationAllowsTwentyFiveDegrees()
        {
            var foundation = BuildCatalog.Get("foundation");

            _world.SlopeDegrees = 24.9f;
            Assert.That(Validate(foundation).Ok, Is.True);

            _world.SlopeDegrees = 25.1f;
            Assert.That(Validate(foundation).Reason, Is.EqualTo(PlacementReason.Slope));
        }

        [Test]
        public void StationAllowsFifteenDegrees()
        {
            var station = BuildCatalog.Get("workbench");

            _world.SlopeDegrees = 15f;
            Assert.That(Validate(station).Ok, Is.True);

            _world.SlopeDegrees = 15.1f;
            Assert.That(Validate(station).Reason, Is.EqualTo(PlacementReason.Slope));
        }

        [Test]
        public void TrapAllowsThirtyDegrees()
        {
            var trap = BuildCatalog.Get("spike_trap");

            _world.SlopeDegrees = 29.9f;
            Assert.That(Validate(trap).Ok, Is.True);

            _world.SlopeDegrees = 30.1f;
            Assert.That(Validate(trap).Reason, Is.EqualTo(PlacementReason.Slope));
        }

        [Test]
        public void TuningCarriesTheFourPlanSlopeLimits()
        {
            var tuning = PlacementTuning.Default;

            PlacementTestAssert.Near(20f, tuning.MaxSlopeDegreesFor(BuildCatalog.Get("wall")));
            PlacementTestAssert.Near(20f, tuning.MaxSlopeDegreesFor(BuildCatalog.Get("floor")));
            PlacementTestAssert.Near(25f, tuning.MaxSlopeDegreesFor(BuildCatalog.Get("foundation")));
            PlacementTestAssert.Near(15f, tuning.MaxSlopeDegreesFor(BuildCatalog.Get("workbench")));
            PlacementTestAssert.Near(30f, tuning.MaxSlopeDegreesFor(BuildCatalog.Get("spike_trap")));
        }

        [Test]
        public void CustomTuningOverridesTheCategoryLimit()
        {
            var strict = new PlacementTuning(10f, 10f, 10f, 10f);
            _world.SlopeDegrees = 15f;

            var result = PlacementValidator.Validate(_wall, 1, _pose, _world, _materials, strict);

            Assert.That(result.Reason, Is.EqualTo(PlacementReason.Slope));
        }

        [Test]
        public void HeightErrorAtOneMetreIsStillAbsorbed()
        {
            _world.HeightErrorValue = 1.0f;

            Assert.That(Validate().Ok, Is.True);
        }

        [Test]
        public void HeightErrorAboveOneMetreNeedsPad()
        {
            _world.HeightErrorValue = 1.0001f;

            Assert.That(Validate().Reason, Is.EqualTo(PlacementReason.NeedsPad));
        }

        [Test]
        public void HeightErrorAtPointThreeStaysInTheFlattenBand()
        {
            _world.HeightErrorValue = 0.3f;

            Assert.That(Validate().Ok, Is.True);
        }

        [Test]
        public void VandalismIsAWarningThatKeepsOk()
        {
            _world.OwnedValue = true;
            _world.OwnedHouseId = 17;

            var result = Validate();

            Assert.That(result.Ok, Is.True);
            Assert.That(result.Reason, Is.EqualTo(PlacementReason.None));
            Assert.That(result.Warning, Is.EqualTo(PlacementWarning.Vandalism));
        }

        [Test]
        public void OwnedByOtherIsQueriedAtTheCandidatePose()
        {
            _world.OwnedValue = true;

            Validate();

            Assert.That(_world.LastOwnedPoint, Is.EqualTo(_pose.Position));
        }

        [Test]
        public void WarningSurvivesALaterFailure()
        {
            _world.OwnedValue = true;
            _world.InsideTileValue = false;

            var result = Validate();

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Reason, Is.EqualTo(PlacementReason.OutOfTile));
            Assert.That(result.Warning, Is.EqualTo(PlacementWarning.Vandalism));
        }

        [Test]
        public void OutOfTileIsTheLastCheck()
        {
            _world.InsideTileValue = false;

            var result = Validate();

            Assert.That(result.Reason, Is.EqualTo(PlacementReason.OutOfTile));
            Assert.That(_world.LastInsidePoint, Is.EqualTo(_pose.Position));
        }

        [Test]
        public void FootprintAndSlopeSampleUseTheCandidatePose()
        {
            _pose = new PiecePose(new Vec3(4.5f, 2f, -3.5f), 90f);

            Validate();

            Assert.That(_world.LastSlopePoint, Is.EqualTo(new Vec2(4.5f, -3.5f)));
            Assert.That(_world.LastFootprint.Center, Is.EqualTo(new Vec2(4.5f, -3.5f)));
            PlacementTestAssert.Near(1.5f, _world.LastFootprint.HalfExtents.X);
            PlacementTestAssert.Near(0.125f, _world.LastFootprint.HalfExtents.Y);
            PlacementTestAssert.Near(90f, _world.LastFootprint.YawDegrees);
        }

        [Test]
        public void FortifyAnchorIsForwardedToTheOverlapTest()
        {
            var request = new PlacementRequest(_wall, 1, _pose, 42);

            PlacementValidator.Validate(request, _world, _materials);

            Assert.That(_world.LastExcludeAnchorId, Is.EqualTo(42));
        }

        [Test]
        public void DefaultOverlapExclusionIsZero()
        {
            Validate();

            Assert.That(_world.LastExcludeAnchorId, Is.EqualTo(0));
        }

        [Test]
        public void MaterialsQueryGetsTheRequestedTierCost()
        {
            _materials.HasValue = false;

            PlacementValidator.Validate(_wall, 2, _pose, _world, _materials);

            Assert.That(_materials.LastCost, Is.SameAs(_wall.CostAt(2)));
        }

        [Test]
        public void UnsupportedTierThrowsInsteadOfReturningAReason()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => PlacementValidator.Validate(_wall, 0, _pose, _world, _materials));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => PlacementValidator.Validate(_wall, 5, _pose, _world, _materials));
        }

        [Test]
        public void NullArgumentsThrow()
        {
            Assert.Throws<ArgumentNullException>(
                () => PlacementValidator.Validate(null, 1, _pose, _world, _materials));
            Assert.Throws<ArgumentNullException>(
                () => PlacementValidator.Validate(_wall, 1, _pose, null, _materials));
            Assert.Throws<ArgumentNullException>(
                () => PlacementValidator.Validate(_wall, 1, _pose, _world, null));
        }

        [Test]
        public void ResultToStringIsStableForTheUi()
        {
            Assert.That(PlacementResult.Success().ToString(), Is.EqualTo("Ok"));
            Assert.That(
                PlacementResult.Failure(PlacementReason.Slope).ToString(),
                Is.EqualTo("Slope"));
            Assert.That(
                PlacementResult.Success(PlacementWarning.Vandalism).ToString(),
                Is.EqualTo("Ok (Vandalism)"));
        }
    }
}
