// Scope: offline tests for the pure direct-control firearm trigger latch.

#region

using NUnit.Framework;
using Zombera.World.Input;

#endregion

namespace Zombera.Tests.DirectControl
{
    public sealed class DirectFirearmTriggerTests
    {
        private static DirectFirearmTrigger NewTrigger()
        {
            return new DirectFirearmTrigger();
        }

        [Test]
        public void Press_Fires()
        {
            var trigger = NewTrigger();

            trigger.Update(true, true, false);

            Assert.That(trigger.Firing, Is.True);
        }

        [Test]
        public void Held_KeepsFiring()
        {
            var trigger = NewTrigger();

            trigger.Update(true, true, false);
            trigger.Update(true, true, false);
            trigger.Update(true, true, false);

            Assert.That(trigger.Firing, Is.True);
        }

        [Test]
        public void Release_StopsFiring()
        {
            var trigger = NewTrigger();
            trigger.Update(true, true, false);

            trigger.Update(true, false, false);

            Assert.That(trigger.Firing, Is.False);
        }

        [Test]
        public void RefusedPress_StaysNotFiringWhileHeld()
        {
            var trigger = NewTrigger();

            trigger.Update(true, true, true);
            trigger.Update(true, true, false);
            trigger.Update(true, true, false);

            Assert.That(trigger.Firing, Is.False, "a refused press needs a release and a new press");
        }

        [Test]
        public void RefusedPress_RepressFires()
        {
            var trigger = NewTrigger();
            trigger.Update(true, true, true);

            trigger.Update(true, false, false);
            trigger.Update(true, true, false);

            Assert.That(trigger.Firing, Is.True);
        }

        [Test]
        public void NoFirearm_NeverFires()
        {
            var trigger = NewTrigger();

            trigger.Update(false, true, false);
            trigger.Update(false, true, false);

            Assert.That(trigger.Firing, Is.False);
        }

        [Test]
        public void FirearmMidHold_DoesNotFireUntilRepress()
        {
            var trigger = NewTrigger();
            trigger.Update(false, true, false);

            trigger.Update(true, true, false);

            Assert.That(trigger.Firing, Is.False, "the hold began without a firearm, so it is not a press");

            trigger.Update(true, false, false);
            trigger.Update(true, true, false);

            Assert.That(trigger.Firing, Is.True);
        }

        [Test]
        public void LosingFirearm_StopsFiring()
        {
            var trigger = NewTrigger();
            trigger.Update(true, true, false);

            trigger.Update(false, true, false);

            Assert.That(trigger.Firing, Is.False);
        }

        [Test]
        public void IsPress_IsTrueOnlyOnTheRisingEdge_AndChangesNothing()
        {
            var trigger = NewTrigger();

            Assert.That(trigger.IsPress(true), Is.True, "first held frame is a press");
            Assert.That(trigger.IsPress(true), Is.True, "IsPress is a pure read, so the edge is still pending");
            Assert.That(trigger.Firing, Is.False, "IsPress must not fire");

            trigger.Update(true, true, false);

            Assert.That(trigger.IsPress(true), Is.False, "the update consumed the edge");
            Assert.That(trigger.IsPress(false), Is.False, "released is never a press");
        }

        [Test]
        public void Reset_ClearsFiringAndMakesNextHeldAPress()
        {
            var trigger = NewTrigger();
            trigger.Update(true, true, false);

            trigger.Reset();

            Assert.That(trigger.Firing, Is.False);
            Assert.That(trigger.IsPress(true), Is.True);

            trigger.Update(true, true, false);

            Assert.That(trigger.Firing, Is.True);
        }
    }
}
