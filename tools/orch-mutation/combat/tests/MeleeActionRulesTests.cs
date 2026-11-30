using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Combat.Melee;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace OrchMutation.Combat.Tests
{
    [TestFixture]
    public sealed class MeleeActionRulesTests
    {
        [Test]
        public void LateMastery01_AndCreateFighter_VerifyExactStats()
        {
            Assert.That(MeleeActionRules.LateMastery01(1f), Is.EqualTo(0f).Within(1e-5f));
            var t50 = SkillProgressionCurve.Normalize(50f);
            Assert.That(MeleeActionRules.LateMastery01(50f), Is.EqualTo(t50 * t50).Within(1e-5f));
            Assert.That(MeleeActionRules.LateMastery01(100f), Is.EqualTo(1f).Within(1e-5f));

            var surv = MeleeActionRules.CreateFighter(
                1, "Hero", CombatFaction.Survivor, "", CombatWeaponKind.Grenade, 50f, 120f, -5f, new SimVec3(1f, 0f, 2f), 45f);
            var e50 = SkillProgressionCurve.Eased(50f);
            var l50 = MeleeActionRules.LateMastery01(50f);
            Assert.That(surv.Sex, Is.EqualTo("male"));
            Assert.That(surv.SkillLevel, Is.EqualTo(50f));
            Assert.That(surv.Strength, Is.EqualTo(100f));
            Assert.That(surv.Agility, Is.EqualTo(1f));
            Assert.That(surv.MaxHp, Is.EqualTo(100f));
            Assert.That(surv.MaxStamina, Is.EqualTo(70f + 50f * e50 + 45f * l50).Within(1e-3f));
            Assert.That(surv.MaxPoise, Is.EqualTo(22f + 22f * e50 + 38f * l50).Within(1e-3f));
            Assert.That(surv.GrenadesLeft, Is.EqualTo(4));
            Assert.That(surv.GrabPartnerId, Is.EqualTo(-1));
            Assert.That(surv.AimTargetId, Is.EqualTo(-1));

            var zomb = MeleeActionRules.CreateFighter(
                2, "Zed", CombatFaction.Zombie, "female", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f, maxHpOverride: 77f);
            Assert.That(zomb.Sex, Is.EqualTo("female"));
            Assert.That(zomb.MaxHp, Is.EqualTo(77f));
            Assert.That(zomb.MaxStamina, Is.EqualTo(80f));
            Assert.That(zomb.MaxPoise, Is.EqualTo(28f));
            Assert.That(zomb.GrenadesLeft, Is.EqualTo(0));

            var zombDef = MeleeActionRules.CreateFighter(3, "Z2", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 1f, 1f, 1f, SimVec3.Zero, 0f);
            Assert.That(zombDef.MaxHp, Is.EqualTo(52f));
        }

        [Test]
        public void TickVitals_ExactRatesAcrossFactionsAndPhases()
        {
            var dead = MeleeActionRules.CreateFighter(1, "A", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 10f, 10f, SimVec3.Zero, 0f);
            dead.Hp = 0f;
            dead.Phase = MeleePhase.Dead;
            dead.Poise = 5f;
            MeleeActionRules.TickVitals(dead, 1f);
            Assert.That(dead.Poise, Is.EqualTo(5f));

            var f = MeleeActionRules.CreateFighter(2, "F", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 10f, 10f, SimVec3.Zero, 0f);
            var e50 = SkillProgressionCurve.Eased(50f);
            var l50 = MeleeActionRules.LateMastery01(50f);
            f.Phase = MeleePhase.Guard;
            f.Stamina = 10f;
            f.Poise = 0f;
            MeleeActionRules.TickVitals(f, 0.5f);
            Assert.That(f.Stamina, Is.EqualTo(10f - MeleeDefenseRules.HoldStaminaPerSecond * 0.5f).Within(1e-4f));
            Assert.That(f.Poise, Is.EqualTo((10f + 14f * e50 + 12f * l50) * 0.5f).Within(1e-3f));

            f.Phase = MeleePhase.Ready;
            f.Stamina = 5f;
            MeleeActionRules.TickVitals(f, 0.5f);
            Assert.That(f.Stamina, Is.EqualTo(5f + (16f + 16f * e50 + 18f * l50) * 0.5f).Within(1e-3f));

            f.Phase = MeleePhase.Aiming;
            f.Stamina = 5f;
            MeleeActionRules.TickVitals(f, 0.5f);
            Assert.That(f.Stamina, Is.GreaterThan(10f));

            f.Phase = MeleePhase.Windup;
            f.Stamina = 20f;
            MeleeActionRules.TickVitals(f, 1f);
            Assert.That(f.Stamina, Is.EqualTo(20f));

            var z = MeleeActionRules.CreateFighter(3, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 50f, 10f, 10f, SimVec3.Zero, 0f);
            z.Stamina = 10f;
            z.Poise = 0f;
            MeleeActionRules.TickVitals(z, 0.5f);
            Assert.That(z.Stamina, Is.EqualTo(17f).Within(1e-3f));
            Assert.That(z.Poise, Is.EqualTo(4f).Within(1e-3f));
        }

        [Test]
        public void StartAttack_ExactWindupReleaseStaminaComboRiposteAndEvents()
        {
            var events = new List<CombatTraceEvent>();
            var traces = new SwingTraceSet();
            traces.AddOrReplace(new SwingTraceClip
            {
                ClipName = "UAL_Sword_Light_A", Duration = 0.8f, ReleaseStart = 0.30f, ReleaseEnd = 0.70f, Direction = SwingDirection.Left
            });

            // Survivor Lv50 with clip, normal vs heavy vs shove vs riposte
            var f = MeleeActionRules.CreateFighter(1, "K", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, new SimVec3(2f, 0f, 3f), 0f);
            var spec = WeaponCombatCatalog.For(CombatWeaponKind.Katana);
            var e50 = SkillProgressionCurve.Eased(50f);
            var l50 = MeleeActionRules.LateMastery01(50f);
            var baseScale = 1.64f - 0.46f * e50 - 0.58f * l50;

            f.LastSwingEndTime = 1.0f;
            var stam0 = f.Stamina;
            MeleeActionRules.StartAttack(f, "UAL_Sword_Light_A", SwingDirection.None, false, false, traces, 1.85f, 10, events);
            var expW = SimMath.Clamp(0.8f * 0.30f * baseScale, 0.11f, 0.78f);
            var expR = SimMath.Clamp(0.8f * 0.40f * SimMath.Lerp(1.0f, 0.85f, l50), 0.12f, 0.42f);
            Assert.That(f.PhaseDuration, Is.EqualTo(expW).Within(1e-3f));
            Assert.That(f.ClipDuration, Is.EqualTo(expW + expR).Within(1e-3f));
            Assert.That(f.Stamina, Is.EqualTo(stam0 - MeleeStrengthModel.SwingStamina(spec.StaminaCost, 50f, 0f)).Within(1e-3f));
            Assert.That(f.ComboCount, Is.EqualTo(1));
            Assert.That(f.ComboSwings, Is.EqualTo(1));
            Assert.That(f.SwingDir, Is.EqualTo(SwingDirection.Left));
            Assert.That(events[0].Tick, Is.EqualTo(10));
            Assert.That(events[0].AttackerId, Is.EqualTo(1));
            Assert.That(events[0].DefenderId, Is.EqualTo(-1));
            Assert.That(events[0].ClipName, Is.EqualTo("UAL_Sword_Light_A"));

            // Heavy swing (1.18x windup, 1.35x stamina) + break combo (> 0.85s)
            f.Stamina = 100f;
            f.LastSwingEndTime = 1.0f;
            MeleeActionRules.StartAttack(f, "UAL_Sword_Light_A", SwingDirection.Right, true, false, traces, 1.86f, 11, events);
            Assert.That(f.ComboCount, Is.EqualTo(1));
            Assert.That(f.PhaseDuration, Is.EqualTo(SimMath.Clamp(0.24f * baseScale * 1.18f, 0.11f, 0.78f)).Within(1e-3f));
            Assert.That(f.Stamina, Is.EqualTo(100f - MeleeStrengthModel.SwingStamina(spec.StaminaCost * 1.35f, 50f, 0f)).Within(1e-3f));

            // Shove + Riposte bonus (0.65x * 0.72x windup, 7f stamina), null traces + empty clipName
            f.Stamina = 100f;
            f.RiposteReadyUntil = 3.0f;
            MeleeActionRules.StartAttack(f, "", SwingDirection.None, false, true, null, 3.0f, 12, events);
            Assert.That(f.ActiveClip, Is.EqualTo(spec.AttackClips[0]));
            Assert.That(f.SwingDir, Is.EqualTo(SwingDirection.Right));
            Assert.That(f.Stamina, Is.EqualTo(100f - MeleeStrengthModel.SwingStamina(7f, 50f, 0f)).Within(1e-3f));
            Assert.That(f.PhaseDuration, Is.EqualTo(SimMath.Clamp(spec.WindupSec * baseScale * 0.65f * 0.72f, 0.11f, 0.78f)).Within(1e-3f));

            // Zombie speedScale = 0.96f
            var z = MeleeActionRules.CreateFighter(2, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            var zSpec = WeaponCombatCatalog.For(CombatWeaponKind.ZombieClaw);
            MeleeActionRules.StartAttack(z, "ZF_Swipe", SwingDirection.Right, false, false, null, 1f, 13, events);
            Assert.That(z.PhaseDuration, Is.EqualTo(SimMath.Clamp(zSpec.WindupSec * 0.96f, 0.11f, 0.78f)).Within(1e-3f));

            // Heavy weapon uses ResolveActiveReleaseEndNorm
            var sledge = MeleeActionRules.CreateFighter(3, "S", CombatFaction.Survivor, "m", CombatWeaponKind.Sledgehammer2H, 50f, 50f, 50f, SimVec3.Zero, 0f);
            traces.AddOrReplace(new SwingTraceClip
            {
                ClipName = "HeavyClip", Duration = 1.0f, ReleaseStart = 0.25f, ReleaseEnd = 0.85f,
                Samples = new[]
                {
                    new SwingTraceSample(0.25f, 0, 1, 0, 0f, 1, 0, 0, 0),
                    new SwingTraceSample(0.45f, 0, 1, 0, 2.5f, 1, 0, 0, 0),
                    new SwingTraceSample(0.85f, 0, 1, 0, 2.5f, 1, 0, 0, 0)
                }
            });
            MeleeActionRules.StartAttack(sledge, "HeavyClip", SwingDirection.Overhead, false, false, traces, 5.0f, 14, events);
            Assert.That(sledge.ReleaseEndNorm, Is.EqualTo(0.45f).Within(1e-3f));
        }

        [Test]
        public void StartGuard_StartDodge_AndCancelFeint_VerifyAllBranchesAndCosts()
        {
            var events = new List<CombatTraceEvent>();
            var pole = MeleeActionRules.CreateFighter(1, "P", CombatFaction.Survivor, "m", CombatWeaponKind.Polearm, 50f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(pole, SwingDirection.Left, 1.0f, 0.5f);
            Assert.That(pole.Phase, Is.EqualTo(MeleePhase.Guard));
            Assert.That(pole.ClipDuration, Is.EqualTo(0.6f).Within(1e-4f));
            var poleSpec = WeaponCombatCatalog.For(CombatWeaponKind.Polearm);
            Assert.That(pole.ClipNormTime, Is.EqualTo(poleSpec.BlockClip == "KI_Rifle_Reload" ? 0.68f : 0f).Within(1e-4f));

            // Weapon with empty BlockClip falls back to IdleClip
            var z = MeleeActionRules.CreateFighter(2, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            MeleeActionRules.StartGuard(z, SwingDirection.None, 1.0f);
            Assert.That(z.ActiveClip, Is.EqualTo(WeaponCombatCatalog.For(CombatWeaponKind.ZombieClaw).IdleClip));
            Assert.That(z.ClipNormTime, Is.EqualTo(0f));

            // Dodge: insufficient vs valid stamina deduction & event
            var kat = MeleeActionRules.CreateFighter(3, "K", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, SimVec3.Zero, 0f);
            var dodgeCost = MeleeDefenseRules.DodgeStaminaCost(50f);
            kat.Stamina = dodgeCost - 0.1f;
            MeleeActionRules.StartDodge(kat, new SimVec2(1f, 0f), 2.0f, 5, events);
            Assert.That(kat.Phase, Is.EqualTo(MeleePhase.Ready));

            kat.Stamina = 50f;
            MeleeActionRules.StartDodge(kat, SimVec2.Zero, 2.0f, 6, events);
            Assert.That(kat.Phase, Is.EqualTo(MeleePhase.Dodge));
            Assert.That(kat.Stamina, Is.EqualTo(50f - dodgeCost).Within(1e-3f));
            Assert.That(kat.DodgeDirXZ.y, Is.EqualTo(-1f).Within(1e-4f));
            Assert.That(kat.ActiveClip, Is.EqualTo("UAL_Dodge_L"));
            Assert.That(events[events.Count - 1].Kind, Is.EqualTo(CombatEventKind.Dodge));

            var sw = MeleeActionRules.CreateFighter(4, "S", CombatFaction.Survivor, "m", CombatWeaponKind.Sword1H, 50f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartDodge(sw, new SimVec2(2f, 0f), 3.0f, 7, events);
            Assert.That(sw.ActiveClip, Is.EqualTo("KI_Dodge"));
            Assert.That(sw.DodgeDirXZ.x, Is.EqualTo(1f).Within(1e-4f));

            // Feint
            MeleeActionRules.CancelFeint(sw, 3.1f, 8, events);
            Assert.That(sw.Phase, Is.EqualTo(MeleePhase.Dodge));
            sw.Phase = MeleePhase.Windup;
            sw.Stamina = 20f;
            MeleeActionRules.CancelFeint(sw, 3.2f, 9, events);
            Assert.That(sw.Phase, Is.EqualTo(MeleePhase.Ready));
            Assert.That(sw.Stamina, Is.EqualTo(15f).Within(1e-4f));
            Assert.That(events[events.Count - 1].Kind, Is.EqualTo(CombatEventKind.Feint));
        }

        [Test]
        public void AdvancePhase_ExactClipNormTimesHeavyReleaseAndAllEarlyExits()
        {
            var events = new List<CombatTraceEvent>();
            var f = MeleeActionRules.CreateFighter(1, "F", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, SimVec3.Zero, 0f);

            // Early exits: Dead, Grabbed, Grabbing
            foreach (var ph in new[] { MeleePhase.Dead, MeleePhase.Grabbed, MeleePhase.Grabbing })
            {
                f.Phase = ph;
                f.PhaseTimer = 0f;
                MeleeActionRules.AdvancePhase(f, 0.5f, 1f, 1, events);
                Assert.That(f.PhaseTimer, Is.EqualTo(0f));
            }

            // Ready movement walk/jog exact ClipNormTime
            f.Phase = MeleePhase.Ready;
            f.ClipNormTime = 0f;
            f.Vel = new SimVec3(1.95f, 0f, 0f);
            MeleeActionRules.AdvancePhase(f, 0.2f, 0.2f, 2, events);
            Assert.That(f.ActiveClip, Is.EqualTo("Walk"));
            Assert.That(f.ClipDuration, Is.EqualTo(0.95f).Within(1e-4f));
            Assert.That(f.ClipNormTime, Is.EqualTo(0.2f).Within(1e-3f));

            f.Vel = new SimVec3(3f, 0f, 0f);
            MeleeActionRules.AdvancePhase(f, 0.1f, 0.3f, 3, events);
            Assert.That(f.ActiveClip, Is.EqualTo("Jog"));
            Assert.That(f.ClipDuration, Is.EqualTo(0.68f).Within(1e-4f));

            // Ready idle exact ClipNormTime advance
            f.Vel = SimVec3.Zero;
            MeleeActionRules.AdvancePhase(f, 0.25f, 0.55f, 4, events);
            Assert.That(f.ClipNormTime, Is.EqualTo(0.25f).Within(1e-3f));

            // Zombie walk/run
            var z = MeleeActionRules.CreateFighter(2, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            z.Vel = new SimVec3(2.5f, 0f, 0f);
            MeleeActionRules.AdvancePhase(z, 0.1f, 0.1f, 5, events);
            Assert.That(z.ActiveClip, Is.EqualTo("ZombieRun"));
            z.Vel = new SimVec3(1f, 0f, 0f);
            MeleeActionRules.AdvancePhase(z, 0.1f, 0.2f, 6, events);
            Assert.That(z.ActiveClip, Is.EqualTo("ZombieWalk"));

            // Heavy weapon Windup -> Release exact PhaseDuration (heavyWeight=2.25, clamp [0.40..0.52])
            var sl = MeleeActionRules.CreateFighter(3, "S", CombatFaction.Survivor, "m", CombatWeaponKind.Sledgehammer2H, 50f, 50f, 50f, SimVec3.Zero, 0f);
            MeleeActionRules.StartAttack(sl, "Heavy", SwingDirection.Overhead, false, false, null, 1f, 10, events);
            MeleeActionRules.AdvancePhase(sl, sl.PhaseDuration, 1.5f, 11, events);
            Assert.That(sl.Phase, Is.EqualTo(MeleePhase.Release));
            Assert.That(sl.PhaseDuration, Is.InRange(0.40f, 0.52f));
            Assert.That(events[events.Count - 1].Kind, Is.EqualTo(CombatEventKind.ReleaseStart));
            Assert.That(events[events.Count - 1].ClipNormTime, Is.EqualTo(sl.ReleaseStartNorm).Within(1e-4f));

            // Light weapon Windup -> Release -> Recovery -> Ready
            MeleeActionRules.StartAttack(f, "UAL_Sword_Light_A", SwingDirection.Right, false, false, null, 2f, 12, events);
            MeleeActionRules.AdvancePhase(f, f.PhaseDuration, 2.4f, 13, events);
            Assert.That(f.Phase, Is.EqualTo(MeleePhase.Release));
            Assert.That(f.PhaseDuration, Is.InRange(0.14f, 0.36f));
            MeleeActionRules.AdvancePhase(f, f.PhaseDuration, 2.8f, 14, events);
            Assert.That(f.Phase, Is.EqualTo(MeleePhase.Recovery));
            MeleeActionRules.AdvancePhase(f, f.PhaseDuration, 3.5f, 15, events);
            Assert.That(f.Phase, Is.EqualTo(MeleePhase.Ready));

            // Down -> GettingUp & Reloading -> Ammo restored
            f.Phase = MeleePhase.Down; f.PhaseTimer = 0f; f.PhaseDuration = 0.5f;
            MeleeActionRules.AdvancePhase(f, 0.5f, 4f, 16, events);
            Assert.That(f.Phase, Is.EqualTo(MeleePhase.GettingUp));
            Assert.That(f.ActiveClip, Is.EqualTo("UAL_KipUp"));
            Assert.That(f.PhaseDuration, Is.EqualTo(0.85f).Within(1e-4f));

            z.Phase = MeleePhase.Down; z.PhaseTimer = 0f; z.PhaseDuration = 0.5f;
            MeleeActionRules.AdvancePhase(z, 0.5f, 4f, 17, events);
            Assert.That(z.ActiveClip, Is.EqualTo("KI_Knockdown_StandUp"));

            var gun = MeleeActionRules.CreateFighter(4, "G", CombatFaction.Survivor, "m", CombatWeaponKind.Pistol, 50f, 50f, 50f, SimVec3.Zero, 0f);
            gun.Ammo = 0; gun.Phase = MeleePhase.Reloading; gun.PhaseTimer = 0f; gun.PhaseDuration = 0.5f;
            MeleeActionRules.AdvancePhase(gun, 0.5f, 5f, 18, events);
            Assert.That(gun.Ammo, Is.EqualTo(gun.MaxAmmo));
        }

        [Test]
        public void EnterRecovery_ReactionsAndMarkDead_CoverAllClipAndFormulaBranches()
        {
            var events = new List<CombatTraceEvent>();
            var f = MeleeActionRules.CreateFighter(1, "F", CombatFaction.Survivor, "m", CombatWeaponKind.Katana, 50f, 50f, 50f, SimVec3.Zero, 0f);
            var spec = WeaponCombatCatalog.For(CombatWeaponKind.Katana);
            var scale = 1.62f - 0.52f * SkillProgressionCurve.Eased(50f) - 0.55f * MeleeActionRules.LateMastery01(50f);

            f.ActiveClip = "UAL_Sword_Light_B";
            MeleeActionRules.EnterRecovery(f, 1f, false);
            Assert.That(f.ActiveClip, Is.EqualTo("UAL_Sword_Light_B_Rec"));
            Assert.That(f.PhaseDuration, Is.EqualTo(SimMath.Clamp(spec.RecoverySec * scale, 0.14f, 0.72f)).Within(1e-3f));

            f.ActiveClip = "UAL_Sword_Regular_A";
            MeleeActionRules.EnterRecovery(f, 2f, true);
            Assert.That(f.ActiveClip, Is.EqualTo("UAL_Sword_Regular_A_Rec"));
            Assert.That(f.PhaseDuration, Is.EqualTo(SimMath.Clamp(spec.RecoverySec * scale * 1.25f, 0.14f, 0.72f)).Within(1e-3f));

            f.ActiveClip = "UAL_Sword_Heavy_B";
            MeleeActionRules.EnterRecovery(f, 3f, false);
            Assert.That(f.ActiveClip, Is.EqualTo("UAL_Sword_Heavy_A_Rec"));

            f.ActiveClip = "UAL_Sword_Unknown";
            MeleeActionRules.EnterRecovery(f, 3.5f, false);
            Assert.That(f.ActiveClip, Is.EqualTo(string.IsNullOrEmpty(spec.RecoveryClip) ? "UAL_Sword_Light_A_Rec" : spec.RecoveryClip));

            f.ActiveClip = "KI_Slash_1";
            f.ClipNormTime = 0.10f; // clamps up to 0.35
            MeleeActionRules.EnterRecovery(f, 4f, false);
            Assert.That(f.RecoveryStartNorm, Is.EqualTo(0.35f).Within(1e-4f));

            // Zombie EnterRecovery scale = 0.95f, ZF_ prefix keeps clip, else branch uses IdleClip fallback
            var z = MeleeActionRules.CreateFighter(2, "Z", CombatFaction.Zombie, "m", CombatWeaponKind.ZombieClaw, 10f, 10f, 10f, SimVec3.Zero, 0f);
            var zSpec = WeaponCombatCatalog.For(CombatWeaponKind.ZombieClaw);
            z.ActiveClip = "ZF_Swipe";
            z.ClipNormTime = 0.99f; // clamps down to 0.88
            MeleeActionRules.EnterRecovery(z, 4f, false);
            Assert.That(z.RecoveryStartNorm, Is.EqualTo(0.88f).Within(1e-4f));
            Assert.That(z.PhaseDuration, Is.EqualTo(SimMath.Clamp(zSpec.RecoverySec * 0.95f, 0.14f, 0.72f)).Within(1e-3f));

            z.ActiveClip = "GenericClip";
            MeleeActionRules.EnterRecovery(z, 4.5f, false);
            Assert.That(z.ActiveClip, Is.EqualTo(string.IsNullOrEmpty(zSpec.RecoveryClip) ? zSpec.IdleClip : zSpec.RecoveryClip));

            var pole = MeleeActionRules.CreateFighter(3, "P", CombatFaction.Survivor, "m", CombatWeaponKind.Polearm, 50f, 50f, 50f, SimVec3.Zero, 0f);
            pole.ActiveClip = "KI_Pole_Thrust";
            MeleeActionRules.EnterRecovery(pole, 4f, false);
            Assert.That(pole.RecoveryStartNorm, Is.EqualTo(0.0f).Within(1e-4f));
            pole.ActiveClip = "KI_Pole_Thrust";
            MeleeActionRules.EnterRecovery(pole, 4.1f, true);
            Assert.That(pole.RecoveryStartNorm, Is.EqualTo(0.18f).Within(1e-4f));

            pole.Phase = MeleePhase.Recovery; pole.RecoveryStartNorm = 0.20f; pole.PhaseTimer = 0f; pole.PhaseDuration = 1f;
            MeleeActionRules.AdvancePhase(pole, 0.5f, 4.5f, 10, events);
            Assert.That(pole.ClipNormTime, Is.EqualTo(0.60f).Within(1e-3f));

            pole.Phase = MeleePhase.Guard; pole.ActiveClip = "KI_Rifle_Reload"; pole.PhaseTimer = 0f; pole.PhaseDuration = 1f;
            MeleeActionRules.AdvancePhase(pole, 0.5f, 5f, 11, events);
            Assert.That(pole.ClipNormTime, Is.EqualTo(0.50f).Within(1e-3f));

            // Reactions: verify StaggerCount, EventKind, ClipDuration floor, and reaction clips
            var scBefore = z.StaggerCount;
            MeleeActionRules.ApplyStaggerOrKnockdown(z, MeleePhase.StaggerLight, 0.10f, new SimVec2(1f, 2f), BodyZone.Head, 5f, 12, events, 1);
            Assert.That(z.StaggerCount, Is.EqualTo(scBefore + 1));
            Assert.That(z.ClipDuration, Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(z.Vel.z, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(z.ActiveClip, Is.EqualTo("ZF_Hit_Head"));
            Assert.That(events[events.Count - 1].Kind, Is.EqualTo(CombatEventKind.StaggerLight));

            MeleeActionRules.ApplyStaggerOrKnockdown(z, MeleePhase.StaggerHeavy, 0.5f, SimVec2.Zero, BodyZone.Legs, 5f, 13, events, 1);
            Assert.That(z.ActiveClip, Is.EqualTo("ZF_Hit_LLeg"));
            Assert.That(events[events.Count - 1].Kind, Is.EqualTo(CombatEventKind.StaggerHeavy));

            MeleeActionRules.ApplyStaggerOrKnockdown(z, MeleePhase.StaggerLight, 0.4f, SimVec2.Zero, BodyZone.Torso, 5f, 14, events, 1);
            Assert.That(z.ActiveClip, Is.EqualTo("UAL_Hit_Chest"));
            Assert.That(z.ClipNormTime, Is.EqualTo(0f).Within(1e-4f));
            MeleeActionRules.ApplyStaggerOrKnockdown(z, MeleePhase.StaggerLight, 0.4f, SimVec2.Zero, BodyZone.None, 5f, 14, events, 1);
            Assert.That(z.ActiveClip, Is.EqualTo("ZF_Hit_RArm"));
            MeleeActionRules.ApplyStaggerOrKnockdown(z, MeleePhase.StaggerHeavy, 0.4f, SimVec2.Zero, BodyZone.Torso, 5f, 14, events, 1);
            Assert.That(z.ActiveClip, Is.EqualTo("KI_Damage_2"));
            Assert.That(z.ClipNormTime, Is.EqualTo(0.20f).Within(1e-4f));

            MeleeActionRules.ApplyStaggerOrKnockdown(z, MeleePhase.Down, 1.1f, SimVec2.Zero, BodyZone.Torso, 5f, 15, events, 1);
            Assert.That(z.ActiveClip, Is.EqualTo("KI_Knockdown_Fall"));
            Assert.That(events[events.Count - 1].Kind, Is.EqualTo(CombatEventKind.Knockdown));

            MeleeActionRules.ApplyStaggerOrKnockdown(f, MeleePhase.StaggerLight, 0.4f, SimVec2.Zero, BodyZone.Legs, 5f, 16, events, 2);
            Assert.That(f.ActiveClip, Is.EqualTo("KI_Damage_1"));
            MeleeActionRules.ApplyStaggerOrKnockdown(f, MeleePhase.StaggerLight, 0.4f, SimVec2.Zero, BodyZone.Head, 5f, 16, events, 2);
            Assert.That(f.ActiveClip, Is.EqualTo("UAL_Hit_Head"));
            MeleeActionRules.ApplyStaggerOrKnockdown(f, MeleePhase.StaggerLight, 0.4f, SimVec2.Zero, BodyZone.Torso, 5f, 17, events, 2);
            Assert.That(f.ActiveClip, Is.EqualTo("UAL_Hit_Chest"));
            MeleeActionRules.ApplyStaggerOrKnockdown(f, MeleePhase.StaggerHeavy, 0.4f, SimVec2.Zero, BodyZone.Head, 5f, 17, events, 2);
            Assert.That(f.ActiveClip, Is.EqualTo("KI_Damage_2"));
            Assert.That(f.ClipNormTime, Is.EqualTo(0.20f).Within(1e-4f));

            // MarkDead with null killer (-1 AttackerId), dead stagger no-op, and normal killer
            MeleeActionRules.MarkDead(z, null, 6f, 18, events);
            Assert.That(events[events.Count - 1].AttackerId, Is.EqualTo(-1));
            Assert.That(z.ActiveClip, Is.EqualTo("ZF_Death_1"));
            var stAfterDeath = z.StaggerCount;
            MeleeActionRules.ApplyStaggerOrKnockdown(z, MeleePhase.StaggerLight, 0.4f, SimVec2.Zero, BodyZone.Head, 6.1f, 19, events, 1);
            Assert.That(z.StaggerCount, Is.EqualTo(stAfterDeath));

            MeleeActionRules.MarkDead(f, pole, 6.2f, 20, events);
            Assert.That(pole.Kills, Is.EqualTo(1));
            Assert.That(events[events.Count - 1].AttackerId, Is.EqualTo(pole.Id));
            Assert.That(f.ActiveClip, Is.EqualTo("KI_Death_1"));
        }
    }
}
