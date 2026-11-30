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
    public sealed class MeleeActionResolutionTests
    {
        private static BodyZoneContactResult Hit(BodyZone zone, bool graze = false) =>
            new BodyZoneContactResult(!graze, graze, zone, new SimVec3(0f, 1.2f, 0f), graze ? 0.03f : -0.05f, 0.1f);

        private static DeterministicRng RngForCertainHit() => new DeterministicRng(7UL);

        [Test]
        public void ResolveMeleeHit_ExactDamageFormulaAcrossFactionSkillStrengthHeavyShoveSpeedCleaveAndGraze()
        {
            var events = new List<CombatTraceEvent>();
            var spec = WeaponCombatCatalog.For(CombatWeaponKind.Katana);
            var profile = MeleeClassProfiles.For(spec.MeleeClass);

            // Human Lv60, Str80, handSpeed=6f -> exact unblocked damage!
            var atk = MeleeActionRules.CreateFighter(1, "A", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 60f, 80f, 50f, SimVec3.Zero, 0f);
            var def = MeleeActionRules.CreateFighter(2, "D", CombatFaction.HostileHuman, "m", CombatWeaponKind.Sword1H, 10f, 10f, 1f, new SimVec3(0f, 0f, 1f), 180f);
            def.Hp = 500f; def.Poise = 500f;

            var strM = MeleeStrengthModel.DamageMultiplier(80f);
            var formM = 0.86f + 0.04f * SkillProgressionCurve.Eased(60f) + 0.28f * MeleeActionRules.LateMastery01(60f);
            var spdM = SimMath.Clamp(0.82f + 6f * 0.045f, 0.85f, 1.32f);
            var expectedHit = spec.Damage * strM * formM * 1.50f * spdM;

            MeleeActionRules.ResolveMeleeHit(atk, def, Hit(BodyZone.Head), 6f, 0, 1f, 10, RngForCertainHit(), events);
            Assert.That(500f - def.Hp, Is.EqualTo(expectedHit).Within(0.05f));
            Assert.That(atk.DamageDealt, Is.EqualTo(expectedHit).Within(0.05f));
            Assert.That(def.DamageTaken, Is.EqualTo(expectedHit).Within(0.05f));

            // Heavy swing (1.35x) & Shove (4f) & Cleave 1 & 2 & Graze & Speed clamps (0f -> 0.85, 20f -> 1.32)
            atk.IsHeavySwing = true;
            def.Hp = 500f;
            MeleeActionRules.ResolveMeleeHit(atk, def, Hit(BodyZone.Torso), 0f, 1, 1f, 11, RngForCertainHit(), events);
            Assert.That(500f - def.Hp, Is.EqualTo(spec.Damage * 1.35f * strM * formM * 0.85f * spec.SecondaryCleaveScale).Within(0.05f));

            atk.IsHeavySwing = false;
            atk.IsShove = true;
            def.Hp = 500f;
            MeleeActionRules.ResolveMeleeHit(atk, def, Hit(BodyZone.Torso), 20f, 2, 1f, 12, RngForCertainHit(), events);
            Assert.That(500f - def.Hp, Is.EqualTo(4f * strM * formM * 1.32f * (spec.SecondaryCleaveScale * 0.78f)).Within(0.05f));

            // Explicit graze uses Max(0.45f, profile.GrazeDamageFraction)
            atk.IsShove = false;
            def.Hp = 500f;
            MeleeActionRules.ResolveMeleeHit(atk, def, Hit(BodyZone.Torso, graze: true), 6f, 0, 1f, 13, RngForCertainHit(), events);
            var grazeMult = SimMath.Max(0.45f, profile.GrazeDamageFraction);
            Assert.That(500f - def.Hp, Is.EqualTo(spec.Damage * strM * formM * spdM * grazeMult).Within(0.05f));

            // Zombie attacker uses strMult=1, formMult=1 (independent of zombie Strength/Skill!)
            var z = MeleeActionRules.CreateFighter(3, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 100f, 100f, 50f, SimVec3.Zero, 0f);
            var zSpec = WeaponCombatCatalog.For(CombatWeaponKind.ZombieClaw);
            def.Hp = 500f;
            MeleeActionRules.ResolveMeleeHit(z, def, Hit(BodyZone.Torso), 6f, 0, 1f, 14, RngForCertainHit(), events);
            Assert.That(500f - def.Hp, Is.EqualTo(zSpec.Damage * spdM).Within(0.05f));

            // Friendly fire halves damage; dead/dodging defenders ignore hit; lethal hit marks dead
            var ally = MeleeActionRules.CreateFighter(4, "Al", CombatFaction.Survivor, "m", CombatWeaponKind.Sword1H, 10f, 10f, 1f, new SimVec3(0f, 0f, 1f), 180f);
            ally.Hp = 500f; ally.Poise = 500f;
            MeleeActionRules.ResolveMeleeHit(atk, ally, Hit(BodyZone.Head), 6f, 0, 1f, 15, RngForCertainHit(), events);
            Assert.That(500f - ally.Hp, Is.EqualTo(expectedHit * MeleeActionRules.FriendlyFireScale).Within(0.05f));

            ally.Phase = MeleePhase.Dodge;
            var hpDodge = ally.Hp;
            MeleeActionRules.ResolveMeleeHit(atk, ally, Hit(BodyZone.Head), 6f, 0, 1f, 16, RngForCertainHit(), events);
            Assert.That(ally.Hp, Is.EqualTo(hpDodge));

            ally.Phase = MeleePhase.Ready;
            ally.Hp = 5f;
            MeleeActionRules.ResolveMeleeHit(atk, ally, Hit(BodyZone.Head), 6f, 0, 1f, 17, RngForCertainHit(), events);
            Assert.That(ally.Phase, Is.EqualTo(MeleePhase.Dead));
        }

        [Test]
        public void ResolveMeleeHit_ExactPoiseKnockdownHeavyAndLightStaggerDurations()
        {
            var events = new List<CombatTraceEvent>();
            // 1. Heavy FireAxe2H (StaggerPower >= 48) breaks poise to 0 -> Down!
            var axe = MeleeActionRules.CreateFighter(1, "Ax", CombatFaction.Survivor, "m", CombatWeaponKind.FireAxe2H, 80f, 80f, 50f, SimVec3.Zero, 0f);
            axe.IsHeavySwing = true;
            var def = MeleeActionRules.CreateFighter(2, "D", CombatFaction.HostileHuman, "m", CombatWeaponKind.Sword1H, 100f, 50f, 1f, SimVec3.Zero, 0f); // Coincident Pos tests pushDir fallback!
            def.Hp = 500f; def.Poise = 5f;
            MeleeActionRules.ResolveMeleeHit(axe, def, Hit(BodyZone.Head), 6f, 0, 1f, 10, RngForCertainHit(), events);
            Assert.That(def.Phase, Is.EqualTo(MeleePhase.Down));
            Assert.That(def.Poise, Is.EqualTo(def.MaxPoise));
            Assert.That(def.Vel.z, Is.EqualTo(3.4f).Within(1e-3f)); // Fallback to ForwardXZ(0)=(0,1) * 3.4

            // 2. Sledgehammer2H: solid hit downs at Poise <= 12, but GRAZE does NOT down!
            var sl = MeleeActionRules.CreateFighter(3, "Sl", CombatFaction.Survivor, "m", CombatWeaponKind.Sledgehammer2H, 1f, 1f, 50f, SimVec3.Zero, 0f);
            def.Phase = MeleePhase.Ready; def.Poise = 35f; // after graze stagger still > 0 and <= 12
            MeleeActionRules.ResolveMeleeHit(sl, def, Hit(BodyZone.Legs, graze: true), 5f, 0, 1f, 11, RngForCertainHit(), events);
            Assert.That(def.Phase, Is.Not.EqualTo(MeleePhase.Down));

            // 3. Heavy stagger exact durations: Human Lv100 -> 0.24f, Zombie -> 0.62f
            var sw = MeleeActionRules.CreateFighter(4, "Sw", CombatFaction.Survivor, "m", CombatWeaponKind.Sword1H, 80f, 80f, 50f, SimVec3.Zero, 0f);
            def.Phase = MeleePhase.Ready; def.Poise = 1f; def.Pos = new SimVec3(0f, 0f, 1f);
            MeleeActionRules.ResolveMeleeHit(sw, def, Hit(BodyZone.Torso), 6f, 0, 1f, 12, RngForCertainHit(), events);
            Assert.That(def.Phase, Is.EqualTo(MeleePhase.StaggerHeavy));
            Assert.That(def.PhaseDuration, Is.EqualTo(0.24f).Within(1e-3f));
            Assert.That(def.Poise, Is.EqualTo(def.MaxPoise * 0.65f).Within(1e-3f));

            var z = MeleeActionRules.CreateFighter(5, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 1f, new SimVec3(0f, 0f, 1f), 180f);
            z.Hp = 500f; z.Poise = 1f;
            MeleeActionRules.ResolveMeleeHit(sw, z, Hit(BodyZone.Torso), 6f, 0, 1f, 13, RngForCertainHit(), events);
            Assert.That(z.Phase, Is.EqualTo(MeleePhase.StaggerHeavy));
            Assert.That(z.PhaseDuration, Is.EqualTo(0.62f).Within(1e-3f));

            // 4. Light stagger exact durations: Zombie normal vs Zombie shove vs Human Lv100
            z.Phase = MeleePhase.Ready; z.Poise = 200f;
            var weakSurv = MeleeActionRules.CreateFighter(6, "W", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 1f, 1f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.ResolveMeleeHit(weakSurv, z, Hit(BodyZone.Legs), 4f, 0, 1f, 14, RngForCertainHit(), events);
            Assert.That(z.Phase, Is.EqualTo(MeleePhase.StaggerLight));
            Assert.That(z.PhaseDuration, Is.EqualTo(0.30f).Within(1e-3f));
            Assert.That(z.Vel.z, Is.EqualTo(1.5f).Within(1e-3f));

            weakSurv.IsShove = true; z.Phase = MeleePhase.Ready; z.Poise = 200f;
            MeleeActionRules.ResolveMeleeHit(weakSurv, z, Hit(BodyZone.Torso), 4f, 0, 1f, 15, RngForCertainHit(), events);
            Assert.That(z.PhaseDuration, Is.EqualTo(0.62f).Within(1e-3f));
            Assert.That(z.Vel.z, Is.EqualTo(3.2f).Within(1e-3f));

            // Shove on low-poise zombie knocks down; on human does NOT down
            z.Phase = MeleePhase.Ready; z.Poise = 5f;
            MeleeActionRules.ResolveMeleeHit(weakSurv, z, Hit(BodyZone.Torso), 4f, 0, 1f, 16, RngForCertainHit(), events);
            Assert.That(z.Phase, Is.EqualTo(MeleePhase.Down));

            def.Phase = MeleePhase.Ready; def.Poise = 200f;
            var zAtk = MeleeActionRules.CreateFighter(7, "ZA", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            MeleeActionRules.ResolveMeleeHit(zAtk, def, Hit(BodyZone.Legs), 4f, 0, 1f, 17, RngForCertainHit(), events);
            Assert.That(def.Phase, Is.EqualTo(MeleePhase.StaggerLight));
            Assert.That(def.PhaseDuration, Is.EqualTo(0.14f).Within(1e-3f));

            // Already down defender keeps Down phase
            def.Phase = MeleePhase.Down;
            MeleeActionRules.ResolveMeleeHit(zAtk, def, Hit(BodyZone.Torso), 4f, 0, 1f, 18, RngForCertainHit(), events);
            Assert.That(def.Phase, Is.EqualTo(MeleePhase.Down));
            Assert.That(def.LastReactionEnteredTick, Is.EqualTo(18));
        }

        [Test]
        public void ResolveMeleeHit_GuardParryGuardBreakForceCrushAndLethalChip()
        {
            var events = new List<CombatTraceEvent>();
            var atk = MeleeActionRules.CreateFighter(1, "A", CombatFaction.HostileHuman, "m", CombatWeaponKind.Sword1H, 50f, 50f, 50f, new SimVec3(0f, 0f, 1f), 180f);
            atk.SwingDir = SwingDirection.Left;

            // Non-blocking weapon (Pistol) bypasses guard
            var gunDef = MeleeActionRules.CreateFighter(2, "U", CombatFaction.Survivor, "m", CombatWeaponKind.Pistol, 50f, 50f, 50f, SimVec3.Zero, 0f);
            gunDef.Phase = MeleePhase.Guard;
            MeleeActionRules.ResolveMeleeHit(atk, gunDef, Hit(BodyZone.Torso), 6f, 0, 1f, 10, RngForCertainHit(), events);
            Assert.That(gunDef.BlocksCount, Is.EqualTo(0));

            // Parry Lv80+ cooldown = 0.35f vs Lv50 cooldown = LockoutSeconds (1.0f)
            var def80 = MeleeActionRules.CreateFighter(3, "D80", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 80f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(def80, SwingDirection.Left, 1.0f);
            MeleeActionRules.ResolveMeleeHit(atk, def80, Hit(BodyZone.Torso), 6f, 0, 1.05f, 11, RngForCertainHit(), events);
            Assert.That(def80.ParryCooldownUntil, Is.EqualTo(1.40f).Within(1e-3f));
            Assert.That(def80.RiposteReadyUntil, Is.EqualTo(2.20f).Within(1e-3f));
            Assert.That(def80.PhaseDuration, Is.EqualTo(0.16f).Within(1e-4f));
            Assert.That(atk.Phase, Is.EqualTo(MeleePhase.StaggerLight));
            Assert.That(atk.Vel.z, Is.EqualTo(2.2f).Within(1e-3f));

            var def50 = MeleeActionRules.CreateFighter(4, "D50", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(def50, SwingDirection.None, 2.0f);
            atk.Phase = MeleePhase.Ready;
            MeleeActionRules.ResolveMeleeHit(atk, def50, Hit(BodyZone.Torso), 6f, 0, 2.05f, 12, RngForCertainHit(), events);
            Assert.That(def50.ParryCooldownUntil, Is.EqualTo(3.05f).Within(1e-3f));

            // Force crush checks: CrushThrough + Heavy + !inParry + !HasShield + Stamina < 24 -> GuardBroken (0.5f chip, lethal kills!)
            var crusher = MeleeActionRules.CreateFighter(5, "Cr", CombatFaction.HostileHuman, "m", CombatWeaponKind.Sledgehammer2H, 50f, 50f, 50f, new SimVec3(0f, 0f, 1f), 180f);
            crusher.IsHeavySwing = true; crusher.SwingDir = SwingDirection.Sweep;

            // Shield resists forceCrush even at stamina 20!
            var sh = MeleeActionRules.CreateFighter(6, "Sh", CombatFaction.Survivor, "m", CombatWeaponKind.SwordAndShield, 50f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(sh, SwingDirection.Right, 1f);
            sh.Stamina = 20f;
            MeleeActionRules.ResolveMeleeHit(crusher, sh, Hit(BodyZone.Torso), 6f, 0, 1.5f, 13, RngForCertainHit(), events);
            Assert.That(sh.Phase, Is.EqualTo(MeleePhase.Guard));
            Assert.That(sh.Hp, Is.EqualTo(sh.MaxHp)); // 0 chip on shield!

            // Katana at stamina 24 (>= 24) does NOT forceCrush!
            var kHigh = MeleeActionRules.CreateFighter(7, "KH", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(kHigh, SwingDirection.Left, 1f);
            kHigh.Stamina = 24f;
            MeleeActionRules.ResolveMeleeHit(crusher, kHigh, Hit(BodyZone.Torso), 6f, 0, 1.5f, 14, RngForCertainHit(), events);
            Assert.That(kHigh.Phase, Is.EqualTo(MeleePhase.Guard));

            // Katana at stamina 20 -> forceCrush GuardBroken + lethal chip kills when HP low!
            var kLow = MeleeActionRules.CreateFighter(8, "KL", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(kLow, SwingDirection.Left, 1f);
            kLow.Stamina = 20f; kLow.Hp = 2f;
            MeleeActionRules.ResolveMeleeHit(crusher, kLow, Hit(BodyZone.Torso), 6f, 0, 1.5f, 15, RngForCertainHit(), events);
            Assert.That(kLow.Phase, Is.EqualTo(MeleePhase.Dead));
            Assert.That(kLow.Stamina, Is.EqualTo(0f));

            // Normal block chip: human vs human (full res.DamageTaken) vs human vs zombie (reduced by 1 - 0.88*late), plus lethal normal block chip!
            var zAtk = MeleeActionRules.CreateFighter(9, "ZA", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, new SimVec3(0f, 0f, 1f), 180f);
            var master = MeleeActionRules.CreateFighter(10, "M", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 100f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(master, SwingDirection.Right, 1f);
            MeleeActionRules.ResolveMeleeHit(zAtk, master, Hit(BodyZone.Torso), 6f, 0, 1.5f, 16, RngForCertainHit(), events);
            var expectedZombieRaw = WeaponCombatCatalog.For(CombatWeaponKind.ZombieClaw).Damage * SimMath.Clamp(0.82f + 6f * 0.045f, 0.85f, 1.32f);
            var expectedZombieRes = MeleeDefenseRules.Resolve(expectedZombieRaw, false, 100f, 50f, master.MaxStamina, true, false);
            Assert.That(master.DamageTaken, Is.EqualTo(expectedZombieRes.DamageTaken * (1f - 0.88f)).Within(0.05f));

            // Human-vs-human normal block lethal chip kills defender
            var lowDef = MeleeActionRules.CreateFighter(11, "LD", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 1f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(lowDef, SwingDirection.Left, 1f);
            lowDef.Hp = 1f;
            atk.Phase = MeleePhase.Ready;
            MeleeActionRules.ResolveMeleeHit(atk, lowDef, Hit(BodyZone.Torso), 6f, 0, 1.5f, 17, RngForCertainHit(), events);
            Assert.That(lowDef.Phase, Is.EqualTo(MeleePhase.Dead));
        }

        [Test]
        public void GrabLifecycle_AllGuardsBreakRatesBiteAndRescueEdgeCases()
        {
            var events = new List<CombatTraceEvent>();
            var z1 = MeleeActionRules.CreateFighter(1, "Z1", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            var z2 = MeleeActionRules.CreateFighter(2, "Z2", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            var v = MeleeActionRules.CreateFighter(3, "V", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, new SimVec3(0f, 0f, 0.5f), 0f);
            var rescuer = MeleeActionRules.CreateFighter(4, "R", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, new SimVec3(1f, 0f, 0.5f), 0f);
            var all = new List<ArenaFighterState> { z1, z2, v, rescuer };

            // All TryStartGrab guards
            z1.Hp = 0f; Assert.That(MeleeActionRules.TryStartGrab(z1, v, all, 1f, 1, events), Is.False); z1.Hp = 50f;
            v.Hp = 0f; Assert.That(MeleeActionRules.TryStartGrab(z1, v, all, 1f, 2, events), Is.False); v.Hp = 100f;
            Assert.That(MeleeActionRules.TryStartGrab(z1, z2, all, 1f, 3, events), Is.False);
            Assert.That(MeleeActionRules.TryStartGrab(rescuer, v, all, 1f, 4, events), Is.False);
            v.Phase = MeleePhase.Down; Assert.That(MeleeActionRules.TryStartGrab(z1, v, all, 1f, 5, events), Is.False);
            v.Phase = MeleePhase.Dodge; Assert.That(MeleeActionRules.TryStartGrab(z1, v, all, 1f, 6, events), Is.False);
            v.Phase = MeleePhase.Ready;
            z1.GrabCooldownUntil = 5f; Assert.That(MeleeActionRules.TryStartGrab(z1, v, all, 1f, 7, events), Is.False); z1.GrabCooldownUntil = 0f;
            v.GrabCooldownUntil = 5f; Assert.That(MeleeActionRules.TryStartGrab(z1, v, all, 1f, 8, events), Is.False); v.GrabCooldownUntil = 0f;

            // Active grabber check when victim phase was manually reset to Ready while z1 still grabbing
            Assert.That(MeleeActionRules.TryStartGrab(z1, v, all, 1f, 9, events), Is.True);
            v.Phase = MeleePhase.Ready;
            Assert.That(MeleeActionRules.TryStartGrab(z2, v, all, 1.1f, 10, events), Is.False);
            v.Phase = MeleePhase.Grabbed;

            // TickGrabPair: < 0.45s keeps start clip, verifies exact stamina drain & break progress
            var stamBefore = v.Stamina;
            MeleeActionRules.TickGrabPair(z1, v, 0.20f, 1.2f, 11, events);
            Assert.That(z1.ActiveClip, Is.EqualTo("ZF_Grab_Start"));
            Assert.That(v.ActiveClip, Is.EqualTo("ZF_Victim_Grab_Start"));
            Assert.That(v.Stamina, Is.EqualTo(stamBefore - 9f * 0.20f).Within(1e-3f));
            var expRate = 0.38f + 0.52f * SkillProgressionCurve.Eased(50f) + 0.48f * SkillProgressionCurve.Eased(50f);
            Assert.That(v.GrabBreakProgress, Is.EqualTo(expRate * 0.20f).Within(1e-3f));

            // Low stamina (<= 12) slows break progress by 0.45x, and >= 0.45s switches to Loop clips
            v.Stamina = 10f;
            var progBefore = v.GrabBreakProgress;
            MeleeActionRules.TickGrabPair(z1, v, 0.30f, 1.5f, 12, events);
            Assert.That(z1.ActiveClip, Is.EqualTo("ZF_Grab_Loop"));
            Assert.That(v.ActiveClip, Is.EqualTo("ZF_Victim_Grab_Loop"));
            Assert.That(v.GrabBreakProgress - progBefore, Is.EqualTo(expRate * 0.45f * 0.30f).Within(1e-3f));

            // Break free releases both, sets cooldowns (3.2 / 2.6), staggers zombie
            v.Stamina = 50f;
            MeleeActionRules.TickGrabPair(z1, v, 1.0f, 2.5f, 13, events);
            Assert.That(v.Phase, Is.EqualTo(MeleePhase.Ready));
            Assert.That(v.GrabCooldownUntil, Is.EqualTo(5.1f).Within(1e-3f));
            Assert.That(z1.GrabCooldownUntil, Is.EqualTo(5.7f).Within(1e-3f));
            Assert.That(z1.Phase, Is.EqualTo(MeleePhase.StaggerLight));
            Assert.That(events[events.Count - 1].Kind, Is.EqualTo(CombatEventKind.GrabBreakFree));

            // Non-grabbing TickGrabPair no-op, and dead victim releases zombie cleanly
            MeleeActionRules.TickGrabPair(z1, v, 0.1f, 3f, 14, events);
            z1.Phase = MeleePhase.Grabbing; z1.GrabPartnerId = v.Id;
            MeleeActionRules.TickGrabPair(z1, null, 0.1f, 3f, 15, events);
            Assert.That(z1.Phase, Is.EqualTo(MeleePhase.Ready));

            // Bite when GrabTimer >= 1.55 deals exact 18 damage & kills when HP <= 18
            var weak = MeleeActionRules.CreateFighter(5, "W", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 1f, 1f, 1f, new SimVec3(0f, 0f, 0.5f), 0f);
            weak.Stamina = 5f; weak.Hp = 18f;
            z1.GrabCooldownUntil = 0f;
            Assert.That(MeleeActionRules.TryStartGrab(z1, weak, new List<ArenaFighterState> { z1, weak }, 10f, 20, events), Is.True);
            MeleeActionRules.TickGrabPair(z1, weak, 1.55f, 11.55f, 21, events);
            Assert.That(weak.BitesSuffered, Is.EqualTo(1));
            Assert.That(weak.DamageTaken, Is.EqualTo(18f).Within(1e-3f));
            Assert.That(z1.DamageDealt, Is.EqualTo(18f).Within(1e-3f));
            Assert.That(weak.Phase, Is.EqualTo(MeleePhase.Dead));

            // Rescue: non-grabbing no-op, valid rescue, and rescue with missing victim (-1)
            MeleeActionRules.TryRescueGrabbed(rescuer, z2, all, 15f, 25, events);
            z2.Phase = MeleePhase.Grabbing; z2.GrabPartnerId = 999;
            MeleeActionRules.TryRescueGrabbed(rescuer, z2, all, 15f, 26, events);
            Assert.That(z2.Phase, Is.EqualTo(MeleePhase.Ready));
            Assert.That(events[events.Count - 1].DefenderId, Is.EqualTo(-1));
        }
    }
}
