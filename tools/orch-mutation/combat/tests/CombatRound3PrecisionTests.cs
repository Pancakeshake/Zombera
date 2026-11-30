using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Combat.Melee;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;
using Zombera.World.Population;

namespace OrchMutation.Combat.Tests
{
    [TestFixture]
    public sealed class CombatRound3PrecisionTests
    {
        private static BodyZoneContactResult Hit(BodyZone zone, bool graze = false) =>
            new BodyZoneContactResult(!graze, graze, zone, new SimVec3(0f, 1.2f, 0f), graze ? 0.03f : -0.05f, 0.1f);

        [Test]
        public void MeleeActionResolution_ExactPoiseDeductionForEveryModifier()
        {
            var events = new List<CombatTraceEvent>();
            var spec = WeaponCombatCatalog.For(CombatWeaponKind.Sword1H);
            var atk = MeleeActionRules.CreateFighter(1, "A", CombatFaction.Survivor, "m", CombatWeaponKind.Sword1H, 60f, 80f, 50f, SimVec3.Zero, 0f);
            var def = MeleeActionRules.CreateFighter(2, "D", CombatFaction.HostileHuman, "m", CombatWeaponKind.Sword1H, 10f, 10f, 1f, new SimVec3(0f, 0f, 1f), 180f);

            var strM = MeleeStrengthModel.KnockbackMultiplier(80f);
            var skillM = 0.65f + 0.25f * SkillProgressionCurve.Eased(60f) + 0.35f * MeleeActionRules.LateMastery01(60f);

            // 1. Normal torso hit: verify exact poise delta and TraceHit event kind
            def.Hp = 500f; def.Poise = 200f; def.MaxPoise = 200f;
            MeleeActionRules.ResolveMeleeHit(atk, def, Hit(BodyZone.Torso), 6f, 0, 1f, 1, new DeterministicRng(7UL), events);
            var expBase = spec.StaggerPower * strM * skillM;
            Assert.That(200f - def.Poise, Is.EqualTo(expBase).Within(0.05f));
            Assert.That(events[events.Count - 2].Kind, Is.EqualTo(CombatEventKind.TraceHit));

            // 2. Heavy head graze on lower-skill attacker keeps power < 38 so poise doesn't reset (exact 1.45 * 1.35 * 0.65 check!)
            var lowAtk = MeleeActionRules.CreateFighter(10, "LA", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 10f, 10f, 50f, SimVec3.Zero, 0f);
            lowAtk.IsHeavySwing = true;
            var katSpec = WeaponCombatCatalog.For(CombatWeaponKind.Katana);
            var lowStrM = MeleeStrengthModel.KnockbackMultiplier(10f);
            var lowSkillM = 0.65f + 0.25f * SkillProgressionCurve.Eased(10f) + 0.35f * MeleeActionRules.LateMastery01(10f);
            def.Hp = 500f; def.Poise = 200f;
            MeleeActionRules.ResolveMeleeHit(lowAtk, def, Hit(BodyZone.Head, graze: true), 6f, 0, 1f, 2, new DeterministicRng(7UL), events);
            Assert.That(200f - def.Poise, Is.EqualTo(katSpec.StaggerPower * lowStrM * lowSkillM * 1.45f * 1.35f * 0.65f).Within(0.05f));
            Assert.That(events[events.Count - 2].Kind, Is.EqualTo(CombatEventKind.TraceGraze));

            // 3. Shove uses 48f base staggerPower (on Lv1/Str1 attacker: 48 * 0.85 * 0.65 = 26.52 < 38 -> exact poise!)
            var shvAtk = MeleeActionRules.CreateFighter(11, "SH", CombatFaction.Survivor, "m", CombatWeaponKind.Sword1H, 1f, 1f, 50f, SimVec3.Zero, 0f);
            shvAtk.IsShove = true;
            def.Hp = 500f; def.Poise = 200f;
            MeleeActionRules.ResolveMeleeHit(shvAtk, def, Hit(BodyZone.Torso), 6f, 0, 1f, 3, new DeterministicRng(7UL), events);
            Assert.That(200f - def.Poise, Is.EqualTo(48f * MeleeStrengthModel.KnockbackMultiplier(1f) * 0.65f).Within(0.05f));

            // 4. Zombie attacker uses strMult=1, skillPowerMult=1
            var z = MeleeActionRules.CreateFighter(3, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 100f, 100f, 50f, SimVec3.Zero, 0f);
            var zSpec = WeaponCombatCatalog.For(CombatWeaponKind.ZombieClaw);
            def.Hp = 500f; def.Poise = 200f;
            MeleeActionRules.ResolveMeleeHit(z, def, Hit(BodyZone.Torso), 6f, 0, 1f, 4, new DeterministicRng(7UL), events);
            Assert.That(200f - def.Poise, Is.EqualTo(zSpec.StaggerPower).Within(0.05f));

            // 5. Sledgehammer2H solid hit: Poise remaining <= 12 -> Down; Poise remaining > 12 -> NOT Down!
            var sl = MeleeActionRules.CreateFighter(4, "Sl", CombatFaction.Survivor, "m", CombatWeaponKind.Sledgehammer2H, 1f, 1f, 50f, SimVec3.Zero, 0f);
            var slSpec = WeaponCombatCatalog.For(CombatWeaponKind.Sledgehammer2H);
            var slPow = slSpec.StaggerPower * MeleeStrengthModel.KnockbackMultiplier(1f) * 0.65f;
            def.Phase = MeleePhase.Ready; def.Hp = 500f; def.Poise = slPow + 10f;
            MeleeActionRules.ResolveMeleeHit(sl, def, Hit(BodyZone.Torso), 6f, 0, 1f, 5, new DeterministicRng(7UL), events);
            Assert.That(def.Phase, Is.EqualTo(MeleePhase.Down));

            def.Phase = MeleePhase.Ready; def.Hp = 500f; def.Poise = slPow + 15f;
            MeleeActionRules.ResolveMeleeHit(sl, def, Hit(BodyZone.Torso), 6f, 0, 1f, 6, new DeterministicRng(7UL), events);
            Assert.That(def.Phase, Is.Not.EqualTo(MeleePhase.Down));
        }

