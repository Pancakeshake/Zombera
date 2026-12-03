// MeleeDuelBrain.cs — Pure Kenshi-scaled AI controller for human melee combat, defense, shoves, feints, and footwork.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System;
using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Sim;
using Zombera.World.Population;

namespace Zombera.Combat.Melee.Actions
{
    /// <summary>Stateless AI decision helpers ticking fighters inside CombatArenaSim.</summary>
    public static partial class MeleeDuelBrain
    {
        public static void TickFighterAI(
            ArenaFighterState self,
            IReadOnlyList<ArenaFighterState> fighters,
            IReadOnlyList<ArenaWall> walls,
            SwingTraceSet traces,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events,
            List<ArenaProjectile> projectiles,
            ref int nextProjectileId)
        {
            if (!self.IsAlive || self.IsIncapacitated) return;
            if (self.Phase == MeleePhase.Dodge)
            {
                self.Vel = new SimVec3(self.DodgeDirXZ.x, 0f, self.DodgeDirXZ.y) * MeleeActionRules.DodgeSpeed;
                return;
            }

            if (self.Faction == CombatFaction.Zombie)
            {
                TickZombieAI(self, fighters, walls, traces, nowSec, tick, rng, events);
                return;
            }

            var spec = WeaponCombatCatalog.For(self.Weapon);
            if (spec.IsRanged)
            {
                TickRangedAI(self, in spec, fighters, walls, nowSec, tick, rng, events, projectiles, ref nextProjectileId);
                return;
            }

            TickHumanMeleeAI(self, in spec, fighters, walls, traces, nowSec, tick, rng, events);
        }

        private static void TickHumanMeleeAI(
            ArenaFighterState self,
            in WeaponCombatSpec spec,
            IReadOnlyList<ArenaFighterState> fighters,
            IReadOnlyList<ArenaWall> walls,
            SwingTraceSet traces,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events)
        {
            var target = self.HasFormationSlot
                ? PickFormationTarget(self, fighters, out var dist, out var nearbyThreats, out var packCenterXZ)
                : PickPriorityMeleeTarget(self, fighters, out dist, out nearbyThreats, out packCenterXZ);
            if (target == null)
            {
                self.Vel = SimVec3.Zero;
                return;
            }

            var eased = SkillProgressionCurve.Eased(self.SkillLevel);
            var late = MeleeActionRules.LateMastery01(self.SkillLevel);
            FaceMeleeTarget(self, target);

            if (self.Phase == MeleePhase.Windup)
            {
                TryFeintVsHumanGuard(self, target, late, nowSec, tick, rng, events);
                self.Vel = SimVec3.Zero;
                return;
            }

            var incomingAttack = target.Phase is MeleePhase.Windup or MeleePhase.Release;
            if (self.Phase is MeleePhase.Release or MeleePhase.Recovery or MeleePhase.Parry)
            {
                var holdVsPolearm = incomingAttack && target.Weapon == CombatWeaponKind.Polearm;
                self.Vel = self.Phase == MeleePhase.Recovery && !holdVsPolearm
                    ? ComputeHumanMoveVel(self, target, in spec, traces, fighters, nearbyThreats, packCenterXZ, eased, late, walls) * 0.45f
                    : SimVec3.Zero;
                return;
            }

            var spacingDuel = UsesDuelSpacing(self, target, nearbyThreats);
            var defended = spacingDuel
                ? TrySpacingResponse(self, target, dist, in spec, walls, traces, eased, late, nowSec, tick, rng, events)
                : TryDefendAgainstIncoming(self, in spec, fighters, nearbyThreats, eased, late, nowSec, tick, rng, events);
            if (defended)
            {
                if (self.Phase == MeleePhase.Guard) self.Vel = SimVec3.Zero;
                return;
            }

            if (self.Phase == MeleePhase.Guard)
            {
                // Plant feet behind guard when facing an active swing instead of crowding face-first into the weapon.
                self.Vel = incomingAttack
                    ? SimVec3.Zero
                    : ComputeHumanMoveVel(self, target, in spec, traces, fighters, nearbyThreats, packCenterXZ, eased, late, walls) * 0.35f;
                return;
            }

            self.Vel = ComputeHumanMoveVel(self, target, in spec, traces, fighters, nearbyThreats, packCenterXZ, eased, late, walls);
            if (nowSec < self.NextDecisionTime) return;
            ChooseHumanAttack(self, target, dist, in spec, fighters, nearbyThreats, spacingDuel, eased, late, traces, nowSec, tick, rng, events);
        }

