// Battle roster and first-contact regressions for the Godot showcase's scoped friendly-fire rules.
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;
using Zombera.World.Population;

namespace OrchMutation.Combat.Tests
{
    [TestFixture]
    public sealed class ShowcaseBattleTests
    {
        [TestCase(CombatWeaponKind.ZombieLunge, "ZF_Attack_Fwd_1", true)]
        [TestCase(CombatWeaponKind.ZombieLunge, "ZF_Attack_Lunge_2", true)]
        [TestCase(CombatWeaponKind.ZombieClaw, "ZF_Attack_Fwd_1", false)]
        public void ShieldDeflectsZombieLungeFromTheContactFrame(CombatWeaponKind weapon, string clip, bool retracts)
        {
            var events = new List<CombatTraceEvent>();
            var zombie = MeleeActionRules.CreateFighter(4, "Zombie", CombatFaction.Zombie, "male", weapon, 50f, 50f, 50f, SimVec3.Zero, 0f);
            var shield = MeleeActionRules.CreateFighter(1, "Guard", CombatFaction.Survivor, "male", CombatWeaponKind.SwordAndShield,
                50f, 50f, 50f, new SimVec3(0f, 0f, 1.2f), 180f);
            MeleeActionRules.StartAttack(zombie, clip, SwingDirection.Overhead, false, false, null, 0f, 1, events);
            zombie.Phase = MeleePhase.Release;
            zombie.PhaseTimer = 1f / 30f;
            zombie.PhaseDuration = 0.283f;
            zombie.ReleaseStartNorm = 0.235f;
            zombie.ReleaseEndNorm = 0.475f;
            const float contactPhase = 0.263258f;
            zombie.ClipNormTime = contactPhase;
            MeleeActionRules.StartGuard(shield, SwingDirection.Overhead, 0f, 1f);
            var beforeHp = shield.Hp;
            var contact = new BodyZoneContactResult(true, false, BodyZone.Head, new SimVec3(0f, 1.47f, 1f), 0f, 0f);
            MeleeActionRules.ResolveMeleeHit(zombie, shield, in contact, 5f, 0, 3.2f, 96, new DeterministicRng(42), events);
            var block = events.Single(e => e.Kind == CombatEventKind.Blocked);
            Assert.That((block.Tick, block.AttackerId, block.DefenderId, shield.Hp), Is.EqualTo((96L, 4, 1, beforeHp)));
            MeleeActionRules.AdvancePhase(zombie, 1f / 30f, 3.233f, 97, events);
            Assert.That(zombie.Phase, Is.EqualTo(MeleePhase.Recovery));
            Assert.That(zombie.ActiveClip, Is.EqualTo(clip));
            var start = retracts ? contactPhase : zombie.ReleaseEndNorm;
            Assert.That(zombie.ClipNormTime, Is.EqualTo(start).Within(0.0001f));
            MeleeActionRules.AdvancePhase(zombie, zombie.PhaseDuration * 0.5f, 3.5f, 105, events);
            Assert.That(zombie.ClipNormTime, Is.EqualTo((start + (retracts ? 0f : 1f)) * 0.5f).Within(0.0001f));
            MeleeActionRules.StartAttack(zombie, clip, SwingDirection.Overhead, false, false, null, 4f, 120, events);
            MeleeActionRules.EnterRecovery(zombie, 4.5f, false);
            Assert.That(zombie.RecoveryEndNorm, Is.EqualTo(1f));
        }

        [TestCase(CombatArenaSim.ShowcaseMeleeTeams, 6, false, false)]
        [TestCase(CombatArenaSim.ShowcaseRiflesVsMelee, 6, true, false)]
        [TestCase(CombatArenaSim.ShowcaseMeleeVsZombies, 6, false, true)]
        [TestCase(CombatArenaSim.ShowcaseMixedVsZombies, 8, true, true)]
        public void ScenariosRegisterTwoFactionsWithTheExpectedRoster(string name, int count, bool rifles, bool zombies)
        {
            var sim = new CombatArenaSim(name, 42);
            Assert.That(CombatArenaSim.BuiltInScenarioNames, Does.Contain(name));
            Assert.That(sim.Fighters.Count, Is.EqualTo(count));
            Assert.That(sim.Fighters.Select(f => f.Id).Distinct().Count(), Is.EqualTo(count));
            Assert.That(sim.Fighters.Select(f => f.Faction).Distinct().Count(), Is.EqualTo(2));
            Assert.That(sim.Fighters.Any(f => f.Weapon == CombatWeaponKind.Rifle), Is.EqualTo(rifles));
            Assert.That(sim.Fighters.Any(f => f.Faction == CombatFaction.Zombie), Is.EqualTo(zombies));
            Assert.That(sim.ProjectileFriendlyFireEnabled, Is.EqualTo(rifles));
        }

