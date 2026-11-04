using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Combat;
using Zombera.Core;
using Zombera.OfflineCombat;

namespace Zombera.OfflineMeleeP8
{
    /// <summary>
    /// Bug 9: a click-move must end a fight a zombie opened, not be cancelled by the next round's Stop().
    /// These tests link the real CombatEncounterManager source; only Unity/domain collaborators are shims.
    /// </summary>
    [TestFixture]
    public sealed class P8LeaveEncounterTests
    {
        [SetUp]
        public void SetUp()
        {
            DirectControlRegistry.Reset();
            HealthLog.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            DirectControlRegistry.Reset();
        }

        [TestCase(UnitRole.Player, TestName = "P8_PlayerClickMove_LeavesZombieStartedFight")]
        [TestCase(UnitRole.SquadMember, TestName = "P8_SquadClickMove_LeavesZombieStartedFight")]
        public void ClickMove_LeavesZombieStartedFight_AndMoveSurvivesRound(UnitRole role)
        {
            var manager = NewManager();
            var zombie = NewUnit("zombie", UnitRole.Zombie, UnitFaction.Zombie, new Vector3(1f, 0f, 0f));
            var unit = NewUnit("unit", role, UnitFaction.Survivor, Vector3.zero);

            Assert.That(manager.TryStartEncounter(zombie, unit), Is.True, "zombie must open the encounter");
            Assert.That(manager.IsUnitInEncounter(zombie), Is.True, "initiator is indexed");
            Assert.That(manager.IsUnitInEncounter(unit), Is.False,
                "defender is deliberately absent from _encounterIdByUnit (the defect's shape)");

            var stateBeforeClick = FirstEncounter(manager);

            // This is what PlayerInputController does for a local click, or must do for a selection move.
            var disengaged = manager.TryDisengageUnit(unit, "player-move-disengage");
            unit.Controller.MoveTo(new Vector3(5f, 0f, 0f));

            // A round would start here: both units are still inside disengage range. A fixed manager has
            // removed the encounter, so there is no round to run; the unfixed one ticks and Stop()s the move.
            if (CountEncountersWith(manager, unit) > 0)
                Reflect.Call(manager, "ExecuteTick", stateBeforeClick);

            Assert.Multiple(() =>
            {
                Assert.That(disengaged, Is.True, "the defender must be findable and the encounter ended");
                Assert.That(unit.Controller.HasMoveTarget, Is.True, "the click-move must still stand");
                Assert.That(CountEncountersWith(manager, unit), Is.Zero, "the unit must have left the fight");
            });
        }

        [Test]
        public void ZombieReopensAfterClickMove_WhileStillInRange_MoveSurvivesTheNewRound()
        {
            var manager = NewManager();
            var zombie = NewUnit("zombie", UnitRole.Zombie, UnitFaction.Zombie, new Vector3(1f, 0f, 0f));
            var unit = NewUnit("unit", UnitRole.Player, UnitFaction.Survivor, Vector3.zero);

            Assert.That(manager.TryStartEncounter(zombie, unit), Is.True, "zombie opens the fight");
            var stopsAfterOpening = unit.Controller.StopCalls;

            // The shipped order: the click-move is issued first, then the click asks to leave.
            unit.Controller.MoveTo(new Vector3(5f, 0f, 0f));
            Assert.That(manager.TryDisengageUnit(unit, "player-move-disengage"), Is.True,
                "the click ends the zombie-opened fight");
            Assert.That(CountEncountersWith(manager, unit), Is.Zero, "the click left the fight");

            // Next zombie AI tick: ZombieController.aiTickInterval = 0.4 s and the runner is still
            // inside engageRange (1.4 m), so TryStartEncounter is called again. The old test ended here
            // and never let the zombie re-open, which is why it passed on a tree that only fixed round one.
            Assert.That(manager.TryStartEncounter(zombie, unit), Is.True,
                "the zombie re-opens while the runner is still in range");
            Assert.That(CountEncountersWith(manager, unit), Is.EqualTo(1), "a new fight exists");

            RunRound(manager);

            Assert.Multiple(() =>
            {
                Assert.That(unit.Controller.HasMoveTarget, Is.True,
                    "the click-move must survive the re-opened fight");
                Assert.That(unit.Controller.StopCalls, Is.EqualTo(stopsAfterOpening),
                    "neither opening the new fight nor its round may stop a unit that left by click");
                Assert.That(CountEncountersWith(manager, unit), Is.EqualTo(1),
                    "the zombie keeps the re-opened fight");
                Assert.That(HasPendingAttack(manager), Is.True,
                    "the zombie may still swing at a leaver in reach");
            });
        }

