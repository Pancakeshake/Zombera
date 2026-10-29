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

            Assert.That(tuning.blockMoveSpeedMultiplier, Is.EqualTo(0.5f).Within(Tolerance));
            Assert.That(tuning.blockMinRaiseStamina, Is.EqualTo(8f).Within(Tolerance));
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

        [Test]
        public void BlockStartedTime_IsNegativeInfinityBeforeAnyBlock()
        {
            var state = NewState();

            Assert.That(float.IsNegativeInfinity(state.BlockStartedTime), Is.True);
        }

        [Test]
        public void BlockStartedTime_RecordsTheRisingEdge()
        {
            var state = NewState();

            state.SetBlockHeld(true, 3.25f);

            Assert.That(state.BlockStartedTime, Is.EqualTo(3.25f).Within(Tolerance));
        }

        [Test]
        public void BlockStartedTime_UnchangedWhileHeld()
        {
            var state = NewState();

            state.SetBlockHeld(true, 1f);
            state.Tick(2f);
            state.Tick(3f);

            Assert.That(state.BlockStartedTime, Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void BlockStartedTime_TakesNewValueOnReRaise()
        {
            var state = NewState();

            state.SetBlockHeld(true, 1f);
            state.SetBlockHeld(false, 2f);
            state.SetBlockHeld(true, 4.5f);

            Assert.That(state.BlockStartedTime, Is.EqualTo(4.5f).Within(Tolerance));
        }

        [Test]
        public void RaiseAllowed_False_NeverRaisesTheBlock()
        {
            var state = NewState();

            state.SetBlockHeld(true, 0f, false);
            state.Tick(0.5f);

            Assert.That(state.IsBlocking, Is.False);
        }

        [Test]
        public void RaiseAllowed_False_KeepsAnAlreadyRaisedBlockUp()
        {
            var state = NewState();
            state.SetBlockHeld(true, 0f, true);
            Assert.That(state.IsBlocking, Is.True);

            state.SetBlockHeld(true, 0.1f, false);
            Assert.That(state.IsBlocking, Is.True, "an up block drains to 0 instead of dropping instantly");

            state.Tick(0.2f);
            Assert.That(state.IsBlocking, Is.True);
        }

        [Test]
        public void RaiseAllowed_True_RaisesOnTheFirstPressAfterItWasFalse()
        {
            var state = NewState();

            state.SetBlockHeld(true, 0f, false);
            state.Tick(0.1f);
            Assert.That(state.IsBlocking, Is.False);

            state.SetBlockHeld(true, 0.5f, true);

            Assert.That(state.IsBlocking, Is.True);
            Assert.That(state.BlockStartedTime, Is.EqualTo(0.5f).Within(Tolerance));
        }

        [Test]
        public void ForceBlockBreak_DropsTheBlockImmediately()
        {
            var state = NewState();
            state.SetBlockHeld(true, 1f);

            state.ForceBlockBreak(1f, 0.5f, 1f);

            Assert.That(state.IsBlocking, Is.False);
        }

        [Test]
        public void ForceBlockBreak_HeldDuringLockoutIsNotBlocking()
        {
            var state = NewState();
            state.SetBlockHeld(true, 0f);
            state.ForceBlockBreak(1f, 0.5f, 0f);

            state.Tick(0.6f);

            Assert.That(state.IsBlocking, Is.False);
            Assert.That(state.IsBlockLockedOut, Is.True);
            Assert.That(state.IsStunned, Is.False);
        }

        [Test]
        public void ForceBlockBreak_HeldThroughLockout_StaysUnblocked()
        {
            var state = NewState();
            state.SetBlockHeld(true, 0f);
            state.ForceBlockBreak(1f, 0.5f, 0f);

            for (var t = 0.1f; t <= 2f; t += 0.1f)
                state.SetBlockHeld(true, t);

            Assert.That(state.IsBlocking, Is.False, "a held button must not re-raise the broken block");
        }

        [Test]
        public void ForceBlockBreak_ReleaseThenPressAfterLockout_BlocksWithNewStart()
        {
            var state = NewState();
            state.SetBlockHeld(true, 0f);
            state.ForceBlockBreak(1f, 0.5f, 0f);

            state.SetBlockHeld(false, 0.5f);
            state.Tick(1f);
            Assert.That(state.IsBlocking, Is.False);

            state.SetBlockHeld(true, 1.1f);

            Assert.That(state.IsBlocking, Is.True);
            Assert.That(state.BlockStartedTime, Is.EqualTo(1.1f).Within(Tolerance));
        }

        [Test]
        public void ForceBlockBreak_ReleaseAndPressDuringLockout_BlocksWhenLockoutEnds()
        {
            var state = NewState();
            state.SetBlockHeld(true, 0f);
            state.ForceBlockBreak(1f, 0.5f, 0f);

            state.SetBlockHeld(false, 0.2f);
            state.SetBlockHeld(true, 0.3f);
            state.Tick(0.99f);
            Assert.That(state.IsBlocking, Is.False);

            state.Tick(1f);

            Assert.That(state.IsBlocking, Is.True);
            Assert.That(state.BlockStartedTime, Is.EqualTo(1f).Within(Tolerance));
        }

        [Test]
        public void ForceBlockBreak_ReleaseAndPressDuringLockout_WithRaiseRefused_StaysDown()
        {
            var state = NewState();
            state.SetBlockHeld(true, 0f);
            state.ForceBlockBreak(1f, 0.5f, 0f);

            // T8b scenario with the new hysteresis: the press during the lockout happens at ~0 stamina,
            // so the 0-stamina block may not come back and re-break with another stun.
            state.SetBlockHeld(false, 0.2f, false);
            state.SetBlockHeld(true, 0.3f, false);
            state.Tick(1f);
            state.Tick(2f);

            Assert.That(state.IsBlocking, Is.False, "the 0-stamina re-break cannot happen");

            state.SetBlockHeld(true, 2.5f, true);

            Assert.That(state.IsBlocking, Is.True, "a press once stamina is back still blocks");
        }

        [Test]
        public void ForceBlockBreak_HeldForTenSeconds_NeverReRaises()
        {
            var state = NewState();
            state.SetBlockHeld(true, 0f);
            state.ForceBlockBreak(1f, 0.5f, 0f);

            const float step = 1f / 60f;
            for (var t = step; t <= 10f; t += step)
            {
                state.SetBlockHeld(true, t);
                state.Tick(t);
                Assert.That(state.IsBlocking, Is.False, "the block must never come back without a fresh press");
            }

            Assert.That(state.IsBlockLockedOut, Is.False, "the lockout itself did expire");
        }

        [Test]
        public void Stun_RefusesAttackDodgeAndMovement()
        {
            var state = NewState();
            state.ForceBlockBreak(1f, 0.5f, 0f);

            Assert.That(state.IsStunned, Is.True);
            Assert.That(state.CanAttack, Is.False);
            Assert.That(state.MoveSpeedMultiplier, Is.EqualTo(0f).Within(Tolerance));
            Assert.That(state.TryStartDodge(DodgeForward, 0.1f), Is.False);
            Assert.That(state.IsDodging, Is.False);
        }

        [Test]
        public void Stun_EndsWhenTheStunTimeElapses()
        {
            var state = NewState();
            state.ForceBlockBreak(5f, 0.5f, 1f);

            state.Tick(1.499f);
            Assert.That(state.IsStunned, Is.True);
            Assert.That(state.CanAttack, Is.False);

            state.Tick(1.5f);
            Assert.That(state.IsStunned, Is.False);
            Assert.That(state.CanAttack, Is.True);
            Assert.That(state.MoveSpeedMultiplier, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(state.IsBlockLockedOut, Is.True);
        }

        [Test]
        public void Dodge_IsAllowedDuringLockoutOnceStunIsOver()
        {
            var state = NewState();
            state.ForceBlockBreak(10f, 0.5f, 0f);
            state.Tick(0.5f);

            Assert.That(state.IsStunned, Is.False);
            Assert.That(state.IsBlockLockedOut, Is.True);
            Assert.That(state.TryStartDodge(DodgeForward, 0.5f), Is.True);
        }

        [Test]
        public void ForceBlockBreak_NegativeDurationsClampToZero()
        {
            var state = NewState();
            state.ForceBlockBreak(-1f, -2f, 3f);

            Assert.That(state.IsBlockLockedOut, Is.False);
            Assert.That(state.IsStunned, Is.False);
            Assert.That(state.CanAttack, Is.True);
        }
    }
}
