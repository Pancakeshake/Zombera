using NUnit.Framework;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace OrchMutation.Combat.Tests
{
    [TestFixture]
    public sealed class CombatArenaSimCombatTests
    {
        [TestCase(0.10f, false)]
        [TestCase(0.40f, true)]
        public void ShieldFighterHoldsGroundDuringInitialKnockback(float staggerTime, bool shouldApproach)
        {
            var duel = new CombatArenaSim("1v1_human_duel", 42);
            var shield = duel.Fighters[0];
            var pole = duel.Fighters[1];
            shield.Pos = SimVec3.Zero;
            pole.Pos = new SimVec3(0f, 0f, 1.4f);
            pole.Phase = MeleePhase.StaggerLight;
            pole.PhaseDuration = 0.65f;
            pole.PhaseTimer = staggerTime;
            duel.Step();
            Assert.That(shield.Pos.z > 0.01f, Is.EqualTo(shouldApproach));
        }

        private static SwingTraceSet MakeFixedBladeTraces(string clipName, SimVec3 baseLocal, SimVec3 tipLocal, float rx1 = 0f, float rz1 = 0f)
        {
            var set = new SwingTraceSet();
            set.AddOrReplace(new SwingTraceClip
            {
                ClipName = clipName, Duration = 1.0f, ReleaseStart = 0.2f, ReleaseEnd = 0.8f,
                Samples = new[]
                {
                    new SwingTraceSample(0f, baseLocal.x, baseLocal.y, baseLocal.z, tipLocal.x, tipLocal.y, tipLocal.z, 0f, 0f),
                    new SwingTraceSample(1f, baseLocal.x, baseLocal.y, baseLocal.z, tipLocal.x, tipLocal.y, tipLocal.z, rx1, rz1)
                }
            });
            return set;
        }

        [Test]
        public void ComputeMaxCleave_CoversShoveAllHorizDirsAndSkillBoundaries()
        {
            var spec = WeaponCombatCatalog.For(CombatWeaponKind.Katana);
            var f = MeleeActionRules.CreateFighter(1, "F", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 10f, 50f, 50f, SimVec3.Zero, 0f);

            f.IsShove = true;
            Assert.That(CombatArenaSim.MutationComputeMaxCleave(f, in spec), Is.EqualTo(3));
            f.IsShove = false;

            f.SwingDir = SwingDirection.Overhead;
            Assert.That(CombatArenaSim.MutationComputeMaxCleave(f, in spec), Is.EqualTo(1));
            f.SwingDir = SwingDirection.Thrust;
            Assert.That(CombatArenaSim.MutationComputeMaxCleave(f, in spec), Is.EqualTo(1));

            foreach (var dir in new[] { SwingDirection.Left, SwingDirection.Right, SwingDirection.Sweep })
            {
                f.SwingDir = dir;
                f.SkillLevel = 34.9f; Assert.That(CombatArenaSim.MutationComputeMaxCleave(f, in spec), Is.EqualTo(1));
                f.SkillLevel = 35.0f; Assert.That(CombatArenaSim.MutationComputeMaxCleave(f, in spec), Is.EqualTo(SimMath.Min(2, spec.CleaveCount)));
                f.SkillLevel = 74.9f; Assert.That(CombatArenaSim.MutationComputeMaxCleave(f, in spec), Is.EqualTo(SimMath.Min(2, spec.CleaveCount)));
                f.SkillLevel = 75.0f; Assert.That(CombatArenaSim.MutationComputeMaxCleave(f, in spec), Is.EqualTo(spec.CleaveCount));
            }
        }

        [Test]
        public void EvaluateActiveSwingTraces_LungeWallBounceDistalHeadAndSweptPrevBlade()
        {
            var traces = MakeFixedBladeTraces("SwingH", new SimVec3(0f, 1.15f, 0.2f), new SimVec3(0f, 1.15f, 1.6f), 0f, 3.0f);
            var sim = new CombatArenaSim("1v1_katana_vs_zombie", 123UL, traces);
            sim.MutationReset(10, 1.0f);
            sim.MutationAddWall(new ArenaWall(-1f, 0.7f, 1f, 1.1f, 2.5f));

            var atk = MeleeActionRules.CreateFighter(1, "A", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, SimVec3.Zero, 0f);
            atk.Phase = MeleePhase.Release; atk.ActiveClip = "SwingH"; atk.ClipNormTime = 0.5f; atk.SwingDir = SwingDirection.Right;
            sim.MutationAddFighter(atk);

            sim.MutationEvaluateActiveSwingTraces();
            Assert.That(atk.Pos.z, Is.EqualTo(3.0f * CombatArenaSim.FixedDt * 0.28f).Within(1e-3f));
            Assert.That(atk.Phase, Is.EqualTo(MeleePhase.Recovery));
            Assert.That(atk.HasPrevBlade, Is.False);
            Assert.That(sim.Events[sim.Events.Count - 1].Kind, Is.EqualTo(CombatEventKind.WallBounce));

            // Wall bounce exemptions
            atk.SwingDir = SwingDirection.Thrust; Assert.That(sim.MutationCheckWallBounce(atk, new SimVec3(0, 1.15f, 0.2f), new SimVec3(0, 1.15f, 1.4f)), Is.False);
            atk.SwingDir = SwingDirection.Overhead; Assert.That(sim.MutationCheckWallBounce(atk, new SimVec3(0, 1.15f, 0.2f), new SimVec3(0, 1.15f, 1.4f)), Is.False);
            atk.SwingDir = SwingDirection.Right; atk.IsShove = true; Assert.That(sim.MutationCheckWallBounce(atk, new SimVec3(0, 1.15f, 0.2f), new SimVec3(0, 1.15f, 1.4f)), Is.False);
            var z = MeleeActionRules.CreateFighter(2, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            z.SwingDir = SwingDirection.Right; Assert.That(sim.MutationCheckWallBounce(z, new SimVec3(0, 1.15f, 0.2f), new SimVec3(0, 1.15f, 1.4f)), Is.False);

            // FireAxe2H distal [0.90..1.00] swept from prevBlade -> hits target at swept head, misses target at swept handle!
            var axeTraces = MakeFixedBladeTraces("Axe", new SimVec3(0.6f, 1.15f, 0.2f), new SimVec3(0.6f, 1.15f, 1.6f));
            var sim2 = new CombatArenaSim("1v1_katana_vs_zombie", 77UL, axeTraces);
            sim2.MutationReset(10, 1.0f);
            var axe = MeleeActionRules.CreateFighter(1, "Ax", CombatFaction.Survivor, "m", CombatWeaponKind.FireAxe2H, 80f, 80f, 50f, SimVec3.Zero, 0f);
            axe.Phase = MeleePhase.Release; axe.ActiveClip = "Axe"; axe.ClipNormTime = 0.5f; axe.SwingDir = SwingDirection.Right;
            axe.HasPrevBlade = true;
            axe.PrevBladeBase = new SimVec3(-0.6f, 1.15f, 0.2f);
            axe.PrevBladeTip = new SimVec3(-0.6f, 1.15f, 1.6f);
            var handleZ = MeleeActionRules.CreateFighter(2, "H", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, new SimVec3(0f, 0f, 0.70f), 180f);
            var headZ = MeleeActionRules.CreateFighter(3, "T", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, new SimVec3(0f, 0f, 1.55f), 180f);
            sim2.MutationAddFighter(axe); sim2.MutationAddFighter(handleZ); sim2.MutationAddFighter(headZ);

            sim2.MutationEvaluateActiveSwingTraces();
            Assert.That(handleZ.Hp, Is.EqualTo(handleZ.MaxHp));
            Assert.That(headZ.Hp, Is.LessThan(headZ.MaxHp));
        }

        [Test]
        public void EvaluateActiveSwingTraces_CleaveCapFriendlyShoveSkipGrabRescueAndGhostAudit()
        {
            var traces = MakeFixedBladeTraces("Kat", new SimVec3(0f, 1.15f, 0.2f), new SimVec3(0f, 1.15f, 1.4f));
            var sim = new CombatArenaSim("1v1_katana_vs_zombie", 55UL, traces);
            sim.MutationReset(10, 1.0f);

            // Lv10 attacker (maxCleave=1) hitting grabbing zombie rescues victim and enters Recovery after 1st target!
            var atk = MeleeActionRules.CreateFighter(1, "A", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 10f, 50f, 50f, SimVec3.Zero, 0f);
            atk.Phase = MeleePhase.Release; atk.ActiveClip = "Kat"; atk.ClipNormTime = 0.5f; atk.SwingDir = SwingDirection.Right;
            var grabZ = MeleeActionRules.CreateFighter(2, "GZ", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, new SimVec3(0f, 0f, 0.8f), 180f);
            var victim = MeleeActionRules.CreateFighter(3, "V", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 10f, 50f, 50f, new SimVec3(0f, 0f, 2.5f), 0f);
            var behindZ = MeleeActionRules.CreateFighter(4, "BZ", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, new SimVec3(0f, 0f, 1.1f), 180f);
            grabZ.Phase = MeleePhase.Grabbing; grabZ.GrabPartnerId = victim.Id;
            victim.Phase = MeleePhase.Grabbed; victim.GrabPartnerId = grabZ.Id;

            sim.MutationAddFighter(atk); sim.MutationAddFighter(grabZ); sim.MutationAddFighter(victim); sim.MutationAddFighter(behindZ);
            sim.MutationEvaluateActiveSwingTraces();
            Assert.That(victim.Phase, Is.EqualTo(MeleePhase.Ready)); // Rescued!
            Assert.That(atk.Phase, Is.EqualTo(MeleePhase.Recovery)); // Stopped at maxCleave=1!
            Assert.That(behindZ.Hp, Is.EqualTo(behindZ.MaxHp));      // Second target untouched!

            // Friendly shove skips ally; already-hit target & dead target skipped
            var simShove = new CombatArenaSim("1v1_katana_vs_zombie", 55UL, traces);
            simShove.MutationReset(10, 1.0f);
            var shover = MeleeActionRules.CreateFighter(1, "S", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, SimVec3.Zero, 0f);
            shover.Phase = MeleePhase.Release; shover.ActiveClip = "Kat"; shover.ClipNormTime = 0.5f; shover.IsShove = true;
            var ally = MeleeActionRules.CreateFighter(2, "Al", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, new SimVec3(0f, 0f, 0.8f), 0f);
            var deadZ = MeleeActionRules.CreateFighter(3, "DZ", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, new SimVec3(0f, 0f, 0.8f), 0f);
            deadZ.Hp = 0f; deadZ.Phase = MeleePhase.Dead;
            simShove.MutationAddFighter(shover); simShove.MutationAddFighter(ally); simShove.MutationAddFighter(deadZ);
            simShove.MutationEvaluateActiveSwingTraces();
            Assert.That(ally.Hp, Is.EqualTo(ally.MaxHp));
            Assert.That(shover.HitTargetsCount, Is.EqualTo(0));

            // Zombie grab roll: ZombieLunge vs ZombieClaw & blocked victim doesn't trigger grab
            var zSim = new CombatArenaSim("1v1_katana_vs_zombie", 12UL, traces);
            zSim.MutationReset(10, 1.0f);
            var z = MeleeActionRules.CreateFighter(1, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            z.Phase = MeleePhase.Release; z.ActiveClip = "Kat"; z.ClipNormTime = 0.5f; z.GrabPropensityBonus = 1.0f;
            var guardDef = MeleeActionRules.CreateFighter(2, "G", CombatFaction.Survivor, "m", CombatWeaponKind.SwordAndShield, 50f, 50f, 50f, new SimVec3(0f, 0f, 0.9f), 180f);
            MeleeActionRules.StartGuard(guardDef, SwingDirection.None, 0.5f);
            zSim.MutationAddFighter(z); zSim.MutationAddFighter(guardDef);
            zSim.MutationEvaluateActiveSwingTraces();
            Assert.That(z.Phase, Is.Not.EqualTo(MeleePhase.Grabbing)); // Blocked hit never triggers grab!

            // AuditVisualGhost: counts when no hit/block/parry/gb event was added; suppresses when one WAS added or surfDist >= 0
            var pen = new BodyZoneContactResult(true, false, BodyZone.Head, SimVec3.Zero, -0.05f, 0.1f);
            zSim.MutationAuditVisualGhost(z, guardDef, in pen, false, false, zSim.Events.Count);
            Assert.That(zSim.MutationVisualGhosts, Is.EqualTo(1));
            zSim.MutationAuditVisualGhost(z, guardDef, in pen, false, false, 0); // Events[0..] contains Blocked -> suppressed!
            Assert.That(zSim.MutationVisualGhosts, Is.EqualTo(1));
            var nonPen = new BodyZoneContactResult(true, false, BodyZone.Head, SimVec3.Zero, 0.0f, 0.14f);
            zSim.MutationAuditVisualGhost(z, guardDef, in nonPen, false, false, zSim.Events.Count);
            Assert.That(zSim.MutationVisualGhosts, Is.EqualTo(1));
        }

        [Test]
        public void StepProjectiles_ExpiryWallRescueLethalBullet_AndGrenadeGravityFalloffRescue()
        {
            var sim = new CombatArenaSim("1v1_katana_vs_zombie", 99UL);
            sim.MutationReset(10, 1.0f);
            sim.MutationAddWall(new ArenaWall(5f, -1f, 6f, 1f, 2.5f));

            var owner = MeleeActionRules.CreateFighter(1, "O", CombatFaction.Survivor, "m", CombatWeaponKind.Pistol, 50f, 50f, 50f, new SimVec3(-3f, 0f, 0f), 0f);
            var ally = MeleeActionRules.CreateFighter(2, "Al", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, new SimVec3(0f, 0f, 0f), 0f);
            var grabZ = MeleeActionRules.CreateFighter(3, "GZ", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, new SimVec3(2f, 0f, 0f), 180f);
            var farZ = MeleeActionRules.CreateFighter(4, "FZ", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, new SimVec3(12f, 0f, 0f), 180f);
            grabZ.Phase = MeleePhase.Grabbing; grabZ.GrabPartnerId = ally.Id;
            ally.Phase = MeleePhase.Grabbed; ally.GrabPartnerId = grabZ.Id;
            sim.MutationAddFighter(owner); sim.MutationAddFighter(grabZ); sim.MutationAddFighter(ally); sim.MutationAddFighter(farZ);

            // Expired bullet & dead projectile removed
            var expB = new ArenaProjectile { Id = 1, OwnerId = 1, OwnerFaction = CombatFaction.Survivor, Pos = new SimVec3(0, 1, 5), Vel = new SimVec3(1, 0, 0), LifeRemaining = 0.01f, Alive = true };
            var wallB = new ArenaProjectile { Id = 2, OwnerId = 1, OwnerFaction = CombatFaction.Survivor, Pos = new SimVec3(4.9f, 1.2f, 0), Vel = new SimVec3(30, 0, 0), Damage = 10f, LifeRemaining = 1f, Alive = true };
            var hitB = new ArenaProjectile { Id = 3, OwnerId = 1, OwnerFaction = CombatFaction.Survivor, Pos = new SimVec3(1.5f, 1.55f, 0), Vel = new SimVec3(30, 0, 0), Damage = 20f, LifeRemaining = 1f, Alive = true };
            sim.MutationAddProjectile(new ArenaProjectile { Id = 99, Alive = false });
            sim.MutationAddProjectile(expB); sim.MutationAddProjectile(wallB); sim.MutationAddProjectile(hitB);

            sim.MutationStepProjectiles();
            Assert.That(expB.Alive, Is.False);
            Assert.That(wallB.Alive, Is.False);
            Assert.That(hitB.Alive, Is.False);
            Assert.That(ally.Phase, Is.EqualTo(MeleePhase.Ready)); // Bullet rescued ally!
            Assert.That(grabZ.Hp, Is.EqualTo(grabZ.MaxHp - 30f).Within(1e-2f));
            Assert.That(grabZ.Vel.x, Is.EqualTo(1.4f).Within(1e-3f));
            Assert.That(owner.HitsLanded, Is.EqualTo(1));
            Assert.That(owner.DamageDealt, Is.EqualTo(30f).Within(1e-2f));

            // Grenade airborne gravity check, ground bounce, then detonation with exact falloff, rescue & farZ outside BlastRadius!
            grabZ.Phase = MeleePhase.Grabbing; grabZ.GrabPartnerId = ally.Id;
            ally.Phase = MeleePhase.Grabbed; ally.GrabPartnerId = grabZ.Id;
            var airNade = new ArenaProjectile
            {
                Id = 4, OwnerId = 1, OwnerFaction = CombatFaction.Survivor,
                Pos = new SimVec3(1.0f, 1.0f, 0f), Vel = new SimVec3(0f, 0f, 0f),
                Damage = 40f, BlastRadius = 4f, FuseTimer = 0.08f, IsGrenade = true, Alive = true
            };
            sim.MutationAddProjectile(airNade);
            sim.MutationStepProjectiles();
            Assert.That(airNade.Vel.y, Is.EqualTo(-9.81f * CombatArenaSim.FixedDt).Within(1e-3f));
            Assert.That(airNade.Pos.y, Is.GreaterThan(0.5f));

            // Move grenade to ground bounce height and detonate next tick
            airNade.Pos = new SimVec3(1.0f, 0.05f, 0f);
            airNade.Vel = new SimVec3(2f, -1f, 0f);
            airNade.FuseTimer = 0.05f;
            sim.MutationStepProjectiles(); // bounces to y=0.08, vx=0.9
            Assert.That(airNade.Pos.y, Is.EqualTo(0.08f).Within(1e-4f));
            Assert.That(airNade.Vel.x, Is.EqualTo(0.9f).Within(1e-3f));

            var allyHp0 = ally.Hp;
            var ownerDmg0 = owner.DamageDealt;
            sim.MutationStepProjectiles(); // detonates at x ~ 1.03!
            Assert.That(airNade.Alive, Is.False);
            Assert.That(farZ.Hp, Is.EqualTo(farZ.MaxHp)); // outside BlastRadius=4
            Assert.That(grabZ.Phase, Is.EqualTo(MeleePhase.Dead));
            Assert.That(ally.Phase, Is.EqualTo(MeleePhase.Down));
            Assert.That(ally.Vel.x, Is.EqualTo(-3.8f).Within(1e-2f));
            var dAlly = SimVec3.DistanceXZ(airNade.Pos, ally.Pos);
            var expAllyDmg = 40f * (1f - 0.65f * (dAlly / 4f)) * MeleeActionRules.FriendlyFireScale;
            Assert.That(allyHp0 - ally.Hp, Is.EqualTo(expAllyDmg).Within(0.2f));
            Assert.That(owner.DamageDealt, Is.GreaterThan(ownerDmg0 + expAllyDmg));
        }
    }
}