        [Test]
        public void SelectionOrderIssuedBeforeDisengage_IsNotCancelledByEndingTheFight()
        {
            var manager = NewManager();
            var zombie = NewUnit("zombie", UnitRole.Zombie, UnitFaction.Zombie, new Vector3(1f, 0f, 0f));
            var member = NewUnit("member", UnitRole.SquadMember, UnitFaction.Survivor, Vector3.zero);

            Assert.That(manager.TryStartEncounter(zombie, member), Is.True);

            // The shipped selection path: SquadManager.TryIssueOrderToSelection -> MoveTo, THEN
            // TryDisengageSelectedMembersForMovement. EndEncounter must not clear that order.
            member.Controller.MoveTo(new Vector3(5f, 0f, 0f));
            var stopsBeforeDisengage = member.Controller.StopCalls;

            Assert.That(manager.TryDisengageUnit(member, "squad-move-disengage"), Is.True,
                "the defender is findable and the fight ends");

            Assert.Multiple(() =>
            {
                Assert.That(member.Controller.HasMoveTarget, Is.True,
                    "ending the fight after the order neither clears the target nor cancels the squad move");
                Assert.That(member.Controller.StopCalls, Is.EqualTo(stopsBeforeDisengage),
                    "EndEncounter does not Stop the unit; the order is issued before disengage");
                Assert.That(CountEncountersWith(manager, member), Is.Zero, "the fight is over");
            });
        }

        [Test]
        public void DeliberateReAttack_StopsBeingALeaver()
        {
            var manager = NewManager();
            var zombie = NewUnit("zombie", UnitRole.Zombie, UnitFaction.Zombie, new Vector3(1f, 0f, 0f));
            var player = NewUnit("player", UnitRole.Player, UnitFaction.Survivor, Vector3.zero);

            Assert.That(manager.TryStartEncounter(zombie, player), Is.True);
            player.Controller.MoveTo(new Vector3(5f, 0f, 0f));
            Assert.That(manager.TryDisengageUnit(player, "player-move-disengage"), Is.True);
            Assert.That(LeaverCount(manager), Is.EqualTo(1), "the click recorded a leaver");

            // A deliberate new attack (the player clicks a hostile) is not a leave any more.
            Assert.That(manager.TryStartEncounter(player, zombie), Is.True, "the deliberate re-attack opens a fight");
            Assert.That(LeaverCount(manager), Is.Zero, "re-attacking releases the leave record");
            Assert.That(player.Controller.HasMoveTarget, Is.False,
                "opening the deliberate fight stops the runner, so the order is not protected");
        }

        [Test]
        public void LeaverRecord_ClearsWhenOrderEndsChangesOrUnitDies()
        {
            var manager = NewManager();
            var zombie = NewUnit("zombie", UnitRole.Zombie, UnitFaction.Zombie, new Vector3(1f, 0f, 0f));
            var unit = NewUnit("unit", UnitRole.Player, UnitFaction.Survivor, Vector3.zero);

            void LeaveOn(Unit target, Vector3 moveTarget)
            {
                Assert.That(manager.TryStartEncounter(zombie, target), Is.True);
                target.Controller.MoveTo(moveTarget);
                Assert.That(manager.TryDisengageUnit(target, "player-move-disengage"), Is.True);
            }

            LeaveOn(unit, new Vector3(5f, 0f, 0f));
            Assert.That(LeaverCount(manager), Is.EqualTo(1), "a click-leaver is recorded");

            // The order ended (arrived / Stop): the record must not outlive it.
            unit.Controller.Stop();
            Reflect.Call(manager, "PruneMoveLeavers");
            Assert.That(LeaverCount(manager), Is.Zero, "an ended order drops the record");

            // A different move is not the order the click left on.
            LeaveOn(unit, new Vector3(5f, 0f, 0f));
            Assert.That(LeaverCount(manager), Is.EqualTo(1));
            unit.Controller.MoveTo(new Vector3(9f, 0f, 0f));
            Reflect.Call(manager, "PruneMoveLeavers");
            Assert.That(LeaverCount(manager), Is.Zero, "a new move that is not a leave drops the record");

            // Death.
            LeaveOn(unit, new Vector3(5f, 0f, 0f));
            Assert.That(LeaverCount(manager), Is.EqualTo(1));
            unit.IsAlive = false;
            Reflect.Call(manager, "PruneMoveLeavers");
            Assert.That(LeaverCount(manager), Is.Zero, "a dead unit drops the record");

            // Despawn: the controller is gone.
            unit.IsAlive = true;
            LeaveOn(unit, new Vector3(5f, 0f, 0f));
            Assert.That(LeaverCount(manager), Is.EqualTo(1));
            unit.Controller = null;
            Reflect.Call(manager, "PruneMoveLeavers");
            Assert.That(LeaverCount(manager), Is.Zero, "a despawned unit drops the record");
        }

