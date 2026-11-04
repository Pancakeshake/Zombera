// P6: the three block outcomes through the real CombatEncounterManager melee resolution, with the
// production DirectDefenseState (the state machine UnitDirectDefense forwards to) holding the block.
// No product math is re-implemented; every number asserted comes from facts.md.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Core;
using Zombera.Factions;
using Zombera.OfflineCombat;

namespace Zombera.OfflineMeleeCombat.Tests
{
    [TestFixture]
    public sealed class P6BlockTests
    {
        /// <summary>
        ///     Adapter over the real <see cref="DirectDefenseState"/>: the same state machine
        ///     <see cref="UnitDirectDefense"/> forwards every call to, plus the production hold-drain
        ///     call. Only the MonoBehaviour wrapper and the input read are omitted.
        /// </summary>
        public sealed class ProductionBlockState : MonoBehaviour, IMeleeBlockState
        {
            private readonly DirectDefenseState _state = new(DirectDefenseTuning.Default);

            public int BreakCalls { get; private set; }
            public float LastLockoutSeconds { get; private set; }
            public float HoldDrained { get; private set; }
            public bool IsBlocking => _state.IsBlocking;
            public float BlockStartedTime => _state.BlockStartedTime;
            public bool IsBlockLockedOut => _state.IsBlockLockedOut;
            public bool IsStunned => _state.IsStunned;

            public void Hold(bool held) => _state.SetBlockHeld(held, Time.time);

            public void Tick(UnitStats stats)
            {
                _state.Tick(Time.time);
                if (!_state.IsBlocking || stats == null) return;

                var drain = DirectBlockStamina.HoldDrain(MeleeDefenseRules.HoldStaminaPerSecond, Time.deltaTime);
                HoldDrained += drain;
                stats.DrainStamina(drain);
            }

            public void ForceBlockBreak(float lockoutSeconds)
            {
                BreakCalls++;
                LastLockoutSeconds = lockoutSeconds;
                _state.ForceBlockBreak(lockoutSeconds, MeleeDefenseRules.BlockBreakStunSeconds, Time.time);
            }
        }

        private sealed class Round
        {
            public Unit Attacker;
            public Unit Defender;
            public ProductionBlockState Block;
            public FakeStunTarget Stun;
            public CombatTickResolvedEvent Tick;
            public UnitBlockedHitEvent? BlockedEvent;
            public int TickCount;
            public int BlockedEventCount;
            public int DamageApplications;
            public float HealthBefore;
            public float HealthAfter;
            public float StaminaBefore;
            public float StaminaAfter;
            public float HoldDrained;
            public bool Requested;

            public float HealthDelta => HealthBefore - HealthAfter;
            public float StaminaDelta => StaminaBefore - StaminaAfter;
        }

        [SetUp]
        public void SetUp()
        {
            FactionManager.Hostile = true;
            SimClockHost.Current = new SimClock();
            CoreEventBus.Clear();
            HealthLog.Clear();
        }

        private static void Reset(float startTime = 0f)
        {
            SimClockHost.Current = new SimClock();
            SimClockHost.Current.Reset(1f);
            if (startTime > 0f) SimClockHost.Current.Step(startTime);
            CoreEventBus.Clear();
            HealthLog.Clear();
        }

        /// <summary>
        ///     One player Blade light swing at the target. <paramref name="raiseAt"/> &lt; 0 means no
        ///     block (control). A non-negative value raises the real block state at that clock time via
        ///     the same <c>SetBlockHeld</c> entry point a player's RMB hold reaches.
        /// </summary>
        private static Round RunRound(float raiseAt, float stamina, bool holdBeforeSwing)
        {
            Reset();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 1, 1,
                MeleeClass.Blade, out _);
            var defender = MeleeSim.SpawnTarget("defender", UnitRole.Survivor, UnitFaction.Survivor);
            attacker.transform.position = Vector3.zero;
            attacker.transform.forward = Vector3.forward;
            defender.transform.position = new Vector3(0f, 0f, 1f);
            defender.transform.forward = new Vector3(0f, 0f, -1f);
            defender.Stats.Stamina = stamina;

            var block = defender.gameObject.AddComponent<ProductionBlockState>();
            var stun = attacker.gameObject.AddComponent<FakeStunTarget>();
            attacker.OptionalAI = stun;

