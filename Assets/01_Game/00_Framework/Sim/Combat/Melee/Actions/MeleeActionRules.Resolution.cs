// MeleeActionRules.Resolution.cs — Hit damage, block/parry/guard-break, stagger/knockdown, and zombie grab rules.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Sim;
using Zombera.World.Population;

namespace Zombera.Combat.Melee.Actions
{
    public static partial class MeleeActionRules
    {
        public static void ResolveMeleeHit(
            ArenaFighterState atk,
            ArenaFighterState def,
            in BodyZoneContactResult contact,
            float handSpeed,
            int cleaveIndex,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events)
        {
            if (!def.IsAlive || def.Phase == MeleePhase.Dodge) return;

            var spec = WeaponCombatCatalog.For(atk.Weapon);
            var rawDmg = ComputeRawHitDamage(atk, def, in spec, in contact, handSpeed, cleaveIndex, rng, out var isGraze);

            if (def.IsBlocking && TryResolveGuardOrParry(atk, def, in spec, in contact, rawDmg, nowSec, tick, events))
            {
                return;
            }

            if (atk.Faction == def.Faction)
            {
                rawDmg *= FriendlyFireScale;
            }

            ApplyUnblockedHit(atk, def, in spec, in contact, rawDmg, isGraze, nowSec, tick, events);
            if (atk.Weapon == CombatWeaponKind.Polearm && atk.ActiveClip == "UAL_Kick" && def.IsIncapacitated && def.IsAlive)
                atk.RetreatAfterKickUntil = nowSec + 1.05f;
        }

