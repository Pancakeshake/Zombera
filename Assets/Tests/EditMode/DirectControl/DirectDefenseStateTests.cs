using NUnit.Framework;
using UnityEngine;
using Zombera.Characters.DirectControl;

namespace Zombera.Tests.DirectControl
{
    public sealed class DirectDefenseStateTests
    {
        private const float Tolerance = 0.0001f;
        private static readonly Vector3 DodgeForward = new(0f, 0f, 1f);

        private static DirectDefenseState NewState()
        {
            return new DirectDefenseState(DirectDefenseTuning.Default);
        }

        private static void AssertVector(Vector3 expected, Vector3 actual)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(Tolerance), "x");
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(Tolerance), "y");
            Assert.That(actual.z, Is.EqualTo(expected.z).Within(Tolerance), "z");
        }

        [Test]
        public void DefaultTuning_MatchesTheDocumentedValues()
        {
            var tuning = DirectDefenseTuning.Default;

            Assert.That(tuning.blockDamageReduction, Is.EqualTo(0.6f).Within(Tolerance));
            Assert.That(tuning.blockMoveSpeedMultiplier, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(tuning.dodgeDistance, Is.EqualTo(3f).Within(Tolerance));
            Assert.That(tuning.dodgeDurationSeconds, Is.EqualTo(0.35f).Within(Tolerance));
            Assert.That(tuning.dodgeCooldownSeconds, Is.EqualTo(0.9f).Within(Tolerance));
            Assert.That(tuning.dodgeIFrameSeconds, Is.EqualTo(0.30f).Within(Tolerance));
        }

        [Test]
        public void InitialState_IsIdleAndCanAttack()
        {
            var state = NewState();

            Assert.That(state.IsBlocking, Is.False);
            Assert.That(state.IsDodging, Is.False);
            Assert.That(state.IsInvulnerable, Is.False);
            Assert.That(state.CanAttack, Is.True);
            Assert.That(state.MoveSpeedMultiplier, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(state.DodgeVelocity, Is.EqualTo(Vector3.zero));
            Assert.That(state.CooldownRemaining(0f), Is.EqualTo(0f).Within(Tolerance));
        }

        [Test]
        public void SetBlockHeld_True_BlocksAndSlowsMovement()
        {
            var state = NewState();

            state.SetBlockHeld(true, 0f);

            Assert.That(state.IsBlocking, Is.True);
            Assert.That(state.MoveSpeedMultiplier, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(state.CanAttack, Is.False);
            Assert.That(state.IsInvulnerable, Is.False);
        }

        [Test]
        public void SetBlockHeld_False_StopsBlocking()
        {
            var state = NewState();

            state.SetBlockHeld(true, 0f);
            state.SetBlockHeld(false, 0.1f);

            Assert.That(state.IsBlocking, Is.False);
            Assert.That(state.MoveSpeedMultiplier, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(state.CanAttack, Is.True);
        }

        [Test]
        public void Tick_KeepsBlockingWhileHeld()
        {
            var state = NewState();

            state.SetBlockHeld(true, 0f);
            state.Tick(0.1f);
            state.Tick(0.2f);

            Assert.That(state.IsBlocking, Is.True);
        }

        [Test]
        public void TryStartDodge_EntersDodgeWithVelocity()
        {
            var state = NewState();

            var started = state.TryStartDodge(DodgeForward, 0f);
            state.Tick(0f);

            Assert.That(started, Is.True);
            Assert.That(state.IsDodging, Is.True);
            Assert.That(state.IsInvulnerable, Is.True);
            Assert.That(state.CanAttack, Is.False);
            AssertVector(new Vector3(0f, 0f, 3f / 0.35f), state.DodgeVelocity);
        }

        [Test]
        public void TryStartDodge_RefusedWhileMidDodge()
        {
            var state = NewState();

            state.TryStartDodge(DodgeForward, 0f);

            Assert.That(state.TryStartDodge(Vector3.right, 0.2f), Is.False);
        }

        [Test]
        public void TryStartDodge_RefusedDuringCooldown()
        {
            var state = NewState();

            state.TryStartDodge(DodgeForward, 0f);

            Assert.That(state.TryStartDodge(Vector3.right, 0.4f), Is.False);
            Assert.That(state.TryStartDodge(Vector3.right, 0.899f), Is.False);
        }

        [Test]
        public void TryStartDodge_AllowedExactlyAtCooldownEnd()
        {
            var state = NewState();

            state.TryStartDodge(DodgeForward, 0f);
            state.Tick(0.9f);

            Assert.That(state.TryStartDodge(Vector3.right, 0.9f), Is.True);
        }

        [Test]
        public void CooldownRemaining_CountsDownAndClampsAtZero()
        {
            var state = NewState();

            state.TryStartDodge(DodgeForward, 0f);

            Assert.That(state.CooldownRemaining(0.3f), Is.EqualTo(0.6f).Within(Tolerance));
            Assert.That(state.CooldownRemaining(0.9f), Is.EqualTo(0f).Within(Tolerance));
            Assert.That(state.CooldownRemaining(2f), Is.EqualTo(0f).Within(Tolerance));
        }

        [Test]
        public void IFrame_IsInclusiveAtStartAndExclusiveAtWindowEnd()
        {
            var state = NewState();

            state.TryStartDodge(DodgeForward, 0f);
            state.Tick(0.299f);
            Assert.That(state.IsInvulnerable, Is.True);

            state.Tick(0.30f);
            Assert.That(state.IsInvulnerable, Is.False);
            Assert.That(state.IsDodging, Is.True);
        }

        [Test]
        public void Dodge_EndsAtDurationAndStopsMoving()
        {
            var state = NewState();

            state.TryStartDodge(DodgeForward, 0f);
            state.Tick(0.35f);

            Assert.That(state.IsDodging, Is.False);
            Assert.That(state.IsInvulnerable, Is.False);
            Assert.That(state.DodgeVelocity, Is.EqualTo(Vector3.zero));
            Assert.That(state.CooldownRemaining(0.35f), Is.EqualTo(0.55f).Within(Tolerance));
        }

        [Test]
        public void Dodge_CancelsAHeldBlock()
        {
            var state = NewState();

            state.SetBlockHeld(true, 0f);
            state.Tick(0f);
            Assert.That(state.IsBlocking, Is.True);

            state.TryStartDodge(DodgeForward, 0.1f);
            state.Tick(0.1f);

            Assert.That(state.IsBlocking, Is.False);
            Assert.That(state.CanAttack, Is.False);

            state.Tick(0.5f);
            Assert.That(state.IsBlocking, Is.False, "the held block must not resume after the dodge");
        }

        [Test]
        public void BlockAfterDodge_RequiresAFreshHold()
        {
            var state = NewState();

            state.TryStartDodge(DodgeForward, 0f);
            state.Tick(1f);
            state.SetBlockHeld(true, 1f);
            state.Tick(1f);

            Assert.That(state.IsBlocking, Is.True);
        }

        [Test]
        public void TryStartDodge_RefusesZeroDirection()
        {
            var state = NewState();

            Assert.That(state.TryStartDodge(Vector3.zero, 0f), Is.False);
            Assert.That(state.IsDodging, Is.False);
        }

        [Test]
        public void TryStartDodge_RefusesNonPositiveDuration()
        {
            var tuning = DirectDefenseTuning.Default;
            tuning.dodgeDurationSeconds = 0f;
            var state = new DirectDefenseState(tuning);

            Assert.That(state.TryStartDodge(DodgeForward, 0f), Is.False);
        }

        [Test]
        public void CustomTuning_DodgeVelocityUsesDistanceOverDuration()
        {
            var tuning = DirectDefenseTuning.Default;
            tuning.dodgeDistance = 2f;
            tuning.dodgeDurationSeconds = 0.5f;
            var state = new DirectDefenseState(tuning);

            state.TryStartDodge(new Vector3(1f, 0f, 0f), 0f);

            AssertVector(new Vector3(4f, 0f, 0f), state.DodgeVelocity);
        }

        [Test]
        public void CustomTuning_BlockMoveSpeedMultiplierIsUsed()
        {
            var tuning = DirectDefenseTuning.Default;
            tuning.blockMoveSpeedMultiplier = 0.25f;
            var state = new DirectDefenseState(tuning);

            state.SetBlockHeld(true, 0f);

            Assert.That(state.MoveSpeedMultiplier, Is.EqualTo(0.25f).Within(Tolerance));
        }

        [Test]
        public void DodgeVelocity_IsZeroBeforeAnyDodge()
        {
            var state = NewState();

            state.Tick(5f);

            Assert.That(state.DodgeVelocity, Is.EqualTo(Vector3.zero));
            Assert.That(state.CooldownRemaining(5f), Is.EqualTo(0f).Within(Tolerance));
        }

        [Test]
        public void CanAttack_IsFalseWhileBlocking()
        {
            var state = NewState();

            state.SetBlockHeld(true, 0f);

            Assert.That(state.CanAttack, Is.False);
        }
    }
}
