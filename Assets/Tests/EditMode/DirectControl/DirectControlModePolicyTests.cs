using NUnit.Framework;
using Zombera.World.Input;

namespace Zombera.Tests.DirectControl
{
    public sealed class DirectControlModePolicyTests
    {
        private const int UnitA = 101;
        private const int UnitB = 202;

        private static DirectControlPolicyInput Input(
            int selectedCount,
            bool eligible = true,
            int selectedId = UnitA,
            bool move = false,
            bool esc = false,
            bool suspended = false)
        {
            return new DirectControlPolicyInput
            {
                SelectedCount = selectedCount,
                SelectedIsEligible = eligible,
                SelectedId = selectedId,
                MovePressed = move,
                EscPressed = esc,
                Suspended = suspended
            };
        }

        private static void Tick(DirectControlModePolicy policy, DirectControlPolicyInput input)
        {
            policy.Tick(input);
        }

        private static DirectControlModePolicy EnteredLatch()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.LatchOnMoveKey);
            Tick(policy, Input(1, move: true));

            Assert.That(policy.Active, Is.True, "precondition: latch entered");
            Assert.That(policy.Entered, Is.True, "precondition: entry reported");

            return policy;
        }

        [Test]
        public void Latch_NoMoveKey_StaysInactive()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.LatchOnMoveKey);

            Tick(policy, Input(1));

            Assert.That(policy.Active, Is.False);
            Assert.That(policy.Entered, Is.False);
            Assert.That(policy.ControlledId, Is.EqualTo(-1));
        }

        [Test]
        public void Latch_MoveKeyWithSingleEligible_Enters()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.LatchOnMoveKey);

            Tick(policy, Input(1, move: true));

            Assert.That(policy.Active, Is.True);
            Assert.That(policy.Entered, Is.True);
            Assert.That(policy.Exited, Is.False);
            Assert.That(policy.ControlledId, Is.EqualTo(UnitA));
        }

        [Test]
        public void Latch_SingleIneligibleUnit_DoesNotEnter()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.LatchOnMoveKey);

            Tick(policy, Input(1, eligible: false, move: true));

            Assert.That(policy.Active, Is.False);
        }

        [Test]
        public void Latch_ZeroSelected_DoesNotEnter()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.LatchOnMoveKey);

            Tick(policy, Input(0, eligible: false, move: true));

            Assert.That(policy.Active, Is.False);
        }

        [Test]
        public void Latch_TwoSelected_DoesNotEnter()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.LatchOnMoveKey);

            Tick(policy, Input(2, move: true));

            Assert.That(policy.Active, Is.False);
        }

        [Test]
        public void Latch_EscExitsAndIsConsumed()
        {
            var policy = EnteredLatch();

            Tick(policy, Input(1, esc: true));

            Assert.That(policy.Active, Is.False);
            Assert.That(policy.Exited, Is.True);
            Assert.That(policy.ConsumedEsc, Is.True);
            Assert.That(policy.ControlledId, Is.EqualTo(-1));
        }

        [Test]
        public void Latch_EscWhileInactive_IsNotConsumed()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.LatchOnMoveKey);

            Tick(policy, Input(1, esc: true));

            Assert.That(policy.Active, Is.False);
            Assert.That(policy.ConsumedEsc, Is.False);
            Assert.That(policy.Exited, Is.False);
        }

        [Test]
        public void Latch_SwapToAnotherEligibleSingle_StaysActiveAndFollowsId()
        {
            var policy = EnteredLatch();

            Tick(policy, Input(1, selectedId: UnitB));

            Assert.That(policy.Active, Is.True);
            Assert.That(policy.ControlledId, Is.EqualTo(UnitB));
            Assert.That(policy.Entered, Is.False);
            Assert.That(policy.Exited, Is.False);
        }

        [Test]
        public void Latch_SelectionBecomesZero_Exits()
        {
            var policy = EnteredLatch();

            Tick(policy, Input(0, eligible: false));

            Assert.That(policy.Active, Is.False);
            Assert.That(policy.Exited, Is.True);
            Assert.That(policy.ConsumedEsc, Is.False);
        }

        [Test]
        public void Latch_SelectionBecomesTwo_Exits()
        {
            var policy = EnteredLatch();

            Tick(policy, Input(2));

            Assert.That(policy.Active, Is.False);
            Assert.That(policy.Exited, Is.True);
        }

        [Test]
        public void Latch_ControlledUnitBecomesIneligible_Exits()
        {
            var policy = EnteredLatch();

            Tick(policy, Input(1, eligible: false));

            Assert.That(policy.Active, Is.False);
            Assert.That(policy.Exited, Is.True);
        }

        [Test]
        public void Latch_EscWithTwoSelected_ExitsWithoutConsuming()
        {
            var policy = EnteredLatch();

            Tick(policy, Input(2, esc: true));

            Assert.That(policy.Active, Is.False);
            Assert.That(policy.ConsumedEsc, Is.False);
        }

        [Test]
        public void Latch_Suspended_Exits()
        {
            var policy = EnteredLatch();

            Tick(policy, Input(1, suspended: true));

            Assert.That(policy.Active, Is.False);
            Assert.That(policy.Exited, Is.True);
        }

        [Test]
        public void Latch_Suspended_DoesNotEnter()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.LatchOnMoveKey);

            Tick(policy, Input(1, move: true, suspended: true));

            Assert.That(policy.Active, Is.False);
            Assert.That(policy.Entered, Is.False);
        }

        [Test]
        public void Latch_ReentersAfterExitWhenMoveKeyPressedAgain()
        {
            var policy = EnteredLatch();

            Tick(policy, Input(1, esc: true));
            Tick(policy, Input(1, move: true));

            Assert.That(policy.Active, Is.True);
            Assert.That(policy.Entered, Is.True);
            Assert.That(policy.Exited, Is.False);
        }

        [Test]
        public void AlwaysWhenSingle_EntersWithoutMoveKey()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.AlwaysWhenSingle);

            Tick(policy, Input(1));

            Assert.That(policy.Active, Is.True);
            Assert.That(policy.Entered, Is.True);
            Assert.That(policy.ControlledId, Is.EqualTo(UnitA));
        }

        [Test]
        public void AlwaysWhenSingle_EscIsNoOpAndNotConsumed()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.AlwaysWhenSingle);
            Tick(policy, Input(1));

            Tick(policy, Input(1, esc: true));

            Assert.That(policy.Active, Is.True);
            Assert.That(policy.ConsumedEsc, Is.False);
            Assert.That(policy.Exited, Is.False);
        }

        [Test]
        public void AlwaysWhenSingle_TwoSelected_Exits()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.AlwaysWhenSingle);
            Tick(policy, Input(1));

            Tick(policy, Input(2));

            Assert.That(policy.Active, Is.False);
            Assert.That(policy.Exited, Is.True);
        }

        [Test]
        public void AlwaysWhenSingle_SwapFollowsIdWithoutReentry()
        {
            var policy = new DirectControlModePolicy(DirectControlEntry.AlwaysWhenSingle);
            Tick(policy, Input(1));

            Tick(policy, Input(1, selectedId: UnitB));

            Assert.That(policy.Active, Is.True);
            Assert.That(policy.ControlledId, Is.EqualTo(UnitB));
            Assert.That(policy.Entered, Is.False);
            Assert.That(policy.Exited, Is.False);
        }

        [Test]
        public void EditionFlags_AreFrameLocal()
        {
            var policy = EnteredLatch();
            Assert.That(policy.Entered, Is.True);

            Tick(policy, Input(1));

            Assert.That(policy.Entered, Is.False);
            Assert.That(policy.Exited, Is.False);
            Assert.That(policy.ConsumedEsc, Is.False);
        }
    }
}
