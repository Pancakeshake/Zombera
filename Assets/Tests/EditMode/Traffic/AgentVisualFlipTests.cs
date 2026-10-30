using NUnit.Framework;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Pure gate-flip rules: the cached hidden flag, the shared counter and the null-gate answer.
    ///     No scene, no renderers.
    /// </summary>
    [TestFixture]
    public sealed class AgentVisualFlipTests
    {
        [Test]
        public void UnchangedAnswer_DoesNotFlip()
        {
            var flip = new AgentVisualFlip();
            var hiddenCount = 0;

            Assert.IsFalse(flip.TryFlip(true, ref hiddenCount), "an already-visible agent must not flip");
            Assert.IsFalse(flip.IsHidden);
            Assert.AreEqual(0, hiddenCount);

            Assert.IsTrue(flip.TryFlip(false, ref hiddenCount), "the first hide flips");
            Assert.IsFalse(flip.TryFlip(false, ref hiddenCount), "staying hidden must not flip again");
            Assert.IsTrue(flip.IsHidden);
            Assert.AreEqual(1, hiddenCount);
        }

        [Test]
        public void HideThenShow_FlipsTwice_AndBalancesTheCounter()
        {
            var flip = new AgentVisualFlip();
            var hiddenCount = 0;

            Assert.IsTrue(flip.TryFlip(false, ref hiddenCount));
            Assert.AreEqual(1, hiddenCount);

            Assert.IsTrue(flip.TryFlip(true, ref hiddenCount));
            Assert.AreEqual(0, hiddenCount);
            Assert.IsFalse(flip.IsHidden);
        }

        [Test]
        public void NullGate_ShowsEveryHiddenAgent()
        {
            var first = new AgentVisualFlip();
            var second = new AgentVisualFlip();
            var hiddenCount = 0;

            Assert.IsTrue(first.TryFlipFromGate(true, false, ref hiddenCount));
            Assert.IsTrue(second.TryFlipFromGate(true, false, ref hiddenCount));
            Assert.AreEqual(2, hiddenCount);

            // Current went null (player left the house): every hidden agent must be shown on that pass.
            Assert.IsTrue(first.TryFlipFromGate(false, false, ref hiddenCount));
            Assert.IsTrue(second.TryFlipFromGate(false, false, ref hiddenCount));
            Assert.AreEqual(0, hiddenCount);
            Assert.IsFalse(first.IsHidden);
            Assert.IsFalse(second.IsHidden);
        }

        [Test]
        public void GateAnswer_IsPassedThroughWhenPresent()
        {
            var flip = new AgentVisualFlip();
            var hiddenCount = 0;

            Assert.IsTrue(flip.TryFlipFromGate(true, false, ref hiddenCount), "invisible + gate = hide");
            Assert.IsTrue(flip.TryFlipFromGate(true, true, ref hiddenCount), "visible + gate = show");
            Assert.AreEqual(0, hiddenCount);
        }

        [Test]
        public void Counter_NeverGoesNegative_OnRepeatedShow()
        {
            var flip = new AgentVisualFlip();
            var hiddenCount = 0;

            Assert.IsFalse(flip.TryShow(ref hiddenCount));
            Assert.AreEqual(0, hiddenCount);

            Assert.IsTrue(flip.TryFlip(false, ref hiddenCount));
            Assert.IsTrue(flip.TryShow(ref hiddenCount));
            Assert.IsFalse(flip.TryShow(ref hiddenCount), "a second show is not a flip");
            Assert.AreEqual(0, hiddenCount);
        }

        [Test]
        public void Counter_TracksSeveralAgents()
        {
            var first = new AgentVisualFlip();
            var second = new AgentVisualFlip();
            var hiddenCount = 0;

            Assert.IsTrue(first.TryFlip(false, ref hiddenCount));
            Assert.IsTrue(second.TryFlip(false, ref hiddenCount));
            Assert.AreEqual(2, hiddenCount);

            Assert.IsTrue(first.TryShow(ref hiddenCount));
            Assert.AreEqual(1, hiddenCount);
            Assert.IsTrue(second.TryShow(ref hiddenCount));
            Assert.AreEqual(0, hiddenCount);
        }
    }
}