        private static void FaceMeleeTarget(ArenaFighterState self, ArenaFighterState target)
        {
            var delta = target.Pos.XZ - self.Pos.XZ;
            if (delta.SqrMagnitude > 1e-4f && self.Phase != MeleePhase.Release)
                self.YawDeg = SimMath.YawDegFromXZ(delta.x, delta.y);
        }

        private static void ChooseHumanAttack(ArenaFighterState self, ArenaFighterState target, float dist,
            in WeaponCombatSpec spec, IReadOnlyList<ArenaFighterState> fighters, int nearbyThreats, bool spacingDuel,
            float eased, float late, SwingTraceSet traces, float nowSec, long tick, DeterministicRng rng, List<CombatTraceEvent> events)
        {
            var reactionDelay = 0.36f - 0.19f * eased - 0.08f * late;
            var crowdPenalty = SimMath.Max(0, nearbyThreats - 1) * (0.08f * (1f - 0.88f * late));
            if (self.HasFormationSlot && HasSupportingFormationAlly(self, fighters))
            {
                reactionDelay *= 0.68f;
                crowdPenalty = 0f;
            }
            self.NextDecisionTime = nowSec + SimMath.Max(0.08f, reactionDelay + crowdPenalty);

            if (spacingDuel && spec.HasShield)
            {
                TryShieldLight(self, target, dist, fighters, traces, nowSec, tick, rng, events);
                return;
            }
            if (spacingDuel && ShouldWaitForKick(self, target, dist, nowSec)) return;
            if (TryShoveCrowd(self, fighters, eased, late, traces, nowSec, tick, rng, events))
            {
                return;
            }

            TryLaunchMeleeSwing(self, target, dist, in spec, fighters, eased, late, traces, nowSec, tick, rng, events);
        }

        private static bool TryDefendAgainstIncoming(
            ArenaFighterState self,
            in WeaponCombatSpec spec,
            IReadOnlyList<ArenaFighterState> fighters,
            int nearbyThreats,
            float eased,
            float late,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events)
        {
            if (self.Phase == MeleePhase.Guard) return false;

            var threat = FindMostUrgentAttacker(self, fighters, out var timeToHit, out var threatCountAttacking);
            if (threat == null) return false;

            var isShieldBearer = self.Weapon == CombatWeaponKind.SwordAndShield;
            var holdFormation = IsFormationHoldRole(self);
            if (holdFormation && nowSec < self.RiposteReadyUntil) return false;
            if (isShieldBearer && TryRaiseGuardOrParry(self, in spec, threat, timeToHit, nearbyThreats, eased, late, nowSec, rng, true))
            {
                return true;
            }

            var dodgeChance = (threatCountAttacking >= 2 || self.Stamina < 24f)
                ? (0.06f + 0.25f * eased + 0.42f * late)
                : (isShieldBearer ? 0.02f : (0.03f + 0.10f * eased + 0.16f * late));
            if (nowSec >= self.DodgeCooldownUntil && self.Stamina >= 15f && !self.HasAnchor && !holdFormation && rng.Chance(dodgeChance))
            {
                var away = (self.Pos.XZ - threat.Pos.XZ).Normalized;
                var strafe = new SimVec2(-away.y, away.x) * (rng.Chance(0.5f) ? 0.55f : -0.55f);
                MeleeActionRules.StartDodge(self, (away + strafe).Normalized, nowSec, tick, events);
                return true;
            }

            return !isShieldBearer && TryRaiseGuardOrParry(self, in spec, threat, timeToHit, nearbyThreats, eased, late, nowSec, rng, false);
        }

