using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.LogicTests.WasdSeam
{
    /// <summary>
    ///     The three decisions a direct-driven (WASD) unit asks around a 1 km tile seam. The measured seam sits at
    ///     z = 8000, so the unit is placed just short of it; tile size, trigger, heading, far point and timeout are
    ///     the runtime defaults.
    /// </summary>
    public class DirectSeamAssistMathTests
    {
        private const float Tile = 1000f;
        private const float Trigger = 1.5f;
        private const float HeadingDot = 0.5f;
        private const float FarPoint = 3f;
        private const float MinSpeed = 0.25f;
        private const float Crossed = 0.5f;
        private const float Timeout = 2f;

        private static DirectSeamPlan Plan(float x, float z, float vx, float vz)
        {
            Assert.IsTrue(DirectSeamAssistMath.TryPlanAttempt(
                x, z, vx, vz, Tile, Trigger, HeadingDot, FarPoint, MinSpeed, out var plan));
            return plan;
        }

        private static bool Attempts(float x, float z, float vx, float vz) =>
            DirectSeamAssistMath.TryPlanAttempt(
                x, z, vx, vz, Tile, Trigger, HeadingDot, FarPoint, MinSpeed, out _);

        private static bool Accepts(bool complete, float corner, float straight, float pastLine, float ratio = 2f) =>
            DirectSeamAssistMath.AcceptsPath(complete, corner, straight, pastLine, ratio);

        private static DirectSeamEndReason End(
            bool onLink, bool pathInvalid, float elapsed, float pushDot, float pastLine) =>
            DirectSeamAssistMath.ShouldEnd(
                new DirectSeamEndInput(onLink, pathInvalid, elapsed, Timeout, pushDot, pastLine, Crossed));

        // ------------------------------------------------------------------ should attempt

        [Test]
        public void PushesAcrossTheSeamLine()
        {
            var plan = Plan(9750f, 8000.9f, 0f, -4f);

            Assert.AreEqual(8000f, plan.LineZ, 1e-3f);
            Assert.AreEqual(9750f, plan.LineX, 1e-3f);
            Assert.AreEqual(0f, plan.NormalX, 1e-4f);
            Assert.AreEqual(-1f, plan.NormalZ, 1e-4f);
            Assert.AreEqual(0.9f, plan.DistanceToLineMeters, 1e-3f);
            Assert.AreEqual(3.9f, plan.StraightDistanceMeters, 1e-3f);
        }

        [Test]
        public void FarPointIsThreeMetresPastTheLine()
        {
            var plan = Plan(9750f, 8000.9f, 0f, -4f);

            Assert.AreEqual(7997f, plan.FarZ, 1e-2f);
            Assert.AreEqual(3f, (plan.LineZ - plan.FarZ) * -plan.NormalZ, 1e-2f);
        }

        [Test]
        public void FarPointStaysThreeMetresPastTheLineOnADiagonal()
        {
            // 0.6 of the push is across the seam, so the far point must be pushed 3 / 0.6 along the diagonal.
            var plan = Plan(9750f, 8000.9f, 4f, -3f);
            var pastLine = (plan.LineZ - plan.FarZ) * -plan.NormalZ;

            Assert.AreEqual(3f, pastLine, 1e-2f);
            Assert.AreEqual(7997f, plan.FarZ, 1e-2f);
        }

        [Test]
        public void CornerPicksTheNearerTileLine()
        {
            var plan = Plan(9999f, 8000.7f, 1f, -1f);

            Assert.AreEqual(8000f, plan.LineZ, 1e-3f);
            Assert.AreEqual(0f, plan.NormalX, 1e-4f);
            Assert.AreEqual(-1f, plan.NormalZ, 1e-4f);
            Assert.AreEqual(0.7f, plan.DistanceToLineMeters, 1e-3f);
        }

        [Test]
        public void PushesAwayFromTheLineDoesNotAttempt()
        {
            Assert.IsFalse(Attempts(9750f, 8000.9f, 0f, 4f));
        }

        [Test]
        public void PushesTowardADistantLineDoesNotAttempt()
        {
            Assert.IsFalse(Attempts(9750f, 8500f, 0f, 4f));
        }

        [Test]
        public void FarFromEveryTileLineDoesNotAttempt()
        {
            Assert.IsFalse(Attempts(9750f, 8500f, 0f, -4f));
        }

        [Test]
        public void PushesAlongTheSeamDoesNotAttempt()
        {
            Assert.IsFalse(Attempts(9750f, 8000.9f, 4f, 0f));
        }

        [Test]
        public void HeadingBelowToleranceDoesNotAttempt()
        {
            // About 26 degrees across the seam, inside the trigger but below the 0.5 heading cosine.
            Assert.IsFalse(Attempts(9750f, 8000.9f, 4f, -2f));
        }

        [Test]
        public void NoInputDoesNotAttempt()
        {
            Assert.IsFalse(Attempts(9750f, 8000.9f, 0f, 0f));
        }

        // ------------------------------------------------------------------ accept path

        [Test]
        public void AcceptsACompletePathAcrossTheLine()
        {
            Assert.IsTrue(Accepts(true, 4f, 3f, 3f));
        }

        [Test]
        public void RejectsAPartialPath()
        {
            Assert.IsFalse(Accepts(false, 1f, 4f, 3f));
        }

        [Test]
        public void RejectsATooLongDetour()
        {
            Assert.IsFalse(Accepts(true, 10f, 4f, 3f));
        }

        [Test]
        public void AcceptsTheDetourRatioBoundary()
        {
            Assert.IsTrue(Accepts(true, 8f, 4f, 3f));
        }

        [Test]
        public void RejectsAFarPointThatStayedOnTheNearSide()
        {
            // SamplePosition snapped back inside the unit's own tile: the far side is not reachable.
            Assert.IsFalse(Accepts(true, 2f, 3f, 0.2f));
        }

        [Test]
        public void RejectsDegenerateDistances()
        {
            Assert.IsFalse(Accepts(true, 0f, 3f, 3f));
            Assert.IsFalse(Accepts(true, 3f, 0f, 3f));
        }

        [Test]
        public void FloorsTheDetourRatioAtOne()
        {
            // A misconfigured ratio below 1 must not reject a path shorter than the straight line.
            Assert.IsTrue(Accepts(true, 1f, 3f, 3f, 0f));
        }

        // ------------------------------------------------------------------ should end

        [Test]
        public void KeepsRunningBeforeCrossing()
        {
            Assert.AreEqual(DirectSeamEndReason.None, End(false, false, 0.2f, 4f, 0.49f));
        }

        [Test]
        public void EndsAfterCrossingTheLine()
        {
            Assert.AreEqual(DirectSeamEndReason.Crossed, End(false, false, 0.2f, 4f, 0.5f));
        }

        [Test]
        public void CrossedWinsOverTheTimeout()
        {
            Assert.AreEqual(DirectSeamEndReason.Crossed, End(false, false, 9f, 4f, 1f));
        }

        [Test]
        public void EndsWhenInputReverses()
        {
            Assert.AreEqual(DirectSeamEndReason.InputReversed, End(false, false, 0.2f, -0.1f, 0.1f));
        }

        [Test]
        public void EndsWhenInputIsReleased()
        {
            Assert.AreEqual(DirectSeamEndReason.InputReversed, End(false, false, 0.2f, 0f, 0.1f));
        }

        [Test]
        public void EndsAtTheTimeout()
        {
            Assert.AreEqual(DirectSeamEndReason.TimedOut, End(false, false, 2f, 4f, 0.1f));
        }

        [Test]
        public void EndsWhenThePathIsLost()
        {
            Assert.AreEqual(DirectSeamEndReason.PathInvalid, End(false, true, 0.2f, 4f, 0.1f));
        }

        [Test]
        public void NeverEndsWhileOnALink()
        {
            // Every other end condition is true; the traversal still owns the agent.
            Assert.AreEqual(DirectSeamEndReason.None, End(true, true, 9f, -5f, 10f));
        }
    }
}
