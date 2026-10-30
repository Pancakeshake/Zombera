// Scope: EditMode coverage for the pure stealth cue selector, the stub contract and the no-event control.

#region

using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.AI.Perception.Actions;
using Zombera.Characters;
using Zombera.Core;

#endregion

namespace Zombera.Audio.Tests
{
    public sealed class SfxStealthCueSelectorTests
    {
        private const float At = 10f;

        private static SfxStealthCueResult Select(SfxStealthCueSelector selector, StealthActionKind kind,
            StealthActionPhase phase, bool success, int actorId = 7, float time = At)
        {
            return selector.Select(kind, phase, success, true, actorId, time);
        }

        private static SfxStealthCueResult SelectNoActor(SfxStealthCueSelector selector, StealthActionKind kind,
            StealthActionPhase phase, bool success, float time = At)
        {
            return selector.Select(kind, phase, success, false, 0, time);
        }

        [Test]
        public void AssassinateResolved_Success_PlaysKnifeStab()
        {
            var result = Select(new SfxStealthCueSelector(), StealthActionKind.TakedownAssassinate,
                StealthActionPhase.Resolved, true);

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result.First, Is.EqualTo(SfxCueKind.TakedownKnifeStab));
            Assert.That(result.Second, Is.EqualTo(SfxCueKind.None));
        }