        private static bool TryRaiseGuardOrParry(
            ArenaFighterState self,
            in WeaponCombatSpec spec,
            ArenaFighterState threat,
            float timeToHit,
            int nearbyThreats,
            float eased,
            float late,
            float nowSec,
            DeterministicRng rng,
            bool isShieldBearer)
        {
            if (!spec.CanBlock || nowSec < self.GuardLockoutUntil || self.Stamina < 10f) return false;

            var holdFormation = IsFormationHoldRole(self);
            if (holdFormation && !isShieldBearer && self.Stamina < 28f) return false;

            var maxLead = holdFormation
                ? (isShieldBearer ? 0.30f : 0.18f)
                : (isShieldBearer ? SimMath.Lerp(0.42f, 0.26f, late) : SimMath.Lerp(0.32f, 0.16f, late));
            if (timeToHit > maxLead) return false;

            var blockProb = holdFormation
                ? (isShieldBearer ? (0.48f + 0.28f * eased + 0.20f * late) : (0.14f + 0.16f * eased + 0.20f * late))
                : ((isShieldBearer ? 0.48f : 0.20f) + 0.32f * eased + 0.46f * late);
            if (nearbyThreats >= 3 && !holdFormation) blockProb *= SimMath.Lerp(0.62f, 0.99f, late);
            if (!rng.Chance(SimMath.Clamp01(blockProb))) return false;

            var toThreat = threat.Pos.XZ - self.Pos.XZ;
            if (toThreat.SqrMagnitude > 1e-4f)
            {
                self.YawDeg = SimMath.YawDegFromXZ(toThreat.x, toThreat.y);
            }

            var dirAcc = isShieldBearer ? (0.65f + 0.33f * eased) : (0.35f + 0.60f * eased);
            var guardDir = (threat.Faction == CombatFaction.Zombie || rng.Chance(dirAcc))
                ? threat.SwingDir
                : (threat.SwingDir == SwingDirection.Left ? SwingDirection.Right : SwingDirection.Left);
            var guardHoldSec = holdFormation ? (isShieldBearer ? 0.30f : 0.20f) : SimMath.Lerp(0.46f, 0.28f, late);
            MeleeActionRules.StartGuard(self, guardDir, nowSec, guardHoldSec);
            return true;
        }

        private static bool TryShoveCrowd(
            ArenaFighterState self,
            IReadOnlyList<ArenaFighterState> fighters,
            float eased,
            float late,
            SwingTraceSet traces,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events)
        {
            if (nowSec < self.ShoveCooldownUntil || self.Stamina < 14f) return false;

            var closeZombies = 0;
            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (other.IsAlive && other.Faction == CombatFaction.Zombie && SimVec3.DistanceXZ(self.Pos, other.Pos) <= 1.20f)
                {
                    closeZombies++;
                }
            }

            var minShoveCount = (self.HasFormationSlot &&
                                 (self.Weapon == CombatWeaponKind.Sledgehammer2H || self.Weapon == CombatWeaponKind.Polearm))
                ? 1
                : 2;
            if (closeZombies < minShoveCount) return false;
            var shoveChance = self.HasFormationSlot ? (0.28f + 0.38f * eased + 0.26f * late) : (0.08f + 0.38f * eased + 0.44f * late);
            if (!rng.Chance(shoveChance)) return false;

            self.ShoveCooldownUntil = nowSec + SimMath.Lerp(3.2f, 1.6f, late);
            MeleeActionRules.StartAttack(self, "UAL_Kick", SwingDirection.Thrust, false, true, traces, nowSec, tick, events);
            return true;
        }

        private static void TryLaunchMeleeSwing(
            ArenaFighterState self,
            ArenaFighterState target,
            float dist,
            in WeaponCombatSpec spec,
            IReadOnlyList<ArenaFighterState> fighters,
            float eased,
            float late,
            SwingTraceSet traces,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events)
        {
            var effectiveReach = ResolveEffectiveReach(in spec, traces);
            var leadSec = spec.IsHeavy ? 0.58f : (self.Weapon == CombatWeaponKind.Polearm ? 0.28f : 0f);
            var effectiveDist = leadSec > 0f ? PredictClosingDist(self, target, dist, leadSec) : dist;
            var reachMult = ShouldBypassAllyArcCheck(self) ? 1.14f : 1.06f;
            if (effectiveDist > effectiveReach * reachMult || self.Stamina < 8f) return;

            // Avoid standing-height horizontal swings over a prone target; only strike down with Overhead or wait for GettingUp
            if (target.Phase == MeleePhase.Down && target.DownProgress01 > 0.55f)
            {
                var groundClip = FindClipByDirection(spec.AttackClips, traces, SwingDirection.Overhead, SwingDirection.None);
                if (groundClip == null) return;
            }

            var clip = PickBestAttackClip(self, target, in spec, fighters, eased, late, traces, rng, out var dir, out var isHeavy);
            if (clip == null) return;

            var aimJitterDeg = (1f - eased) * 14f + (1f - late) * 4f;
            var toTarget = target.Pos.XZ - self.Pos.XZ;
            self.YawDeg = SimMath.YawDegFromXZ(toTarget.x, toTarget.y) + rng.Range(-aimJitterDeg, aimJitterDeg);

            MeleeActionRules.StartAttack(self, clip, dir, isHeavy, false, traces, nowSec, tick, events);
        }

