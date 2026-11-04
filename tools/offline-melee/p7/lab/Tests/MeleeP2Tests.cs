// P2 real-combat integration tests: the linked manager, DamageSystem, UnitKnockout and the real
// UnitStats.Melee XP partial. No product math is re-implemented here.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Characters.DirectControl;
using Zombera.Core;
using Zombera.Data;
using Zombera.Factions;
using Zombera.OfflineCombat;

namespace Zombera.OfflineMeleeCombat.Tests
{
    [TestFixture]
    public sealed class MeleeP2Tests
    {
        private static readonly string[] ArtifactRoots =
        {
            "A:\\Zombera\\.claude\\worktrees\\melee-weapons-da2553\\artifacts\\melee\\p2"
        };

        [SetUp]
        public void SetUp()
        {
            FactionManager.Hostile = true;
            SimClockHost.Current = new SimClock();
            CoreEventBus.Clear();
            HealthLog.Clear();
        }

        private static void ResetClock(float time = 0f)
        {
            SimClockHost.Current = new SimClock();
            SimClockHost.Current.Reset(1f);
            if (time > 0f) SimClockHost.Current.Step(time);
            CoreEventBus.Clear();
            HealthLog.Clear();
        }

        // ── 1. one resolved attack per swing, contact fraction, Combo parts ──────────────

        [Test]
        public void OneResolvedAttackPerSwing_AndContactIsAtTheRowFraction()
        {
            var result = MeleeSim.Run(MeleeClass.Blade, 50, 50, 12f, 11);
            Assert.That(result.Windups, Is.GreaterThan(0), "the fights must swing");
            Assert.That(result.Resolved, Is.InRange(result.Windups - 1, result.Windups),
                "one resolved tick per completed windup (the last swing may still be in flight)");

            const float expected = CombatSwingCatalog.SwordLightASeconds * 0.7273f;
            var swing = MeleeSim.OneSwing(MeleeClass.Blade, 50, 50,
                new SequenceRandomSource(0.0f, 0.5f, 0.99f), out var damage, out var resolvedAt, out _, out _);
            Assert.That(swing.HasValue, Is.True);
            Assert.That(damage, Is.GreaterThan(0f));
            Assert.That(resolvedAt, Is.EqualTo(expected).Within(2f * MeleeSim.StepSeconds + 1e-3f),
                "contact must land at the row's first hit fraction");
        }

        [Test]
        public void Combo_IsThreePartsFromOneRoll()
        {
            var clock = new SimClock();
            clock.Reset(1f);
            SimClockHost.Current = clock;
            CoreEventBus.Clear();
            HealthLog.Clear();

            var attacker = MeleeSim.SpawnTarget("player", UnitRole.Player, UnitFaction.Survivor);
            var target = MeleeSim.SpawnTarget("zombie", UnitRole.Zombie, UnitFaction.Zombie);
            attacker.transform.forward = Vector3.forward;
            target.transform.position = new Vector3(0f, 0f, 1f);

            var manager = MeleeSim.NewManager();
            // draw 1 = style (0.95 sits inside Combo's weighted band), draw 2 = hit band,
            // draw 3 = critical, then one stagger draw per applied part.
            var rng = new SequenceRandomSource(0.95f, 0.0f, 0.5f);
            manager.RandomSource = rng;

            Assert.That(manager.TryRequestSwing(attacker, target), Is.True);
            Assert.That(CoreEventBus.Windups.Count, Is.EqualTo(1));
            Assert.That(CoreEventBus.Windups[0].AttackStyle, Is.EqualTo(CombatAttackStyle.Combo));

            for (var frame = 0; frame < 300; frame++)
            {
                clock.Step(MeleeSim.StepSeconds);
                Reflect.Call(manager, "Update");
            }

            Assert.That(CoreEventBus.Resolved.Count, Is.EqualTo(3), "Combo resolves three ordered parts");
            Assert.That(CoreEventBus.Windups.Count, Is.EqualTo(1), "from ONE roll / one windup");
            Assert.That(CoreEventBus.Resolved[0].Damage, Is.EqualTo(CoreEventBus.Resolved[1].Damage).Within(1e-3f));
            Assert.That(CoreEventBus.Resolved[1].Damage, Is.EqualTo(CoreEventBus.Resolved[2].Damage).Within(1e-3f));
            Assert.That(rng.Draws, Is.EqualTo(6),
                "style + band + critical + one stagger draw per part; no per-part hit roll");
        }

        // ── 2. forced miss / graze / hit ─────────────────────────────────────────────────

        [Test]
        public void ForcedMiss_NoDamage_NoHit_NoXp()
        {
            var swing = MeleeSim.OneSwing(MeleeClass.Blade, 50, 50,
                new SequenceRandomSource(0.99f, 0.5f, 0.99f), out var damage, out _, out var stats, out _);

            Assert.That(swing.HasValue, Is.True);
            Assert.That(damage, Is.EqualTo(0f));
            Assert.That(swing.Value.DidHit, Is.False);
            Assert.That(swing.Value.IsGraze, Is.False);
            Assert.That(stats.GetStatExperience(UnitStatKey.Melee), Is.EqualTo(0f));
            Assert.That(stats.GetStatExperience(UnitStatKey.Strength), Is.EqualTo(0f));
        }