        [Test]
        public void LeaverDoesNotCounterSwing_WhileRunning()
        {
            var manager = NewManager();
            var zombie = NewUnit("zombie", UnitRole.Zombie, UnitFaction.Zombie, new Vector3(1f, 0f, 0f));
            var member = NewUnit("member", UnitRole.SquadMember, UnitFaction.Survivor, Vector3.zero);

            Assert.That(manager.TryStartEncounter(zombie, member), Is.True);
            member.Controller.MoveTo(new Vector3(5f, 0f, 0f));
            Assert.That(manager.TryDisengageUnit(member, "squad-move-disengage"), Is.True);
            Assert.That(manager.TryStartEncounter(zombie, member), Is.True, "the zombie re-opens");

            // Hand the turn to the leaver: a running leaver must hand it back, not counter-swing.
            var state = FirstEncounter(manager);
            Reflect.Set(state, "CurrentAttacker", member);
            RunRound(manager);

            Assert.Multiple(() =>
            {
                Assert.That((Unit)Reflect.Get(state, "PendingAttacker"), Is.SameAs(zombie),
                    "the zombie gets the turn the running leaver refuses");
                Assert.That((bool)Reflect.Get(state, "HasPendingAttack"), Is.True);
                Assert.That(member.Controller.HasMoveTarget, Is.True, "the leaver is still running its order");
            });
        }

        [Test]
        public void LeaverInReach_IsStillHitByTheZombiesSwing()
        {
            var manager = NewManager();
            manager.RandomSource = new FixedRandomSource();
            // In front of the runner (+z) and exactly at requiredMeleeHitRange, so facing and reach both pass.
            var zombie = NewUnit("zombie", UnitRole.Zombie, UnitFaction.Zombie, new Vector3(0f, 0f, -1f));
            var unit = NewUnit("unit", UnitRole.Player, UnitFaction.Survivor, Vector3.zero);

            Assert.That(manager.TryStartEncounter(zombie, unit), Is.True);
            unit.Controller.MoveTo(new Vector3(5f, 0f, 0f));
            Assert.That(manager.TryDisengageUnit(unit, "player-move-disengage"), Is.True);
            Assert.That(manager.TryStartEncounter(zombie, unit), Is.True, "the zombie re-opens");
            RunRound(manager);

            var state = FirstEncounter(manager);
            var before = unit.Health.CurrentHealth;
            Reflect.Call(manager, "ResolvePendingAttack", state);

            Assert.Multiple(() =>
            {
                Assert.That(unit.Health.CurrentHealth, Is.LessThan(before),
                    "the zombie's swing still lands on a leaver that is in reach");
                Assert.That(unit.Controller.HasMoveTarget, Is.True, "the leaver keeps running after the hit");
            });
        }

        [Test]
        public void ReEngagingAfterLeave_StillStartsAFight()
        {
            var manager = NewManager();
            var zombie = NewUnit("zombie", UnitRole.Zombie, UnitFaction.Zombie, new Vector3(1f, 0f, 0f));
            var player = NewUnit("player", UnitRole.Player, UnitFaction.Survivor, Vector3.zero);

            Assert.That(manager.TryStartEncounter(zombie, player), Is.True);
            Assert.That(manager.TryDisengageUnit(player, "player-move-disengage"), Is.True);
            Assert.That(CountEncountersWith(manager, player), Is.Zero);

            Assert.That(manager.TryStartEncounter(player, zombie), Is.True, "a deliberate re-engage must work");
            Assert.That(manager.IsUnitInEncounter(player), Is.True, "the player is the initiator this time");
        }

        [Test]
        public void DirectControlledDefender_IsStillExemptFromTheRoundStop()
        {
            var manager = NewManager();
            var zombie = NewUnit("zombie", UnitRole.Zombie, UnitFaction.Zombie, new Vector3(1f, 0f, 0f));
            var direct = NewUnit("direct", UnitRole.Player, UnitFaction.Survivor, Vector3.zero);
            DirectControlRegistry.Acquire(direct);

            Assert.That(manager.TryStartEncounter(zombie, direct), Is.True);
            direct.Controller.MoveTo(new Vector3(5f, 0f, 0f));

            RunRound(manager);

            Assert.Multiple(() =>
            {
                Assert.That(direct.Controller.HasMoveTarget, Is.True, "WASD/direct movement is not the round's to cancel");
                Assert.That(direct.Controller.StopCalls, Is.Zero, "a manual unit is never stopped by the encounter clock");
                Assert.That(CountEncountersWith(manager, direct), Is.EqualTo(1), "direct control did not silently leave");
            });
        }

