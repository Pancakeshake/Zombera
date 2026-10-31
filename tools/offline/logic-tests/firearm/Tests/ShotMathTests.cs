// Cone sampling, shot-centre/pellet composition and the vector/capsule geometry beneath them.
using System;
using NUnit.Framework;
using Zombera.Combat.Firearms;

namespace Zombera.LogicTests.Firearm
{
    [TestFixture]
    public sealed class ShotSpreadSamplerTests
    {
        private static double AngleDegrees(ConeDirection direction)
        {
            return Math.Acos(direction.Z) * (180.0 / Math.PI);
        }

        [Test]
        public void Sample_RejectsAMissingRandom()
        {
            Assert.Throws<ArgumentNullException>(() => ShotSpreadSampler.Sample(null, 10f));
        }

        [Test]
        public void Sample_NonPositiveOrNanConeIsTheForwardAxis()
        {
            Assert.That(ShotSpreadSampler.Sample(new ScriptedRandom(), 0f).Z, Is.EqualTo(1f));
            Assert.That(ShotSpreadSampler.Sample(new ScriptedRandom(), -1f).Z, Is.EqualTo(1f));
            var nan = ShotSpreadSampler.Sample(new ScriptedRandom(), float.NaN);
            Assert.That(nan.X, Is.EqualTo(0f));
            Assert.That(nan.Y, Is.EqualTo(0f));
            Assert.That(nan.Z, Is.EqualTo(1f));
        }