        [TestCase(false, 1.01f, 1.06f, 2)]
        [TestCase(true, 1.01f, 1.06f, 2)]
        [TestCase(false, 0.60f, 1.06f, 3)]
        public void FirstCapsuleSurfaceInterceptsRegardlessOfRosterOrder(bool reverse, float enemyZ, float allyZ, int expectedId)
        {
            var sim = SetupFlight(CombatArenaSim.ShowcaseRiflesVsMelee, reverse, enemyZ, allyZ);
            sim.MutationStepProjectiles();
            var hit = sim.Events.Single(e => e.Kind == CombatEventKind.ProjectileHit);
            Assert.That(hit.DefenderId, Is.EqualTo(expectedId));
            Assert.That(sim.FriendlyProjectileHits, Is.EqualTo(expectedId == 2 ? 1 : 0));
            Assert.That(sim.BuildReport().FriendlyProjectileHits, Is.EqualTo(sim.FriendlyProjectileHits));
            var damage = expectedId == 2 ? 20f * MeleeActionRules.FriendlyFireScale : 20f;
            Assert.That(hit.Damage, Is.EqualTo(damage).Within(0.001f));
            if (expectedId == 2) Assert.That(hit.ContactZ, Is.EqualTo(0.74f).Within(0.001f));
        }

        [TestCase(0.5f, true)]
        [TestCase(1.5f, false)]
        public void WallOccludesOnlyBodiesBehindIt(float wallZ, bool blocked)
        {
            var sim = SetupFlight(CombatArenaSim.ShowcaseMixedVsZombies, false, 1.01f, 1.06f);
            sim.MutationAddWall(new ArenaWall(-2f, wallZ, 2f, wallZ + 0.1f));
            sim.MutationStepProjectiles();
            Assert.That(sim.Events.Any(e => e.Kind == CombatEventKind.ProjectileHit), Is.EqualTo(!blocked));
            Assert.That(sim.FriendlyProjectileHits, Is.EqualTo(blocked ? 0 : 1));
        }

        [Test]
        public void LegacyScenarioKeepsAllyProjectileImmunity()
        {
            var sim = SetupFlight("combined_arms_choke", false, 1.01f, 1.06f);
            sim.MutationStepProjectiles();
            Assert.That(sim.Events.Single(e => e.Kind == CombatEventKind.ProjectileHit).DefenderId, Is.EqualTo(3));
            Assert.That(sim.BuildReport().FriendlyProjectileHits, Is.Zero);
        }

        [TestCase(0f, false)]
        [TestCase(1f, true)]
        public void ShooterOnlyFiresWhenTheAllyIsClearOfTheIntendedShot(float allyX, bool fires)
        {
            var sim = new CombatArenaSim(CombatArenaSim.ShowcaseRiflesVsMelee, 42);
            sim.MutationReset();
            sim.MutationAddFighter(Fighter(1, CombatFaction.Survivor, 0f, -6f));
            sim.MutationAddFighter(Fighter(2, CombatFaction.Survivor, allyX, -3f));
            sim.MutationAddFighter(Fighter(3, CombatFaction.HostileHuman, 0f, 0f));
            sim.Step();
            Assert.That(sim.Events.Any(e => e.AttackerId == 1 && e.Kind == CombatEventKind.ProjectileFired), Is.EqualTo(fires));
        }

        private static CombatArenaSim SetupFlight(string scenario, bool reverse, float enemyZ, float allyZ)
        {
            var sim = new CombatArenaSim(scenario, 42);
            sim.MutationReset();
            var owner = Fighter(1, CombatFaction.Survivor, 0f, 0f);
            var ally = Fighter(2, CombatFaction.Survivor, 0f, allyZ);
            var enemy = Fighter(3, CombatFaction.HostileHuman, 0.30f, enemyZ);
            sim.MutationAddFighter(owner);
            sim.MutationAddFighter(reverse ? ally : enemy);
            sim.MutationAddFighter(reverse ? enemy : ally);
            sim.MutationAddProjectile(new ArenaProjectile
            {
                Id = 1, OwnerId = owner.Id, OwnerFaction = owner.Faction, WeaponKind = CombatWeaponKind.Rifle,
                Pos = new SimVec3(0f, 1.2f, 0f), Vel = new SimVec3(0f, 0f, 120f), Damage = 20f,
                LifeRemaining = 1f, Alive = true
            });
            return sim;
        }

        private static ArenaFighterState Fighter(int id, CombatFaction faction, float x, float z) =>
            MeleeActionRules.CreateFighter(id, "Test" + id, faction, "male", CombatWeaponKind.Rifle,
                50f, 50f, 50f, new SimVec3(x, 0f, z), 0f);
    }
}