        [Test]
        public void ForcedGraze_IsClassFractionTimesHitDamage_AndFlagged()
        {
            var profile = MeleeClassProfiles.For(MeleeClass.Blade);
            var chances = MeleeAccuracyModel.Compute(profile, 50, 50, 1);
            var grazeRoll = chances.Hit + (chances.Graze * 0.5f);

            var graze = MeleeSim.OneSwing(MeleeClass.Blade, 50, 50,
                new SequenceRandomSource(grazeRoll, 0.5f, 0.99f), out var grazeDamage, out _, out _, out _);
            var hit = MeleeSim.OneSwing(MeleeClass.Blade, 50, 50,
                new SequenceRandomSource(0.0f, 0.5f, 0.99f), out var hitDamage, out _, out _, out _);

            Assert.That(graze.Value.IsGraze, Is.True);
            Assert.That(graze.Value.DidHit, Is.False, "graze is not a clean hit");
            Assert.That(grazeDamage, Is.EqualTo(hitDamage * profile.GrazeDamageFraction).Within(0.01f));
            Assert.That(hit.Value.DidHit, Is.True);
        }

        private sealed class FightCell
        {
            public MeleeClass Class;
            public int Melee;
            public int Strength;
            public double DpsMean;
            public double DpsCi;
            public double SwingsPerMinuteMean;
            public double SwingsPerMinuteCi;
            public double HitRate;
            public double GrazeRate;
            public double MissRate;
            public double Stamina0;
            public double Stamina15;
            public double Stamina30;
            public double Stamina60;
        }

        private static FightCell Aggregate(MeleeClass meleeClass, int melee, int strength, int seeds,
            bool meleeRegen)
        {
            var dps = new double[seeds];
            var swings = new double[seeds];
            var hitRates = new double[seeds];
            var grazeRates = new double[seeds];
            var missRates = new double[seeds];
            var stamina = new double[4];

            for (var i = 0; i < seeds; i++)
            {
                var run = MeleeSim.Run(meleeClass, melee, strength, 60f, 1000 + i, meleeRegen);
                dps[i] = run.Dps;
                swings[i] = run.SwingsPerMinute;
                var parts = Math.Max(1, run.Resolved);
                hitRates[i] = run.Hits / (double)parts;
                grazeRates[i] = run.Grazes / (double)parts;
                missRates[i] = run.Misses / (double)parts;
                stamina[0] += run.StaminaAt0;
                stamina[1] += run.StaminaAt15;
                stamina[2] += run.StaminaAt30;
                stamina[3] += run.StaminaAt60;
            }

            return new FightCell
            {
                Class = meleeClass,
                Melee = melee,
                Strength = strength,
                DpsMean = Mean(dps),
                DpsCi = Ci95(dps),
                SwingsPerMinuteMean = Mean(swings),
                SwingsPerMinuteCi = Ci95(swings),
                HitRate = Mean(hitRates),
                GrazeRate = Mean(grazeRates),
                MissRate = Mean(missRates),
                Stamina0 = stamina[0] / seeds,
                Stamina15 = stamina[1] / seeds,
                Stamina30 = stamina[2] / seeds,
                Stamina60 = stamina[3] / seeds
            };
        }

        private static double Mean(double[] values)
        {
            var total = 0.0;
            for (var i = 0; i < values.Length; i++) total += values[i];
            return total / values.Length;
        }

        /// <summary>Two-sided 95% CI, t = 2.045 for n = 30.</summary>
        private static double Ci95(double[] values)
        {
            var mean = Mean(values);
            var sum = 0.0;
            for (var i = 0; i < values.Length; i++)
            {
                var delta = values[i] - mean;
                sum += delta * delta;
            }

            var sd = Math.Sqrt(sum / Math.Max(1, values.Length - 1));
            return 2.045 * sd / Math.Sqrt(values.Length);
        }

