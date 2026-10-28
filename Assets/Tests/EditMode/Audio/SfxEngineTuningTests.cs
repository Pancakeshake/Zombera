using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    public sealed class SfxEngineTuningTests
    {
        [Test]
        public void AtRest_UsesIdlePitchAndFloorVolume()
        {
            Assert.That(SfxEngineTuning.Pitch(0f, 14f, 0.8f, 1.4f), Is.EqualTo(0.8f).Within(0.0001f));
            Assert.That(SfxEngineTuning.Volume(0f, 14f, 0.35f), Is.EqualTo(0.35f).Within(0.0001f));
        }

        [Test]
        public void AtTopSpeed_UsesTopPitchAndFullVolume()
        {
            Assert.That(SfxEngineTuning.Pitch(14f, 14f, 0.8f, 1.4f), Is.EqualTo(1.4f).Within(0.0001f));
            Assert.That(SfxEngineTuning.Volume(14f, 14f, 0.35f), Is.EqualTo(1f).Within(0.0001f));
        }

        [Test]
        public void HalfSpeed_InterpolatesBothCurves()
        {
            Assert.That(SfxEngineTuning.NormalizedSpeed(7f, 14f), Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(SfxEngineTuning.Pitch(7f, 14f, 0.8f, 1.4f), Is.EqualTo(1.1f).Within(0.0001f));
            Assert.That(SfxEngineTuning.Volume(7f, 14f, 0.35f), Is.EqualTo(0.675f).Within(0.0001f));
        }

        [TestCase(-3f)]
        [TestCase(0f)]
        public void AtOrBelowZero_ClampsToZero(float speed)
        {
            Assert.That(SfxEngineTuning.NormalizedSpeed(speed, 14f), Is.EqualTo(0f));
        }

        [Test]
        public void LowPositiveSpeed_KeepsItsFraction()
        {
            Assert.That(SfxEngineTuning.NormalizedSpeed(0.5f, 14f), Is.EqualTo(0.035714f).Within(0.0001f));
        }

        [Test]
        public void AboveTopSpeed_ClampsToTop()
        {
            Assert.That(SfxEngineTuning.NormalizedSpeed(100f, 14f), Is.EqualTo(1f));
            Assert.That(SfxEngineTuning.Volume(100f, 14f, 0.35f), Is.EqualTo(1f));
        }

        [Test]
        public void NonPositiveTopSpeed_CountsAsTopped()
        {
            Assert.That(SfxEngineTuning.NormalizedSpeed(0f, 0f), Is.EqualTo(1f));
            Assert.That(SfxEngineTuning.Pitch(0f, 0f, 0.8f, 1.4f), Is.EqualTo(1.4f).Within(0.0001f));
        }
    }
}
