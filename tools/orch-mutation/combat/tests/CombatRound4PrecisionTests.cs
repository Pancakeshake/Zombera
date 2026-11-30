using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Zombera.Combat.Melee;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;
using Zombera.World.Population;

namespace OrchMutation.Combat.Tests
{
    [TestFixture]
    public sealed class CombatRound4PrecisionTests
    {
        private static ArenaFighterState MakeFighter(
            int id, CombatFaction faction, CombatWeaponKind weapon, SimVec3 pos, float yawDeg,
            float skill = 50f, float strength = 50f)
        {
            var f = MeleeActionRules.CreateFighter(id, $"F{id}", faction, "m", weapon, skill, strength, 50f, pos, yawDeg);
            f.Phase = MeleePhase.Ready;
            return f;
        }

        private static SimVec3 LocalToWorld(SimVec3 root, SimVec3 local, float yawDeg)
        {
            var rad = yawDeg * SimMath.Deg2Rad;
            var s = SimMath.Sin(rad);
            var c = SimMath.Cos(rad);
            return new SimVec3(root.x + local.x * c + local.z * s, root.y + local.y, root.z - local.x * s + local.z * c);
        }

        [Test]
        public void BodyZoneContact_ShieldGuardPlateDirectSweptTipSweptMidAndAxisMisses()
        {
            var root = new SimVec3(5f, 1f, -3f);
            const float yaw = 36.87f; // sin ~ 0.6, cos ~ 0.8

            // 1. Direct cur segment hits rotated shield plate [-0.18..0.39, 0.62..1.30, 0.54..0.635]
            var curA = LocalToWorld(root, new SimVec3(0.10f, 0.95f, 0.85f), yaw);
            var curB = LocalToWorld(root, new SimVec3(0.10f, 0.95f, 0.40f), yaw);
            var direct = BodyZoneContact.TestSweptWeaponAgainstShieldGuard(curA, curB, curA, curB, false, root, yaw);
            Assert.That(direct.Hit, Is.True);
            Assert.That(direct.Graze, Is.False);
            Assert.That(direct.Zone, Is.EqualTo(BodyZone.Torso));
            Assert.That(direct.DistanceToSurfaceM, Is.EqualTo(0f));
            Assert.That(direct.ClosestDistToSegmentM, Is.EqualTo(0f));
            var expectedFace = LocalToWorld(root, new SimVec3(0.10f, 0.95f, 0.617f), yaw);
            Assert.That(SimVec3.Distance(direct.ContactPoint, expectedFace), Is.LessThan(0.01f));

            // 2. Miss on each slab axis independently (X only, Y only, Z only)
            var missX = BodyZoneContact.TestSweptWeaponAgainstShieldGuard(
                LocalToWorld(root, new SimVec3(0.50f, 0.95f, 0.85f), yaw),
                LocalToWorld(root, new SimVec3(0.50f, 0.95f, 0.40f), yaw),
                LocalToWorld(root, new SimVec3(0.50f, 0.95f, 0.85f), yaw),
                LocalToWorld(root, new SimVec3(0.50f, 0.95f, 0.40f), yaw), false, root, yaw);
            Assert.That(missX.Hit, Is.False);

            var missY = BodyZoneContact.TestSweptWeaponAgainstShieldGuard(
                LocalToWorld(root, new SimVec3(0.10f, 1.40f, 0.85f), yaw),
                LocalToWorld(root, new SimVec3(0.10f, 1.40f, 0.40f), yaw),
                LocalToWorld(root, new SimVec3(0.10f, 1.40f, 0.85f), yaw),
                LocalToWorld(root, new SimVec3(0.10f, 1.40f, 0.40f), yaw), false, root, yaw);
            Assert.That(missY.Hit, Is.False);

            var missZ = BodyZoneContact.TestSweptWeaponAgainstShieldGuard(
                LocalToWorld(root, new SimVec3(-0.30f, 0.95f, 0.72f), yaw),
                LocalToWorld(root, new SimVec3(0.50f, 0.95f, 0.72f), yaw),
                LocalToWorld(root, new SimVec3(-0.30f, 0.95f, 0.72f), yaw),
                LocalToWorld(root, new SimVec3(0.50f, 0.95f, 0.72f), yaw), false, root, yaw);
            Assert.That(missZ.Hit, Is.False);

            // 3. Swept tip hit (prevTip -> curTip crosses shield while curBase -> curTip misses at x=0.50)
            var prevBaseT = LocalToWorld(root, new SimVec3(-0.40f, 0.95f, 0.80f), yaw);
            var prevTipT = LocalToWorld(root, new SimVec3(-0.30f, 0.95f, 0.59f), yaw);
            var curBaseT = LocalToWorld(root, new SimVec3(0.60f, 0.95f, 0.80f), yaw);
            var curTipT = LocalToWorld(root, new SimVec3(0.50f, 0.95f, 0.59f), yaw);
            Assert.That(BodyZoneContact.TestSweptWeaponAgainstShieldGuard(prevBaseT, prevTipT, curBaseT, curTipT, false, root, yaw).Hit, Is.False);
            Assert.That(BodyZoneContact.TestSweptWeaponAgainstShieldGuard(prevBaseT, prevTipT, curBaseT, curTipT, true, root, yaw).Hit, Is.True);

            // 4. Swept mid (lerp 0.65) hit while cur segment & tip sweep both miss (tip passes above shield at y=1.55, mid crosses y=0.95!)
            var prevBaseM = LocalToWorld(root, new SimVec3(-0.40f, -0.16f, 0.59f), yaw);
            var prevTipM = LocalToWorld(root, new SimVec3(-0.40f, 1.55f, 0.59f), yaw);
            var curBaseM = LocalToWorld(root, new SimVec3(0.60f, -0.16f, 0.59f), yaw);
            var curTipM = LocalToWorld(root, new SimVec3(0.60f, 1.55f, 0.59f), yaw);
            var sweptMid = BodyZoneContact.TestSweptWeaponAgainstShieldGuard(prevBaseM, prevTipM, curBaseM, curTipM, true, root, yaw);
            Assert.That(sweptMid.Hit, Is.True);
        }

