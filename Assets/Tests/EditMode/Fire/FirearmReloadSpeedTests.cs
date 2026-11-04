using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Characters.Tests
{
    public sealed class FirearmReloadSpeedTests
    {
        private const float KevinReloadClipSeconds = 1.7f;

        [Test]
        public void ResolveReloadSpeed_M14_MatchesTheAuthoredExitOnTheTimer()
        {
            var speed = PlayerAnimationController.ResolveReloadSpeed(KevinReloadClipSeconds, 2.2f);

            Assert.That(speed, Is.EqualTo(0.9f * 1.7f / 2.2f).Within(1e-4f));
            Assert.That(0.9f * KevinReloadClipSeconds / speed, Is.EqualTo(2.2f).Within(1e-3f));
        }

        [Test]
        public void ResolveReloadSpeed_M14_UsesTheSpecialityEffectiveTimerAtLevel52()
        {
            const float effectiveSeconds = 1.8997f;
            var speed = PlayerAnimationController.ResolveReloadSpeed(KevinReloadClipSeconds, effectiveSeconds);

            Assert.That(speed, Is.EqualTo(0.9f * 1.7f / effectiveSeconds).Within(1e-5f));
            Assert.That(0.9f * KevinReloadClipSeconds / speed, Is.EqualTo(effectiveSeconds).Within(1e-4f));
        }

        [TestCase(1.4f, 1.0929f)]
        [TestCase(1.8f, 0.85f)]
        [TestCase(2.6f, 0.5885f)]
        [TestCase(3.0f, 0.51f)]
        [TestCase(3.2f, 0.4781f)]
        [TestCase(3.5f, 0.4371f)]
        [TestCase(4.5f, 0.34f)]
        public void ResolveReloadSpeed_UsesTheBaseReloadTable(float reloadSeconds, float expected)
        {
            Assert.That(PlayerAnimationController.ResolveReloadSpeed(KevinReloadClipSeconds, reloadSeconds),
                Is.EqualTo(expected).Within(5e-4f));
        }

        [Test]
        public void ResolveReloadSpeed_ClampsToTheAnimatorSafeRange()
        {
            Assert.That(PlayerAnimationController.ResolveReloadSpeed(KevinReloadClipSeconds, 0.1f), Is.EqualTo(3f));
            Assert.That(PlayerAnimationController.ResolveReloadSpeed(KevinReloadClipSeconds, 20f), Is.EqualTo(0.1f));
            Assert.That(PlayerAnimationController.ResolveReloadSpeed(KevinReloadClipSeconds, 0f), Is.EqualTo(3f));
            Assert.That(PlayerAnimationController.ResolveReloadSpeed(KevinReloadClipSeconds, -5f), Is.EqualTo(3f));
        }

        [Test]
        public void ResolveReloadSpeed_ZeroClip_IsTheFloor()
        {
            Assert.That(PlayerAnimationController.ResolveReloadSpeed(0f, 2.2f), Is.EqualTo(0.1f));
        }
    }
}
