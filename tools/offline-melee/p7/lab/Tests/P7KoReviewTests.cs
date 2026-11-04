// P7 review (A-D): tests added BEFORE the fix so each one fails on the p7a tree.
// A/B/D(block, in-flight swing) exercise the real UnitKnockout, UnitCombat, UnitDirectDefense and
// CombatEncounterManager. C/D(dodge, direct control) are source-order guards: the shipped UnitController
// and PlayerInputController need NavMeshAgent/InputSystem plumbing this offline lab cannot host, so the
// test reads the product source and asserts the guard's presence and order.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Factions;
using Zombera.OfflineCombat;

namespace Zombera.OfflineMeleeCombat.P7
{
    [TestFixture]
    public sealed class P7KoReviewTests
    {
        private const string P7Src =
            @"A:\Zombera\.claude\worktrees\melee-weapons-da2553\tools\offline-melee\p7\src\Assets\01_Game";

        private SimClock _clock;

        [SetUp]
        public void SetUp()
        {
            _clock = new SimClock();
            _clock.Reset();
            SimClockHost.Current = _clock;
            FactionManager.Hostile = true;
            CoreEventBus.Clear();
            HealthLog.Clear();

            var manager = new CombatEncounterManager();
            Reflect.Set(manager, "tickScheduler", new CombatTickScheduler());
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", manager);
        }

        [TearDown]
        public void TearDown()
        {
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", null);
        }

        // ── A. stuck forever after death ────────────────────────────────────────────────

        [Test]
        public void A_Revive_After_Death_While_Out_Can_Act_Again()
        {
            var attacker = Spawn("attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var knockout = attacker.gameObject.AddComponent<UnitKnockout>();

            knockout.Apply(10f);
            _clock.Step(1f);
            attacker.Health.TakeDamage(999999f);
            Assert.That(attacker.IsAlive, Is.False, "control: the body is dead");

            _clock.Step(20f);
            Reflect.Call(knockout, "Update");
            Assert.That(knockout.IsOut, Is.False, "the timer wakes the corpse");

            // The same body is reused/revived by SurvivorSpawner/PoolDispatch/DevMode.
            attacker.Health.ResetHealthToMax();
            Assert.That(attacker.IsAlive, Is.True, "control: the body is alive again");

            Assert.That(attacker.Controller.IsKnockedOut, Is.False,
                "a revived body must not stay movement-suspended");
            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.True,
                "a revived body must accept a new attack");
        }

        [Test]
        public void A_Corpse_Attack_Matches_A_Never_Knocked_Out_Corpse()
        {
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));

            var neverKo = Spawn("never-ko", Vector3.zero);
            neverKo.Health.TakeDamage(999999f);
            var neverKoAttack = neverKo.Combat.Attack(Targets(defender));

            var koCorpse = Spawn("ko-corpse", new Vector3(0f, 0f, 2f));
            var knockout = koCorpse.gameObject.AddComponent<UnitKnockout>();
            knockout.Apply(10f);
            koCorpse.Health.TakeDamage(999999f);
            _clock.Step(20f);
            Reflect.Call(knockout, "Update");
            var koCorpseAttack = koCorpse.Combat.Attack(Targets(defender));