        [Test]
        public void KnockoutStart_PlaysChokeAndRemembersTheActor()
        {
            var selector = new SfxStealthCueSelector();

            var result = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false);

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result.First, Is.EqualTo(SfxCueKind.TakedownChoke));
            Assert.That(selector.Count, Is.EqualTo(1));
        }

        [Test]
        public void ChokeStartThenResolved_PlaysBodyFallOnly()
        {
            var selector = new SfxStealthCueSelector();
            Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false, 7, At);

            var result = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Resolved, true,
                7, At + 2.5f);

            Assert.That(result.Count, Is.EqualTo(1), "a choke already played its struggle");
            Assert.That(result.First, Is.EqualTo(SfxCueKind.BodyFall));
            Assert.That(result.Second, Is.EqualTo(SfxCueKind.None));
            Assert.That(selector.Count, Is.Zero, "the record is consumed");
        }

        [Test]
        public void KnockoutResolvedWithoutStart_PlaysBodyFallThenBluntHit()
        {
            var result = Select(new SfxStealthCueSelector(), StealthActionKind.TakedownKnockout,
                StealthActionPhase.Resolved, true);

            Assert.That(result.Count, Is.EqualTo(2));
            Assert.That(result.First, Is.EqualTo(SfxCueKind.BodyFall));
            Assert.That(result.Second, Is.EqualTo(SfxCueKind.TakedownBluntHit));
        }

        [Test]
        public void AssassinateResolved_Failure_PlaysFailStruggle()
        {
            var result = Select(new SfxStealthCueSelector(), StealthActionKind.TakedownAssassinate,
                StealthActionPhase.Resolved, false);

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result.First, Is.EqualTo(SfxCueKind.TakedownFailStruggle));
        }

        [Test]
        public void FailedChoke_PlaysFailStruggleAndClearsTheRecord()
        {
            var selector = new SfxStealthCueSelector();
            Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false);

            var failed = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Resolved, false,
                7, At + 2.5f);
            var next = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Resolved, true,
                7, At + 3f);

            Assert.That(failed.First, Is.EqualTo(SfxCueKind.TakedownFailStruggle));
            Assert.That(failed.Count, Is.EqualTo(1));
            Assert.That(selector.Count, Is.Zero, "the failed act cleared the choke record");
            Assert.That(next.Count, Is.EqualTo(2), "the next success is blunt, not a pair");
            Assert.That(next.Second, Is.EqualTo(SfxCueKind.TakedownBluntHit));
        }

        [TestCase(StealthActionPhase.Start)]
        [TestCase(StealthActionPhase.Resolved)]
        public void AlarmShout_PlaysInEitherPhase(StealthActionPhase phase)
        {
            var result = Select(new SfxStealthCueSelector(), StealthActionKind.AlarmShout, phase, false);

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result.First, Is.EqualTo(SfxCueKind.VoiceAlarmShout));
        }

        [Test]
        public void PickpocketResolved_Failure_PlaysFumble()
        {
            var result = Select(new SfxStealthCueSelector(), StealthActionKind.Pickpocket,
                StealthActionPhase.Resolved, false);

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result.First, Is.EqualTo(SfxCueKind.PickpocketFumble));
        }

        [Test]
        public void PickpocketResolved_Success_IsSilent()
        {
            var result = Select(new SfxStealthCueSelector(), StealthActionKind.Pickpocket,
                StealthActionPhase.Resolved, true);

            Assert.That(result.Count, Is.Zero, "a silent theft plays nothing");
        }

        [TestCase(StealthActionKind.Pickpocket)]
        [TestCase(StealthActionKind.TakedownAssassinate)]
        public void StartPhaseOnAnActThatOnlyResolves_IsSilent(StealthActionKind kind)
        {
            var result = Select(new SfxStealthCueSelector(), kind, StealthActionPhase.Start, true);

            Assert.That(result.Count, Is.Zero);
        }

        [Test]
        public void ChokeStartSixSecondsBeforeResolved_IsTreatedAsBlunt()
        {
            var selector = new SfxStealthCueSelector();
            Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false, 7, At);

            var result = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Resolved, true,
                7, At + 6f);

            Assert.That(result.Count, Is.EqualTo(2));
            Assert.That(result.Second, Is.EqualTo(SfxCueKind.TakedownBluntHit), "the paired choke window expired");
            Assert.That(selector.Count, Is.Zero, "the stale record was cleared");
        }

        [Test]
        public void TwoActorsInterleaved_PairIndependently()
        {
            var selector = new SfxStealthCueSelector();
            Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false, 11, At);
            Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false, 12, At + 0.5f);

            var first = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Resolved, true,
                11, At + 2.5f);
            var second = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Resolved, true,
                12, At + 3f);
            var third = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Resolved, true,
                13, At + 3.5f);

            Assert.That(first.Count, Is.EqualTo(1), "actor 11 choked");
            Assert.That(second.Count, Is.EqualTo(1), "actor 12 choked");
            Assert.That(third.Count, Is.EqualTo(2), "actor 13 never started a choke");
            Assert.That(selector.Count, Is.Zero);
        }

        [Test]
        public void NullActor_KnockoutStart_PlaysChokeButPairsNothing()
        {
            var selector = new SfxStealthCueSelector();

            var start = SelectNoActor(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false);
            var resolved = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Resolved, true,
                0, At + 2.5f);

            Assert.That(start.First, Is.EqualTo(SfxCueKind.TakedownChoke));
            Assert.That(selector.Count, Is.Zero, "a null actor has no id to remember");
            Assert.That(resolved.Count, Is.EqualTo(2), "a null-actor knockout is blunt");
            Assert.That(resolved.Second, Is.EqualTo(SfxCueKind.TakedownBluntHit));
        }

        [Test]
        public void NullActor_KnockoutResolved_IsTreatedAsBlunt()
        {
            var result = SelectNoActor(new SfxStealthCueSelector(), StealthActionKind.TakedownKnockout,
                StealthActionPhase.Resolved, true);

            Assert.That(result.Count, Is.EqualTo(2));
            Assert.That(result.First, Is.EqualTo(SfxCueKind.BodyFall));
            Assert.That(result.Second, Is.EqualTo(SfxCueKind.TakedownBluntHit));
        }

        [TestCase(int.MinValue)]
        [TestCase(-987654)]
        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(123456)]
        [TestCase(int.MaxValue)]
        public void AnyIntActorId_Pairs(int actorId)
        {
            var selector = new SfxStealthCueSelector();
            Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false, actorId, At);

            var result = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Resolved, true,
                actorId, At + 2.5f);

            Assert.That(result.Count, Is.EqualTo(1), "the same id must pair, whatever its value");
            Assert.That(result.First, Is.EqualTo(SfxCueKind.BodyFall));
        }

        [Test]
        public void Reset_ForgetsPendingChokes()
        {
            var selector = new SfxStealthCueSelector();
            Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false);

            selector.Reset();
            var result = Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Resolved, true,
                7, At + 2.5f);

            Assert.That(selector.Count, Is.Zero);
            Assert.That(result.Count, Is.EqualTo(2), "a reset choke pairs nothing");
        }

        [Test]
        public void NonPositiveCapacity_IsClampedToOne()
        {
            var selector = new SfxStealthCueSelector(0);
            Assert.That(selector.Capacity, Is.EqualTo(1));

            Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false, 1, At);
            Select(selector, StealthActionKind.TakedownKnockout, StealthActionPhase.Start, false, 2, At + 0.1f);

            Assert.That(selector.Count, Is.LessThanOrEqualTo(selector.Capacity));
        }

        [Test]
        public void Control_NoStealthEvent_SelectorIsNotConsultedAndCombatCuesAreUnchanged()
        {
            var selector = new SfxStealthCueSelector();

            Assert.That(selector.Consultations, Is.Zero, "no stealth event reached the selector");
            Assert.That(selector.Count, Is.Zero);
            Assert.That(typeof(SfxStealthCueSelector).GetEvents(), Is.Empty, "the selector subscribes to nothing");

            Assert.That(SfxRouting.ForTickResolved(true), Is.EqualTo(SfxCueKind.MeleeHitFlesh));
            Assert.That(SfxRouting.ForBlockedHit(), Is.EqualTo(SfxCueKind.MeleeBlock));
            Assert.That(SfxRouting.ForDodge(), Is.EqualTo(SfxCueKind.MeleeDodge));
        }

        /// <summary>
        ///     Compile-time contract: this test and <c>SfxGameplayBridge.Stealth.cs</c> compile against the
        ///     harness-only stub, and every member the bridge reads must exist on the event.
        /// </summary>
        [Test]
        public void Contract_StealthActionEventCarriesEveryMemberTheBridgeReads()
        {
            var type = typeof(StealthActionEvent);

            Assert.That(type.GetField("Actor")?.FieldType, Is.EqualTo(typeof(Unit)));
            Assert.That(type.GetField("Target")?.FieldType, Is.EqualTo(typeof(Unit)));
            Assert.That(type.GetField("CivilianId")?.FieldType, Is.EqualTo(typeof(int)));
            Assert.That(type.GetField("PersonId")?.FieldType, Is.EqualTo(typeof(int)));
            Assert.That(type.GetField("Kind")?.FieldType, Is.EqualTo(typeof(StealthActionKind)));
            Assert.That(type.GetField("Phase")?.FieldType, Is.EqualTo(typeof(StealthActionPhase)));
            Assert.That(type.GetField("Success")?.FieldType, Is.EqualTo(typeof(bool)));
            Assert.That(type.GetField("Position")?.FieldType, Is.EqualTo(typeof(Vector3)));
            Assert.That(type.GetInterfaces(), Does.Contain(typeof(IGameEvent)));

            Assert.That(Enum.GetValues(typeof(StealthActionKind)).Length, Is.EqualTo(4));
            Assert.That(Enum.GetValues(typeof(StealthActionPhase)).Length, Is.EqualTo(2));
        }
    }
}