            var round = new Round
            {
                Attacker = attacker,
                Defender = defender,
                Block = block,
                Stun = stun,
                StaminaBefore = defender.Stats.Stamina,
                HealthBefore = defender.Health.CurrentHealth
            };

            if (raiseAt >= 0f && holdBeforeSwing) block.Hold(true);

            var clock = SimClockHost.Current;
            var manager = MeleeSim.NewManager();
            manager.RandomSource = new SequenceRandomSource(0f, 0.5f); // hit, not critical
            var weapon = attacker.GetComponent<WeaponSystem>();
            round.Requested = manager.TryRequestDirectSwing(attacker, defender.Health,
                () => weapon.TryAttackTarget(defender.Health));

            var raised = raiseAt >= 0f && holdBeforeSwing;
            for (var frame = 0; frame < 240 && CoreEventBus.Resolved.Count == 0; frame++)
            {
                clock.Step(MeleeSim.StepSeconds);
                if (!raised && raiseAt >= 0f && clock.Time >= raiseAt)
                {
                    block.Hold(true);
                    raised = true;
                }

                block.Tick(defender.Stats);
                Reflect.Call(manager, "Update");
            }

            round.StaminaAfter = defender.Stats.Stamina;
            round.HealthAfter = defender.Health.CurrentHealth;
            round.HoldDrained = block.HoldDrained;
            round.DamageApplications = HealthLog.DamageApplied.Count;
            round.TickCount = CoreEventBus.Resolved.Count;
            if (round.TickCount > 0) round.Tick = CoreEventBus.Resolved[0];

            for (var i = 0; i < CoreEventBus.Published.Count; i++)
            {
                if (CoreEventBus.Published[i] is not UnitBlockedHitEvent blocked) continue;
                round.BlockedEventCount++;
                round.BlockedEvent = blocked;
            }

            return round;
        }