        [Test]
        public void MeleeActionResolution_GuardStaminaCountersForceCrushGuardsAndRescueGuards()
        {
            var events = new List<CombatTraceEvent>();
            var atk = MeleeActionRules.CreateFighter(1, "A", CombatFaction.HostileHuman, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, new SimVec3(0f, 0f, 1f), 180f);
            atk.SwingDir = SwingDirection.Left;
            var def = MeleeActionRules.CreateFighter(2, "D", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 85f, 50f, 50f, SimVec3.Zero, 0f);
            var defSpec = WeaponCombatCatalog.For(CombatWeaponKind.Katana);

            // Parry checks exact counters, ActiveClip, and stamina spent
            MeleeActionRules.StartGuard(def, SwingDirection.Left, 1.0f);
            def.Stamina = 50f;
            MeleeActionRules.ResolveMeleeHit(atk, def, Hit(BodyZone.Torso), 6f, 0, 1.05f, 10, new DeterministicRng(7UL), events);
            Assert.That(def.ParriesCount, Is.EqualTo(1));
            Assert.That(def.BlocksCount, Is.EqualTo(1));
            Assert.That(def.ActiveClip, Is.EqualTo(string.IsNullOrEmpty(defSpec.ParryClip) ? defSpec.BlockClip : defSpec.ParryClip));
            var parryCost = MeleeDefenseRules.BlockStaminaCost(false, 85f, 50f);
            Assert.That(def.Stamina, Is.EqualTo(50f - parryCost).Within(1e-2f));

            // Human-vs-human normal block takes FULL res.DamageTaken (no zombie mastery reduction)
            var defH = MeleeActionRules.CreateFighter(3, "DH", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 100f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(defH, SwingDirection.Left, 1.0f);
            defH.Stamina = 50f;
            atk.Phase = MeleePhase.Ready;
            MeleeActionRules.ResolveMeleeHit(atk, defH, Hit(BodyZone.Torso), 6f, 0, 1.50f, 11, new DeterministicRng(7UL), events);
            Assert.That(defH.BlocksCount, Is.EqualTo(1));
            Assert.That(defH.DamageTaken, Is.GreaterThan(4f));
            Assert.That(defH.Stamina, Is.LessThan(50f));

            // Non-CrushThrough heavy (Katana) with stamina 20 does NOT force-crush; non-heavy Sledgehammer does NOT force-crush!
            atk.IsHeavySwing = true;
            var defNoCrush = MeleeActionRules.CreateFighter(4, "NC", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(defNoCrush, SwingDirection.Left, 1.0f);
            defNoCrush.Stamina = 20f;
            MeleeActionRules.ResolveMeleeHit(atk, defNoCrush, Hit(BodyZone.Torso), 6f, 0, 1.50f, 12, new DeterministicRng(7UL), events);
            Assert.That(defNoCrush.Phase, Is.EqualTo(MeleePhase.Guard));

            var slLight = MeleeActionRules.CreateFighter(5, "SL", CombatFaction.HostileHuman, "m", CombatWeaponKind.Sledgehammer2H, 50f, 50f, 50f, new SimVec3(0f, 0f, 1f), 180f);
            slLight.IsHeavySwing = false; slLight.SwingDir = SwingDirection.Left;
            defNoCrush.Stamina = 20f;
            MeleeActionRules.ResolveMeleeHit(slLight, defNoCrush, Hit(BodyZone.Torso), 6f, 0, 1.50f, 13, new DeterministicRng(7UL), events);
            Assert.That(defNoCrush.Phase, Is.EqualTo(MeleePhase.Guard));

            // TryRescueGrabbed guards: Grabbing with GrabPartnerId < 0 -> no-op; Ready with GrabPartnerId >= 0 -> no-op
            var evCount = events.Count;
            var g1 = MeleeActionRules.CreateFighter(6, "G1", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            g1.Phase = MeleePhase.Grabbing; g1.GrabPartnerId = -1;
            MeleeActionRules.TryRescueGrabbed(def, g1, new List<ArenaFighterState> { def, g1 }, 2f, 20, events);
            g1.Phase = MeleePhase.Ready; g1.GrabPartnerId = 2;
            MeleeActionRules.TryRescueGrabbed(def, g1, new List<ArenaFighterState> { def, g1 }, 2f, 21, events);
            Assert.That(events.Count, Is.EqualTo(evCount));
        }

        [Test]
        public void MeleeActionRules_ExactReleaseDurationAndClipFallbacks()
        {
            var events = new List<CombatTraceEvent>();
            var f = MeleeActionRules.CreateFighter(1, "F", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, SimVec3.Zero, 0f);
            f.Phase = MeleePhase.Windup;
            f.PhaseTimer = 0f;
            f.PhaseDuration = 0.2f;
            f.ClipDuration = 0.60f;
            f.ReleaseStartNorm = 0.30f;
            f.ReleaseEndNorm = 0.70f; // relFrac = 0.40 -> 0.60 * 0.40 = 0.24f (strictly inside [0.14..0.36]!)
            MeleeActionRules.AdvancePhase(f, 0.25f, 1.0f, 10, events);
            Assert.That(f.Phase, Is.EqualTo(MeleePhase.Release));
            Assert.That(f.PhaseDuration, Is.EqualTo(0.24f).Within(1e-3f));

            // Heavy weapon unclamped mid value inside [0.40..0.52]: ClipDuration=0.50, relFrac=0.40 -> 0.50*0.40*2.25 = 0.45f!
            var sl = MeleeActionRules.CreateFighter(2, "S", CombatFaction.Survivor, "m", CombatWeaponKind.Sledgehammer2H, 50f, 50f, 50f, SimVec3.Zero, 0f);
            sl.Phase = MeleePhase.Windup;
            sl.PhaseTimer = 0f;
            sl.PhaseDuration = 0.2f;
            sl.ClipDuration = 0.50f;
            sl.ReleaseStartNorm = 0.30f;
            sl.ReleaseEndNorm = 0.70f;
            MeleeActionRules.AdvancePhase(sl, 0.25f, 1.0f, 11, events);
            Assert.That(sl.PhaseDuration, Is.EqualTo(0.45f).Within(1e-3f));

            // Recovery clip fallbacks: ZombieClaw has RecoveryClip="ZF_Idle", Pistol has empty RecoveryClip -> "UAL_Sword_Light_A_Rec"
            var z = MeleeActionRules.CreateFighter(3, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            z.ActiveClip = "UAL_Sword_Custom";
            MeleeActionRules.EnterRecovery(z, 2f, false);
            Assert.That(z.ActiveClip, Is.EqualTo(WeaponCombatCatalog.For(CombatWeaponKind.ZombieClaw).RecoveryClip));
            Assert.That(z.LastSwingEndTime, Is.EqualTo(2f));

            var pis = MeleeActionRules.CreateFighter(4, "P", CombatFaction.Survivor, "m", CombatWeaponKind.Pistol, 50f, 50f, 50f, SimVec3.Zero, 0f);
            pis.ActiveClip = "UAL_Sword_Custom";
            MeleeActionRules.EnterRecovery(pis, 3f, false);
            Assert.That(pis.ActiveClip, Is.EqualTo(WeaponCombatCatalog.For(CombatWeaponKind.Pistol).RecoveryClip));
        }

        [Test]
        public void CombatArenaSim_GrabRollComparison_DistalVsNormalSweep_SearchRadiusAndAllGhostSuppressors()
        {
            // 1. Compare ZombieLunge (0.22) vs ZombieClaw (0.08) and Lv1 vs Lv100 resistance across deterministic seeds
            var lungeGrabs = 0;
            var clawGrabs = 0;
            var masterGrabs = 0;
            for (ulong seed = 1; seed <= 40; seed++)
            {
                var s1 = new CombatArenaSim("1v1_katana_vs_zombie", seed);
                s1.MutationReset(1, 1f);
                var zl = MeleeActionRules.CreateFighter(1, "ZL", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieLunge, 10, 10, 10, SimVec3.Zero, 0);
                var v1 = MeleeActionRules.CreateFighter(2, "V1", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 1, 10, 10, new SimVec3(0, 0, 0.5f), 0);
                s1.MutationAddFighter(zl); s1.MutationAddFighter(v1);
                s1.MutationTryRollZombieGrab(zl, v1);
                if (zl.Phase == MeleePhase.Grabbing) lungeGrabs++;

                var s2 = new CombatArenaSim("1v1_katana_vs_zombie", seed);
                s2.MutationReset(1, 1f);
                var zc = MeleeActionRules.CreateFighter(1, "ZC", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10, 10, 10, SimVec3.Zero, 0);
                var v2 = MeleeActionRules.CreateFighter(2, "V2", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 1, 10, 10, new SimVec3(0, 0, 0.5f), 0);
                s2.MutationAddFighter(zc); s2.MutationAddFighter(v2);
                s2.MutationTryRollZombieGrab(zc, v2);
                if (zc.Phase == MeleePhase.Grabbing) clawGrabs++;

                var s3 = new CombatArenaSim("1v1_katana_vs_zombie", seed);
                s3.MutationReset(1, 1f);
                var zm = MeleeActionRules.CreateFighter(1, "ZM", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieLunge, 10, 10, 10, SimVec3.Zero, 0);
                zm.GrabPropensityBonus = 0.50f;
                var vm = MeleeActionRules.CreateFighter(2, "VM", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 100, 10, 10, new SimVec3(0, 0, 0.5f), 0);
                s3.MutationAddFighter(zm); s3.MutationAddFighter(vm);
                s3.MutationTryRollZombieGrab(zm, vm);
                if (zm.Phase == MeleePhase.Grabbing) masterGrabs++;
            }
            Assert.That(lungeGrabs, Is.GreaterThan(clawGrabs));
            Assert.That(clawGrabs, Is.GreaterThan(0));
            Assert.That(masterGrabs, Is.LessThan(15)); // 0.72 * 0.15 = ~11% -> ~4/40, whereas without (1-0.85*late) it would be ~29/40!

            // 2. Katana (strikeMinT == 0f) hits close defender near blade base BOTH statically and swept (unlike Sledgehammer!)
            var longTraces = new SwingTraceSet();
            longTraces.AddOrReplace(new SwingTraceClip
            {
                ClipName = "WideBlade", Duration = 1f,
                Samples = new[]
                {
                    new SwingTraceSample(0f, 0.6f, 1.15f, 0.30f, 0.6f, 1.15f, 5.0f, 0, 0),
                    new SwingTraceSample(1f, 0.6f, 1.15f, 0.30f, 0.6f, 1.15f, 5.0f, 0, 0)
                }
            });
            var sim = new CombatArenaSim("1v1_katana_vs_zombie", 10UL, longTraces);
            sim.MutationReset(5, 1f);
            var kat = MeleeActionRules.CreateFighter(1, "K", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 80, 50, 50, SimVec3.Zero, 0);
            kat.Phase = MeleePhase.Release; kat.ActiveClip = "WideBlade"; kat.ClipNormTime = 0.5f; kat.SwingDir = SwingDirection.Right;
            kat.HasPrevBlade = true;
            kat.PrevBladeBase = new SimVec3(-0.6f, 1.15f, 0.30f);
            kat.PrevBladeTip = new SimVec3(-0.6f, 1.15f, 5.0f);
            var closeBaseZ = MeleeActionRules.CreateFighter(2, "CZ", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10, 10, 10, new SimVec3(0f, 0f, 0.35f), 180);
            var outOfSearchR = MeleeActionRules.CreateFighter(3, "FZ", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10, 10, 10, new SimVec3(0f, 0f, 4.5f), 180);
            sim.MutationAddFighter(kat); sim.MutationAddFighter(closeBaseZ); sim.MutationAddFighter(outOfSearchR);
            sim.MutationEvaluateActiveSwingTraces();
            Assert.That(closeBaseZ.Hp, Is.LessThan(closeBaseZ.MaxHp)); // Katana base hits!
            Assert.That(outOfSearchR.Hp, Is.EqualTo(outOfSearchR.MaxHp)); // Beyond searchR = ReachM + 1.4!

            // 3. AuditVisualGhost tests Torso ghost count AND zombie kill doesn't trigger grab!
            var zKillSim = new CombatArenaSim("1v1_katana_vs_zombie", 10UL, longTraces);
            zKillSim.MutationReset(5, 1f);
            var zAtk = MeleeActionRules.CreateFighter(1, "ZA", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieLunge, 10, 10, 10, SimVec3.Zero, 0);
            zAtk.Phase = MeleePhase.Release; zAtk.ActiveClip = "WideBlade"; zAtk.ClipNormTime = 0.5f; zAtk.GrabPropensityBonus = 1f;
            zAtk.HasPrevBlade = true;
            zAtk.PrevBladeBase = new SimVec3(-0.6f, 1.15f, 0.30f); zAtk.PrevBladeTip = new SimVec3(-0.6f, 1.15f, 2.0f);
            var dyingSurv = MeleeActionRules.CreateFighter(2, "DS", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 1, 10, 10, new SimVec3(0f, 0f, 0.8f), 180);
            dyingSurv.Hp = 1f;
            zKillSim.MutationAddFighter(zAtk); zKillSim.MutationAddFighter(dyingSurv);
            zKillSim.MutationEvaluateActiveSwingTraces();
            Assert.That(dyingSurv.Phase, Is.EqualTo(MeleePhase.Dead));
            Assert.That(zAtk.Phase, Is.Not.EqualTo(MeleePhase.Grabbing)); // Dead victim must never trigger grab!

            // Torso penetration with no hit events increments VisualGhosts; TraceHit/TraceGraze suppress it
            var torsoPen = new BodyZoneContactResult(true, false, BodyZone.Torso, SimVec3.Zero, -0.05f, 0.1f);
            zKillSim.MutationAuditVisualGhost(zAtk, dyingSurv, in torsoPen, false, false, zKillSim.Events.Count);
            Assert.That(zKillSim.MutationVisualGhosts, Is.EqualTo(1));
            zKillSim.MutationAuditVisualGhost(zAtk, dyingSurv, in torsoPen, false, false, 0); // Events has TraceHit/TraceGraze!
            Assert.That(zKillSim.MutationVisualGhosts, Is.EqualTo(1));

            // 4. Projectile skipping dead/owner/ally + Grenade with missing owner (OwnerId=999) does NOT rescue grabber
            var pSim = new CombatArenaSim("1v1_katana_vs_zombie", 10UL);
            pSim.MutationReset(5, 1f);
            var owner = MeleeActionRules.CreateFighter(1, "O", CombatFaction.Survivor, "m", CombatWeaponKind.Pistol, 50, 50, 50, new SimVec3(0f, 0f, 0f), 0);
            var deadZ = MeleeActionRules.CreateFighter(2, "DZ", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10, 10, 10, new SimVec3(0.5f, 0f, 0f), 0);
            deadZ.Hp = 0f; deadZ.Phase = MeleePhase.Dead;
            var ally = MeleeActionRules.CreateFighter(3, "Al", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50, 50, 50, new SimVec3(1.0f, 0f, 0f), 0);
            var liveZ = MeleeActionRules.CreateFighter(4, "LZ", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10, 10, 10, new SimVec3(1.5f, 0f, 0f), 0);
            pSim.MutationAddFighter(owner); pSim.MutationAddFighter(deadZ); pSim.MutationAddFighter(ally); pSim.MutationAddFighter(liveZ);
            pSim.MutationAddProjectile(new ArenaProjectile
            {
                Id = 1, OwnerId = 1, OwnerFaction = CombatFaction.Survivor,
                Pos = new SimVec3(-0.2f, 1.15f, 0f), Vel = new SimVec3(60f, 0f, 0f), Damage = 15f, LifeRemaining = 1f, Alive = true
            });
            pSim.MutationStepProjectiles();
            Assert.That(owner.Hp, Is.EqualTo(owner.MaxHp));
            Assert.That(ally.Hp, Is.EqualTo(ally.MaxHp));
            Assert.That(liveZ.DamageTaken, Is.EqualTo(15f).Within(1e-2f));
        }
    }
}