        [Test]
        public void ZombieStillStopsAndSwingsAtAMovingDefender_WhenItDidNotLeave()
        {
            var manager = NewManager();
            var zombie = NewUnit("zombie", UnitRole.Zombie, UnitFaction.Zombie, new Vector3(1f, 0f, 0f));
            var unit = NewUnit("unit", UnitRole.Player, UnitFaction.Survivor, Vector3.zero);

            Assert.That(manager.TryStartEncounter(zombie, unit), Is.True);
            var stopsAfterOpening = unit.Controller.StopCalls;
            unit.Controller.MoveTo(new Vector3(5f, 0f, 0f));
            RunRound(manager);

            Assert.Multiple(() =>
            {
                Assert.That(unit.Controller.HasMoveTarget, Is.False, "without a click the old hold rule stands");
                Assert.That(unit.Controller.StopCalls, Is.EqualTo(stopsAfterOpening + 1),
                    "the round stopped the non-manual defender");
                Assert.That(HasPendingAttack(manager), Is.True,
                    $"the zombie still begins its swing at a close defender (windups={Zombera.Core.CoreEventBus.Windups.Count}, state={Describe(manager)})");
            });
        }

        private static int LeaverCount(CombatEncounterManager manager)
        {
            return ((IDictionary)Reflect.Get(manager, "_moveLeavers")).Count;
        }

        private static CombatEncounterManager NewManager()
        {
            var gameObject = new GameObject("CombatEncounterManager");
            return gameObject.AddComponent<CombatEncounterManager>();
        }

        private static Unit NewUnit(string name, UnitRole role, UnitFaction faction, Vector3 position)
        {
            var gameObject = new GameObject(name);
            var unit = gameObject.AddComponent<Unit>();
            unit.Role = role;
            unit.Faction = faction;
            unit.IsAlive = true;

            var health = gameObject.AddComponent<UnitHealth>();
            health.Owner = unit;
            unit.Health = health;

            var controller = gameObject.AddComponent<UnitController>();
            unit.Controller = controller;

            // Opening initiative is a stat comparison. Give the zombie a deterministic edge so these
            // tests do not depend on the tie-break roll.
            if (role == UnitRole.Zombie)
            {
                var stats = gameObject.AddComponent<UnitStats>();
                stats.Melee = 100;
                stats.Shooting = 100;
                stats.Strength = 100;
                unit.Stats = stats;
            }

            gameObject.transform.position = position;
            return unit;
        }

        private static void RunRound(CombatEncounterManager manager)
        {
            var state = FirstEncounter(manager);
            Assert.That(state, Is.Not.Null, "expected a live encounter to tick");
            Reflect.Call(manager, "ExecuteTick", state);
        }

        private static object FirstEncounter(CombatEncounterManager manager)
        {
            var encounters = (IDictionary)Reflect.Get(manager, "_encountersById");
            foreach (var value in encounters.Values) return value;
            return null;
        }

        private static int CountEncountersWith(CombatEncounterManager manager, Unit unit)
        {
            var count = 0;
            var encounters = (IDictionary)Reflect.Get(manager, "_encountersById");
            foreach (var value in encounters.Values)
            {
                var unitA = (Unit)Reflect.Get(value, "UnitA");
                var unitB = (Unit)Reflect.Get(value, "UnitB");
                if (ReferenceEquals(unitA, unit) || ReferenceEquals(unitB, unit)) count++;
            }

            return count;
        }

        private static bool HasPendingAttack(CombatEncounterManager manager)
        {
            var state = FirstEncounter(manager);
            return state != null && (bool)Reflect.Get(state, "HasPendingAttack");
        }

        private static string Describe(CombatEncounterManager manager)
        {
            var state = FirstEncounter(manager);
            if (state == null) return "no-state";
            var attacker = (Unit)Reflect.Get(state, "CurrentAttacker");
            var a = (Unit)Reflect.Get(state, "UnitA");
            var b = (Unit)Reflect.Get(state, "UnitB");
            return $"a={a.name},b={b.name},attacker={attacker?.name},pending={Reflect.Get(state, "HasPendingAttack")}";
        }

        /// <summary>Always a hit and a critical, so a reach test never depends on the seeded band.</summary>
        private sealed class FixedRandomSource : IRandomSource
        {
            public float NextFloat01()
            {
                return 0f;
            }
        }
    }
}
