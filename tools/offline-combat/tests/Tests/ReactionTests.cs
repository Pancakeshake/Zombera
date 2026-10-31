#if REACT_VARIANT
using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.OfflineCombat;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     Brief 18 proofs, run against the react copy of ZombieAnimationController.CombatEvents.cs: the reaction
    ///     restarts on the hit frame instead of queueing a trigger, and the reaction hint carries THIS hit's
    ///     damage/stun (the resolved-event cache still holds the previous hit's).
    /// </summary>
    [TestFixture]
    public sealed class ReactionTests
    {
        private SimClock _clock;
        private GameObject _go;
        private Unit _unit;
        private UnitHealth _health;
        private Animator _animator;
        private ZombieAnimationController _controller;

        [SetUp]
        public void SetUp()
        {
            _clock = new SimClock();
            _clock.Reset(1f);
            SimClockHost.Current = _clock;
            Debug.Messages.Clear();
            ZombieAnimationController.AppliedVariants.Clear();

            _go = new GameObject("reaction-zombie");
            _unit = _go.AddComponent<Unit>();
            _unit.Role = UnitRole.Zombie;
            _unit.Faction = UnitFaction.Zombie;
            _unit.IsAlive = true;
            _health = _go.AddComponent<UnitHealth>();
            _health.Owner = _unit;
            _unit.Health = _health;
            _animator = _go.AddComponent<Animator>();
            _animator.parameters = new[]
            {
                new AnimatorControllerParameter
                {
                    name = "HitTrigger", type = AnimatorControllerParameterType.Trigger
                }
            };
            _controller = _go.AddComponent<ZombieAnimationController>();
            Reflect.Set(_controller, "unit", _unit);
            Reflect.Set(_controller, "unitHealth", _health);
            Reflect.Set(_controller, "animator", _animator);
            _clock.Step(1f / 60f);
        }

        [Test]
        [Category("React")]
        public void React_TwoHits300msApart_RestartTheReactionOnEachHitFrame()
        {
            _animator.KnownStates.Add(Animator.StringToHash("Hit"));
            var first = _clock.Time;

            Reflect.Call(_controller, "TriggerHit", CombatReactionArea.Chest, 10f, 0f);
            _clock.Step(0.3f);
            Reflect.Call(_controller, "TriggerHit", CombatReactionArea.Chest, 10f, 0f);

            Assert.That(_animator.CrossFades.Count, Is.EqualTo(2), "each landed hit must play a reaction");
            Assert.That(_animator.CrossFadeTimes[1] - _animator.CrossFadeTimes[0], Is.EqualTo(0.3f).Within(1e-4f),
                "the second reaction plays at the second hit, not when the first exits");
            Assert.That(_animator.CrossFadeTimes[0], Is.EqualTo(first).Within(1e-4f));
            Assert.That(_animator.CurrentShortNameHash, Is.EqualTo(Animator.StringToHash("Hit")));
            Assert.That(_animator.SetTriggers, Is.Empty, "no trigger may be left queued");
            Assert.That(_animator.Triggers, Is.Empty, "the reaction must not go through SetTrigger");
            Assert.That(_animator.TriggerResets.Count, Is.EqualTo(2), "the trigger is cleared with each restart");
        }

        [Test]
        [Category("React")]
        public void React_HeavyThenLight_SecondReactionIsWeightedByTheSecondHitsDamage()
        {
            _animator.KnownStates.Add(Animator.StringToHash("Hit"));
            var heavy = new AnimationClip { name = "Hit_Chest_Heavy" };
            var light = new AnimationClip { name = "Hit_Chest_Light" };
            Reflect.Set(_controller, "baseHitClip", heavy);
            var variants = (List<AnimationClip>)Reflect.Get(_controller, "_hitVariants");
            variants.Add(heavy);
            variants.Add(light);
            Reflect.Set(_controller, "weightedHitReactionRules", RuleArray(Rule("heavy", 1000f, 0.5f), Rule("light", 1000f, 0f)));
            Reflect.Set(_controller, "unmatchedHitReactionBaseWeight", 0f);

            // Hit 1 (heavy) resolves; the event cache is published after the damage and holds this hit.
            Reflect.Call(_controller, "HandleCombatTickResolved", Resolved(20f));
            _clock.Step(0.1f); // inside the 0.25 s cache TTL

            // Control: with only the stale cache alive, a light second hit would use the heavy first hit's numbers.
            Reflect.Call(_controller, "HandleDamaged", 2f);
            Assert.That(ZombieAnimationController.AppliedVariants[ZombieAnimationController.AppliedVariants.Count - 1],
                Is.SameAs(heavy), "control: the event cache is the previous hit's numbers");

            // Hit 2 (light) lands 0.3 s after hit 1 and registers its own hint before applying damage.
            _clock.Step(0.2f);
            CombatAttackPresentationRegistry.RegisterIncomingReactionHint(_unit, CombatReactionArea.Chest, 2f, 0f);
            Reflect.Call(_controller, "HandleDamaged", 2f);

            Assert.That(ZombieAnimationController.AppliedVariants[ZombieAnimationController.AppliedVariants.Count - 1],
                Is.SameAs(light), "the second reaction must be weighted by the second hit's damage");
            Assert.That(_animator.CrossFades.Count, Is.EqualTo(2), "restart, never queue");
        }

        [Test]
        [Category("React")]
        public void React_MissingHitState_FallsBackToTheTriggerAndLogsOnce()
        {
            _animator.KnownStates.Add(Animator.StringToHash("Idle")); // the controller has no Hit state

            Reflect.Call(_controller, "TriggerHit", CombatReactionArea.Chest, 10f, 0f);
            _clock.Step(0.3f);
            Reflect.Call(_controller, "TriggerHit", CombatReactionArea.Chest, 10f, 0f);

            Assert.That(_animator.CrossFades, Is.Empty, "no state to cross-fade to");
            Assert.That(_animator.Triggers.Count, Is.EqualTo(2), "today's trigger still plays");
            Assert.That(CountMessages("hit reaction state"), Is.EqualTo(1), "the fallback warns once");
        }

        private CombatTickResolvedEvent Resolved(float damage)
        {
            return new CombatTickResolvedEvent
            {
                Attacker = null,
                Defender = _unit,
                DidHit = true,
                Damage = damage,
                AttackerStunChance01 = 0f,
                PreferredReactionArea = CombatReactionArea.Default
            };
        }

        private static object Rule(string keyword, float baseWeight, float minDamage01)
        {
            var type = RuleType();
            var rule = Activator.CreateInstance(type);
            type.GetField("clipNameKeywords").SetValue(rule, new[] { keyword });
            type.GetField("baseWeight").SetValue(rule, baseWeight);
            type.GetField("minDamage01").SetValue(rule, minDamage01);
            return rule;
        }

        private static Array RuleArray(params object[] rules)
        {
            var array = Array.CreateInstance(RuleType(), rules.Length);
            for (var i = 0; i < rules.Length; i++) array.SetValue(rules[i], i);
            return array;
        }

        private static Type RuleType()
        {
            var type = typeof(ZombieAnimationController).GetNestedType("WeightedHitReactionRule",
                BindingFlags.NonPublic);
            Assert.That(type, Is.Not.Null, "the controller's weighting rule type must exist");
            return type;
        }

        private static int CountMessages(string token)
        {
            var count = 0;
            foreach (var message in Debug.Messages) if (message.Contains(token)) count++;
            return count;
        }
    }
}
#endif
