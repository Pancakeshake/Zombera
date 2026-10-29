using NUnit.Framework;
using UnityEngine;
using Zombera.Characters.DirectControl;

namespace Zombera.Tests.DirectControl
{
    public sealed class DirectBlockStaminaTests
    {
        private const float Dt = 1f / 60f;
        private const float HoldPerSecond = 2f;
        private const float RegenPerSecond = 8f;
        private const float RegenDelay = 1.5f;
        private const float MaxStamina = 100f;
        private const float Tolerance = 0.0001f;

        [Test]
        public void HoldDrain_UsesClampedInputs()
        {
            Assert.That(DirectBlockStamina.HoldDrain(2f, 0.5f), Is.EqualTo(1f).Within(Tolerance));
            Assert.That(DirectBlockStamina.HoldDrain(0f, 0.5f), Is.EqualTo(0f).Within(Tolerance));
            Assert.That(DirectBlockStamina.HoldDrain(-2f, 0.5f), Is.EqualTo(0f).Within(Tolerance));
            Assert.That(DirectBlockStamina.HoldDrain(2f, -0.5f), Is.EqualTo(0f).Within(Tolerance));
        }

        [Test]
        public void Breaks_OnlyAtOrBelowZero()
        {
            Assert.That(DirectBlockStamina.Breaks(0f), Is.True);
            Assert.That(DirectBlockStamina.Breaks(-0.5f), Is.True);
            Assert.That(DirectBlockStamina.Breaks(0.001f), Is.False);
        }

        [Test]
        public void CanRaise_RequiresTheMinimumStamina()
        {
            Assert.That(DirectBlockStamina.CanRaise(8f, 8f), Is.True, "exactly at the minimum");
            Assert.That(DirectBlockStamina.CanRaise(8.5f, 8f), Is.True, "above the minimum");
            Assert.That(DirectBlockStamina.CanRaise(7.999f, 8f), Is.False, "below the minimum");
            Assert.That(DirectBlockStamina.CanRaise(0f, 0f), Is.True, "zero minimum accepts empty stamina");
            Assert.That(DirectBlockStamina.CanRaise(-0.001f, 0f), Is.False);
        }

        [Test]
        public void CanRaise_NegativeMinimumClampsToZero()
        {
            Assert.That(DirectBlockStamina.CanRaise(0f, -5f), Is.True);
            Assert.That(DirectBlockStamina.CanRaise(3f, -5f), Is.True);
            Assert.That(DirectBlockStamina.CanRaise(-0.001f, -5f), Is.False);
        }

        [Test]
        public void HoldRegenCooldown_ExtendsButNeverMovesBackwards()
        {
            Assert.That(
                DirectBlockStamina.HoldRegenCooldown(0f, 10f, RegenDelay),
                Is.EqualTo(11.5f).Within(Tolerance));

            Assert.That(
                DirectBlockStamina.HoldRegenCooldown(20f, 10f, RegenDelay),
                Is.EqualTo(20f).Within(Tolerance));

            Assert.That(
                DirectBlockStamina.HoldRegenCooldown(5f, 10f, -1f),
                Is.EqualTo(10f).Within(Tolerance));

            Assert.That(
                DirectBlockStamina.HoldRegenCooldown(5f, 10f, 0f),
                Is.EqualTo(10f).Within(Tolerance));
        }

        [Test]
        public void HeldBlock_WithPause_BreaksAfterAboutFiftySeconds()
        {
            Assert.That(SimulateHeldBlock(true, out var breakSeconds), Is.True);
            Assert.That(breakSeconds, Is.GreaterThan(49f));
            Assert.That(breakSeconds, Is.LessThan(51f));
        }

        [Test]
        public void HeldBlock_WithoutPause_NeverBreaksWithinThreeHundredSeconds()
        {
            Assert.That(SimulateHeldBlock(false, out _), Is.False);
        }

        [Test]
        public void Regen_ResumesOneDelayAfterRelease()
        {
            var stamina = MaxStamina;
            var cooldownAt = 0f;
            var now = 0f;

            for (var frame = 0; frame < 60; frame++)
            {
                now += Dt;
                cooldownAt = DirectBlockStamina.HoldRegenCooldown(cooldownAt, now, RegenDelay);
                stamina -= DirectBlockStamina.HoldDrain(HoldPerSecond, Dt);
            }

            var releaseStamina = stamina;

            // 1.4 s after release the pause is still open.
            for (var frame = 0; frame < 84; frame++)
            {
                now += Dt;
                if (now >= cooldownAt) stamina = Mathf.Min(MaxStamina, stamina + (RegenPerSecond * Dt));
            }

            Assert.That(stamina, Is.EqualTo(releaseStamina).Within(Tolerance));

            // Another 0.2 s crosses the 1.5 s delay, so regen has resumed.
            for (var frame = 0; frame < 12; frame++)
            {
                now += Dt;
                if (now >= cooldownAt) stamina = Mathf.Min(MaxStamina, stamina + (RegenPerSecond * Dt));
            }

            Assert.That(stamina, Is.GreaterThan(releaseStamina));
        }

        private static bool SimulateHeldBlock(bool pauseRegen, out float breakSeconds)
        {
            var stamina = MaxStamina;
            var cooldownAt = 0f;
            var now = 0f;
            breakSeconds = -1f;

            for (var frame = 0; frame < 300 * 60; frame++)
            {
                now += Dt;
                if (pauseRegen) cooldownAt = DirectBlockStamina.HoldRegenCooldown(cooldownAt, now, RegenDelay);

                stamina = Mathf.Max(0f, stamina - DirectBlockStamina.HoldDrain(HoldPerSecond, Dt));
                if (now >= cooldownAt) stamina = Mathf.Min(MaxStamina, stamina + (RegenPerSecond * Dt));

                if (!DirectBlockStamina.Breaks(stamina)) continue;

                breakSeconds = now;
                return true;
            }

            return false;
        }
    }
}
