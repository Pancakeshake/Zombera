#if HITS_VARIANT
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     Brief 16 proofs: the user-picked contact frames are the numbers in the catalog, and a Combo resolves
    ///     three hits of ONE swing, splitting the single resolved attack's damage across them.
    /// </summary>
    [TestFixture]
    public sealed class HitFrameTests
    {
        private static readonly (CombatAttackStyle Style, int[] Frames)[] PickedStyles =
        {
            (CombatAttackStyle.Jab, new[] { 7 }),
            (CombatAttackStyle.Cross, new[] { 12 }),
            (CombatAttackStyle.Hook, new[] { 8 }),
            (CombatAttackStyle.Uppercut, new[] { 9 }),
            (CombatAttackStyle.Knee, new[] { 9 }),
            (CombatAttackStyle.LowKick, new[] { 9 }),
            (CombatAttackStyle.Combo, new[] { 9, 26, 45 }),
            (CombatAttackStyle.SwordSlash, new[] { 8 }),
            (CombatAttackStyle.SwordLightB, new[] { 8 }),
            (CombatAttackStyle.SwordLightC, new[] { 14 })
        };

        private static readonly CombatAttackStyle[] UnpickedStyles =
        {
            CombatAttackStyle.SwordLightD, CombatAttackStyle.ZombieBite, CombatAttackStyle.ZombieScratch
        };

        [Test]
        [Category("Hits")]
        public void Hits_Frames_RecomputeFromTheClipAt30Fps()
        {
            foreach (var (style, frames) in PickedStyles)
            {
                var row = CombatSwingCatalog.FindRow(style);
                Assert.That(row, Is.Not.Null, $"no catalog row for {style}");
                var framesInClip = Mathf.RoundToInt(row.ClipSeconds * 30f);
                Assert.That(framesInClip, Is.GreaterThan(0), $"bad clip length for {style}");

                Assert.That(row.HitFraction, Is.EqualTo(frames[0] / (float)framesInClip).Within(1e-3f),
                    $"{style}: HitFraction {row.HitFraction} != frame {frames[0]}/{framesInClip}");
                Assert.That(row.FollowUpHitFractions.Length, Is.EqualTo(frames.Length - 1),
                    $"{style}: follow-up count");

                for (var i = 1; i < frames.Length; i++)
                {
                    var expected = frames[i] / (float)framesInClip;
                    Assert.That(row.FollowUpHitFractions[i - 1], Is.EqualTo(expected).Within(1e-3f),
                        $"{style}: follow-up {i} {row.FollowUpHitFractions[i - 1]} != {frames[i]}/{framesInClip}");
                    Assert.That(row.FollowUpHitFractions[i - 1], Is.GreaterThan(row.HitFraction),
                        $"{style}: follow-ups must ascend");
                    Assert.That(row.FollowUpHitFractions[i - 1], Is.LessThan(1f), $"{style}: follow-up < 1");
                }
            }
        }

        [Test]
        [Category("Hits")]
        public void Hits_PickedStyles_LandAtTheirPickedFrame()
        {
            foreach (var (style, frames) in PickedStyles)
            {
                var kind = style == CombatAttackStyle.SwordSlash || style == CombatAttackStyle.SwordLightB
                    || style == CombatAttackStyle.SwordLightC
                    ? CombatSwingAttackerKind.PlayerSword
                    : CombatSwingAttackerKind.SurvivorUnarmed;
                var profile = CombatSwingCatalog.For(kind, style, 0.45f);
                var expected = frames[0] / 30f;
                Assert.That(profile.HitAtSeconds, Is.EqualTo(expected).Within(1f / 30f),
                    $"{style}: first hit at {profile.HitAtSeconds:0.0000}s, picked frame says {expected:0.0000}s");
                Assert.That(profile.HitCount, Is.EqualTo(frames.Length), $"{style}: hit count");
            }
        }

        [Test]
        [Category("Hits")]
        public void Hits_UnpickedStyles_KeepThePlaceholder()
        {
            foreach (var style in UnpickedStyles)
            {
                var row = CombatSwingCatalog.FindRow(style);
                Assert.That(row, Is.Not.Null, $"no catalog row for {style}");
                Assert.That(row.HitFraction, Is.EqualTo(0.45f).Within(1e-6f), $"{style}: not picked yet");
                Assert.That(row.FollowUpHitFractions, Is.Empty, $"{style}: no follow-ups");
            }
        }

        [Test]
        [Category("Hits")]
        public void Hits_NoRow_UsesTheManagerFallback()
        {
            var manager = new CombatEncounterManager();
            var fallback = (float)Reflect.Get(manager, "attackHitFraction");
            var profile = CombatSwingCatalog.For(CombatSwingAttackerKind.PlayerUnarmed,
                CombatAttackStyle.Unknown, fallback);
            Assert.That(profile.HitFraction, Is.EqualTo(fallback), "a style without a row must use attackHitFraction");
            Assert.That(profile.HitCount, Is.EqualTo(1), "an unknown style is a single hit");
        }

        [Test]
        [Category("Hits")]
        public void Hits_Combo_ResolvesThreeTimesAndSplitsTheDamage()
        {
            var clock = NewManager(out var manager);
            var attacker = MakeUnit("combo-attacker", UnitRole.Survivor, UnitFaction.Survivor, 0f);
            var defender = MakeUnit("combo-defender", UnitRole.Zombie, UnitFaction.Zombie, 0.9f);
            CombatRecorder.Begin(new[] { attacker, defender });
            CombatRecorder.RegisterKind(attacker, UnitKind.Survivor);
            CombatRecorder.RegisterKind(defender, UnitKind.Zombie);

            SimRandom.Reseed(SeedForComboHit());
            var events = new List<CombatTickResolvedEvent>();
            Action<CombatTickResolvedEvent> tap = e => events.Add(e);
            CoreEventBus.Instance.Subscribe(tap);
            try
            {
                CombatRecorder.Route = AttackRoute.Encounter;
                Assert.That(manager.TryRequestSwing(attacker, defender), Is.True, "combo swing must be accepted");
                var windup = CombatRecorder.Swings[CombatRecorder.Swings.Count - 1];
                Assert.That(windup.AttackStyle, Is.EqualTo(CombatAttackStyle.Combo), "seed must pick Combo");

                defender.Health.CurrentHealth = 1000f;
                var before = defender.Health.CurrentHealth;
                AdvanceTo(clock, manager, windup.Time + windup.SwingSeconds + 0.05f);

                Assert.That(events.Count, Is.EqualTo(3), "Combo must resolve exactly 3 times in one swing");
                var expectedOffsets = new[] { 0.30f, 26f / 30f, 45f / 30f };
                var expectedAreas = new[]
                {
                    CombatReactionArea.Chest, CombatReactionArea.Chest, CombatReactionArea.Head
                };
                for (var i = 0; i < 3; i++)
                {
                    Assert.That(CombatRecorder.Attacks[i].Time - windup.Time,
                        Is.EqualTo(expectedOffsets[i]).Within(2f / 60f + 1e-3f),
                        $"hit {i + 1} time");
                    Assert.That(events[i].PreferredReactionArea, Is.EqualTo(expectedAreas[i]),
                        $"hit {i + 1} reaction area");
                }

                var lost = before - defender.Health.CurrentHealth;
                var sum = 0f;
                for (var i = 0; i < events.Count; i++) sum += events[i].Damage;
                Assert.That(sum, Is.EqualTo(lost).Within(1e-4f), "damage parts must sum to the one resolved attack");
                Assert.That(events[0].Damage, Is.EqualTo(events[1].Damage).Within(1e-5f),
                    "the first two parts are equal");
                Assert.That(events[2].Damage,
                    Is.EqualTo(lost - events[0].Damage - events[1].Damage).Within(2e-4f),
                    "the last part carries the remainder");
            }
            finally
            {
                CoreEventBus.Instance.Unsubscribe(tap);
            }
        }

        [Test]
        [Category("Hits")]
        public void Hits_Combo_EncounterRouteAlsoResolvesThreeTimes()
        {
            var clock = NewManager(out var manager);
            var attacker = MakeUnit("combo-encounter-attacker", UnitRole.Survivor, UnitFaction.Survivor, 0f);
            var defender = MakeUnit("combo-encounter-defender", UnitRole.Zombie, UnitFaction.Zombie, 0.9f);
            CombatRecorder.Begin(new[] { attacker, defender });
            CombatRecorder.RegisterKind(attacker, UnitKind.Survivor);
            CombatRecorder.RegisterKind(defender, UnitKind.Zombie);
            Reflect.Set(manager, "lockUnarmedSurvivorCounterattacksToFocusTarget", false);

            SimRandom.Reseed(SeedForComboHit());
            var events = new List<CombatTickResolvedEvent>();
            Action<CombatTickResolvedEvent> tap = e => events.Add(e);
            CoreEventBus.Instance.Subscribe(tap);
            try
            {
                Assert.That(manager.TryStartEncounter(attacker, defender, out var encounterId), Is.True);
                var states = (System.Collections.IDictionary)Reflect.Get(manager, "_encountersById");
                Reflect.Set(states[encounterId], "CurrentAttacker", attacker);

                // TryStartEncounter consumed the opening-initiative / scheduler randoms; the swing must still
                // roll the Combo style, so reseed immediately before the tick that begins it.
                SimRandom.Reseed(SeedForComboHit());
                CombatRecorder.Route = AttackRoute.Encounter;
                var scheduler = (CombatTickScheduler)Reflect.Get(manager, "tickScheduler");
                scheduler.Defer(encounterId);
                clock.Step(1f / 60f);
                Reflect.Call(manager, "Update");

                var windup = CombatRecorder.Swings[CombatRecorder.Swings.Count - 1];
                Assert.That(windup.AttackStyle, Is.EqualTo(CombatAttackStyle.Combo), "seed must pick Combo");
                AdvanceTo(clock, manager, windup.Time + windup.SwingSeconds + 0.05f);
                Assert.That(events.Count, Is.EqualTo(3), "the encounter route must resolve all three hits");
            }
            finally
            {
                CoreEventBus.Instance.Unsubscribe(tap);
            }
        }

        [Test]
        [Category("Hits")]
        public void Hits_Combo_DefenderKilledByHitOneDropsTheFollowUps()
        {
            var clock = NewManager(out var manager);
            var attacker = MakeUnit("combo-kill-attacker", UnitRole.Survivor, UnitFaction.Survivor, 0f);
            var defender = MakeUnit("combo-kill-defender", UnitRole.Zombie, UnitFaction.Zombie, 0.9f);
            CombatRecorder.Begin(new[] { attacker, defender });
            CombatRecorder.RegisterKind(attacker, UnitKind.Survivor);
            CombatRecorder.RegisterKind(defender, UnitKind.Zombie);

            SimRandom.Reseed(SeedForComboHit());
            var events = new List<CombatTickResolvedEvent>();
            Action<CombatTickResolvedEvent> tap = e =>
            {
                events.Add(e);
                if (events.Count != 1) return;
                defender.IsAlive = false;
                defender.Health.Die();
            };
            CoreEventBus.Instance.Subscribe(tap);
            try
            {
                CombatRecorder.Route = AttackRoute.Encounter;
                Assert.That(manager.TryRequestSwing(attacker, defender), Is.True);
                var windup = CombatRecorder.Swings[CombatRecorder.Swings.Count - 1];
                AdvanceTo(clock, manager, windup.Time + windup.SwingSeconds + 0.05f);
                Assert.That(events.Count, Is.EqualTo(1), "hits 2-3 must be dropped, not resolved later");
            }
            finally
            {
                CoreEventBus.Instance.Unsubscribe(tap);
            }
        }

        private static int SeedForComboHit()
        {
            for (var seed = 1; seed < 100000; seed++)
            {
                SimRandom.Reseed(seed);
                if (CombatSwingCatalog.SelectUnarmedStyle(SimRandom.Value) != CombatAttackStyle.Combo) continue;
                if (SimRandom.Value < 0.5f) return seed;
            }

            throw new InvalidOperationException("no seed produced a landing Combo in the unarmed pool");
        }

        private static SimClock NewManager(out CombatEncounterManager manager)
        {
            var clock = new SimClock();
            clock.Reset(1f);
            SimClockHost.Current = clock;
            manager = new CombatEncounterManager();
            Reflect.Set(manager, "tickScheduler", new CombatTickScheduler());
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", manager);
            return clock;
        }

        private static void AdvanceTo(SimClock clock, CombatEncounterManager manager, float until)
        {
            var guard = 0;
            while (clock.Time < until && guard++ < 10000)
            {
                clock.Step(1f / 60f);
                Reflect.Call(manager, "Update");
            }
        }

        private static Unit MakeUnit(string objectName, UnitRole role, UnitFaction faction, float z)
        {
            var go = new GameObject(objectName);
            var unit = go.AddComponent<Unit>();
            unit.Role = role;
            unit.Faction = faction;
            unit.IsAlive = true;
            unit.Stats = go.AddComponent<UnitStats>();
            unit.Inventory = go.AddComponent<UnitInventory>();
            unit.Health = go.AddComponent<UnitHealth>();
            unit.Health.Owner = unit;
            unit.Controller = go.AddComponent<UnitController>();

            var combat = go.AddComponent<UnitCombat>();
            Reflect.Call(combat, "Awake");
            unit.Combat = combat;

            go.transform.position = new Vector3(0f, 0f, z);
            go.transform.forward = z > 0f ? new Vector3(0f, 0f, -1f) : Vector3.forward;
            return unit;
        }
    }
}
#endif
