// P7d: the pure E tap/hold state machine, the choice order/re-check, and the get-up acting hold.
// Real UnitKnockout/UnitRestraint/KoBodyRules are compiled; Unit and PlayerAnimationController are stubs.
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Interaction;
using Zombera.OfflineCombat;

namespace Zombera.OfflineMeleeCombat.P7
{
    public sealed partial class P7KoBodyTests
    {
        // ── E press tracker ─────────────────────────────────────────────────────────────

        [Test]
        public void K1_Tap_Releases_Before_The_Threshold()
        {
            var tracker = new KoBodyPressTracker();
            tracker.Begin(10f);

            Assert.That(tracker.Tick(10.1f, true, true, true, true), Is.EqualTo(KoBodyPressResult.None));
            Assert.That(tracker.Tick(10.2f, false, true, true, true), Is.EqualTo(KoBodyPressResult.Tap));
            Assert.That(tracker.IsTracking, Is.False, "a tap resolves once and stops tracking");
        }

        [Test]
        public void K2_Hold_Opens_Once_When_The_Threshold_Is_Reached()
        {
            var tracker = new KoBodyPressTracker();
            tracker.Begin(0f);

            Assert.That(tracker.Tick(0.2f, true, true, true, true), Is.EqualTo(KoBodyPressResult.None));
            Assert.That(tracker.Tick(KoBodyRules.HoldSeconds, true, true, true, true),
                Is.EqualTo(KoBodyPressResult.Hold));
            Assert.That(tracker.Tick(KoBodyRules.HoldSeconds + 0.5f, true, true, true, true),
                Is.EqualTo(KoBodyPressResult.None), "a hold is emitted once, not every frame");
        }

        [Test]
        public void K3_Release_On_The_Threshold_Frame_Is_A_Hold()
        {
            var tracker = new KoBodyPressTracker();
            tracker.Begin(0f);

            Assert.That(tracker.Tick(KoBodyRules.HoldSeconds, false, true, true, true),
                Is.EqualTo(KoBodyPressResult.Hold),
                "the threshold was reached, so this release is not a tap");
        }

        [Test]
        public void K4_Invalid_Target_Or_Out_Of_Reach_Cancels()
        {
            var woke = new KoBodyPressTracker();
            woke.Begin(0f);
            Assert.That(woke.Tick(0.1f, true, false, true, true), Is.EqualTo(KoBodyPressResult.Cancelled),
                "woke or died mid-hold: no action");

            var outOfReach = new KoBodyPressTracker();
            outOfReach.Begin(0f);
            Assert.That(outOfReach.Tick(KoBodyRules.HoldSeconds, true, true, false, true),
                Is.EqualTo(KoBodyPressResult.Cancelled),
                "reached the threshold but the body left reach: no loot and no panel");

            var tapOutOfReach = new KoBodyPressTracker();
            tapOutOfReach.Begin(0f);
            Assert.That(tapOutOfReach.Tick(0.1f, false, true, false, true),
                Is.EqualTo(KoBodyPressResult.Tap),
                "a tap out of reach is still a tap; Execute walks to the body");
        }

        [Test]
        public void K5_Focus_Lost_Cancels_Without_Acting()
        {
            var tracker = new KoBodyPressTracker();
            tracker.Begin(0f);

            Assert.That(tracker.Tick(0.1f, true, true, true, false),
                Is.EqualTo(KoBodyPressResult.Cancelled));
            Assert.That(tracker.IsTracking, Is.False);
        }

        // ── choice order and click-time re-check ────────────────────────────────────────

        [Test]
        public void K6_Options_Put_Free_Or_Tie_First_And_Kill_Second()
        {
            var actor = Spawn("actor", Vector3.zero);
            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var knockout = Knock(target, 60f);
            var options = new KoBodyAction[KoBodyChoiceModel.MaxOptions];

            Assert.That(KoBodyChoiceModel.FillOptions(target, options), Is.EqualTo(3));
            Assert.That(options[0], Is.EqualTo(KoBodyAction.Tie), "unconscious: tie leads");
            Assert.That(options[1], Is.EqualTo(KoBodyAction.Kill), "kill is second, never the default");
            Assert.That(options[2], Is.EqualTo(KoBodyAction.Cancel), "cancel is always offered");

            var restraint = UnitRestraint.GetOrAdd(target);
            Assert.That(restraint.TryTie(actor), Is.True);
            Assert.That(KoBodyChoiceModel.FillOptions(target, options), Is.EqualTo(3));
            Assert.That(options[0], Is.EqualTo(KoBodyAction.Free), "tied: free leads");
            Assert.That(options[1], Is.EqualTo(KoBodyAction.Kill), "kill is still second");
            Assert.That(options[2], Is.EqualTo(KoBodyAction.Cancel));
            Assert.That(knockout.IsOut, Is.True);
        }