        [Test]
        public void Control_NoBlock_SameSwingHitsNormally_WithNoBlockedEvent()
        {
            var round = RunRound(-1f, 100f, false);

            Assert.That(round.Requested, Is.True, "the swing must be requested");
            Assert.That(round.TickCount, Is.EqualTo(1), "one CombatTickResolvedEvent per swing");
            Assert.That(round.BlockedEventCount, Is.EqualTo(0), "no block => no UnitBlockedHitEvent");
            Assert.That(round.HealthDelta, Is.EqualTo(18f).Within(1e-3f), "full Blade light damage");
            Assert.That(round.Tick.Damage, Is.EqualTo(18f).Within(1e-3f));
            Assert.That(round.Tick.DidHit, Is.True);
            Assert.That(round.Tick.IsGraze, Is.False);
            Assert.That(round.StaminaDelta, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(round.DamageApplications, Is.EqualTo(1));
        }

        [Test]
        public void BlockHeldLongBeforeImpact_IsBlocked_HalfDamage_EightStamina_OneEvent()
        {
            var round = RunRound(0f, 100f, true);

            Assert.That(round.Requested, Is.True);
            Assert.That(round.BlockedEventCount, Is.EqualTo(1), "one UnitBlockedHitEvent per blocked part");
            Assert.That(round.TickCount, Is.EqualTo(1), "one CombatTickResolvedEvent per swing");
            Assert.That(round.HealthDelta, Is.EqualTo(9f).Within(1e-3f), "18 x (1 - 0.50) at Melee 1");
            Assert.That(round.Tick.Damage, Is.EqualTo(9f).Within(1e-3f));
            Assert.That(round.Tick.DidHit, Is.True, "a blocked hit is still a landed hit");
            Assert.That(round.Tick.IsGraze, Is.False);
            Assert.That(round.BlockedEvent.HasValue, Is.True);
            Assert.That(round.BlockedEvent.Value.Defender, Is.SameAs(round.Defender));
            Assert.That(round.BlockedEvent.Value.Attacker, Is.SameAs(round.Attacker));
            Assert.That(round.BlockedEvent.Value.Position, Is.EqualTo(round.Defender.transform.position));
            Assert.That(round.BlockedEvent.Value.DamageAfterBlock, Is.EqualTo(9f).Within(1e-3f));
            Assert.That(round.BlockedEvent.Value.Parried, Is.False);
            Assert.That(round.StaminaDelta, Is.EqualTo(8f + round.HoldDrained).Within(1e-3f),
                "light block costs 8 plus the 2/s hold drain");
            Assert.That(round.Block.BreakCalls, Is.EqualTo(0));
            Assert.That(round.DamageApplications, Is.EqualTo(1));
        }

        [Test]
        public void BlockRaisedInsideParryWindow_IsParried_ZeroDamage_EightStamina_OneEvent()
        {
            // Swing requested at 0, block raised at 0.2, contact at ~0.283 (17 x 1/60):
            // elapsed ~0.083 s, inside the 0.10 s window at Melee 1.
            var round = RunRound(0.2f, 100f, false);

            Assert.That(round.Requested, Is.True);
            Assert.That(round.BlockedEventCount, Is.EqualTo(1));
            Assert.That(round.TickCount, Is.EqualTo(1));
            Assert.That(round.HealthDelta, Is.EqualTo(0f).Within(1e-3f), "a parry takes no damage");
            Assert.That(round.Tick.Damage, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(round.Tick.DidHit, Is.True, "the hit landed, the block negated it");
            Assert.That(round.BlockedEvent.HasValue, Is.True);
            Assert.That(round.BlockedEvent.Value.DamageAfterBlock, Is.EqualTo(0f));
            Assert.That(round.BlockedEvent.Value.Parried, Is.True);
            Assert.That(round.BlockedEvent.Value.Defender, Is.SameAs(round.Defender));
            Assert.That(round.BlockedEvent.Value.Attacker, Is.SameAs(round.Attacker));
            Assert.That(round.Stun.LastStunSeconds, Is.EqualTo(0.6f).Within(1e-4f),
                "a parry stuns the attacker for 0.6 s");
            Assert.That(round.StaminaDelta, Is.EqualTo(8f + round.HoldDrained).Within(1e-3f),
                "a parry still pays the block cost plus the hold drain");
            Assert.That(round.Block.BreakCalls, Is.EqualTo(0));
            Assert.That(round.DamageApplications, Is.EqualTo(0), "zero damage is never applied");
        }

        [Test]
        public void HoldDrainBelowCost_BreaksTheHeldBlock_FullDamage_NoBlockCost_OneSecondLockout()
        {
            // Raised at the 8-stamina minimum; 2/s hold drain over the ~0.283 s windup leaves
            // ~7.43 < 8 at contact, so the hit breaks the block.
            var round = RunRound(0f, 8f, true);

            Assert.That(round.Requested, Is.True);
            Assert.That(round.BlockedEventCount, Is.EqualTo(1));
            Assert.That(round.TickCount, Is.EqualTo(1));
            Assert.That(round.HealthDelta, Is.EqualTo(18f).Within(1e-3f), "a broken block takes full damage");
            Assert.That(round.Tick.Damage, Is.EqualTo(18f).Within(1e-3f));
            Assert.That(round.BlockedEvent.HasValue, Is.True);
            Assert.That(round.BlockedEvent.Value.DamageAfterBlock, Is.EqualTo(18f).Within(1e-3f));
            Assert.That(round.BlockedEvent.Value.Parried, Is.False);
            Assert.That(round.Block.BreakCalls, Is.EqualTo(1), "the manager calls ForceBlockBreak once");
            Assert.That(round.Block.LastLockoutSeconds, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(round.Block.IsBlocking, Is.False, "a broken block drops");
            Assert.That(round.Block.IsBlockLockedOut, Is.True, "and refuses a re-raise for 1 s");
            Assert.That(round.StaminaDelta, Is.EqualTo(round.HoldDrained).Within(1e-3f),
                "a break spends no block stamina; only the hold drain is gone");
            Assert.That(round.DamageApplications, Is.EqualTo(1));
        }

        [Test]
        public void BreakPrecedence_BelowCostInsideParryWindow_StillBreaks()
        {
            // Raised at 0.2 (inside the window at contact) but the hold has drained 8 -> ~7.83 < 8.
            var round = RunRound(0.2f, 8f, false);

            Assert.That(round.Requested, Is.True);
            Assert.That(round.BlockedEventCount, Is.EqualTo(1));
            Assert.That(round.BlockedEvent.Value.Parried, Is.False, "break is tested before the parry window");
            Assert.That(round.BlockedEvent.Value.DamageAfterBlock, Is.EqualTo(18f).Within(1e-3f));
            Assert.That(round.HealthDelta, Is.EqualTo(18f).Within(1e-3f));
            Assert.That(round.Block.BreakCalls, Is.EqualTo(1));
        }
    }
}