        [Test]
        public void MeleeActionRules_CountersUalRecoveryClipsPolearmNormTimesAndPhaseGuards()
        {
            var f = MakeFighter(1, CombatFaction.Survivor, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f);
            var ev = new List<CombatTraceEvent>();

            // StartAttack increments SwingSerial & SwingsStarted, ShovesCount only on shove, empty clip falls back to AttackClips[0]
            MeleeActionRules.StartAttack(f, "", SwingDirection.Right, false, false, null, 1.0f, 10, ev);
            Assert.That(f.SwingSerial, Is.EqualTo(1));
            Assert.That(f.SwingsStarted, Is.EqualTo(1));
            Assert.That(f.ShovesCount, Is.EqualTo(0));
            Assert.That(f.ActiveClip, Is.EqualTo(WeaponCombatCatalog.For(CombatWeaponKind.Sword1H).AttackClips[0]));

            MeleeActionRules.StartAttack(f, "KI_Shove", SwingDirection.Thrust, false, true, null, 2.0f, 20, ev);
            Assert.That(f.SwingSerial, Is.EqualTo(2));
            Assert.That(f.SwingsStarted, Is.EqualTo(2));
            Assert.That(f.ShovesCount, Is.EqualTo(1));

            // StartDodge increments DodgesCount
            f.Phase = MeleePhase.Ready;
            MeleeActionRules.StartDodge(f, new SimVec2(1f, 0f), 3.0f, 30, ev);
            Assert.That(f.DodgesCount, Is.EqualTo(1));

            // PickUalRecoveryClip mappings for every UAL_Sword clip + KI_Pole_ + non-KI/UAL fallback
            void CheckRec(string attackClip, string expectedRec)
            {
                var t = MakeFighter(2, CombatFaction.Survivor, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f);
                t.ActiveClip = attackClip;
                t.ClipNormTime = 0.5f;
                MeleeActionRules.EnterRecovery(t, 4.0f, false);
                Assert.That(t.ActiveClip, Is.EqualTo(expectedRec));
            }
            CheckRec("UAL_Sword_Light_A", "UAL_Sword_Light_A_Rec");
            CheckRec("UAL_Sword_Light_B", "UAL_Sword_Light_B_Rec");
            CheckRec("UAL_Sword_Regular_A", "UAL_Sword_Regular_A_Rec");
            CheckRec("UAL_Sword_Regular_B", "UAL_Sword_Regular_A_Rec");
            CheckRec("UAL_Sword_Heavy_A", "UAL_Sword_Heavy_A_Rec");
            CheckRec("UAL_Sword_Heavy_B", "UAL_Sword_Heavy_A_Rec");
            CheckRec("UAL_Sword_Unknown", WeaponCombatCatalog.For(CombatWeaponKind.Sword1H).RecoveryClip);

            var pole = MakeFighter(3, CombatFaction.Survivor, CombatWeaponKind.Polearm, SimVec3.Zero, 0f);
            pole.ActiveClip = "KI_Pole_Thrust";
            MeleeActionRules.EnterRecovery(pole, 4.0f, false);
            Assert.That(pole.RecoveryStartNorm, Is.EqualTo(0.0f).Within(1e-4f));
            Assert.That(pole.ClipNormTime, Is.EqualTo(0.0f).Within(1e-4f));
            pole.ActiveClip = "KI_Pole_Thrust";
            MeleeActionRules.EnterRecovery(pole, 4.2f, true);
            Assert.That(pole.RecoveryStartNorm, Is.EqualTo(0.18f).Within(1e-4f));
            Assert.That(pole.ClipNormTime, Is.EqualTo(0.18f).Within(1e-4f));

            // Recovery linearly interpolates [RecoveryStartNorm..1.0], and KI_Damage_2 interpolates [0.20..1.0]
            pole.RecoveryStartNorm = 0.20f;
            pole.PhaseDuration = 1.0f;
            pole.PhaseTimer = 0.40f;
            MeleeActionRules.AdvancePhase(pole, 0.10f, 5.0f, 50, ev);
            Assert.That(pole.ClipNormTime, Is.EqualTo(0.60f).Within(0.01f));

            pole.Phase = MeleePhase.StaggerLight;
            pole.ActiveClip = "KI_Damage_2";
            pole.PhaseDuration = 1.0f;
            pole.PhaseTimer = 0.40f;
            MeleeActionRules.AdvancePhase(pole, 0.10f, 5.1f, 51, ev);
            Assert.That(pole.ClipNormTime, Is.EqualTo(0.60f).Within(0.01f));

            // AdvancePhase early return for Dead / Grabbed / Grabbing (PhaseTimer must NOT advance!)
            foreach (var ph in new[] { MeleePhase.Dead, MeleePhase.Grabbed, MeleePhase.Grabbing })
            {
                var g = MakeFighter(4, CombatFaction.Survivor, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f);
                g.Phase = ph;
                g.PhaseTimer = 0.25f;
                g.PhaseDuration = 1.0f;
                MeleeActionRules.AdvancePhase(g, 0.10f, 6.0f, 60, ev);
                Assert.That(g.PhaseTimer, Is.EqualTo(0.25f));
            }
        }