            Assert.That(neverKoAttack, Is.False,
                "a never-KO'd corpse's Attack is refused by the swing routes' attacker.IsAlive gate");
            Assert.That(koCorpseAttack, Is.EqualTo(neverKoAttack),
                "a corpse killed while out must behave exactly like any other corpse");
        }

        // ── B. pooled while out ─────────────────────────────────────────────────────────

        [Test]
        public void B_Disable_Inside_The_Window_Clears_State_And_Suspension()
        {
            var attacker = Spawn("attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var knockout = attacker.gameObject.AddComponent<UnitKnockout>();

            knockout.Apply(60f);
            _clock.Step(1f);
            Disable(knockout);

            Assert.That(knockout.IsOut, Is.False, "a pooled/reused body must not spawn unconscious");
            Assert.That(attacker.Controller.IsKnockedOut, Is.False, "the controller suspension must clear");
            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.True,
                "the reused body can act immediately");
        }

        [Test]
        public void B_Disable_After_The_Window_Does_Not_Publish_A_Stale_Wake()
        {
            var attacker = Spawn("attacker", Vector3.zero);
            var knockout = attacker.gameObject.AddComponent<UnitKnockout>();

            knockout.Apply(10f);
            _clock.Step(20f);
            Disable(knockout);
            Reflect.Call(knockout, "Update");

            Assert.That(CoreEventBus.KnockoutsEnded.Count, Is.Zero,
                "deactivation must not publish KnockoutEnded for a body that was never woken");
        }

        // ── C. knockback ordering ───────────────────────────────────────────────────────

        [Test]
        public void C_Knockback_Is_Resolved_Before_KnockedOut()
        {
            var body = MethodBody("03_Characters/Controller/UnitController.cs",
                "private MovementTickState ResolveMovementTickState()", "private void ApplyDeadMovementState()");

            var knockback = body.IndexOf("_isKnockedBack", StringComparison.Ordinal);
            var knockedOut = body.IndexOf("_knockedOut", StringComparison.Ordinal);

            Assert.That(knockback, Is.GreaterThanOrEqualTo(0), "the knockback check exists");
            Assert.That(knockedOut, Is.GreaterThanOrEqualTo(0), "the KO check exists");
            Assert.That(knockback, Is.LessThan(knockedOut),
                "a unit KO'd mid-knockback must still run the knockback state to completion");
        }

        // ── D. other acting routes ─────────────────────────────────────────────────────

        [Test]
        public void D_Ko_Unit_Cannot_Start_A_Dodge()
        {
            var body = MethodBody("03_Characters/Controller/UnitController.MoveCommands.cs",
                "public void BeginDodgeStep(", "private IEnumerator DodgeStepRoutine(");

            Assert.That(body.IndexOf("_knockedOut", StringComparison.Ordinal), Is.GreaterThanOrEqualTo(0),
                "BeginDodgeStep must refuse while knocked out");
        }

        [Test]
        public void D_Unconscious_Unit_Cannot_Block()
        {
            var attacker = Spawn("attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var defense = defender.gameObject.AddComponent<UnitDirectDefense>();
            var knockout = defender.gameObject.AddComponent<UnitKnockout>();

            defense.SetBlockHeld(true);
            Assert.That(defense.IsBlocking, Is.True, "control: a conscious hold blocks");

            knockout.Apply(60f);
            _clock.Step(1f);

            Assert.That(defense.IsBlocking, Is.False, "an unconscious person must not hold a block");
        }

        [Test]
        public void D_A_Swing_In_Flight_At_Ko_Time_Does_Not_Land()
        {
            var attacker = Spawn("attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var healthBefore = defender.Health.CurrentHealth;
            var knockout = attacker.gameObject.AddComponent<UnitKnockout>();
            var manager = CombatEncounterManager.Instance;
            manager.RandomSource = new SequenceRandomSource(0f, 0.5f, 0.99f);

            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.True,
                "control: the swing is requested and its hit frame is pending");

            knockout.Apply(60f);
            for (var frame = 0; frame < 120; frame++)
            {
                _clock.Step(MeleeSim.StepSeconds);
                Reflect.Call(manager, "Update");
            }

            Assert.That(defender.Health.CurrentHealth, Is.EqualTo(healthBefore).Within(1e-3f),
                "a hit frame queued before the KO must not land after the attacker went out");
        }

        [Test]
        public void D_Direct_Control_Stops_Driving_A_Ko_Unit()
        {
            var source = File.ReadAllText(Path.Combine(P7Src,
                @"02_World\Bootstrap\Input\PlayerInputController.DirectControl.cs"));
            var start = source.IndexOf("private void TickActiveDirectControl(", StringComparison.Ordinal);
            var end = source.IndexOf("private void TickSuspendedDirectControl(", start, StringComparison.Ordinal);

            Assert.That(start, Is.GreaterThanOrEqualTo(0), "TickActiveDirectControl exists");
            Assert.That(end, Is.GreaterThan(start), "TickSuspendedDirectControl follows it");

            var body = source.Substring(start, end - start);
            Assert.That(body.IndexOf("IsKnockedOut", StringComparison.Ordinal), Is.GreaterThanOrEqualTo(0),
                "direct control must suspend itself for a knocked-out unit (dodge/block/swing/firearm)");
        }

        // ── helpers ────────────────────────────────────────────────────────────────────

        private static void Disable(UnitKnockout knockout)
        {
            var method = typeof(UnitKnockout).GetMethod("OnDisable",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            method?.Invoke(knockout, null);
        }

        private static string MethodBody(string relativePath, string startMarker, string endMarker)
        {
            var path = Path.Combine(P7Src, relativePath);
            Assert.That(File.Exists(path), Is.True, "product source must exist: " + path);

            var source = File.ReadAllText(path);
            var start = source.IndexOf(startMarker, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), startMarker + " exists");
            var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start), endMarker + " follows " + startMarker);

            return source.Substring(start, end - start);
        }

        private static List<IDamageable> Targets(Unit defender)
        {
            return new List<IDamageable> { defender.Health };
        }

        private static Unit Spawn(string objectName, Vector3 position)
        {
            var go = new GameObject(objectName);
            var unit = go.AddComponent<Unit>();
            unit.Role = UnitRole.Survivor;
            unit.Faction = UnitFaction.Survivor;
            unit.IsAlive = true;

            unit.Stats = go.AddComponent<UnitStats>();
            unit.Inventory = go.AddComponent<UnitInventory>();
            unit.Health = go.AddComponent<UnitHealth>();
            unit.Health.Owner = unit;
            unit.Controller = go.AddComponent<UnitController>();

            var combat = go.AddComponent<UnitCombat>();
            Reflect.Call(combat, "Awake");
            unit.Combat = combat;

            go.transform.position = position;
            go.transform.forward = Vector3.forward;
            return unit;
        }
    }
}
