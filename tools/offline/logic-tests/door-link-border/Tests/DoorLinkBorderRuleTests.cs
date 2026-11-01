using NUnit.Framework;
using Zombera.Interiors;

namespace Zombera.LogicTests.DoorLinkBorder
{
    /// <summary>
    ///     Regression tests for the door-link tile-border rule. Door 1 of house 1493 snapped its far endpoint
    ///     onto z = 90 x 89.6 = 8064.00, the border between two bake tiles, and its link never joined. The rule
    ///     under test pushes a sampled endpoint that sits within 0.2 m of a tile line 0.3 m further along its
    ///     own side, so it is clearly inside one tile's polygon. Both axes, both signs and the exact tolerance
    ///     edge are covered.
    /// </summary>
    public sealed class DoorLinkBorderRuleTests
    {
        private const float Tile = HouseDoorLinkBorderRules.DefaultTileSizeMeters;
        private const float Tolerance = HouseDoorLinkBorderRules.BorderToleranceMeters;
        private const float Nudge = HouseDoorLinkBorderRules.NudgeMeters;

        private static bool Adjust(float x, float z, float awayX, float awayZ,
            out float adjustedX, out float adjustedZ)
        {
            return HouseDoorLinkBorderRules.TryAdjust(
                x, z, awayX, awayZ, Tile, Tolerance, Nudge, out adjustedX, out adjustedZ);
        }

        [Test]
        public void DefaultTileIsTheMeasuredEightyNinePointSix()
        {
            Assert.That(Tile, Is.EqualTo(89.6f).Within(0.0001f));
            Assert.That(Nudge, Is.GreaterThan(Tolerance), "a nudge inside the tolerance would stay near the line");
        }

        [Test]
        public void ExactlyOnZLine_IsPushedAwayFromTheDoorCentre()
        {
            // Door centre north of the z line, far endpoint south of it: 90 x 89.6.
            var moved = Adjust(9696.07f, 90f * Tile, 0f, -1f, out var x, out var z);

            Assert.That(moved, Is.True);
            Assert.That(x, Is.EqualTo(9696.07f).Within(0.0001f), "x was not near a line");
            Assert.That(z, Is.EqualTo(90f * Tile - Nudge).Within(0.0001f));
        }

        [Test]
        public void ExactlyOnZLine_OnTheNegativeSide_IsPushedToMinus()
        {
            var moved = Adjust(50f, -2f * Tile, 0f, -1f, out var x, out var z);

            Assert.That(moved, Is.True);
            Assert.That(x, Is.EqualTo(50f).Within(0.0001f));
            Assert.That(z, Is.EqualTo(-2f * Tile - Nudge).Within(0.0001f));
        }

        [Test]
        public void ExactlyOnXLine_IsPushedToPositiveX()
        {
            var moved = Adjust(Tile, 50f, 1f, 0f, out var x, out var z);

            Assert.That(moved, Is.True);
            Assert.That(x, Is.EqualTo(Tile + Nudge).Within(0.0001f));
            Assert.That(z, Is.EqualTo(50f).Within(0.0001f));
        }

        [Test]
        public void ExactlyOnNegativeXLine_IsPushedToMinusX()
        {
            // Negative side of the grid: -1 x 89.6 must resolve the same way as a positive multiple.
            var moved = Adjust(-Tile, 50f, -1f, 0f, out var x, out _);

            Assert.That(moved, Is.True);
            Assert.That(x, Is.EqualTo(-Tile - Nudge).Within(0.0001f));
        }

        [Test]
        public void JustInsideTolerance_OnEitherSide_IsNudged()
        {
            var high = 3f * Tile + 0.19f;
            var low = 3f * Tile - 0.19f;

            Assert.That(Adjust(10f, high, 0f, 1f, out _, out var zHigh), Is.True);
            Assert.That(zHigh, Is.EqualTo(3f * Tile + Nudge).Within(0.0001f));
            Assert.That(Adjust(10f, low, 0f, -1f, out _, out var zLow), Is.True);
            Assert.That(zLow, Is.EqualTo(3f * Tile - Nudge).Within(0.0001f));
        }

        [Test]
        public void NearTheToleranceEdge_IsStillTreatedAsOnTheLine()
        {
            var moved = Adjust(10f, 4f * Tile + 0.195f, 0f, 1f, out _, out var z);

            Assert.That(moved, Is.True);
            Assert.That(z, Is.EqualTo(4f * Tile + Nudge).Within(0.0001f));
        }

