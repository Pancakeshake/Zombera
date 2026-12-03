// MeleeActionRules.cs — Fighter factory, vitals regen, and pure melee action state-machine transitions.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    /// <summary>Pure state-machine transitions, hit/block/parry resolution, stagger/knockdown, and zombie grabs.</summary>
    public static partial class MeleeActionRules
    {
        public const float GrabBiteDelaySeconds = 1.55f;
        public const float GrabBiteDamage = 18f;
        public const float FriendlyFireScale = 0.50f;
        internal const float DodgeDuration = 0.34f;
        internal const float DodgeSpeed = 4.4f;

        public static float LateMastery01(float skillLevel)
        {
            var t = SkillProgressionCurve.Normalize(skillLevel);
            return t * t;
        }

        public static ArenaFighterState CreateFighter(
            int id,
            string name,
            CombatFaction faction,
            string sex,
            CombatWeaponKind weapon,
            float skillLevel,
            float strength,
            float agility,
            SimVec3 pos,
            float yawDeg,
            float maxHpOverride = 0f)
        {
            var spec = WeaponCombatCatalog.For(weapon);
            var eased = SkillProgressionCurve.Eased(skillLevel);
            var late = LateMastery01(skillLevel);
            var maxHp = maxHpOverride > 0f ? maxHpOverride : (faction == CombatFaction.Zombie ? 52f : 100f);
            var maxStam = faction == CombatFaction.Zombie ? 80f : (70f + 50f * eased + 45f * late);
            var maxPoise = faction == CombatFaction.Zombie ? 28f : (22f + 22f * eased + 38f * late);

            return new ArenaFighterState
            {
                Id = id,
                Name = name,
                Faction = faction,
                Sex = string.IsNullOrEmpty(sex) ? "male" : sex,
                Weapon = weapon,
                SkillLevel = SimMath.Clamp(skillLevel, 1f, 100f),
                Strength = SimMath.Clamp(strength, 1f, 100f),
                Agility = SimMath.Clamp(agility, 1f, 100f),
                Hp = maxHp,
                MaxHp = maxHp,
                Stamina = maxStam,
                MaxStamina = maxStam,
                Poise = maxPoise,
                MaxPoise = maxPoise,
                Pos = pos,
                YawDeg = yawDeg,
                Phase = MeleePhase.Ready,
                ActiveClip = spec.IdleClip,
                ClipDuration = 1.0f,
                Ammo = spec.MagSize,
                MaxAmmo = spec.MagSize,
                GrenadesLeft = weapon == CombatWeaponKind.Grenade ? 4 : 0,
                GrabPartnerId = -1,
                AimTargetId = -1
            };
        }

        public static void TickVitals(ArenaFighterState f, float dt)
        {
            if (!f.IsAlive) return;

            var eased = SkillProgressionCurve.Eased(f.SkillLevel);
            var late = LateMastery01(f.SkillLevel);
            var poiseRegen = f.Faction == CombatFaction.Zombie ? 8f : (10f + 14f * eased + 12f * late);
            f.Poise = SimMath.Min(f.MaxPoise, f.Poise + poiseRegen * dt);

            if (f.Phase == MeleePhase.Guard)
            {
                f.Stamina = SimMath.Max(0f, f.Stamina - MeleeDefenseRules.HoldStaminaPerSecond * dt);
                return;
            }

            if (f.Phase == MeleePhase.Ready || f.Phase == MeleePhase.Aiming)
            {
                var regen = f.Faction == CombatFaction.Zombie ? 14f : (16f + 16f * eased + 18f * late);
                f.Stamina = SimMath.Min(f.MaxStamina, f.Stamina + regen * dt);
            }
        }

        public static void StartAttack(
            ArenaFighterState f,
            string clipName,
            SwingDirection dir,
            bool isHeavy,
            bool isShove,
            SwingTraceSet traces,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            var spec = WeaponCombatCatalog.For(f.Weapon);
            var eased = SkillProgressionCurve.Eased(f.SkillLevel);
            var late = LateMastery01(f.SkillLevel);
            SwingTraceClip clip = null;
            var hasClip = traces != null && traces.TryGet(clipName, out clip);

            var baseWindup = hasClip ? clip.Duration * clip.ReleaseStart : spec.WindupSec;
            var baseRel = hasClip ? clip.Duration * (clip.ReleaseEnd - clip.ReleaseStart) : spec.ReleaseSec;
            var speedScale = f.Faction == CombatFaction.Zombie ? 0.96f : (1.64f - 0.46f * eased - 0.58f * late);
            if (isHeavy) speedScale *= 1.18f;
            if (isShove) speedScale *= 0.65f;
            if (nowSec <= f.RiposteReadyUntil) speedScale *= 0.72f;

            var windupSec = SimMath.Clamp(baseWindup * speedScale, 0.11f, 0.78f);
            var relSec = SimMath.Clamp(baseRel * SimMath.Lerp(1.0f, 0.85f, late), 0.12f, 0.42f);
            var stamBase = isShove ? 7f : (isHeavy ? spec.StaminaCost * 1.35f : spec.StaminaCost);
            f.Stamina = SimMath.Max(0f, f.Stamina - MeleeStrengthModel.SwingStamina(stamBase, f.Strength, 0f));

            if (nowSec - f.LastSwingEndTime <= 0.85f)
            {
                f.ComboCount++;
                f.ComboSwings++;
            }
            else
            {
                f.ComboCount = 1;
            }

            f.Phase = MeleePhase.Windup;
            f.PhaseTimer = 0f;
            f.PhaseDuration = windupSec;
            f.ActiveClip = string.IsNullOrEmpty(clipName) ? spec.AttackClips[0] : clipName;
            f.ClipDuration = windupSec + relSec;
            SetReleaseWindow(f, clip, in spec, isShove);
            f.ClipNormTime = 0f;
            f.SwingDir = dir != SwingDirection.None ? dir : (hasClip ? clip.Direction : SwingDirection.Right);
            f.IsHeavySwing = isHeavy || spec.IsHeavy;
            f.IsShove = isShove;
            f.WasDeflected = false;
            f.RecoveryEndNorm = 1f;
            f.SwingSerial++;
            f.SwingsStarted++;
            if (isShove) f.ShovesCount++;
            f.ClearHitTargets();
            f.HasPrevBlade = false;

            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.WindupStart, f.Id, -1,
                BodyZone.None, f.SwingDir, 0f, f.Pos, 0f, f.ActiveClip, 0f));
        }

        private static void SetReleaseWindow(ArenaFighterState f, SwingTraceClip clip, in WeaponCombatSpec spec, bool isShove)
        {
            if (clip == null) { f.ReleaseStartNorm = 0.32f; f.ReleaseEndNorm = 0.84f; return; }
            var poleSwing = f.Weapon == CombatWeaponKind.Polearm && !isShove;
            var start = poleSwing ? SimMath.Min(clip.ReleaseStart, 0.232f) : clip.ReleaseStart;
            f.ReleaseStartNorm = SimMath.Clamp(start, 0.10f, 0.68f);
            f.ReleaseEndNorm = poleSwing || (spec.IsHeavy && !isShove)
                ? clip.ResolveActiveReleaseEndNorm(f.ReleaseStartNorm)
                : SimMath.Clamp(clip.ReleaseEnd, f.ReleaseStartNorm + 0.18f, 0.94f);
        }

        public static void StartGuard(ArenaFighterState f, SwingDirection dir, float nowSec, float holdSec = 0.42f)
        {
            var spec = WeaponCombatCatalog.For(f.Weapon);
            f.Phase = MeleePhase.Guard;
            f.PhaseTimer = 0f;
            f.PhaseDuration = holdSec;
            f.GuardDir = dir;
            f.GuardRaisedAt = nowSec;
            f.ActiveClip = string.IsNullOrEmpty(spec.BlockClip) ? spec.IdleClip : spec.BlockClip;
            f.ClipDuration = 0.6f;
            f.ClipNormTime = 0f;
            f.HasPrevBlade = false;
        }

        public static void StartDodge(
            ArenaFighterState f,
            SimVec2 dirXZ,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            var cost = MeleeDefenseRules.DodgeStaminaCost(f.Agility);
            if (f.Stamina < cost) return;

            f.Stamina = SimMath.Max(0f, f.Stamina - cost);
            f.Phase = MeleePhase.Dodge;
            f.PhaseTimer = 0f;
            f.PhaseDuration = DodgeDuration;
            f.DodgeDirXZ = dirXZ.SqrMagnitude > 1e-4f ? dirXZ.Normalized : -SimMath.ForwardXZFromYawDeg(f.YawDeg);
            f.DodgeCooldownUntil = nowSec + 1.05f;
            f.DodgesCount++;
            f.ActiveClip = f.Weapon == CombatWeaponKind.Katana ? "UAL_Dodge_L" : "KI_Dodge";
            f.ClipDuration = 0.42f;
            f.ClipNormTime = 0f;
            f.HasPrevBlade = false;

            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.Dodge, f.Id, -1,
                BodyZone.None, SwingDirection.None, 0f, f.Pos, 0f, f.ActiveClip, 0f));
        }

        public static void CancelFeint(ArenaFighterState f, float nowSec, long tick, List<CombatTraceEvent> events)
        {
            if (f.Phase != MeleePhase.Windup) return;

            var spec = WeaponCombatCatalog.For(f.Weapon);
            f.Stamina = SimMath.Max(0f, f.Stamina - 5f);
            f.Phase = MeleePhase.Ready;
            f.PhaseTimer = 0f;
            f.PhaseDuration = 0f;
            f.ActiveClip = spec.IdleClip;
            f.ClipNormTime = 0f;
            f.HasPrevBlade = false;

            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.Feint, f.Id, -1,
                BodyZone.None, f.SwingDir, 0f, f.Pos, 0f, f.ActiveClip, 0f));
        }

        public static void AdvancePhase(
            ArenaFighterState f,
            float dt,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            if (f.Phase == MeleePhase.Dead)
            {
                if (f.PhaseTimer < f.PhaseDuration)
                {
                    f.PhaseTimer = SimMath.Min(f.PhaseDuration, f.PhaseTimer + dt);
                    f.ClipNormTime = SimMath.Clamp01(f.PhaseTimer / SimMath.Max(0.05f, f.PhaseDuration));
                }
                return;
            }
            if (f.Phase == MeleePhase.Grabbed || f.Phase == MeleePhase.Grabbing) return;
            if (f.Phase == MeleePhase.Ready) { UpdateReadyLocomotion(f, dt, nowSec); return; }

            f.PhaseTimer += dt;
            UpdateClipNormTime(f);
            if (f.PhaseTimer >= f.PhaseDuration) TransitionPhaseComplete(f, nowSec, tick, events);
        }

        private static void UpdateReadyLocomotion(ArenaFighterState f, float dt, float nowSec)
        {
            var spec = WeaponCombatCatalog.For(f.Weapon);
            var speedSq = f.Vel.x * f.Vel.x + f.Vel.z * f.Vel.z;
            if (speedSq <= 0.09f)
            {
                if (f.ActiveClip != spec.IdleClip)
                {
                    f.ActiveClip = spec.IdleClip;
                    f.ClipDuration = 1.0f;
                    f.ClipNormTime = 0f;
                }
                f.ClipNormTime = SimMath.Repeat(f.ClipNormTime + dt / SimMath.Max(0.25f, f.ClipDuration), 1f);
                return;
            }

            var speed = SimMath.Sqrt(speedSq);
            var useShieldStep = f.Faction != CombatFaction.Zombie && spec.HasShield &&
                                f.GuardRaisedAt > 0f && (nowSec - f.GuardRaisedAt) <= 1.25f;
            var moveClip = f.Faction == CombatFaction.Zombie
                ? (speed > 2.2f ? "ZombieRun" : "ZombieWalk")
                : (useShieldStep || speed <= 2.2f ? "Walk" : "Jog");
            if (f.ActiveClip != moveClip)
            {
                f.ActiveClip = moveClip;
                f.ClipDuration = moveClip == "Walk" ? 0.95f : (speed > 2.2f ? 0.68f : 0.95f);
                if (useShieldStep) f.ClipNormTime = 0.45f;
            }
            var strideLen = moveClip == "Walk" ? 2.65f : 1.95f;
            f.ClipNormTime = SimMath.Repeat(f.ClipNormTime + dt * (speed / strideLen), 1f);
        }

        public static void EnterRecovery(ArenaFighterState f, float nowSec, bool bounced)
        {
            var spec = WeaponCombatCatalog.For(f.Weapon);
            var eased = SkillProgressionCurve.Eased(f.SkillLevel);
            var late = LateMastery01(f.SkillLevel);
            var scale = f.Faction == CombatFaction.Zombie ? 0.95f : (1.62f - 0.52f * eased - 0.55f * late);
            var dur = SimMath.Clamp(spec.RecoverySec * scale * (bounced ? 1.25f : 1.0f), 0.14f, 0.72f);

            f.Phase = MeleePhase.Recovery;
            f.PhaseTimer = 0f;
            f.PhaseDuration = dur;
            f.LastSwingEndTime = nowSec;
            var prevClip = f.ActiveClip ?? string.Empty;
            if (prevClip.StartsWith("UAL_Sword_", System.StringComparison.Ordinal))
            {
                f.ActiveClip = PickUalRecoveryClip(prevClip, spec.RecoveryClip);
                f.RecoveryStartNorm = 0f;
                f.ClipNormTime = 0f;
            }
            else if (prevClip.StartsWith("KI_Pole_", System.StringComparison.Ordinal))
            {
                // Recoil smoothly out of blocked or whiffed polearm thrusts via authored two-handed polearm recovery.
                f.ActiveClip = string.IsNullOrEmpty(spec.RecoveryClip) ? spec.BlockClip : spec.RecoveryClip;
                f.RecoveryStartNorm = bounced ? 0.18f : 0.0f;
                f.ClipNormTime = f.RecoveryStartNorm;
            }
            else if (bounced && f.RecoveryEndNorm == 0f)
            {
                f.ClipNormTime = f.RecoveryStartNorm;
            }
            else if (prevClip.StartsWith("KI_", System.StringComparison.Ordinal) || prevClip.StartsWith("ZF_", System.StringComparison.Ordinal) || prevClip == "UAL_Kick")
            {
                // Keep the swing clip's own natural follow-through instead of snapping to an unrelated UAL clip!
                f.RecoveryStartNorm = SimMath.Clamp(f.ClipNormTime, 0.35f, 0.88f);
                f.ClipNormTime = f.RecoveryStartNorm;
            }
            else
            {
                f.ActiveClip = string.IsNullOrEmpty(spec.RecoveryClip) ? spec.IdleClip : spec.RecoveryClip;
                f.RecoveryStartNorm = 0f;
                f.ClipNormTime = 0f;
            }
            f.ClipDuration = dur;
            f.HasPrevBlade = false;
        }

        private static string PickUalRecoveryClip(string attackClip, string fallback)
        {
            if (attackClip == "UAL_Sword_Light_B") return "UAL_Sword_Light_B_Rec";
            if (attackClip == "UAL_Sword_Light_A") return "UAL_Sword_Light_A_Rec";
            if (attackClip == "UAL_Sword_Regular_A" || attackClip == "UAL_Sword_Regular_B") return "UAL_Sword_Regular_A_Rec";
            if (attackClip == "UAL_Sword_Heavy_A" || attackClip == "UAL_Sword_Heavy_B") return "UAL_Sword_Heavy_A_Rec";
            return string.IsNullOrEmpty(fallback) ? "UAL_Sword_Light_A_Rec" : fallback;
        }

        public static void ApplyStaggerOrKnockdown(
            ArenaFighterState def,
            MeleePhase targetPhase,
            float durationSec,
            SimVec2 knockbackXZ,
            BodyZone zone,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events,
            int attackerId)
        {
            if (!def.IsAlive) return;

            def.Phase = targetPhase;
            def.PhaseTimer = 0f;
            def.PhaseDuration = durationSec;
            def.StaggerCount++;
            def.HasPrevBlade = false;
            def.LastReactionEnteredTick = tick;
            def.Vel = new SimVec3(knockbackXZ.x, 0f, knockbackXZ.y);
            def.ActiveClip = PickReactionClip(def, targetPhase, zone);
            def.ClipDuration = SimMath.Max(0.25f, durationSec);
            def.ClipNormTime = def.ActiveClip == "KI_Damage_2" ? 0.20f : 0f;

            var evKind = targetPhase == MeleePhase.Down
                ? CombatEventKind.Knockdown
                : (targetPhase == MeleePhase.StaggerHeavy ? CombatEventKind.StaggerHeavy : CombatEventKind.StaggerLight);
            events.Add(new CombatTraceEvent(
                tick, nowSec, evKind, attackerId, def.Id,
                zone, SwingDirection.None, 0f, def.Pos, 0f, def.ActiveClip, def.ClipNormTime));
        }

        public static void MarkDead(
            ArenaFighterState victim,
            ArenaFighterState killer,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            if (victim.Phase == MeleePhase.Dead) return;

            victim.Hp = 0f;
            victim.Phase = MeleePhase.Dead;
            victim.PhaseTimer = 0f;
            victim.ClipDuration = victim.Faction == CombatFaction.Zombie ? 1.86f : 1.23f;
            victim.PhaseDuration = victim.ClipDuration;
            victim.Vel = SimVec3.Zero;
            victim.HasPrevBlade = false;
            victim.GrabPartnerId = -1;
            victim.LastReactionEnteredTick = tick;
            victim.ActiveClip = victim.Faction == CombatFaction.Zombie ? "ZF_Death_1" : "KI_Death_1";
            victim.ClipNormTime = 0f;
            if (killer != null && killer.Id != victim.Id) killer.Kills++;

            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.Death, killer != null ? killer.Id : -1, victim.Id,
                BodyZone.Torso, SwingDirection.None, 0f, victim.Pos, 0f, victim.ActiveClip, 0f));
        }

        private static void UpdateClipNormTime(ArenaFighterState f)
        {
            var p = SimMath.Clamp01(f.PhaseTimer / SimMath.Max(0.05f, f.PhaseDuration));
            if (f.Phase == MeleePhase.Windup)
            {
                f.ClipNormTime = p * f.ReleaseStartNorm;
                return;
            }

            if (f.Phase == MeleePhase.Release)
            {
                f.ClipNormTime = SimMath.Lerp(f.ReleaseStartNorm, f.ReleaseEndNorm, p);
                return;
            }

            if (f.Phase == MeleePhase.Recovery)
            {
                f.ClipNormTime = SimMath.Lerp(f.RecoveryStartNorm, f.RecoveryEndNorm, p);
                return;
            }

            if (f.ActiveClip == "KI_Damage_2")
            {
                // Enter KI_Damage_2 at impact recoil onset (0.20), skipping the pre-hit forward anticipation.
                f.ClipNormTime = SimMath.Lerp(0.20f, 1.0f, p);
                return;
            }

            f.ClipNormTime = p;
        }

        private static void TransitionPhaseComplete(
            ArenaFighterState f,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events)
        {
            var spec = WeaponCombatCatalog.For(f.Weapon);
            if (f.Phase == MeleePhase.Windup)
            {
                f.Phase = MeleePhase.Release;
                f.PhaseTimer = 0f;
                var relFrac = SimMath.Clamp(f.ReleaseEndNorm - f.ReleaseStartNorm, 0.18f, 0.55f);
                var heavyWeight = spec.IsHeavy ? 2.25f : 1.0f;
                f.PhaseDuration = SimMath.Clamp(f.ClipDuration * relFrac * heavyWeight, spec.IsHeavy ? 0.40f : 0.14f, spec.IsHeavy ? 0.52f : 0.36f);
                f.HasPrevBlade = false;
                events.Add(new CombatTraceEvent(
                    tick, nowSec, CombatEventKind.ReleaseStart, f.Id, -1,
                    BodyZone.None, f.SwingDir, 0f, f.Pos, 0f, f.ActiveClip, f.ReleaseStartNorm));
                return;
            }

            if (f.Phase == MeleePhase.Release)
            {
                var bounced = f.WasDeflected;
                f.WasDeflected = false;
                EnterRecovery(f, nowSec, bounced);
                return;
            }

            if (f.Phase == MeleePhase.Down)
            {
                f.Phase = MeleePhase.GettingUp;
                f.PhaseTimer = 0f;
                f.PhaseDuration = 0.85f;
                f.ActiveClip = f.Faction == CombatFaction.Zombie ? "KI_Knockdown_StandUp" : "UAL_KipUp";
                f.ClipDuration = 0.85f;
                f.ClipNormTime = 0f;
                return;
            }

            if (f.Phase == MeleePhase.Reloading) f.Ammo = f.MaxAmmo;
            f.Phase = MeleePhase.Ready;
            f.PhaseTimer = 0f;
            f.PhaseDuration = 0f;
            f.ActiveClip = spec.IdleClip;
            f.ClipDuration = 1.0f;
            f.ClipNormTime = 0f;
            f.HasPrevBlade = false;
        }

        private static string PickReactionClip(ArenaFighterState def, MeleePhase phase, BodyZone zone)
        {
            if (phase == MeleePhase.Down) return "KI_Knockdown_Fall";
            if (def.Faction == CombatFaction.Zombie)
            {
                if (zone == BodyZone.Head) return "ZF_Hit_Head";
                if (zone == BodyZone.Legs) return "ZF_Hit_LLeg";
                // Route torso/body hits by stagger severity: heavy hits trigger full torso recoil, light hits chest flinch.
                if (phase == MeleePhase.StaggerHeavy) return "KI_Damage_2";
                return zone == BodyZone.Torso ? "UAL_Hit_Chest" : "ZF_Hit_RArm";
            }

            if (phase == MeleePhase.StaggerHeavy) return "KI_Damage_2";
            if (zone == BodyZone.Head) return "UAL_Hit_Head";
            return zone == BodyZone.Torso ? "UAL_Hit_Chest" : "KI_Damage_1";
        }
    }
}