        [Test]
        public void Sample_DrawZeroLandsOnTheConeEdge()
        {
            var random = new ScriptedRandom(0f, 0f);

            var direction = ShotSpreadSampler.Sample(random, 10f);

            Assert.That(random.Draws, Is.EqualTo(2), "one polar draw and one azimuth draw");
            Assert.That(AngleDegrees(direction), Is.EqualTo(10.0).Within(1e-4));
            Assert.That(direction.X, Is.EqualTo((float)Math.Sin(10.0 * Math.PI / 180.0)).Within(1e-4));
            Assert.That(direction.Y, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(direction.Z, Is.EqualTo((float)Math.Cos(10.0 * Math.PI / 180.0)).Within(1e-4));
        }

        [Test]
        public void Sample_HalfwayDrawLandsInsideTheCone()
        {
            var direction = ShotSpreadSampler.Sample(new ScriptedRandom(0.5f, 0f), 10f);

            Assert.That(AngleDegrees(direction), Is.GreaterThan(0.0));
            Assert.That(AngleDegrees(direction), Is.LessThan(10.0));
        }

        [Test]
        public void Sample_ClampsAConeWiderThanAHalfTurn()
        {
            var direction = ShotSpreadSampler.Sample(new ScriptedRandom(0f, 0f), 720f);

            Assert.That(direction.X, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(direction.Z, Is.EqualTo(-1f), "a 720-degree cone is a 180-degree cone, pointing backwards");
        }

        [Test]
        public void Sample_AzimuthDrawTurnsAroundTheAxis()
        {
            var atZero = ShotSpreadSampler.Sample(new ScriptedRandom(0f, 0f), 90f);
            var atQuarter = ShotSpreadSampler.Sample(new ScriptedRandom(0f, 0.25f), 90f);

            Assert.That(atZero.X, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(atZero.Y, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(atQuarter.X, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(atQuarter.Y, Is.EqualTo(1f).Within(1e-5f));
        }
    }

    [TestFixture]
    public sealed class ShotPatternTests
    {
        private static double AngleBetweenDegrees(ConeDirection a, Float3 b)
        {
            var length = Math.Sqrt((b.X * b.X) + (b.Y * b.Y) + (b.Z * b.Z));
            var dot = ((a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z)) / length;
            return Math.Acos(Math.Clamp(dot, -1.0, 1.0)) * (180.0 / Math.PI);
        }

        [Test]
        public void SampleCentre_ZeroConeNeedsNoRandomness()
        {
            var centre = ShotPattern.SampleCentre(new ScriptedRandom(), 0f);

            Assert.That(centre.X, Is.EqualTo(0f));
            Assert.That(centre.Y, Is.EqualTo(0f));
            Assert.That(centre.Z, Is.EqualTo(1f));
        }

        [Test]
        public void SampleCentre_RejectsAMissingRandom()
        {
            Assert.Throws<ArgumentNullException>(() => ShotPattern.SampleCentre(null, 10f));
        }

        [Test]
        public void SamplePellet_ZeroPatternReturnsTheCentreWithoutADraw()
        {
            var random = new ScriptedRandom();

            var pellet = ShotPattern.SamplePellet(random, new ConeDirection(0.5f, 0.25f, 0.75f), 0f);

            Assert.That(random.Draws, Is.EqualTo(0));
            Assert.That(pellet.X, Is.EqualTo(0.5f));
            Assert.That(pellet.Y, Is.EqualTo(0.25f));
            Assert.That(pellet.Z, Is.EqualTo(0.75f));
        }

        [Test]
        public void SamplePellet_RejectsAMissingRandom()
        {
            Assert.Throws<ArgumentNullException>(() => ShotPattern.SamplePellet(null, new ConeDirection(0f, 0f, 1f), 5f));
        }

        [Test]
        public void SamplePellet_RotatesThePatternOntoTheShotCentre()
        {
            var random = new ScriptedRandom(0f, 0f);

            var pellet = ShotPattern.SamplePellet(random, new ConeDirection(0f, 0f, 1f), 30f);

            Assert.That(random.Draws, Is.EqualTo(2));
            Assert.That(AngleBetweenDegrees(new ConeDirection(0f, 0f, 1f), pellet), Is.EqualTo(30.0).Within(1e-4));
        }

        [Test]
        public void SamplePellet_UsesAnArbitraryShotCentreAxis()
        {
            var pellet = ShotPattern.SamplePellet(new ScriptedRandom(0f, 0f), new ConeDirection(1f, 0f, 0f), 30f);

            Assert.That(pellet.X, Is.EqualTo((float)Math.Cos(30.0 * Math.PI / 180.0)).Within(1e-4));
            Assert.That(pellet.Y, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(pellet.Z, Is.EqualTo(-(float)Math.Sin(30.0 * Math.PI / 180.0)).Within(1e-4));
        }

        [Test]
        public void SampleShotCentre_AFullCapNeverFlinches()
        {
            var random = new ScriptedRandom(0.999f, 0f, 0f);

            var sample = ShotPattern.SampleShotCentre(random, 1f, 10f, 10f, 0.5f, 2f);

            Assert.That(sample.IsFlinch, Is.False);
            Assert.That(random.Draws, Is.EqualTo(3), "the roll is always consumed, then the aim cone's two draws");
            Assert.That(AngleBetweenDegrees(sample.Direction, new Float3(0f, 0f, 1f)), Is.EqualTo(10.0).Within(1e-4));
        }

        [Test]
        public void SampleShotCentre_ARollAtTheCapIsAFlinch()
        {
            var random = new ScriptedRandom(0.5f, 0f, 0f);

            var sample = ShotPattern.SampleShotCentre(random, 0.5f, 10f, 10f, 0.5f, 2f);
            var silhouette = ExpectedSilhouette.Degrees(10f, 0.5f, 2f);

            Assert.That(sample.IsFlinch, Is.True);
            Assert.That(random.Draws, Is.EqualTo(3));
            Assert.That(
                AngleBetweenDegrees(sample.Direction, new Float3(0f, 0f, 1f)),
                Is.EqualTo(silhouette + FlinchSampler.MarginDegrees).Within(1e-3),
                "a flinch lands on the ring just outside the silhouette");
        }

        [Test]
        public void SampleShotCentre_ARollBelowTheCapIsANormalCentre()
        {
            var sample = ShotPattern.SampleShotCentre(new ScriptedRandom(0.49f, 0f, 0f), 0.5f, 10f, 10f, 0.5f, 2f);

            Assert.That(sample.IsFlinch, Is.False);
        }

        [Test]
        public void SampleShotCentre_ForwardsTheFlinchClearance()
        {
            var silhouette = ExpectedSilhouette.Degrees(10f, 0.5f, 2f);
            var random = new ScriptedRandom(0f, 0f, 0f);

            var sample = ShotPattern.SampleShotCentre(random, 0f, 10f, 10f, 0.5f, 2f, 2f);

            Assert.That(sample.IsFlinch, Is.True);
            Assert.That(
                AngleBetweenDegrees(sample.Direction, new Float3(0f, 0f, 1f)),
                Is.EqualTo(silhouette + FlinchSampler.MarginDegrees + 2f).Within(1e-3));
        }

        [Test]
        public void SampleShotCentre_RejectsAMissingRandom()
        {
            Assert.Throws<ArgumentNullException>(
                () => ShotPattern.SampleShotCentre(null, 1f, 10f, 10f, 0.5f, 2f));
        }
    }

    [TestFixture]
    public sealed class ShotGeometryTests
    {
        private static void AssertVector(Float3 actual, double x, double y, double z)
        {
            Assert.That(actual.X, Is.EqualTo((float)x).Within(1e-4));
            Assert.That(actual.Y, Is.EqualTo((float)y).Within(1e-4));
            Assert.That(actual.Z, Is.EqualTo((float)z).Within(1e-4));
        }

        [Test]
        public void RotateOntoAxis_ZeroAxisLeavesTheLocalDirectionAlone()
        {
            AssertVector(ShotGeometry.RotateOntoAxis(new ConeDirection(1f, 2f, 3f), new Float3(0f, 0f, 0f)), 1, 2, 3);
        }

        [Test]
        public void RotateOntoAxis_ForwardAxisIsTheIdentity()
        {
            var axis = new Float3(0f, 0f, 1f);

            AssertVector(ShotGeometry.RotateOntoAxis(new ConeDirection(1f, 0f, 0f), axis), 1, 0, 0);
            AssertVector(ShotGeometry.RotateOntoAxis(new ConeDirection(0f, 1f, 0f), axis), 0, 1, 0);
            AssertVector(ShotGeometry.RotateOntoAxis(new ConeDirection(0f, 0f, 1f), axis), 0, 0, 1);
        }

        [Test]
        public void RotateOntoAxis_MapsLocalForwardOntoTheAxisAndPreservesLength()
        {
            var axis = new Float3(0f, 1f, 0f);

            var rotated = ShotGeometry.RotateOntoAxis(new ConeDirection(0f, 0f, 1f), axis);

            AssertVector(rotated, 0, 1, 0);
            Assert.That(rotated.Length, Is.EqualTo(1f).Within(1e-5f));

            var diagonal = ShotGeometry.RotateOntoAxis(new ConeDirection(0.3f, 0.4f, 0.8660254f), new Float3(1f, 2f, 3f));
            var expectedLength = Math.Sqrt((0.3 * 0.3) + (0.4 * 0.4) + (0.8660254 * 0.8660254));
            Assert.That(diagonal.Length, Is.EqualTo((float)expectedLength).Within(1e-4));
        }

        [Test]
        public void TryIntersectCapsule_HitsTheBottomCapFromTheAxis()
        {
            Assert.That(
                ShotGeometry.TryIntersectCapsule(
                    new Float3(0f, 0f, -10f),
                    new Float3(0f, 0f, 1f),
                    new Float3(0f, 0f, 0f),
                    2f,
                    0.5f,
                    out var distance),
                Is.True);
            Assert.That(distance, Is.EqualTo(10f).Within(1e-5f));
        }

        [Test]
        public void TryIntersectCapsule_HitsTheCylinderSide()
        {
            Assert.That(
                ShotGeometry.TryIntersectCapsule(
                    new Float3(-10f, 1f, 0f),
                    new Float3(1f, 0f, 0f),
                    new Float3(0f, 0f, 0f),
                    2f,
                    0.5f,
                    out var sideDistance),
                Is.True);
            Assert.That(sideDistance, Is.EqualTo(9.5f).Within(1e-5f), "the side starts at x = -0.5");
        }

        [Test]
        public void TryIntersectCapsule_BelowTheCylinderStillHitsTheBottomSphere()
        {
            Assert.That(
                ShotGeometry.TryIntersectCapsule(
                    new Float3(-10f, 0.25f, 0f),
                    new Float3(1f, 0f, 0f),
                    new Float3(0f, 0f, 0f),
                    2f,
                    0.5f,
                    out var distance),
                Is.True);
            Assert.That(
                distance,
                Is.EqualTo(10.0 - Math.Sqrt(0.1875)).Within(1e-5),
                "the side only exists above the bottom cap's centre");
        }

        [Test]
        public void TryIntersectCapsule_MissesAboveAndBehind()
        {
            Assert.That(
                ShotGeometry.TryIntersectCapsule(
                    new Float3(0f, 5f, -10f),
                    new Float3(0f, 0f, 1f),
                    new Float3(0f, 0f, 0f),
                    2f,
                    0.5f,
                    out var missed),
                Is.False);
            Assert.That(missed, Is.EqualTo(0f));

            Assert.That(
                ShotGeometry.TryIntersectCapsule(
                    new Float3(0f, 0f, -10f),
                    new Float3(0f, 0f, -1f),
                    new Float3(0f, 0f, 0f),
                    2f,
                    0.5f,
                    out _),
                Is.False,
                "a hit behind the origin is not a hit");
        }

        [Test]
        public void TryIntersectCapsule_ZeroRadiusIsAZeroWidthCapsule()
        {
            Assert.That(
                ShotGeometry.TryIntersectCapsule(
                    new Float3(0f, 1f, -10f),
                    new Float3(0f, 0f, 1f),
                    new Float3(0f, 0f, 0f),
                    2f,
                    0f,
                    out var distance),
                Is.True);
            Assert.That(distance, Is.EqualTo(10f).Within(1e-5f));
        }

        [Test]
        public void IntersectsCapsule_MatchesTryIntersectCapsule()
        {
            Assert.That(
                ShotGeometry.IntersectsCapsule(
                    new Float3(-10f, 1f, 0f),
                    new Float3(1f, 0f, 0f),
                    new Float3(0f, 0f, 0f),
                    2f,
                    0.5f),
                Is.True);
            Assert.That(
                ShotGeometry.IntersectsCapsule(
                    new Float3(0f, 5f, -10f),
                    new Float3(0f, 0f, 1f),
                    new Float3(0f, 0f, 0f),
                    2f,
                    0.5f),
                Is.False);
        }
    }
}