        [Test]
        public void FightMatrix_IsMonotonic_InMeleeAndStrength()
        {
            const int seeds = 30;
            var levels = new[] { 1, 50, 100 };
            var cells = new Dictionary<string, FightCell>();
            var json = new StringBuilder();
            json.Append("{\n  \"generatedBy\": \"combat-lab\",\n  \"seedsPerCell\": 30,\n  \"durationSeconds\": 60,\n  \"staminaModel\": \"option A: 4/s in melee window, 8/s idle\",\n  \"fights\": [\n");

            var first = true;
            foreach (var meleeClass in new[] { MeleeClass.Blade, MeleeClass.Blunt })
            {
                foreach (var melee in levels)
                {
                    foreach (var strength in levels)
                    {
                        var cell = Aggregate(meleeClass, melee, strength, seeds, true);
                        cells[$"{meleeClass}|{melee}|{strength}"] = cell;

                        if (!first) json.Append(",\n");
                        first = false;
                        json.Append("    {");
                        json.Append($"\"class\": \"{meleeClass}\", \"melee\": {melee}, \"strength\": {strength}, ");
                        json.Append($"\"dpsMean\": {cell.DpsMean:0.###}, \"dpsCi95\": {cell.DpsCi:0.###}, ");
                        json.Append($"\"swingsPerMinuteMean\": {cell.SwingsPerMinuteMean:0.##}, \"swingsPerMinuteCi95\": {cell.SwingsPerMinuteCi:0.##}, ");
                        json.Append($"\"hitRate\": {cell.HitRate:0.####}, \"grazeRate\": {cell.GrazeRate:0.####}, \"missRate\": {cell.MissRate:0.####}, ");
                        json.Append($"\"staminaAt0\": {cell.Stamina0:0.##}, \"staminaAt15\": {cell.Stamina15:0.##}, ");
                        json.Append($"\"staminaAt30\": {cell.Stamina30:0.##}, \"staminaAt60\": {cell.Stamina60:0.##}");
                        json.Append('}');
                    }
                }
            }

            var before = Aggregate(MeleeClass.Blade, 1, 1, seeds, false);
            json.Append(",\n    {");
            json.Append($"\"class\": \"Blade\", \"melee\": 1, \"strength\": 1, \"staminaModel\": \"before option A (no regen tick in lab)\", ");
            json.Append($"\"dpsMean\": {before.DpsMean:0.###}, \"dpsCi95\": {before.DpsCi:0.###}, ");
            json.Append($"\"swingsPerMinuteMean\": {before.SwingsPerMinuteMean:0.##}, \"swingsPerMinuteCi95\": {before.SwingsPerMinuteCi:0.##}");
            json.Append('}');
            json.Append("\n  ]\n}\n");
            WriteArtifact("melee-fight-matrix.json", json.ToString());

            var markdown = new StringBuilder();
            markdown.AppendLine("# P2 melee fight matrix (60 s, mean of 30 seeds, ±95% CI)");
            markdown.AppendLine();
            markdown.AppendLine("| Class | Melee | Str | DPS mean ± CI | Swings/min mean ± CI | Hit | Graze | Miss | Stam 0 | Stam 15 | Stam 30 | Stam 60 |");
            markdown.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
            foreach (var cell in cells.Values)
            {
                markdown.AppendLine($"| {cell.Class} | {cell.Melee} | {cell.Strength} | {cell.DpsMean:0.##} ± {cell.DpsCi:0.##} | {cell.SwingsPerMinuteMean:0.##} ± {cell.SwingsPerMinuteCi:0.##} | {cell.HitRate * 100:0.#}% | {cell.GrazeRate * 100:0.#}% | {cell.MissRate * 100:0.#}% | {cell.Stamina0:0.#} | {cell.Stamina15:0.#} | {cell.Stamina30:0.#} | {cell.Stamina60:0.#} |");
            }

            markdown.AppendLine();
            markdown.AppendLine($"Blade M1S1 swings/min before option A: **{before.SwingsPerMinuteMean:0.##} ± {before.SwingsPerMinuteCi:0.##}**; after: **{cells["Blade|1|1"].SwingsPerMinuteMean:0.##} ± {cells["Blade|1|1"].SwingsPerMinuteCi:0.##}**.");
            WriteArtifact("fight-matrix.md", markdown.ToString());

            var after = cells["Blade|1|1"];
            Assert.That(after.SwingsPerMinuteMean, Is.GreaterThanOrEqualTo(before.SwingsPerMinuteMean * 1.5),
                $"option A must lift Blade M1S1 swings/min from {before.SwingsPerMinuteMean:0.##} to >= {before.SwingsPerMinuteMean * 1.5:0.##}; measured {after.SwingsPerMinuteMean:0.##}");

            var dps1 = cells["Blade|1|50"].DpsMean;
            var dps50 = cells["Blade|50|50"].DpsMean;
            var dps100 = cells["Blade|100|50"].DpsMean;
            Assert.That(dps50, Is.GreaterThan(dps1), "Blade DPS must increase M1 -> M50 at Strength 50");
            Assert.That(dps100, Is.GreaterThan(dps50), "Blade DPS must increase M50 -> M100 at Strength 50");

            var low = MeleeSim.OneSwing(MeleeClass.Blade, 50, 1,
                new SequenceRandomSource(0.0f, 0.5f, 0.99f), out var lowDamage, out _, out _, out _);
            var high = MeleeSim.OneSwing(MeleeClass.Blade, 50, 100,
                new SequenceRandomSource(0.0f, 0.5f, 0.99f), out var highDamage, out _, out _, out _);
            Assert.That(low.HasValue && high.HasValue, Is.True);
            Assert.That(highDamage / lowDamage, Is.EqualTo(2f).Within(0.001f));
        }

        // ── 4. stamina ──────────────────────────────────────────────────────────────────

        [Test]
        public void StaminaGate_RefusesBelowCost_AndStrengthLowersCost()
        {
            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 1,
                MeleeClass.Blade, out var data);
            var target = MeleeSim.SpawnTarget("zombie", UnitRole.Zombie, UnitFaction.Zombie);
            target.transform.position = new Vector3(0f, 0f, 1f);
            var manager = MeleeSim.NewManager();
            manager.RandomSource = new SequenceRandomSource(0f, 0.5f, 0.99f);