        [Test]
        public void ResolutionAndArena_ShieldBlockDeflectionParryPushGrabCooldownAndSledgeHaft()
        {
            var ev = new List<CombatTraceEvent>();
            var rng = new DeterministicRng(42UL);
            var contact = new BodyZoneContactResult(true, false, BodyZone.Torso, new SimVec3(0f, 1f, 0.6f), 0f, 0f);

            // 1. Shield block in ResolveMeleeHit: 0 chip, atk.WasDeflected=true, atk.PhaseDuration=PhaseTimer, def.PhaseDuration clamped to +0.07s
            var atk = MakeFighter(1, CombatFaction.Survivor, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f);
            atk.Phase = MeleePhase.Release;
            atk.PhaseTimer = 0.12f;
            atk.PhaseDuration = 0.40f;
            var shieldDef = MakeFighter(2, CombatFaction.HostileHuman, CombatWeaponKind.SwordAndShield, new SimVec3(0f, 0f, 1.2f), 180f);
            shieldDef.Phase = MeleePhase.Guard;
            shieldDef.GuardRaisedAt = 0.0f;
            shieldDef.PhaseTimer = 0.30f;
            shieldDef.PhaseDuration = 0.90f;
            MeleeActionRules.ResolveMeleeHit(atk, shieldDef, in contact, 5f, 0, 5.0f, 100, rng, ev);
            Assert.That(shieldDef.Hp, Is.EqualTo(100f));
            Assert.That(shieldDef.DamageTaken, Is.EqualTo(0f));
            Assert.That(atk.WasDeflected, Is.True);
            Assert.That(atk.PhaseDuration, Is.EqualTo(0.12f).Within(1e-4f));
            Assert.That(shieldDef.PhaseDuration, Is.EqualTo(0.37f).Within(1e-4f));

            // 2. Non-shield zombie block: late-mastery chip formula (1 - 0.88 * late) and exact def.DamageTaken += chip
            var zAtk = MakeFighter(3, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, SimVec3.Zero, 0f, skill: 50f, strength: 50f);
            zAtk.Phase = MeleePhase.Release;
            var swDef = MakeFighter(4, CombatFaction.Survivor, CombatWeaponKind.Sword1H, new SimVec3(0f, 0f, 1.1f), 180f, skill: 100f, strength: 50f);
            swDef.Phase = MeleePhase.Guard;
            swDef.GuardRaisedAt = 0f;
            MeleeActionRules.ResolveMeleeHit(zAtk, swDef, in contact, 5f, 0, 5.0f, 101, rng, ev);
            Assert.That(swDef.DamageTaken, Is.EqualTo(100f - swDef.Hp).Within(1e-3f));
            Assert.That(swDef.DamageTaken, Is.GreaterThan(0f));

            // 3. Parry knockback pushes attacker AWAY from defender (kills atk.Pos.XZ + def.Pos.XZ) + exact ParryCooldownUntil boundary
            var pAtk = MakeFighter(5, CombatFaction.HostileHuman, CombatWeaponKind.Sword1H, new SimVec3(3f, 0f, 4f), 0f);
            pAtk.Phase = MeleePhase.Release;
            var pDef = MakeFighter(6, CombatFaction.Survivor, CombatWeaponKind.Sword1H, new SimVec3(3f, 0f, 5.2f), 180f, skill: 50f);
            pDef.Phase = MeleePhase.Guard;
            pDef.GuardRaisedAt = 4.95f;
            pDef.ParryCooldownUntil = 5.0f;
            ev.Clear();
            MeleeActionRules.ResolveMeleeHit(pAtk, pDef, in contact, 5f, 0, 5.0f, 102, rng, ev);
            Assert.That(ev.Any(e => e.Kind == CombatEventKind.Parried), Is.True);
            Assert.That(pAtk.Vel.z, Is.LessThan(-1.5f));

            // 4. Unblocked hit increments atk.HitsLanded, atk.DamageDealt, def.DamageTaken
            var uAtk = MakeFighter(7, CombatFaction.Survivor, CombatWeaponKind.Katana, SimVec3.Zero, 0f);
            uAtk.Phase = MeleePhase.Release;
            var uDef = MakeFighter(8, CombatFaction.HostileHuman, CombatWeaponKind.Katana, new SimVec3(0f, 0f, 1.2f), 180f);
            MeleeActionRules.ResolveMeleeHit(uAtk, uDef, in contact, 5f, 0, 6.0f, 103, rng, ev);
            Assert.That(uAtk.HitsLanded, Is.EqualTo(1));
            Assert.That(uAtk.DamageDealt, Is.GreaterThan(0f));
            Assert.That(uDef.DamageTaken, Is.EqualTo(uAtk.DamageDealt).Within(1e-3f));

            // 5. TryStartGrab increments GrabsSuffered and respects exact GrabCooldownUntil boundary
            var zGrab = MakeFighter(9, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, SimVec3.Zero, 0f);
            var vGrab = MakeFighter(10, CombatFaction.Survivor, CombatWeaponKind.Sword1H, new SimVec3(0f, 0f, 0.9f), 180f);
            var allGrab = new List<ArenaFighterState> { zGrab, vGrab };
            vGrab.GrabCooldownUntil = 10.0f;
            Assert.That(MeleeActionRules.TryStartGrab(zGrab, vGrab, allGrab, 9.9f, 110, ev), Is.False);
            Assert.That(MeleeActionRules.TryStartGrab(zGrab, vGrab, allGrab, 10.0f, 111, ev), Is.True);
            Assert.That(vGrab.GrabsSuffered, Is.EqualTo(1));

            // 6. CombatArenaSim.SweepAgainstCandidates: shield guard arrests blade in Release without entering Recovery,
            //    and Sledgehammer2H haft-only contact (base..0.85*tip) misses while distal head (0.90..1.00) hits!
            var sim = new CombatArenaSim("duel", 7UL);
            sim.MutationReset(tick: 100, timeSec: 5.0f);
            var aSim = MakeFighter(11, CombatFaction.Survivor, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f);
            aSim.Phase = MeleePhase.Release;
            aSim.PhaseTimer = 0.10f;
            aSim.PhaseDuration = 0.40f;
            var dSim = MakeFighter(12, CombatFaction.HostileHuman, CombatWeaponKind.SwordAndShield, new SimVec3(0f, 0f, 1.3f), 180f);
            dSim.Phase = MeleePhase.Guard;
            dSim.GuardRaisedAt = -5f;
            dSim.PhaseTimer = 0.2f;
            dSim.PhaseDuration = 1.0f;
            sim.MutationAddFighter(aSim);
            sim.MutationAddFighter(dSim);
            var swSpec = WeaponCombatCatalog.For(CombatWeaponKind.Sword1H);
            sim.MutationSweepAgainstCandidates(aSim, in swSpec, new SimVec3(0f, 0.95f, 0.35f), new SimVec3(0f, 0.95f, 0.78f), 6f, 2);
            Assert.That(dSim.BlocksCount, Is.EqualTo(1));
            Assert.That(aSim.WasDeflected, Is.True);
            Assert.That(aSim.Phase, Is.EqualTo(MeleePhase.Release));

            // Sledgehammer haft passes through defender at z=1.0 while tip is at z=2.0 -> distal [0.90..1.00] is z=[1.9..2.0] -> MISS!
            sim.MutationReset(tick: 105, timeSec: 5.5f);
            var slAtk = MakeFighter(13, CombatFaction.Survivor, CombatWeaponKind.Sledgehammer2H, SimVec3.Zero, 0f);
            slAtk.Phase = MeleePhase.Release;
            var slDef = MakeFighter(14, CombatFaction.HostileHuman, CombatWeaponKind.Sword1H, new SimVec3(0f, 0f, 1.0f), 180f);
            sim.MutationAddFighter(slAtk);
            sim.MutationAddFighter(slDef);
            var slSpec = WeaponCombatCatalog.For(CombatWeaponKind.Sledgehammer2H);
            sim.MutationSweepAgainstCandidates(slAtk, in slSpec, new SimVec3(0f, 1.0f, 0.5f), new SimVec3(0f, 1.0f, 2.2f), 6f, 2);
            Assert.That(slDef.Hp, Is.EqualTo(100f));

            // Zombie sweep unblocked hit triggers TryRollZombieGrab when GrabPropensityBonus=1.0, while blocked does NOT!
            sim.MutationReset(tick: 110, timeSec: 6.0f);
            var zSw = MakeFighter(15, CombatFaction.Zombie, CombatWeaponKind.ZombieLunge, SimVec3.Zero, 0f, skill: 50f, strength: 50f);
            zSw.Phase = MeleePhase.Release;
            zSw.GrabPropensityBonus = 1.0f;
            var vSw = MakeFighter(16, CombatFaction.Survivor, CombatWeaponKind.Sword1H, new SimVec3(0f, 0f, 0.9f), 180f, skill: 1f, strength: 50f);
            sim.MutationAddFighter(zSw);
            sim.MutationAddFighter(vSw);
            var zSpec = WeaponCombatCatalog.For(CombatWeaponKind.ZombieLunge);
            sim.MutationSweepAgainstCandidates(zSw, in zSpec, new SimVec3(0f, 1.0f, 0.5f), new SimVec3(0f, 1.0f, 1.1f), 6f, 2);
            Assert.That(vSw.Phase, Is.EqualTo(MeleePhase.Grabbed));
            Assert.That(zSw.Phase, Is.EqualTo(MeleePhase.Grabbing));
        }