        [Test]
        public void K7_Selection_Rechecks_Eligibility_At_Click_Time()
        {
            var actor = Spawn("actor", Vector3.zero);
            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var knockout = Knock(target, 60f);

            Assert.That(KoBodyChoiceModel.IsActionAllowed(KoBodyAction.Tie, target), Is.True,
                "control: tie is legal while unconscious");
            Assert.That(KoBodyChoiceModel.IsActionAllowed(KoBodyAction.Free, target), Is.False);

            knockout.Wake();
            Assert.That(KoBodyChoiceModel.IsActionAllowed(KoBodyAction.Tie, target), Is.False,
                "the body woke after the panel opened: tie is refused now");
            Assert.That(KoBodyChoiceModel.IsActionAllowed(KoBodyAction.Kill, target), Is.False);
            Assert.That(KoBodyChoiceModel.IsActionAllowed(KoBodyAction.Cancel, target), Is.True,
                "cancel is always legal");
        }

        // ── get-up acting hold ──────────────────────────────────────────────────────────

        [Test]
        public void K8_GetUp_Holds_Acting_For_The_Clip_Then_Resumes()
        {
            var unit = Spawn("unit", Vector3.zero);
            var animation = unit.gameObject.AddComponent<PlayerAnimationController>();
            var knockout = Knock(unit, 10f);

            Assert.That(animation.KnockedOut, Is.True, "the fall bool is pushed while out");

            _clock.Step(11f);
            Reflect.Call(knockout, "Update");

            Assert.That(knockout.IsOut, Is.False);
            Assert.That(Count<KnockoutEnded>(), Is.EqualTo(1), "KnockoutEnded still fires at wake");
            Assert.That(knockout.IsGettingUp, Is.True);
            Assert.That(animation.KnockedOut, Is.False, "the get-up clip starts at wake");
            Assert.That(unit.Controller.IsKnockedOut, Is.True, "acting is held through the clip");

            _clock.Step(UnitKnockout.GetUpSeconds - 0.1f);
            Reflect.Call(knockout, "Update");
            Assert.That(unit.Controller.IsKnockedOut, Is.True, "not released before the clip ends");

            _clock.Step(0.2f);
            Reflect.Call(knockout, "Update");
            Assert.That(knockout.IsGettingUp, Is.False);
            Assert.That(unit.Controller.IsKnockedOut, Is.False, "acting resumes after the clip");
        }

        [Test]
        public void K9_Death_During_GetUp_Cancels_It_Without_Another_Wake()
        {
            var unit = Spawn("unit", Vector3.zero);
            var knockout = Knock(unit, 10f);
            _clock.Step(11f);
            Reflect.Call(knockout, "Update");
            Assert.That(knockout.IsGettingUp, Is.True, "control: the get-up is playing");

            unit.Health.TakeDamage(999999f);
            Assert.That(knockout.IsGettingUp, Is.False, "death cancels the get-up");
            Assert.That(unit.Controller.IsKnockedOut, Is.False, "a corpse is not held by the get-up");
            Assert.That(Count<KnockoutEnded>(), Is.EqualTo(1), "no second wake is published");

            _clock.Step(5f);
            Reflect.Call(knockout, "Update");
            Assert.That(Count<KnockoutEnded>(), Is.EqualTo(1));
        }

        [Test]
        public void K10_Repeat_KO_During_GetUp_Cancels_And_Reenters_The_Fall()
        {
            var unit = Spawn("unit", Vector3.zero);
            var animation = unit.gameObject.AddComponent<PlayerAnimationController>();
            var knockout = Knock(unit, 10f);
            _clock.Step(11f);
            Reflect.Call(knockout, "Update");
            Assert.That(knockout.IsGettingUp, Is.True);

            knockout.Apply(5f);
            Assert.That(knockout.IsGettingUp, Is.False, "a repeat KO cancels the get-up");
            Assert.That(knockout.IsOut, Is.True);
            Assert.That(animation.KnockedOut, Is.True, "the fall bool is pushed again");
            Assert.That(unit.Controller.IsKnockedOut, Is.True);
        }

        [Test]
        public void K11_Wake_While_Tied_Stays_Down_And_Gets_Up_After_Free()
        {
            var actor = Spawn("actor", Vector3.zero);
            var target = Spawn("target", new Vector3(0f, 0f, 1f));
            var animation = target.gameObject.AddComponent<PlayerAnimationController>();
            var knockout = Knock(target, 10f);
            var restraint = UnitRestraint.GetOrAdd(target);
            Assert.That(restraint.TryTie(actor), Is.True);

            _clock.Step(11f);
            Reflect.Call(knockout, "Update");

            Assert.That(knockout.IsOut, Is.False, "the timer woke the unit");
            Assert.That(knockout.IsRestrained, Is.True);
            Assert.That(knockout.IsGettingUp, Is.False, "a tied body does not get up");
            Assert.That(animation.KnockedOut, Is.True, "the fall bool stays on while tied");
            Assert.That(target.Controller.IsKnockedOut, Is.True);

            Assert.That(restraint.TryFree(actor), Is.True);
            Assert.That(knockout.IsGettingUp, Is.True, "freeing starts the get-up now");
            Assert.That(animation.KnockedOut, Is.False);
            Assert.That(target.Controller.IsKnockedOut, Is.True);

            _clock.Step(UnitKnockout.GetUpSeconds + 0.1f);
            Reflect.Call(knockout, "Update");
            Assert.That(target.Controller.IsKnockedOut, Is.False, "released after the clip");
        }
    }
}