            var skill = CombatSpecialityMap.MeleeSkillKey(MeleeClass.Blade);
            var specialityLevel = CombatSpecialityStats.SpecialityLevelOf(attacker.Stats, skill);
            var cost = MeleeStrengthModel.SwingStamina(data.ResolveProfile().LightStaminaCost, 1f, 0f) *
                       CombatSpecialityTuning.SwingStaminaMultiplier(specialityLevel);
            attacker.Stats.Stamina = cost - 0.01f;
            Assert.That(manager.TryRequestDirectSwing(attacker, target.Health, () => false), Is.False,
                "a swing below stamina cost must be refused");
            Assert.That(attacker.Stats.Stamina, Is.EqualTo(cost - 0.01f).Within(0.001f), "a refused swing drains nothing");

            attacker.Stats.Stamina = 100f;
            Assert.That(manager.TryRequestDirectSwing(attacker, target.Health, () => false), Is.True);
            Assert.That(attacker.Stats.Stamina, Is.LessThan(100f));

            var strength1Cost = 100f - attacker.Stats.Stamina;
            var strength100Cost = MeleeStrengthModel.SwingStamina(6f, 100f, 0f);
            Assert.That(strength100Cost, Is.LessThan(strength1Cost), "Strength lowers the swing cost");
        }

        [Test]
        public void StaminaPool_NeverGoesNegative()
        {
            foreach (var level in new[] { 1, 50, 100 })
            {
                var fight = MeleeSim.Run(MeleeClass.Blade, level, level, 60f, 7);
                Assert.That(fight.StaminaAt15, Is.GreaterThanOrEqualTo(0f));
                Assert.That(fight.StaminaAt30, Is.GreaterThanOrEqualTo(0f));
                Assert.That(fight.StaminaAt60, Is.GreaterThanOrEqualTo(0f));
            }
        }

        // ── 5. XP ───────────────────────────────────────────────────────────────────────

