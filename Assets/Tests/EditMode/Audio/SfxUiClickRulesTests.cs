using NUnit.Framework;

namespace Zombera.Audio.Tests
{
    /// <summary>
    ///     Pure one-click decision: press and release on one live, interactable Button during gameplay is exactly
    ///     one click; every other combination is zero. This is the logic SfxUiClickDetector feeds from uGUI.
    /// </summary>
    public sealed class SfxUiClickRulesTests
    {
        private const int ButtonA = 42;
        private const int ButtonB = 43;

        [Test]
        public void PressAndReleaseOnOneInteractableButton_PlaysOnce()
        {
            Assert.That(SfxUiClickRules.ShouldPlayOnRelease(true, ButtonA, ButtonA, true, true, true), Is.True);
        }

        [Test]
        public void PressOnAReleaseOnB_DoesNotPlay()
        {
            Assert.That(SfxUiClickRules.ShouldPlayOnRelease(true, ButtonA, ButtonB, true, true, true), Is.False);
        }

        [Test]
        public void ReleaseWithNoPress_DoesNotPlay()
        {
            Assert.That(SfxUiClickRules.ShouldPlayOnRelease(false, 0, ButtonA, true, true, true), Is.False);
            Assert.That(SfxUiClickRules.ShouldPlayOnRelease(true, 0, ButtonA, true, true, true), Is.False);
        }

        [Test]
        public void ReleaseOutsideUi_DoesNotPlay()
        {
            Assert.That(SfxUiClickRules.ShouldPlayOnRelease(true, ButtonA, 0, true, true, true), Is.False);
        }

        [Test]
        public void DisabledOrInactiveButton_DoesNotPlay()
        {
            Assert.That(SfxUiClickRules.ShouldPlayOnRelease(true, ButtonA, ButtonA, true, false, true), Is.False,
                "a non-interactable Button must not click");
            Assert.That(SfxUiClickRules.ShouldPlayOnRelease(true, ButtonA, ButtonA, false, true, true), Is.False,
                "an inactive Button must not click");
        }

        [Test]
        public void NotGameplayActive_DoesNotRecordOrPlay()
        {
            Assert.That(SfxUiClickRules.ShouldRecordPress(false, true, true), Is.False);
            Assert.That(SfxUiClickRules.ShouldPlayOnRelease(true, ButtonA, ButtonA, true, true, false), Is.False);
        }

        [Test]
        public void PressRecording_RequiresLiveInteractableButtonDuringGameplay()
        {
            Assert.That(SfxUiClickRules.ShouldRecordPress(true, true, true), Is.True);
            Assert.That(SfxUiClickRules.ShouldRecordPress(true, false, true), Is.False);
            Assert.That(SfxUiClickRules.ShouldRecordPress(true, true, false), Is.False);
            Assert.That(SfxUiClickRules.ShouldRecordPress(false, true, true), Is.False);
        }
    }
}