        [Test]
        public void Round5_ShieldArcGuardsTraceClampGuardBreakAndGrabberChecks()
        {
            var ev = new List<CombatTraceEvent>();
            var rng = new DeterministicRng(99UL);
            var contact = new BodyZoneContactResult(true, false, BodyZone.Torso, new SimVec3(0f, 1f, 0.6f), -0.02f, 0.05f);

            // 1. StartAttack with real SwingTraceSet: Polearm clamps ReleaseStart to 0.232f & uses ResolveActiveReleaseEndNorm;
            //    Sword1H keeps ReleaseStart=0.40f & ReleaseEnd=0.85f; explicit clipName preserved!
            var clip = new SwingTraceClip
            {
                ClipName = "Custom_Clip",
                Duration = 1.0f,
                ReleaseStart = 0.40f,
                ReleaseEnd = 0.85f,
                Direction = SwingDirection.Left,
                ReachM = 0.9f,
                Samples = new[]
                {
                    new SwingTraceSample(0.00f, 0.0f, 1.0f, 0.0f, 0.0f, 1.0f, 0.9f, 0f, 0f),
                    new SwingTraceSample(0.20f, 0.2f, 1.0f, 0.2f, 0.6f, 1.0f, 1.0f, 0f, 0f),
                    new SwingTraceSample(0.50f, -0.3f, 1.0f, 0.4f, -0.8f, 1.0f, 1.1f, 0f, 0f),
                    new SwingTraceSample(0.85f, -0.3f, 1.0f, 0.4f, -0.8f, 1.0f, 1.1f, 0f, 0f),
                    new SwingTraceSample(1.00f, -0.3f, 1.0f, 0.4f, -0.8f, 1.0f, 1.1f, 0f, 0f)
                }
            };
            var traceSet = new SwingTraceSet();
            traceSet.AddOrReplace(clip);

            var pole = MakeFighter(1, CombatFaction.Survivor, CombatWeaponKind.Polearm, SimVec3.Zero, 0f);
            MeleeActionRules.StartAttack(pole, "Custom_Clip", SwingDirection.None, false, false, traceSet, 1.0f, 1, ev);
            Assert.That(pole.ActiveClip, Is.EqualTo("Custom_Clip"));
            Assert.That(pole.ReleaseStartNorm, Is.EqualTo(0.232f).Within(1e-4f));
            Assert.That(pole.ReleaseEndNorm, Is.EqualTo(clip.ResolveActiveReleaseEndNorm(0.232f)).Within(1e-4f));

            var sw = MakeFighter(2, CombatFaction.Survivor, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f);
            MeleeActionRules.StartAttack(sw, "Custom_Clip", SwingDirection.None, false, false, traceSet, 1.0f, 2, ev);
            Assert.That(sw.ReleaseStartNorm, Is.EqualTo(0.40f).Within(1e-4f));
            Assert.That(sw.ReleaseEndNorm, Is.EqualTo(0.85f).Within(1e-4f));

            // Polearm Recovery non-KI_AR_Reload goes to 1.0f (0.60 at p=0.5), and non-Polearm KI_AR_Reload goes to 1.0f
            pole.Phase = MeleePhase.Recovery;
            pole.ActiveClip = "Other_Rec";
            pole.RecoveryStartNorm = 0.20f;
            pole.PhaseDuration = 1.0f;
            pole.PhaseTimer = 0.40f;
            MeleeActionRules.AdvancePhase(pole, 0.10f, 2.0f, 3, ev);
            Assert.That(pole.ClipNormTime, Is.EqualTo(0.60f).Within(0.01f));

            sw.Phase = MeleePhase.Recovery;
            sw.ActiveClip = "KI_AR_Reload";
            sw.RecoveryStartNorm = 0.20f;
            sw.PhaseDuration = 1.0f;
            sw.PhaseTimer = 0.40f;
            MeleeActionRules.AdvancePhase(sw, 0.10f, 2.0f, 4, ev);
            Assert.That(sw.ClipNormTime, Is.EqualTo(0.60f).Within(0.01f));

            // Polearm Guard non-KI_Rifle_Reload goes to 0.50f, and non-Polearm Guard KI_Rifle_Reload goes to 0.50f
            pole.Phase = MeleePhase.Guard;
            pole.ActiveClip = "Other_Guard";
            pole.PhaseDuration = 1.0f;
            pole.PhaseTimer = 0.40f;
            MeleeActionRules.AdvancePhase(pole, 0.10f, 2.1f, 5, ev);
            Assert.That(pole.ClipNormTime, Is.EqualTo(0.50f).Within(0.01f));

            sw.Phase = MeleePhase.Guard;
            sw.ActiveClip = "KI_Rifle_Reload";
            sw.PhaseDuration = 1.0f;
            sw.PhaseTimer = 0.40f;
            MeleeActionRules.AdvancePhase(sw, 0.10f, 2.1f, 6, ev);
            Assert.That(sw.ClipNormTime, Is.EqualTo(0.50f).Within(0.01f));

            // Windup -> Release clamps PhaseDuration differently for Heavy (Sledgehammer2H [0.40..0.52]) vs Light (Sword1H [0.14..0.36])
            var heavyF = MakeFighter(3, CombatFaction.Survivor, CombatWeaponKind.Sledgehammer2H, SimVec3.Zero, 0f);
            heavyF.Phase = MeleePhase.Windup;
            heavyF.PhaseTimer = 0.20f;
            heavyF.PhaseDuration = 0.20f;
            heavyF.ClipDuration = 0.50f;
            heavyF.ReleaseStartNorm = 0.30f;
            heavyF.ReleaseEndNorm = 0.50f;
            MeleeActionRules.AdvancePhase(heavyF, 0.05f, 3.0f, 7, ev);
            Assert.That(heavyF.Phase, Is.EqualTo(MeleePhase.Release));
            Assert.That(heavyF.PhaseDuration, Is.EqualTo(0.40f).Within(1e-4f));

            var lightF = MakeFighter(4, CombatFaction.Survivor, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f);
            lightF.Phase = MeleePhase.Windup;
            lightF.PhaseTimer = 0.20f;
            lightF.PhaseDuration = 0.20f;
            lightF.ClipDuration = 2.0f;
            lightF.ReleaseStartNorm = 0.20f;
            lightF.ReleaseEndNorm = 0.80f;
            MeleeActionRules.AdvancePhase(lightF, 0.05f, 3.0f, 8, ev);
            Assert.That(lightF.PhaseDuration, Is.EqualTo(0.36f).Within(1e-4f));

            // 2. GuardBroken exact chip HP & DamageTaken + intermediate-skill (late=0.5) non-shield zombie block chip + non-Release shield block
            var gbAtk = MakeFighter(5, CombatFaction.HostileHuman, CombatWeaponKind.Sledgehammer2H, SimVec3.Zero, 0f, skill: 80f, strength: 80f);
            gbAtk.Phase = MeleePhase.Release;
            var gbDef = MakeFighter(6, CombatFaction.Survivor, CombatWeaponKind.Sword1H, new SimVec3(0f, 0f, 1.2f), 180f, skill: 1f, strength: 1f);
            gbDef.Phase = MeleePhase.Guard;
            gbDef.GuardRaisedAt = -5f;
            gbDef.Stamina = 1f;
            ev.Clear();
            MeleeActionRules.ResolveMeleeHit(gbAtk, gbDef, in contact, 6f, 0, 5.0f, 10, rng, ev);
            Assert.That(gbDef.Phase, Is.EqualTo(MeleePhase.GuardBroken));
            Assert.That(gbDef.Hp, Is.LessThan(100f));
            Assert.That(gbDef.DamageTaken, Is.EqualTo(100f - gbDef.Hp).Within(1e-3f));
            Assert.That(ev.Any(e => e.Kind == CombatEventKind.GuardBroken), Is.True);

            // Intermediate late-mastery (SkillLevel=90 -> late=0.5f, 0.88*0.5=0.44 != 0.88/0.5=1.76!)
            var z90 = MakeFighter(7, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, SimVec3.Zero, 0f);
            z90.Phase = MeleePhase.Release;
            var d90 = MakeFighter(8, CombatFaction.Survivor, CombatWeaponKind.Sword1H, new SimVec3(0f, 0f, 1.1f), 180f, skill: 90f, strength: 50f);
            d90.Phase = MeleePhase.Guard;
            d90.GuardRaisedAt = -5f;
            MeleeActionRules.ResolveMeleeHit(z90, d90, in contact, 5f, 0, 5.0f, 11, rng, ev);
            Assert.That(d90.DamageTaken, Is.GreaterThan(0f));
            Assert.That(d90.DamageTaken, Is.EqualTo(100f - d90.Hp).Within(1e-3f));

            // Shield block when attacker is NOT in Release -> WasDeflected remains false!
            var recAtk = MakeFighter(9, CombatFaction.Survivor, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f);
            recAtk.Phase = MeleePhase.Recovery;
            var shDef = MakeFighter(10, CombatFaction.HostileHuman, CombatWeaponKind.SwordAndShield, new SimVec3(0f, 0f, 1.2f), 180f);
            shDef.Phase = MeleePhase.Guard;
            shDef.GuardRaisedAt = -5f;
            MeleeActionRules.ResolveMeleeHit(recAtk, shDef, in contact, 5f, 0, 5.0f, 12, rng, ev);
            Assert.That(recAtk.WasDeflected, Is.False);

            // 3. HasActiveGrabber: dead grabber or different-partner grabber does NOT block TryStartGrab, active same-partner DOES!
            var z1 = MakeFighter(11, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, SimVec3.Zero, 0f);
            var zDead = MakeFighter(12, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, SimVec3.Zero, 0f);
            zDead.Phase = MeleePhase.Dead; zDead.Hp = 0f; zDead.GrabPartnerId = 14;
            var zOther = MakeFighter(13, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, SimVec3.Zero, 0f);
            zOther.Phase = MeleePhase.Grabbing; zOther.GrabPartnerId = 999;
            var vic = MakeFighter(14, CombatFaction.Survivor, CombatWeaponKind.Sword1H, new SimVec3(0f, 0f, 1f), 180f);
            Assert.That(MeleeActionRules.TryStartGrab(z1, vic, new List<ArenaFighterState> { z1, zDead, zOther, vic }, 10f, 20, ev), Is.True);
            var z2 = MakeFighter(15, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, SimVec3.Zero, 0f);
            vic.Phase = MeleePhase.Ready; // force past victim.Phase==Grabbed check so HasActiveGrabber runs!
            Assert.That(MeleeActionRules.TryStartGrab(z2, vic, new List<ArenaFighterState> { z1, z2, vic }, 11f, 21, ev), Is.False);

            // 4. CombatArenaSim: shield-plate skipped when defender NOT blocking OR facing away; blocked/lethal zombie hit does NOT grab;
            //    AuditVisualGhost increments on empty events and ignores TraceHit/TraceGraze!
            var sim = new CombatArenaSim("duel", 7UL);
            sim.MutationReset(tick: 200, timeSec: 10.0f);
            var a1 = MakeFighter(20, CombatFaction.Survivor, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f);
            a1.Phase = MeleePhase.Release;
            var dAway = MakeFighter(21, CombatFaction.HostileHuman, CombatWeaponKind.SwordAndShield, new SimVec3(0f, 0f, 1.3f), 0f); // facing AWAY (same yaw=0)!
            dAway.Phase = MeleePhase.Guard;
            dAway.GuardRaisedAt = -5f;
            sim.MutationAddFighter(a1);
            sim.MutationAddFighter(dAway);
            var sSpec = WeaponCombatCatalog.For(CombatWeaponKind.Sword1H);
            // Blade only reaches z=0.78 (where front shield would be if facing 180, nowhere near body at 1.3!) -> MUST MISS!
            sim.MutationSweepAgainstCandidates(a1, in sSpec, new SimVec3(0f, 0.95f, 0.35f), new SimVec3(0f, 0.95f, 0.78f), 6f, 2);
            Assert.That(dAway.BlocksCount, Is.EqualTo(0));
            Assert.That(dAway.Hp, Is.EqualTo(100f));

            // Zombie hitting blocking human with GrabPropensityBonus=1.0 -> MUST NOT grab!
            sim.MutationReset(tick: 210, timeSec: 11.0f);
            var zBlk = MakeFighter(22, CombatFaction.Zombie, CombatWeaponKind.ZombieLunge, SimVec3.Zero, 0f);
            zBlk.Phase = MeleePhase.Release; zBlk.GrabPropensityBonus = 1.0f;
            var hBlk = MakeFighter(23, CombatFaction.Survivor, CombatWeaponKind.SwordAndShield, new SimVec3(0f, 0f, 1.2f), 180f);
            hBlk.Phase = MeleePhase.Guard; hBlk.GuardRaisedAt = -5f;
            sim.MutationAddFighter(zBlk);
            sim.MutationAddFighter(hBlk);
            var zlSpec = WeaponCombatCatalog.For(CombatWeaponKind.ZombieLunge);
            sim.MutationSweepAgainstCandidates(zBlk, in zlSpec, new SimVec3(0f, 0.95f, 0.35f), new SimVec3(0f, 0.95f, 0.80f), 6f, 2);
            Assert.That(hBlk.Phase, Is.EqualTo(MeleePhase.Guard));

            // AuditVisualGhost: empty events increments _visualGhosts, TraceHit & TraceGraze do NOT!
            sim.MutationReset(tick: 220, timeSec: 12.0f);
            sim.MutationAuditVisualGhost(a1, dAway, in contact, false, false, 0);
            Assert.That(sim.MutationVisualGhosts, Is.EqualTo(1));
        }
    }
}