        [Test]
        public void ConfirmedHit_PaysTheFalloffRing()
        {
            var go = new GameObject("stats");
            var stats = go.AddComponent<UnitStats>();

            var awarded = new float[5];
            for (var i = 0; i < awarded.Length; i++)
                awarded[i] = stats.RecordConfirmedHit(UnitStatKey.Melee, 42, true, 3f, 0f);

            Assert.That(awarded[0], Is.EqualTo(3f).Within(1e-4f));
            Assert.That(awarded[1], Is.EqualTo(1.8f).Within(1e-4f));
            Assert.That(awarded[2], Is.EqualTo(0.9f).Within(1e-4f));
            Assert.That(awarded[3], Is.EqualTo(0.3f).Within(1e-4f));
            Assert.That(awarded[4], Is.EqualTo(0f).Within(1e-4f));
            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 42, false, 3f, 0f), Is.EqualTo(0f),
                "ineligible targets pay nothing and consume no slot");
            Assert.That(stats.RecordConfirmedHit(UnitStatKey.Melee, 99, true, 3f, 0f), Is.EqualTo(3f).Within(1e-4f),
                "a new target resets the ring");
        }

        [Test]
        public void ShootingAndMelee_LevelUpOnTheSharedCurve()
        {
            var go = new GameObject("stats");
            var stats = go.AddComponent<UnitStats>();
            var total = SkillXpCost.CumulativeXp(100);
            Assert.That(total, Is.EqualTo(6609), "approved curve total");

            stats.RecordConfirmedHit(UnitStatKey.Melee, 1, true, total, 0f);
            stats.RecordConfirmedHit(UnitStatKey.Shooting, 2, true, total, 0f);

            Assert.That(stats.GetStatValue(UnitStatKey.Melee), Is.EqualTo(100));
            Assert.That(stats.GetStatValue(UnitStatKey.Shooting), Is.EqualTo(100));
        }

        [Test]
        public void StrengthAward_UsesTheWeightRow_NotTheLegacy25()
        {
            var swing = MeleeSim.OneSwing(MeleeClass.Blade, 1, 1,
                new SequenceRandomSource(0.0f, 0.5f, 0.99f), out _, out _, out var stats, out _);

            Assert.That(swing.HasValue, Is.True);
            Assert.That(stats.GetStatExperience(UnitStatKey.Strength),
                Is.EqualTo(MeleeXpAwards.StrengthHitXp(1f)).Within(1e-4f),
                "1 kg blade pays 0.875 Strength XP, not the legacy 2.5");
        }

        [Test]
        public void NoXp_OnAlliedOrDownedTargets()
        {
            FactionManager.Hostile = false;
            var allied = MeleeSim.OneSwing(MeleeClass.Blade, 50, 50,
                new SequenceRandomSource(0.0f, 0.5f, 0.99f), out var alliedDamage, out _, out var alliedStats, out _);
            Assert.That(allied.HasValue, Is.True);
            Assert.That(alliedDamage, Is.GreaterThan(0f), "the swing still lands");
            Assert.That(alliedStats.GetStatExperience(UnitStatKey.Melee), Is.EqualTo(0f));

            FactionManager.Hostile = true;
            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 50,
                MeleeClass.Blade, out _);
            var target = MeleeSim.SpawnTarget("downed", UnitRole.Survivor, UnitFaction.Zombie);
            target.transform.position = new Vector3(0f, 0f, 1f);
            target.gameObject.AddComponent<UnitKnockout>().Apply(60f);

            var manager = MeleeSim.NewManager();
            manager.RandomSource = new SequenceRandomSource(0f, 0.5f, 0.99f);
            Assert.That(manager.TryRequestDirectSwing(attacker, target.Health, () => false), Is.True);
            for (var frame = 0; frame < 120; frame++)
            {
                SimClockHost.Current.Step(MeleeSim.StepSeconds);
                Reflect.Call(manager, "Update");
            }

            Assert.That(attacker.Stats.GetStatExperience(UnitStatKey.Melee), Is.EqualTo(0f),
                "a KO'd body pays no XP until it wakes");
        }

        // ── 6. takedown ─────────────────────────────────────────────────────────────────

        [Test]
        public void Assassinate_KillsThroughOneDamageApplication()
        {
            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 50,
                MeleeClass.Blade, out _);
            var target = MeleeSim.SpawnTarget("civilian", UnitRole.Survivor, UnitFaction.Survivor, 80f);
            var manager = MeleeSim.NewManager();

            Assert.That(manager.TryResolveMeleeTakedown(attacker, target, TakedownKind.Assassinate,
                MeleeClass.Blade, true), Is.True);
            Assert.That(target.Health.IsDead, Is.True);
            Assert.That(HealthLog.DamageApplied.Count, Is.EqualTo(1), "one damage application");
            Assert.That(attacker.Stats.GetStatExperience(UnitStatKey.Melee),
                Is.EqualTo(MeleeXpAwards.AssassinateTakedownXp).Within(1e-4f));
        }

        [Test]
        public void Knockout_DurationByStrength_WakesOnce_AndPublishesKnockoutEnded()
        {
            var expected = new[] { 60f, 60f + 120f * SkillProgressionCurve.Eased(50f), 180f };
            var levels = new[] { 1, 50, 100 };

            for (var i = 0; i < levels.Length; i++)
            {
                ResetClock();
                var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50,
                    levels[i], MeleeClass.Blunt, out _);
                var target = MeleeSim.SpawnTarget("human", UnitRole.Survivor, UnitFaction.Survivor);
                var manager = MeleeSim.NewManager();

                Assert.That(manager.TryResolveMeleeTakedown(attacker, target, TakedownKind.Knockout,
                    MeleeClass.Blunt, true), Is.True);

                var knockout = target.GetComponent<UnitKnockout>();
                Assert.That(knockout, Is.Not.Null);
                Assert.That(knockout.IsOut, Is.True);
                Assert.That(knockout.Until, Is.EqualTo(expected[i]).Within(0.5f));
                Assert.That(knockout.CanLoot, Is.True);
                Assert.That(knockout.CanTie, Is.True);
                Assert.That(knockout.CanKill, Is.True);
                Assert.That(target.Health.IsDead, Is.False, "a KO is not a death");

                SimClockHost.Current.Step(expected[i] + 1f);
                Reflect.Call(knockout, "Update");
                Assert.That(knockout.IsOut, Is.False);
                Reflect.Call(knockout, "Update");
                Assert.That(CoreEventBus.KnockoutsEnded.Count, Is.EqualTo(1), "wake publishes exactly once");
                Assert.That(CoreEventBus.KnockoutsEnded[0].Target, Is.EqualTo(target));
                Assert.That(PublishedTypeNameContains("UnitCollapsed"), Is.False, "a KO must not collapse");
            }
        }

        [Test]
        public void ZombieKnockout_DegradesToHeavyStagger()
        {
            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 50,
                MeleeClass.Blunt, out _);
            var zombie = MeleeSim.SpawnTarget("zombie", UnitRole.Zombie, UnitFaction.Zombie);
            var manager = MeleeSim.NewManager();

            Assert.That(manager.TryResolveMeleeTakedown(attacker, zombie, TakedownKind.Knockout,
                MeleeClass.Blunt, true), Is.True);

            Assert.That(zombie.GetComponent<UnitKnockout>(), Is.Null, "never a KO on a zombie");
            Assert.That(HealthLog.DamageApplied.Count, Is.EqualTo(1));
            Assert.That(CoreEventBus.Resolved.Count, Is.EqualTo(1));
            Assert.That(CoreEventBus.Resolved[0].AttackerStunChance01, Is.EqualTo(1f), "guaranteed heavy stagger");
        }

        [Test]
        public void FailedTakedown_IsDoubleHitPlusGuaranteedStagger()
        {
            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 1,
                MeleeClass.Blade, out _);
            var target = MeleeSim.SpawnTarget("human", UnitRole.Survivor, UnitFaction.Survivor, 10000f);
            var manager = MeleeSim.NewManager();

            var normal = MeleeDamageModel.SwingDamage(MeleeClassProfiles.For(MeleeClass.Blade), false, 1f,
                MeleeOutcome.Hit);
            Assert.That(manager.TryResolveMeleeTakedown(attacker, target, TakedownKind.Assassinate,
                MeleeClass.Blade, false), Is.True);

            Assert.That(HealthLog.DamageApplied.Count, Is.EqualTo(1));
            Assert.That(HealthLog.DamageApplied[0], Is.EqualTo(normal * 2f).Within(0.01f));
            Assert.That(CoreEventBus.Resolved.Count, Is.EqualTo(1));
            Assert.That(CoreEventBus.Resolved[0].AttackerStunChance01, Is.EqualTo(1f));
        }

        [Test]
        public void TakedownEntry_TakesSuccessAsInput_AndPublishesNoAudioTakedownEvent()
        {
            var method = typeof(CombatEncounterManager).GetMethod("TryResolveMeleeTakedown");
            Assert.That(method, Is.Not.Null);
            foreach (var parameter in method.GetParameters())
                Assert.That(parameter.ParameterType, Is.Not.EqualTo(typeof(IRandomSource)));

            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 50,
                MeleeClass.Blunt, out _);
            var target = MeleeSim.SpawnTarget("human", UnitRole.Survivor, UnitFaction.Survivor);
            var manager = MeleeSim.NewManager();
            manager.TryResolveMeleeTakedown(attacker, target, TakedownKind.Knockout, MeleeClass.Blunt, true);

            Assert.That(PublishedTypeNameContains("Takedown"), Is.False,
                "melee publishes no audio takedown event");
            Assert.That(PublishedTypeNameContains("UnitCollapsed"), Is.False);
        }

        private static bool PublishedTypeNameContains(string fragment)
        {
            for (var i = 0; i < CoreEventBus.Published.Count; i++)
            {
                var name = CoreEventBus.Published[i].GetType().Name;
                if (name.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            return false;
        }

        // ── 7. regression: cadence = clip, no phantom swings ────────────────────────────

        [Test]
        public void SwingCadence_MatchesTheClip_AndNoPhantomSwings()
        {
            var result = MeleeSim.Run(MeleeClass.Blade, 50, 50, 20f, 13);
            Assert.That(result.Windups, Is.GreaterThan(3));
            Assert.That(result.Resolved, Is.InRange(result.Windups - 1, result.Windups));

            var clip = CombatSwingCatalog.SwordLightASeconds;
            for (var i = 1; i < CoreEventBus.WindupTimes.Count; i++)
            {
                var delta = CoreEventBus.WindupTimes[i] - CoreEventBus.WindupTimes[i - 1];
                Assert.That(delta, Is.GreaterThanOrEqualTo(clip - 1e-3f),
                    $"swing {i} started before the {clip:0.###}s clip finished");
            }
        }

        private static void WriteArtifact(string fileName, string contents)
        {
            foreach (var root in ArtifactRoots)
            {
                if (!Directory.Exists(root)) Directory.CreateDirectory(root);
                File.WriteAllText(Path.Combine(root, fileName), contents);
            }
        }
        // ── 8. block seam, GetMeleeClass, takedown events ───────────────────────────────

        private delegate float ResolveBlockedPartDelegate(CombatEncounterManager manager, Unit attacker, Unit defender, float damage, bool heavy, float nowSeconds, out bool parried, out float attackerStunSeconds);

        private static Unit SpawnBlockFight(MeleeClass meleeClass, out Unit defender,
            out FakeMeleeBlockState block, float stamina = 100f)
        {
            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 1,
                meleeClass, out _);
            defender = MeleeSim.SpawnTarget("defender", UnitRole.Survivor, UnitFaction.Survivor);
            attacker.transform.position = Vector3.zero;
            attacker.transform.forward = Vector3.forward;
            defender.transform.position = new Vector3(0f, 0f, 1f);
            defender.transform.forward = new Vector3(0f, 0f, -1f);
            defender.Stats.Stamina = stamina;
            block = defender.gameObject.AddComponent<FakeMeleeBlockState>();
            return attacker;
        }

        private static CombatTickResolvedEvent SwingAt(Unit attacker, Unit defender, IRandomSource rng,
            out CombatEncounterManager manager)
        {
            var clock = SimClockHost.Current;
            manager = MeleeSim.NewManager();
            manager.RandomSource = rng;
            var weapon = attacker.GetComponent<WeaponSystem>();
            manager.TryRequestDirectSwing(attacker, defender.Health, () => weapon.TryAttackTarget(defender.Health));
            for (var frame = 0; frame < 240 && CoreEventBus.Resolved.Count == 0; frame++)
            {
                clock.Step(MeleeSim.StepSeconds);
                Reflect.Call(manager, "Update");
            }

            Assert.That(CoreEventBus.Resolved.Count, Is.GreaterThan(0), "the swing must resolve");
            return CoreEventBus.Resolved[0];
        }

        [Test]
        public void BlockedLightHit_TakesReducedDamage_AndDrainsDefenderStamina()
        {
            var attacker = SpawnBlockFight(MeleeClass.Blade, out var defender, out var block);
            block.BlockStartedTime = 0f; // contact is ~0.27 s: outside the 0.10 s parry window
            var resolved = SwingAt(attacker, defender, new SequenceRandomSource(0f, 0.5f), out _);

            Assert.That(resolved.Damage, Is.EqualTo(9f).Within(1e-3f), "18 x (1 - 0.50) at Melee 1");
            Assert.That(defender.Stats.Stamina, Is.EqualTo(92f).Within(1e-3f), "light block costs 8");
            Assert.That(block.BreakCalls, Is.EqualTo(0));
        }

        [Test]
        public void HitOutsideThe120DegreeArc_IsNotBlocked()
        {
            var attacker = SpawnBlockFight(MeleeClass.Blade, out var defender, out var block);
            defender.transform.forward = Vector3.forward; // facing away from the attacker
            block.BlockStartedTime = 0f;
            var resolved = SwingAt(attacker, defender, new SequenceRandomSource(0f, 0.5f), out _);

            Assert.That(resolved.Damage, Is.EqualTo(18f).Within(1e-3f));
            Assert.That(defender.Stats.Stamina, Is.EqualTo(100f).Within(1e-3f));
        }

        [Test]
        public void ParryInsideWindow_DealsZero_AndStunsTheAttacker()
        {
            var attacker = SpawnBlockFight(MeleeClass.Blade, out var defender, out var block);
            var stun = attacker.gameObject.AddComponent<FakeStunTarget>();
            attacker.OptionalAI = stun;
            block.BlockStartedTime = 0.2f; // contact ~0.27 s => ~0.07 s into the 0.10 s window
            var resolved = SwingAt(attacker, defender, new SequenceRandomSource(0f, 0.5f), out _);

            Assert.That(resolved.Damage, Is.EqualTo(0f));
            Assert.That(stun.LastStunSeconds, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(defender.Stats.Stamina, Is.EqualTo(92f).Within(1e-3f), "a parry still pays the block cost");
        }

        [Test]
        public void StaminaBelowCost_BreaksBlockOnce_WithOneSecondLockout()
        {
            var attacker = SpawnBlockFight(MeleeClass.Blade, out var defender, out var block, stamina: 1f);
            block.BlockStartedTime = 0f;
            var resolved = SwingAt(attacker, defender, new SequenceRandomSource(0f, 0.5f), out _);

            Assert.That(resolved.Damage, Is.EqualTo(18f).Within(1e-3f), "a broken block takes full damage");
            Assert.That(block.BreakCalls, Is.EqualTo(1));
            Assert.That(block.LastLockoutSeconds, Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void NoBlockComponent_LeavesDamageUnchanged()
        {
            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 1,
                MeleeClass.Blade, out _);
            var defender = MeleeSim.SpawnTarget("defender", UnitRole.Survivor, UnitFaction.Survivor);
            attacker.transform.forward = Vector3.forward;
            defender.transform.position = new Vector3(0f, 0f, 1f);
            defender.transform.forward = new Vector3(0f, 0f, -1f);

            var resolved = SwingAt(attacker, defender, new SequenceRandomSource(0f, 0.5f), out _);
            Assert.That(resolved.Damage, Is.EqualTo(18f).Within(1e-3f));
        }

        [Test]
        public void BlockPath_DoesNotAllocate_PerBlockedHit()
        {
            var attacker = SpawnBlockFight(MeleeClass.Blade, out var defender, out var block, stamina: 1e9f);
            block.BlockStartedTime = 0f;
            var manager = MeleeSim.NewManager();
            var method = typeof(CombatEncounterManager).GetMethod("ResolveBlockedPart",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            var resolve = (ResolveBlockedPartDelegate)method.CreateDelegate(typeof(ResolveBlockedPartDelegate));

            for (var i = 0; i < 100; i++) resolve(manager, attacker, defender, 10f, false, 0.5f, out _, out _);
            GC.Collect();
            // The test bus boxes events into its Published list; the product path must not allocate.
            CoreEventBus.CapturePublished = false;
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) resolve(manager, attacker, defender, 10f, false, 0.5f, out _, out _);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            CoreEventBus.CapturePublished = true;

            Assert.That(allocated, Is.EqualTo(0), "no allocation on the blocked-hit path");
        }

        [Test]
        public void GetMeleeClass_ReportsEveryWeaponClass_AndUnarmed()
        {
            ResetClock();
            var manager = MeleeSim.NewManager();
            var classes = new[] { MeleeClass.Blade, MeleeClass.Blade, MeleeClass.Blunt, MeleeClass.Improvised, MeleeClass.Improvised };
            for (var i = 0; i < classes.Length; i++)
            {
                var unit = MeleeSim.SpawnArmed($"weapon-{i}", UnitRole.Player, UnitFaction.Survivor, 1, 1,
                    classes[i], out _);
                Assert.That(manager.GetMeleeClass(unit), Is.EqualTo(classes[i]), $"weapon {i}");
            }

            var unarmed = MeleeSim.SpawnTarget("unarmed", UnitRole.Player, UnitFaction.Survivor);
            Assert.That(manager.GetMeleeClass(unarmed), Is.EqualTo(MeleeClass.Unarmed));
        }

        [Test]
        public void SuccessfulAssassination_PublishesNoTick_ButOneDeathEvent()
        {
            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 50,
                MeleeClass.Blade, out _);
            var target = MeleeSim.SpawnTarget("target", UnitRole.Survivor, UnitFaction.Survivor, 80f);
            var manager = MeleeSim.NewManager();

            Assert.That(manager.TryResolveMeleeTakedown(attacker, target, TakedownKind.Assassinate,
                MeleeClass.Blade, true), Is.True);

            Assert.That(CoreEventBus.Resolved.Count, Is.EqualTo(0), "no CombatTickResolvedEvent on success");
            Assert.That(CountPublished<UnitDeathEvent>(), Is.EqualTo(1), "UnitDeathEvent still fires");
            Assert.That(HealthLog.DamageApplied.Count, Is.EqualTo(1));
        }

        [Test]
        public void FailedAndDegradedTakedowns_PublishOneTick_FlaggedIsTakedown()
        {
            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 1,
                MeleeClass.Blade, out _);
            var human = MeleeSim.SpawnTarget("human", UnitRole.Survivor, UnitFaction.Survivor, 10000f);
            var manager = MeleeSim.NewManager();
            Assert.That(manager.TryResolveMeleeTakedown(attacker, human, TakedownKind.Assassinate,
                MeleeClass.Blade, false), Is.True);
            Assert.That(CoreEventBus.Resolved.Count, Is.EqualTo(1));
            Assert.That(CoreEventBus.Resolved[0].IsTakedown, Is.True);

            ResetClock();
            var bluntAttacker = MeleeSim.SpawnArmed("blunt", UnitRole.Player, UnitFaction.Survivor, 50, 1,
                MeleeClass.Blunt, out _);
            var zombie = MeleeSim.SpawnTarget("zombie", UnitRole.Zombie, UnitFaction.Zombie);
            var bluntManager = MeleeSim.NewManager();
            Assert.That(bluntManager.TryResolveMeleeTakedown(bluntAttacker, zombie, TakedownKind.Knockout,
                MeleeClass.Blunt, true), Is.True);
            Assert.That(CoreEventBus.Resolved.Count, Is.EqualTo(1));
            Assert.That(CoreEventBus.Resolved[0].IsTakedown, Is.True);
        }


        private static UnitBlockedHitEvent? SingleBlockedEvent()
        {
            UnitBlockedHitEvent? found = null;
            for (var i = 0; i < CoreEventBus.Published.Count; i++)
            {
                if (CoreEventBus.Published[i] is not UnitBlockedHitEvent blocked) continue;
                Assert.That(found, Is.Null, "exactly one UnitBlockedHitEvent per blocked part");
                found = blocked;
            }

            return found;
        }

        [Test]
        public void BlockedHit_PublishesOneUnitBlockedHitEvent_WithDamageAfterBlock()
        {
            var attacker = SpawnBlockFight(MeleeClass.Blade, out var defender, out var block);
            block.BlockStartedTime = 0f;
            SwingAt(attacker, defender, new SequenceRandomSource(0f, 0.5f), out _);

            var blocked = SingleBlockedEvent();
            Assert.That(blocked.HasValue, Is.True);
            Assert.That(blocked.Value.Defender, Is.EqualTo(defender));
            Assert.That(blocked.Value.Attacker, Is.EqualTo(attacker));
            Assert.That(blocked.Value.DamageAfterBlock, Is.EqualTo(9f).Within(1e-3f));
            Assert.That(blocked.Value.Parried, Is.False);
        }

        [Test]
        public void Parry_PublishesOneUnitBlockedHitEvent_WithZeroDamageAndParried()
        {
            var attacker = SpawnBlockFight(MeleeClass.Blade, out var defender, out var block);
            block.BlockStartedTime = 0.2f;
            SwingAt(attacker, defender, new SequenceRandomSource(0f, 0.5f), out _);

            var blocked = SingleBlockedEvent();
            Assert.That(blocked.HasValue, Is.True);
            Assert.That(blocked.Value.DamageAfterBlock, Is.EqualTo(0f));
            Assert.That(blocked.Value.Parried, Is.True);
        }

        [Test]
        public void NoMeleeBlockState_PublishesNoUnitBlockedHitEvent()
        {
            ResetClock();
            var attacker = MeleeSim.SpawnArmed("attacker", UnitRole.Player, UnitFaction.Survivor, 50, 1,
                MeleeClass.Blade, out _);
            var defender = MeleeSim.SpawnTarget("defender", UnitRole.Survivor, UnitFaction.Survivor);
            attacker.transform.forward = Vector3.forward;
            defender.transform.position = new Vector3(0f, 0f, 1f);
            defender.transform.forward = new Vector3(0f, 0f, -1f);
            SwingAt(attacker, defender, new SequenceRandomSource(0f, 0.5f), out _);

            Assert.That(SingleBlockedEvent(), Is.Null);
        }
        private static int CountPublished<T>() where T : struct, IGameEvent
        {
            var count = 0;
            for (var i = 0; i < CoreEventBus.Published.Count; i++)
                if (CoreEventBus.Published[i] is T) count++;
            return count;
        }
    }
}