        private static string PickBestAttackClip(
            ArenaFighterState self,
            ArenaFighterState target,
            in WeaponCombatSpec spec,
            IReadOnlyList<ArenaFighterState> fighters,
            float eased,
            float late,
            SwingTraceSet traces,
            DeterministicRng rng,
            out SwingDirection dir,
            out bool isHeavy)
        {
            var bypassAllyArc = ShouldBypassAllyArcCheck(self);
            var allyDeadAhead = false;
            var allyInWideArc = !bypassAllyArc &&
                                HasAllyInArc(self, fighters, spec.ReachM + 0.3f, 0.40f, out allyDeadAhead);
            if (!bypassAllyArc && !self.HasFormationSlot && allyDeadAhead && rng.Chance(0.35f + 0.55f * eased))
            {
                dir = SwingDirection.None;
                isHeavy = false;
                return null;
            }

            var clips = spec.AttackClips;
            var chosen = clips[rng.NextInt(clips.Length)];
            if ((allyInWideArc || allyDeadAhead) && (self.SkillLevel >= 35f || self.HasFormationSlot))
            {
                chosen = FindClipByDirection(clips, traces, SwingDirection.Overhead, SwingDirection.Thrust) ?? chosen;
            }
            else if (target.Phase == MeleePhase.Down && target.DownProgress01 > 0.55f)
            {
                chosen = FindClipByDirection(clips, traces, SwingDirection.Overhead, SwingDirection.None) ?? chosen;
            }
            else if (target.Faction != CombatFaction.Zombie && target.IsBlocking)
            {
                var counter = target.GuardDir == SwingDirection.Left ? SwingDirection.Right : SwingDirection.Left;
                chosen = FindClipByDirection(clips, traces, counter, SwingDirection.Overhead) ?? chosen;
            }

            dir = ResolveClipDirection(chosen, traces);
            isHeavy = spec.IsHeavy || chosen.IndexOf("Heavy", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      (late > 0.5f && dir == SwingDirection.Sweep && rng.Chance(0.35f));
            return chosen;
        }

        private static void TryFeintVsHumanGuard(
            ArenaFighterState self,
            ArenaFighterState target,
            float late,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events)
        {
            if (self.SkillLevel < 40f || target.Faction == CombatFaction.Zombie) return;
            if (!target.IsBlocking || self.PhaseTimer < self.PhaseDuration * 0.45f) return;
            if (target.GuardDir != self.SwingDir || self.Stamina < 22f) return;

            if (rng.Chance(0.14f + 0.28f * late))
            {
                MeleeActionRules.CancelFeint(self, nowSec, tick, events);
            }
        }

        private static float ResolveEffectiveReach(in WeaponCombatSpec spec, SwingTraceSet traces)
        {
            if (traces == null || spec.AttackClips == null || spec.AttackClips.Length == 0) return spec.ReachM;
            var sum = 0f;
            var count = 0;
            for (var i = 0; i < spec.AttackClips.Length; i++)
            {
                if (traces.TryGet(spec.AttackClips[i], out var clip) && clip.ReachM > 0.45f)
                {
                    sum += clip.ReachM;
                    count++;
                }
            }
            if (count == 0) return spec.ReachM;
            var avgClipReach = sum / count;
            return SimMath.Clamp(SimMath.Min(spec.ReachM, avgClipReach * 0.92f), 1.02f, spec.ReachM);
        }

        private static SimVec3 ComputeHumanMoveVel(
            ArenaFighterState self,
            ArenaFighterState target,
            in WeaponCombatSpec spec,
            SwingTraceSet traces,
            IReadOnlyList<ArenaFighterState> fighters,
            int nearbyThreats,
            SimVec2 packCenterXZ,
            float eased,
            float late,
            IReadOnlyList<ArenaWall> walls)
        {
            if (self.HasFormationSlot)
            {
                return ComputeFormationFootworkVel(self, target, in spec, traces, fighters, eased, late, walls);
            }
            if (UsesDuelSpacing(self, target, nearbyThreats))
                return ComputeDuelSpacingVel(self, target, in spec, traces, eased, late, walls);
            return ComputeFootworkVel(self, target, in spec, traces, nearbyThreats, packCenterXZ, eased, late, walls);
        }

        private static SimVec3 ComputeFootworkVel(
            ArenaFighterState self,
            ArenaFighterState target,
            in WeaponCombatSpec spec,
            SwingTraceSet traces,
            int nearbyThreats,
            SimVec2 packCenterXZ,
            float eased,
            float late,
            IReadOnlyList<ArenaWall> walls)
        {
            var moveSpeed = 2.40f + 0.70f * eased + 0.90f * late;
            if (self.HasAnchor)
            {
                var toAnchor = self.AnchorPos.XZ - self.Pos.XZ;
                if (toAnchor.Magnitude > 1.35f)
                {
                    var aDir = toAnchor.Normalized;
                    return new SimVec3(aDir.x * moveSpeed * 0.85f, 0f, aDir.y * moveSpeed * 0.85f);
                }
            }

            var targetXZ = SteerAroundWalls(self.Pos.XZ, target.Pos.XZ, walls);
            var toTarget = targetXZ - self.Pos.XZ;
            var dist = toTarget.Magnitude;
            var effectiveReach = ResolveEffectiveReach(in spec, traces);
            // Shield bearers brace at spearhead reach instead of walking face-first into an incoming polearm windup/release.
            if (spec.HasShield && target.Weapon == CombatWeaponKind.Polearm &&
                (target.Phase == MeleePhase.Windup || target.Phase == MeleePhase.Release) && dist <= 1.66f)
            {
                return SimVec3.Zero;
            }

            // Hafted heavy 2H & long polearms maintain true distal striking range instead of crowding to shaft distance.
            var isPolearm = self.Weapon == CombatWeaponKind.Polearm;
            var sweetSpot = spec.IsHeavy
                ? effectiveReach * 0.94f
                : (isPolearm ? 1.66f : effectiveReach * 0.74f);
            var backstepMargin = spec.IsHeavy ? 0.14f : (isPolearm ? 0.16f : 0.35f);

            if (nearbyThreats >= 2 && self.SkillLevel >= 35f && !self.HasAnchor)
            {
                var awayPack = (self.Pos.XZ - packCenterXZ).Normalized;
                var strafe = new SimVec2(-awayPack.y, awayPack.x) * ((self.Id % 2 == 0) ? 0.55f : -0.55f);
                // Anchor kiting threshold to effectiveReach (not raw spec.ReachM) so Lv50/Lv100 fighters
                // always step inside real Katana strike range instead of endlessly backpedaling at 100% HP!
                var desired = dist > effectiveReach * 0.90f
                    ? (toTarget.Normalized * 0.72f + strafe * 0.45f).Normalized
                    : (awayPack * 0.80f + strafe).Normalized;
                return new SimVec3(desired.x * moveSpeed, 0f, desired.y * moveSpeed);
            }

            var leadSec = spec.IsHeavy ? 0.58f : (isPolearm ? 0.28f : 0f);
            var approachDist = leadSec > 0f ? PredictClosingDist(self, target, dist, leadSec) : dist;
            if (approachDist > sweetSpot + 0.22f)
            {
                var dir = toTarget.Normalized;
                return new SimVec3(dir.x * moveSpeed, 0f, dir.y * moveSpeed);
            }

            if (dist < sweetSpot - backstepMargin && self.SkillLevel >= 30f && !self.HasAnchor)
            {
                var back = (-toTarget).Normalized;
                var backScale = isPolearm ? 0.88f : 0.75f;
                return new SimVec3(back.x * moveSpeed * backScale, 0f, back.y * moveSpeed * backScale);
            }

            return SimVec3.Zero;
        }

        private static float PredictClosingDist(ArenaFighterState self, ArenaFighterState target, float dist, float leadSec)
        {
            if (dist <= 1e-3f) return dist;
            var toSelf = (self.Pos.XZ - target.Pos.XZ) / dist;
            var closingSpeed = SimMath.Max(0f, SimVec2.Dot(target.Vel.XZ, toSelf));
            return SimMath.Max(0f, dist - closingSpeed * leadSec);
        }
    }
}
