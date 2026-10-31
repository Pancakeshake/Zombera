// TwoBoneSolver tests: the reachable triangle, the out-of-reach clamp and the too-close clamp.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class TwoBoneSolverTests
    {
        private const float Tolerance = 1e-3f;

        [Test]
        public void ReachableTriangle_ReturnsLawOfCosinesAngle()
        {
            // Two unit bones with a unit gap form an equilateral triangle, so the middle joint is 60 degrees.
            var angle = TwoBoneSolver.BendDegrees(1f, 1f, 1f);

            Assert.That(angle, Is.EqualTo(60f).Within(Tolerance));
        }

        [Test]
        public void OutOfReach_ClampsToStraight()
        {
            var angle = TwoBoneSolver.BendDegrees(1f, 1f, 5f);

            Assert.That(angle, Is.EqualTo(TwoBoneSolver.StraightDegrees).Within(Tolerance));
        }

        [Test]
        public void TooClose_ClampsToFolded()
        {
            // The lower bone is shorter, so anything inside the 0.5 m length difference folds the chain shut.
            var angle = TwoBoneSolver.BendDegrees(1f, 0.5f, 0.1f);

            Assert.That(angle, Is.EqualTo(TwoBoneSolver.FoldedDegrees).Within(Tolerance));
        }

        [Test]
        public void ZeroLength_IsTreatedAsFolded()
        {
            var angle = TwoBoneSolver.BendDegrees(0f, 1f, 1f);

            Assert.That(angle, Is.EqualTo(TwoBoneSolver.FoldedDegrees).Within(Tolerance));
        }
    }
}