        public static bool TryStartGrab(
            ArenaFighterState zombie,
            ArenaFighterState victim,
            IReadOnlyList<ArenaFighterState> allFighters,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            if (!zombie.IsAlive || !victim.IsAlive) return false;
            if (zombie.Faction != CombatFaction.Zombie || victim.Faction == CombatFaction.Zombie) return false;
            if (victim.Phase == MeleePhase.Grabbed || victim.IsDown || victim.Phase == MeleePhase.Dodge) return false;
            if (nowSec < victim.GrabCooldownUntil || nowSec < zombie.GrabCooldownUntil) return false;
            if (HasActiveGrabber(victim.Id, allFighters)) return false;

            zombie.Phase = MeleePhase.Grabbing;
            zombie.PhaseTimer = 0f;
            zombie.PhaseDuration = GrabBiteDelaySeconds + 0.5f;
            zombie.GrabPartnerId = victim.Id;
            zombie.GrabTimer = 0f;
            zombie.ActiveClip = "ZF_Grab_Start";
            zombie.ClipDuration = 0.7f;
            zombie.ClipNormTime = 0f;
            zombie.HasPrevBlade = false;

            victim.Phase = MeleePhase.Grabbed;
            victim.PhaseTimer = 0f;
            victim.PhaseDuration = GrabBiteDelaySeconds + 0.5f;
            victim.GrabPartnerId = zombie.Id;
            victim.GrabTimer = 0f;
            victim.GrabBreakProgress = 0f;
            victim.GrabsSuffered++;
            victim.LastReactionEnteredTick = tick;
            victim.ActiveClip = "ZF_Victim_Grab_Start";
            victim.ClipDuration = 0.7f;
            victim.ClipNormTime = 0f;
            victim.HasPrevBlade = false;

            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.GrabStart, zombie.Id, victim.Id,
                BodyZone.Torso, SwingDirection.Thrust, 0f, victim.Pos, 0f, "ZF_Grab_Start", 0f));
            return true;
        }

        public static void TickGrabPair(
            ArenaFighterState zombie,
            ArenaFighterState victim,
            float dt,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            if (zombie.Phase != MeleePhase.Grabbing) return;
            if (victim == null || !victim.IsAlive || victim.Phase != MeleePhase.Grabbed)
            {
                ReleaseGrabClean(zombie, victim, nowSec);
                return;
            }

            zombie.GrabTimer += dt;
            victim.GrabTimer += dt;
            zombie.ActiveClip = zombie.GrabTimer < 0.45f ? "ZF_Grab_Start" : "ZF_Grab_Loop";
            victim.ActiveClip = zombie.GrabTimer < 0.45f ? "ZF_Victim_Grab_Start" : "ZF_Victim_Grab_Loop";
            zombie.ClipNormTime = SimMath.Repeat(zombie.GrabTimer / 0.8f, 1f);
            victim.ClipNormTime = zombie.ClipNormTime;

            var str01 = SkillProgressionCurve.Eased(victim.Strength);
            var skill01 = SkillProgressionCurve.Eased(victim.SkillLevel);
            var stamFactor = victim.Stamina > 12f ? 1.0f : 0.45f;
            victim.GrabBreakProgress += (0.38f + 0.52f * str01 + 0.48f * skill01) * stamFactor * dt;
            victim.Stamina = SimMath.Max(0f, victim.Stamina - 9f * dt);

            if (victim.GrabBreakProgress >= 1.0f)
            {
                ReleaseGrabClean(zombie, victim, nowSec);
                var pushDir = (zombie.Pos.XZ - victim.Pos.XZ).Normalized;
                ApplyStaggerOrKnockdown(zombie, MeleePhase.StaggerLight, 0.65f, pushDir * 3.0f, BodyZone.Torso, nowSec, tick, events, victim.Id);
                events.Add(new CombatTraceEvent(
                    tick, nowSec, CombatEventKind.GrabBreakFree, victim.Id, zombie.Id,
                    BodyZone.Torso, SwingDirection.None, 0f, victim.Pos, 0f, "ZF_Victim_Grab_PushOff", 0f));
                return;
            }

            if (zombie.GrabTimer < GrabBiteDelaySeconds) return;

            victim.Hp = SimMath.Max(0f, victim.Hp - GrabBiteDamage);
            victim.DamageTaken += GrabBiteDamage;
            victim.BitesSuffered++;
            victim.LastHitReceivedTick = tick;
            victim.LastReactionEnteredTick = tick;
            zombie.DamageDealt += GrabBiteDamage;
            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.GrabBite, zombie.Id, victim.Id,
                BodyZone.Torso, SwingDirection.Thrust, GrabBiteDamage, victim.Pos, 0f, "ZF_Grab_Bite", 0.5f));

            ReleaseGrabClean(zombie, victim, nowSec);
            if (victim.Hp <= 0f) MarkDead(victim, zombie, nowSec, tick, events);
        }

        public static void TryRescueGrabbed(
            ArenaFighterState rescuer,
            ArenaFighterState grabber,
            IReadOnlyList<ArenaFighterState> allFighters,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            if (grabber.Phase != MeleePhase.Grabbing || grabber.GrabPartnerId < 0) return;

            ArenaFighterState victim = null;
            for (var i = 0; i < allFighters.Count; i++)
            {
                if (allFighters[i].Id == grabber.GrabPartnerId)
                {
                    victim = allFighters[i];
                    break;
                }
            }

            ReleaseGrabClean(grabber, victim, nowSec);
            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.GrabRescue, rescuer.Id, victim != null ? victim.Id : -1,
                BodyZone.Torso, SwingDirection.None, 0f, grabber.Pos, 0f, "ZF_Grab_PushOff", 0f));
        }

        private static float ComputeRawHitDamage(
            ArenaFighterState atk,
            ArenaFighterState def,
            in WeaponCombatSpec spec,
            in BodyZoneContactResult contact,
            float handSpeed,
            int cleaveIndex,
            DeterministicRng rng,
            out bool isGraze)
        {
            var profile = MeleeClassProfiles.For(spec.MeleeClass);
            var chances = MeleeAccuracyModel.Compute(in profile, atk.SkillLevel, atk.Strength, def.Agility);
            var roll = MeleeAccuracyModel.Roll(in chances, new DeterministicRngAdapter(rng));
            isGraze = contact.Graze || roll != MeleeOutcome.Hit;

            var dmgBase = atk.IsShove ? 4f : (atk.IsHeavySwing ? spec.Damage * 1.35f : spec.Damage);
            var strMult = atk.Faction == CombatFaction.Zombie ? 1.0f : MeleeStrengthModel.DamageMultiplier(atk.Strength);
            var formMult = atk.Faction == CombatFaction.Zombie
                ? 1.0f
                : (0.86f + 0.04f * SkillProgressionCurve.Eased(atk.SkillLevel) + 0.28f * LateMastery01(atk.SkillLevel));
            var zoneMult = BodyZoneContact.ZoneDamageMultiplier(contact.Zone);
            var speedMult = SimMath.Clamp(0.82f + handSpeed * 0.045f, 0.85f, 1.32f);
            var cleaveMult = cleaveIndex == 0 ? 1.0f : (cleaveIndex == 1 ? spec.SecondaryCleaveScale : spec.SecondaryCleaveScale * 0.78f);
            var outcomeMult = isGraze ? SimMath.Max(0.45f, profile.GrazeDamageFraction) : 1.0f;
            return dmgBase * strMult * formMult * zoneMult * speedMult * cleaveMult * outcomeMult;
        }

        private static bool TryResolveGuardOrParry(
            ArenaFighterState atk,
            ArenaFighterState def,
            in WeaponCombatSpec atkSpec,
            in BodyZoneContactResult contact,
            float rawDmg,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            var defSpec = WeaponCombatCatalog.For(def.Weapon);
            if (!defSpec.CanBlock || !IsDirectionBlocked(atk, def, in defSpec)) return false;

            var parryWindow = MeleeDefenseRules.ParryWindowSeconds(def.SkillLevel);
            var inParry = (nowSec - def.GuardRaisedAt) <= parryWindow && nowSec >= def.ParryCooldownUntil;
            var forceCrush = atkSpec.CrushThrough && atk.IsHeavySwing && !inParry && !defSpec.HasShield && def.Stamina < 24f;
            var res = MeleeDefenseRules.Resolve(
                rawDmg, atk.IsHeavySwing, def.SkillLevel, def.Strength,
                forceCrush ? 0f : def.Stamina, true, inParry);

            if (res.Broke)
            {
                ApplyGuardBreak(atk, def, in contact, rawDmg, res, nowSec, tick, events);
                return true;
            }

            def.Stamina = SimMath.Max(0f, def.Stamina - res.StaminaSpent);
            def.LastReactionEnteredTick = tick;

            if (res.Parried)
            {
                ApplyParrySuccess(atk, def, in defSpec, in contact, res, nowSec, tick, events);
                return true;
            }

            ApplyNormalBlock(atk, def, in defSpec, in contact, res, nowSec, tick, events);
            return true;
        }

        public static bool IsFacingAttackerInBlockArc(ArenaFighterState atk, ArenaFighterState def)
        {
            var fwd = SimMath.ForwardXZFromYawDeg(def.YawDeg);
            var toAtk = atk.Pos.XZ - def.Pos.XZ;
            var dot = MeleeDefenseRules.AttackDot(fwd.x, fwd.y, toAtk.x, toAtk.y);
            return MeleeDefenseRules.IsWithinBlockArc(dot);
        }

        private static bool IsDirectionBlocked(ArenaFighterState atk, ArenaFighterState def, in WeaponCombatSpec defSpec)
        {
            if (!IsFacingAttackerInBlockArc(atk, def)) return false;

            var vsHuman = atk.Faction != CombatFaction.Zombie && def.Faction != CombatFaction.Zombie;
            return !vsHuman || defSpec.HasShield || def.GuardDir == SwingDirection.None ||
                   def.GuardDir == atk.SwingDir || atk.SwingDir == SwingDirection.Sweep;
        }

        private static void ApplyGuardBreak(
            ArenaFighterState atk,
            ArenaFighterState def,
            in BodyZoneContactResult contact,
            float rawDmg,
            in MeleeBlockResult res,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            var chip = rawDmg * 0.5f;
            def.Stamina = 0f;
            def.GuardLockoutUntil = nowSec + res.LockoutSeconds;
            def.Phase = MeleePhase.GuardBroken;
            def.PhaseTimer = 0f;
            def.PhaseDuration = res.AttackerStunSeconds;
            def.LastReactionEnteredTick = tick;
            def.ActiveClip = "KI_Stun";
            def.Hp = SimMath.Max(0f, def.Hp - chip);
            def.DamageTaken += chip;
            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.GuardBroken, atk.Id, def.Id,
                contact.Zone, atk.SwingDir, chip, contact.ContactPoint, contact.DistanceToSurfaceM, def.ActiveClip, 0f));
            if (def.Hp <= 0f) MarkDead(def, atk, nowSec, tick, events);
        }

        private static void ApplyParrySuccess(
            ArenaFighterState atk,
            ArenaFighterState def,
            in WeaponCombatSpec defSpec,
            in BodyZoneContactResult contact,
            in MeleeBlockResult res,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            def.ParriesCount++;
            def.BlocksCount++;
            def.Phase = MeleePhase.Parry;
            def.PhaseTimer = 0f;
            def.PhaseDuration = 0.16f;
            def.RiposteReadyUntil = nowSec + 1.15f;
            def.ParryCooldownUntil = nowSec + (def.SkillLevel >= 80f ? 0.35f : res.LockoutSeconds);
            def.ActiveClip = string.IsNullOrEmpty(defSpec.ParryClip) ? defSpec.BlockClip : defSpec.ParryClip;
            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.Parried, atk.Id, def.Id,
                contact.Zone, atk.SwingDir, 0f, contact.ContactPoint, contact.DistanceToSurfaceM, def.ActiveClip, 0f));
            var pushDir = (atk.Pos.XZ - def.Pos.XZ).Normalized;
            ApplyStaggerOrKnockdown(atk, MeleePhase.StaggerLight, res.AttackerStunSeconds, pushDir * 2.2f, BodyZone.Torso, nowSec, tick, events, def.Id);
        }

        private static void ApplyNormalBlock(
            ArenaFighterState atk,
            ArenaFighterState def,
            in WeaponCombatSpec defSpec,
            in BodyZoneContactResult contact,
            in MeleeBlockResult res,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            def.BlocksCount++;
            var late = LateMastery01(def.SkillLevel);
            var chip = defSpec.HasShield
                ? 0f
                : (atk.Faction == CombatFaction.Zombie ? res.DamageTaken * (1f - 0.88f * late) : res.DamageTaken);
            def.Hp = SimMath.Max(0f, def.Hp - chip);
            def.DamageTaken += chip;
            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.Blocked, atk.Id, def.Id,
                contact.Zone, atk.SwingDir, chip, contact.ContactPoint, contact.DistanceToSurfaceM, def.ActiveClip, 0f));
            if (defSpec.HasShield && atk.Phase == MeleePhase.Release)
            {
                // Solid shield arrests the strike on the contact frame; next tick recoils into bounced Recovery
                // while freeing the defender after a crisp 2-tick post-block brace to launch a counter-attack.
                atk.PhaseDuration = atk.PhaseTimer;
                atk.WasDeflected = true;
                if (atk.Weapon == CombatWeaponKind.ZombieLunge)
                {
                    // Retain the struck pose before the truncated release timer completes on the next tick.
                    atk.RecoveryStartNorm = atk.ClipNormTime;
                    atk.RecoveryEndNorm = 0f;
                }
                def.PhaseDuration = SimMath.Min(def.PhaseDuration, def.PhaseTimer + 0.07f);
            }
            if (def.Hp <= 0f) MarkDead(def, atk, nowSec, tick, events);
        }

        private static void ApplyUnblockedHit(
            ArenaFighterState atk,
            ArenaFighterState def,
            in WeaponCombatSpec spec,
            in BodyZoneContactResult contact,
            float dmg,
            bool isGraze,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            def.Hp = SimMath.Max(0f, def.Hp - dmg);
            def.DamageTaken += dmg;
            def.LastHitReceivedTick = tick;
            atk.HitsLanded++;
            atk.DamageDealt += dmg;

            var evKind = isGraze ? CombatEventKind.TraceGraze : CombatEventKind.TraceHit;
            events.Add(new CombatTraceEvent(
                tick, nowSec, evKind, atk.Id, def.Id,
                contact.Zone, atk.SwingDir, dmg, contact.ContactPoint,
                SimMath.Max(0f, contact.DistanceToSurfaceM), atk.ActiveClip, atk.ClipNormTime));

            if (def.Hp <= 0f)
            {
                MarkDead(def, atk, nowSec, tick, events);
                return;
            }

            if (def.IsDown)
            {
                def.LastReactionEnteredTick = tick;
                return;
            }

            var strMult = atk.Faction == CombatFaction.Zombie ? 1.0f : MeleeStrengthModel.KnockbackMultiplier(atk.Strength);
            var skillPowerMult = atk.Faction == CombatFaction.Zombie
                ? 1.0f
                : (0.65f + 0.25f * SkillProgressionCurve.Eased(atk.SkillLevel) + 0.35f * LateMastery01(atk.SkillLevel));
            var power = (atk.IsShove ? 48f : spec.StaggerPower) * strMult * skillPowerMult * (atk.IsHeavySwing ? 1.45f : 1.0f);
            if (contact.Zone == BodyZone.Head) power *= 1.35f;
            if (isGraze) power *= 0.65f;

            def.Poise = SimMath.Max(0f, def.Poise - power);
            var pushDir = (def.Pos.XZ - atk.Pos.XZ).Normalized;
            if (pushDir.SqrMagnitude < 1e-4f) pushDir = SimMath.ForwardXZFromYawDeg(atk.YawDeg);
            var defLate = def.Faction == CombatFaction.Zombie ? 0f : LateMastery01(def.SkillLevel);

            var shouldDown = (atk.IsHeavySwing && spec.StaggerPower >= 48f && def.Poise <= 0f) ||
                             (spec.Kind == CombatWeaponKind.Sledgehammer2H && !isGraze && def.Poise <= 12f) ||
                             (atk.IsShove && def.Faction == CombatFaction.Zombie && def.Poise <= 6f);
            if (shouldDown)
            {
                def.Poise = def.MaxPoise;
                ApplyStaggerOrKnockdown(def, MeleePhase.Down, 1.15f, pushDir * 3.4f, contact.Zone, nowSec, tick, events, atk.Id);
                return;
            }

            var bracedFormation = def.HasFormationSlot && def.FormationRole != FormationRole.WedgeWing;
            if (bracedFormation && def.Poise > 0f && power < 38f &&
                (def.Phase == MeleePhase.Windup || def.Phase == MeleePhase.Release))
            {
                // Braced shield-wall / perimeter-circle stance absorbs light scratches on poise without swing-cancel.
                def.LastReactionEnteredTick = tick;
                return;
            }

            if (def.Poise <= 0f || power >= 38f)
            {
                def.Poise = def.MaxPoise * 0.65f;
                var hDur = def.Faction == CombatFaction.Zombie ? 0.62f : SimMath.Lerp(0.62f, 0.24f, defLate);
                ApplyStaggerOrKnockdown(def, MeleePhase.StaggerHeavy, hDur, pushDir * (bracedFormation ? 1.5f : 2.6f), contact.Zone, nowSec, tick, events, atk.Id);
                return;
            }

            var lDur = def.Faction == CombatFaction.Zombie
                ? (atk.IsShove ? 0.62f : SimMath.Lerp(0.30f, 0.46f, SkillProgressionCurve.Eased(atk.SkillLevel)))
                : SimMath.Lerp(0.46f, 0.14f, defLate);
            if (bracedFormation) lDur *= 0.55f;
            var lPush = atk.IsShove ? 3.2f : (bracedFormation ? 0.85f : 1.5f);
            ApplyStaggerOrKnockdown(def, MeleePhase.StaggerLight, lDur, pushDir * lPush, contact.Zone, nowSec, tick, events, atk.Id);
        }

        private static bool HasActiveGrabber(int victimId, IReadOnlyList<ArenaFighterState> allFighters)
        {
            for (var i = 0; i < allFighters.Count; i++)
            {
                var other = allFighters[i];
                if (other.IsAlive && other.Phase == MeleePhase.Grabbing && other.GrabPartnerId == victimId)
                {
                    return true;
                }
            }
            return false;
        }

        private static void ReleaseGrabClean(ArenaFighterState zombie, ArenaFighterState victim, float nowSec)
        {
            if (zombie != null && zombie.IsAlive)
            {
                zombie.Phase = MeleePhase.Ready;
                zombie.GrabPartnerId = -1;
                zombie.GrabTimer = 0f;
                zombie.GrabCooldownUntil = nowSec + 3.2f;
                zombie.ActiveClip = "ZF_Idle";
            }

            if (victim != null && victim.IsAlive)
            {
                victim.Phase = MeleePhase.Ready;
                victim.GrabPartnerId = -1;
                victim.GrabTimer = 0f;
                victim.GrabBreakProgress = 0f;
                victim.GrabCooldownUntil = nowSec + 2.6f;
                victim.ActiveClip = WeaponCombatCatalog.For(victim.Weapon).IdleClip;
            }
        }
    }
}