        [Test]
        public void JustPastTolerance_IsLeftAlone()
        {
            var moved = Adjust(10f, 4f * Tile + Tolerance + 0.01f, 0f, 1f, out var x, out var z);

            Assert.That(moved, Is.False);
            Assert.That(x, Is.EqualTo(10f).Within(0.0001f));
            Assert.That(z, Is.EqualTo(4f * Tile + Tolerance + 0.01f).Within(0.0001f));
        }

        [Test]
        public void MidTile_IsLeftAlone()
        {
            var moved = Adjust(12f, Tile * 0.5f, 0f, 1f, out var x, out var z);

            Assert.That(moved, Is.False);
            Assert.That(x, Is.EqualTo(12f).Within(0.0001f));
            Assert.That(z, Is.EqualTo(Tile * 0.5f).Within(0.0001f));
        }

        [Test]
        public void BothAxesNearLines_AreBothNudged()
        {
            // A grid corner: the point is on both lines, and the door direction picks the positive quadrant.
            var moved = Adjust(Tile, 2f * Tile, 1f, 1f, out var x, out var z);

            Assert.That(moved, Is.True);
            Assert.That(x, Is.EqualTo(Tile + Nudge).Within(0.0001f));
            Assert.That(z, Is.EqualTo(2f * Tile + Nudge).Within(0.0001f));
        }

        [Test]
        public void NoAwayComponent_UsesThePointsOwnSideOfTheLine()
        {
            var movedHigh = Adjust(Tile + 0.05f, 10f, 0f, 0f, out var xHigh, out _);
            var movedLow = Adjust(Tile - 0.05f, 10f, 0f, 0f, out var xLow, out _);

            Assert.That(movedHigh, Is.True);
            Assert.That(xHigh, Is.EqualTo(Tile + Nudge).Within(0.0001f));
            Assert.That(movedLow, Is.True);
            Assert.That(xLow, Is.EqualTo(Tile - Nudge).Within(0.0001f));
        }

        [Test]
        public void NoAwayComponent_AndExactlyOnLine_DoesNotMove()
        {
            var moved = Adjust(Tile, 10f, 0f, 0f, out var x, out var z);

            Assert.That(moved, Is.False);
            Assert.That(x, Is.EqualTo(Tile).Within(0.0001f));
            Assert.That(z, Is.EqualTo(10f).Within(0.0001f));
        }

        [Test]
        public void AwayDirectionBeatsTheRawSideWhenTheSampleLandedOnTheWrongSide()
        {
            // 1493's far endpoint: raw z is 0.02 m NORTH of 90 x 89.6, but the door centre is further north,
            // so the endpoint belongs SOUTH. The away vector, not the raw value, must pick the side.
            var moved = Adjust(9696.07f, 90f * Tile + 0.02f, 0f, -1f, out _, out var z);

            Assert.That(moved, Is.True);
            Assert.That(z, Is.EqualTo(90f * Tile - Nudge).Within(0.0001f));
        }

        [Test]
        public void NonPositiveTileSize_IsANoOp()
        {
            Assert.That(HouseDoorLinkBorderRules.TryAdjust(
                1f, 1f, 0f, 1f, 0f, Tolerance, Nudge, out var x, out var z), Is.False);
            Assert.That(x, Is.EqualTo(1f));
            Assert.That(z, Is.EqualTo(1f));
            Assert.That(HouseDoorLinkBorderRules.IsNearBorder(0f, 0f, Tolerance), Is.False);
        }

        [Test]
        public void NudgeNotGreaterThanTolerance_IsANoOp()
        {
            var moved = HouseDoorLinkBorderRules.TryAdjust(
                Tile, 10f, 1f, 0f, Tile, Tolerance, Tolerance, out var x, out _);

            Assert.That(moved, Is.False, "the point would still be within tolerance after the move");
            Assert.That(x, Is.EqualTo(Tile).Within(0.0001f));
        }

        [Test]
        public void OneAxisNear_LeavesTheOtherAxisUntouched()
        {
            var moved = Adjust(33.33f, -Tile, 1f, -1f, out var x, out var z);

            Assert.That(moved, Is.True);
            Assert.That(x, Is.EqualTo(33.33f).Within(0.0001f));
            Assert.That(z, Is.EqualTo(-Tile - Nudge).Within(0.0001f));
        }
    }
}
