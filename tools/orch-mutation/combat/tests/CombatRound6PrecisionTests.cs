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
    public sealed class CombatRound6PrecisionTests
    {
        private static ArenaFighterState Make(int id, CombatFaction fac, CombatWeaponKind w, SimVec3 pos, float yaw) =>
            MeleeActionRules.CreateFighter(id, "F" + id, fac, "m", w, 50f, 50f, 50f, pos, yaw);

        private static CombatArenaSim NewSim()
        {
            var sim = new CombatArenaSim("r6", 7UL);
            sim.MutationReset(20, 2.0f);
            return sim;
        }

        [Test]
        public void ShieldPlateAndCleaveArrest_KillCombatArenaSimL97AndL132()
        {
            // Shield plate sits at local z=[0.54..0.635] in front of defender (Yaw=180 -> world z=-0.59, well outside torso!).
            var baseS = new SimVec3(-0.35f, 1.00f, -0.59f);
            var tipS = new SimVec3(0.35f, 1.00f, -0.59f);

            int RunShieldCase(CombatWeaponKind defWeapon, MeleePhase defPhase, float defYaw)
            {
                var sim = NewSim();
                var atk = Make(1, CombatFaction.Survivor, CombatWeaponKind.Sword1H, new SimVec3(0f, 0f, -1.2f), 0f);
                atk.Phase = MeleePhase.Release; atk.HasPrevBlade = false;
                var def = Make(2, CombatFaction.HostileHuman, defWeapon, SimVec3.Zero, defYaw);
                def.Phase = defPhase; def.GuardDir = SwingDirection.Right; def.GuardRaisedAt = 1.0f;
                sim.MutationAddFighter(atk); sim.MutationAddFighter(def);
                sim.MutationSweepAgainstCandidates(atk, WeaponCombatCatalog.For(CombatWeaponKind.Sword1H), baseS, tipS, 6f, 2);
                return sim.Events.Count;
            }

            Assert.That(RunShieldCase(CombatWeaponKind.SwordAndShield, MeleePhase.Guard, 180f), Is.GreaterThan(0));
            Assert.That(RunShieldCase(CombatWeaponKind.SwordAndShield, MeleePhase.Ready, 180f), Is.EqualTo(0));
            Assert.That(RunShieldCase(CombatWeaponKind.Sword1H, MeleePhase.Guard, 180f), Is.EqualTo(0));
            Assert.That(RunShieldCase(CombatWeaponKind.SwordAndShield, MeleePhase.Guard, 0f), Is.EqualTo(0));

            // L132: Cleave arrest ONLY when wasBlocked && defSpec.HasShield && def.Phase == MeleePhase.Guard!
            float RunCleaveSecondTargetHp(CombatWeaponKind def1Weapon, float def1Stamina)
            {
                var sim = NewSim();
                var atk = Make(1, CombatFaction.Survivor, CombatWeaponKind.Katana, new SimVec3(0f, 0f, -1.0f), 0f);
                atk.Phase = MeleePhase.Release; atk.HasPrevBlade = false; atk.SwingDir = SwingDirection.Right;
                var d1 = Make(2, CombatFaction.HostileHuman, def1Weapon, new SimVec3(0f, 0f, 0f), 180f);
                d1.Phase = MeleePhase.Guard; d1.GuardDir = SwingDirection.Right; d1.GuardRaisedAt = 1.0f; d1.Stamina = def1Stamina;
                var d2 = Make(3, CombatFaction.HostileHuman, CombatWeaponKind.Sword1H, new SimVec3(0.35f, 0f, 0f), 180f);
                d2.Phase = MeleePhase.Ready;
                sim.MutationAddFighter(atk); sim.MutationAddFighter(d1); sim.MutationAddFighter(d2);
                sim.MutationSweepAgainstCandidates(atk, WeaponCombatCatalog.For(CombatWeaponKind.Katana),
                    new SimVec3(-0.30f, 1.15f, 0f), new SimVec3(0.60f, 1.15f, 0f), 7f, 3);
                return d2.Hp;
            }

            var d2Max = Make(9, CombatFaction.HostileHuman, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f).MaxHp;
            Assert.That(RunCleaveSecondTargetHp(CombatWeaponKind.SwordAndShield, 100f), Is.EqualTo(d2Max).Within(1e-3f));
            Assert.That(RunCleaveSecondTargetHp(CombatWeaponKind.SwordAndShield, 0f), Is.LessThan(d2Max));
            Assert.That(RunCleaveSecondTargetHp(CombatWeaponKind.Sword1H, 100f), Is.LessThan(d2Max));
        }

        [Test]
        public void ZombieGrabGuardsVisualGhostAndGrenadeRescue_KillCombatArenaSimL126L160L267L311()
        {
            // L126: !wasBlocked && def.IsAlive && def.Hp < hpBefore && atk.Faction == Zombie
            MeleePhase RunZombieHit(MeleePhase defPhase, float defHp)
            {
                var sim = NewSim();
                var z = Make(1, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, new SimVec3(0f, 0f, -0.8f), 0f);
                z.Phase = MeleePhase.Release; z.GrabPropensityBonus = 10f;
                var s = Make(2, CombatFaction.Survivor, CombatWeaponKind.SwordAndShield, SimVec3.Zero, 180f);
                s.Phase = defPhase; s.GuardDir = SwingDirection.Right; s.GuardRaisedAt = 1.0f; s.Hp = defHp; s.SkillLevel = 1f;
                sim.MutationAddFighter(z); sim.MutationAddFighter(s);
                sim.MutationSweepAgainstCandidates(z, WeaponCombatCatalog.For(CombatWeaponKind.ZombieClaw),
                    new SimVec3(-0.2f, 1.15f, 0f), new SimVec3(0.2f, 1.15f, 0f), 6f, 1);
                return s.Phase;
            }

            Assert.That(RunZombieHit(MeleePhase.Ready, 100f), Is.EqualTo(MeleePhase.Grabbed));
            Assert.That(RunZombieHit(MeleePhase.Guard, 100f), Is.Not.EqualTo(MeleePhase.Grabbed));
            Assert.That(RunZombieHit(MeleePhase.Ready, 1f), Is.EqualTo(MeleePhase.Dead));
            Assert.That(RunZombieHit(MeleePhase.Dodge, 100f), Is.Not.EqualTo(MeleePhase.Grabbed));

            // L160: AuditVisualGhost with isolated TraceHit and isolated TraceGraze events
            var gSim = NewSim();
            var ga = Make(1, CombatFaction.Survivor, CombatWeaponKind.Sword1H, SimVec3.Zero, 0f);
            var gd = Make(2, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, new SimVec3(0f, 0f, 1f), 180f);
            var penContact = new BodyZoneContactResult(true, false, BodyZone.Torso, new SimVec3(0f, 1.1f, 1f), -0.05f, 0.1f);
            gSim.MutationAddEvent(new CombatTraceEvent(20, 2f, CombatEventKind.TraceHit, 1, 2, BodyZone.Torso, SwingDirection.Right, 10f, gd.Pos, 0f, "c", 0.5f));
            gSim.MutationAuditVisualGhost(ga, gd, in penContact, false, false, 0);
            Assert.That(gSim.MutationVisualGhosts, Is.EqualTo(0));
            gSim.MutationAddEvent(new CombatTraceEvent(20, 2f, CombatEventKind.TraceGraze, 1, 2, BodyZone.Torso, SwingDirection.Right, 5f, gd.Pos, 0f, "c", 0.5f));
            gSim.MutationAuditVisualGhost(ga, gd, in penContact, false, false, 1);
            Assert.That(gSim.MutationVisualGhosts, Is.EqualTo(0));

            // L267: ProjectileHit event emitted
            var pSim = NewSim();
            var shooter = Make(1, CombatFaction.Survivor, CombatWeaponKind.Pistol, new SimVec3(0f, 0f, -5f), 0f);
            var target = Make(2, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, SimVec3.Zero, 180f);
            pSim.MutationAddFighter(shooter); pSim.MutationAddFighter(target);
            pSim.MutationAddProjectile(new ArenaProjectile
            {
                Id = 1, OwnerId = 1, OwnerFaction = CombatFaction.Survivor, WeaponKind = CombatWeaponKind.Pistol,
                Pos = new SimVec3(0f, 1.2f, -0.5f), PrevPos = new SimVec3(0f, 1.2f, -0.6f),
                Vel = new SimVec3(0f, 0f, 40f), Damage = 20f, LifeRemaining = 1f, IsGrenade = false, Alive = true
            });
            pSim.MutationStepProjectiles();
            Assert.That(pSim.Events.Any(e => e.Kind == CombatEventKind.ProjectileHit), Is.True);

            // L311: Grenade rescue when def.Phase == Grabbing && owner != null, and NO rescue when owner == null
            bool RunGrenadeRescue(int ownerId)
            {
                var grSim = NewSim();
                var own = Make(1, CombatFaction.Survivor, CombatWeaponKind.Grenade, new SimVec3(0f, 0f, -6f), 0f);
                var zom = Make(2, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, SimVec3.Zero, 180f);
                var vic = Make(3, CombatFaction.Survivor, CombatWeaponKind.Sword1H, new SimVec3(0f, 0f, 0.5f), 0f);
                zom.Phase = MeleePhase.Grabbing; zom.GrabPartnerId = vic.Id;
                vic.Phase = MeleePhase.Grabbed; vic.GrabPartnerId = zom.Id;
                grSim.MutationAddFighter(own); grSim.MutationAddFighter(zom); grSim.MutationAddFighter(vic);
                grSim.MutationAddProjectile(new ArenaProjectile
                {
                    Id = 2, OwnerId = ownerId, OwnerFaction = CombatFaction.Survivor, WeaponKind = CombatWeaponKind.Grenade,
                    Pos = new SimVec3(0f, 0.5f, 0f), PrevPos = new SimVec3(0f, 0.5f, 0f), Vel = SimVec3.Zero,
                    Damage = 10f, BlastRadius = 3f, FuseTimer = 0.001f, LifeRemaining = 1f, IsGrenade = true, Alive = true
                });
                grSim.MutationStepProjectiles();
                return grSim.Events.Any(e => e.Kind == CombatEventKind.GrabRescue);
            }

            Assert.That(RunGrenadeRescue(1), Is.True);
            Assert.That(RunGrenadeRescue(999), Is.False);
        }

        [Test]
        public void MeleeActionRulesResolutionBodyContactAndSwingTrace_KillRemainingMutants()
        {
            var ev = new List<CombatTraceEvent>();
            var rng = new DeterministicRng(7UL);

            // MeleeActionRules L173, L244, L296, L308, L313, L319, L322
            var pole = Make(1, CombatFaction.Survivor, CombatWeaponKind.Polearm, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(pole, SwingDirection.Right, 1f);
            Assert.That(pole.ActiveClip, Is.EqualTo("KI_Pole_Parry_Loop"));

            pole.ActiveClip = "KI_Pole_Thrust"; pole.HasPrevBlade = true;
            MeleeActionRules.EnterRecovery(pole, 2f, false);
            Assert.That(pole.ActiveClip, Is.EqualTo("KI_Pole_Parry_Hit"));
            Assert.That(pole.HasPrevBlade, Is.False);

            pole.ActiveClip = "CustomNonPrefix";
            MeleeActionRules.EnterRecovery(pole, 2.5f, false);
            Assert.That(pole.ActiveClip, Is.EqualTo("KI_Pole_Parry_Hit"));

            pole.ActiveClip = "UAL_Sword_Light_A";
            MeleeActionRules.EnterRecovery(pole, 3f, false);
            Assert.That(pole.ActiveClip, Is.EqualTo("UAL_Sword_Light_A_Rec"));

            pole.ActiveClip = "UAL_Sword_Unknown";
            MeleeActionRules.EnterRecovery(pole, 3.5f, false);
            Assert.That(pole.ActiveClip, Is.EqualTo("KI_Pole_Parry_Hit"));

            pole.Phase = MeleePhase.Ready; pole.Vel = new SimVec3(2.2f, 0f, 0f); pole.ActiveClip = "KI_Pole_Idle";
            MeleeActionRules.AdvancePhase(pole, 0.05f, 4f, 10, ev);
            Assert.That(pole.ActiveClip, Is.EqualTo("Walk"));
            pole.Vel = new SimVec3(2.21f, 0f, 0f);
            MeleeActionRules.AdvancePhase(pole, 0.05f, 4.05f, 11, ev);
            Assert.That(pole.ActiveClip, Is.EqualTo("Jog"));

            // Resolution L352 (BladeToCapsuleDistM >= 0), L357 (early return on death), L375 (def-atk pushDir), L379 (heavy vs light FireAxe2H)
            var axe = Make(2, CombatFaction.Survivor, CombatWeaponKind.FireAxe2H, new SimVec3(0f, 0f, 2f), 180f);
            var def = Make(3, CombatFaction.HostileHuman, CombatWeaponKind.Sword1H, new SimVec3(0f, 0f, 1f), 0f);
            axe.IsHeavySwing = false; def.Poise = 0f;
            var hit = new BodyZoneContactResult(true, false, BodyZone.Torso, new SimVec3(0f, 1.1f, 1f), -0.05f, 0.1f);
            ev.Clear();
            MeleeActionRules.ResolveMeleeHit(axe, def, in hit, 6f, 0, 5f, 20, rng, ev);
            Assert.That(ev[0].BladeToCapsuleDistM, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(def.Phase, Is.EqualTo(MeleePhase.StaggerHeavy));
            Assert.That(def.Vel.z, Is.LessThan(0f));

            var victim = Make(4, CombatFaction.Zombie, CombatWeaponKind.ZombieClaw, new SimVec3(0f, 0f, 1f), 0f);
            victim.Hp = 1f; victim.Poise = 50f;
            ev.Clear();
            MeleeActionRules.ResolveMeleeHit(axe, victim, in hit, 6f, 0, 5.5f, 21, rng, ev);
            Assert.That(victim.Phase, Is.EqualTo(MeleePhase.Dead));
            Assert.That(victim.Poise, Is.EqualTo(50f));

            // BodyZoneContact L312: swept weapon starts deep inside Torso (prev) and ends penetrating Head (cur, surfDist <= -0.01)
            var headWin = BodyZoneContact.TestSweptWeaponAgainstDefender(
                new SimVec3(0f, 1.15f, -0.02f), new SimVec3(0f, 1.15f, 0.02f),
                new SimVec3(0.10f, 1.66f, -0.02f), new SimVec3(0.10f, 1.66f, 0.02f),
                true, SimVec3.Zero, false, 0f, 0f);
            Assert.That(headWin.Hit, Is.True);
            Assert.That(headWin.Zone, Is.EqualTo(BodyZone.Head));

            // SwingTraceLibrary L180-206: ResolveActiveReleaseEndNorm with Duration=2.0, Y-axis velocity, exact boundaries
            var clip = new SwingTraceClip
            {
                Duration = 2.0f, ReleaseStart = 0.2f, ReleaseEnd = 0.8f,
                Samples = new[]
                {
                    new SwingTraceSample(0.1f, 0, 0, 0, 0, 0f, 0, 0, 0),
                    new SwingTraceSample(0.2f, 0, 0, 0, 0, 20f, 0, 0, 0), // dt=0.2, v=100 m/s -> peak=100, thresh=12
                    new SwingTraceSample(0.5f, 0, 0, 0, 0, 22f, 0, 0, 0), // dt=0.6, v=3.33 < 12
                    new SwingTraceSample(0.8f, 0, 0, 0, 0, 29.2f, 0, 0, 0) // dt=0.6, v=12.0 == thresh EXACT at ReleaseEnd!
                }
            };
            Assert.That(clip.ResolveActiveReleaseEndNorm(0.2f), Is.EqualTo(0.8f).Within(1e-4f));
            var slowClip = new SwingTraceClip
            {
                Duration = 1.0f, ReleaseStart = 0.2f, ReleaseEnd = 0.8f,
                Samples = new[]
                {
                    new SwingTraceSample(0.2f, 0, 0, 0, 0, 0f, 0, 0, 0),
                    new SwingTraceSample(0.8f, 0, 0, 0, 0, 0.1f, 0, 0, 0)
                }
            };
            Assert.That(slowClip.ResolveActiveReleaseEndNorm(0.2f), Is.EqualTo(0.245f).Within(1e-4f));
        }
    }
}
