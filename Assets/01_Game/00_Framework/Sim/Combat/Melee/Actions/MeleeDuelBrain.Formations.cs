// MeleeDuelBrain.Formations.cs — Formation hold, second-rank polearm reach, target distribution, ally peel, and flanking.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System.Collections.Generic;
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public static partial class MeleeDuelBrain
    {
        private static ArenaFighterState PickFormationTarget(
            ArenaFighterState self,
            IReadOnlyList<ArenaFighterState> fighters,
            out float bestDist,
            out int nearbyThreats,
            out SimVec2 packCenterXZ)
        {
            ArenaFighterState best = null;
            var bestScore = float.MaxValue;
            bestDist = float.MaxValue;
            nearbyThreats = 0;
            var sumX = 0f;
            var sumZ = 0f;
            var anchor = new SimVec2(self.FormationAnchorX, self.FormationAnchorZ);
            var faceFwd = new SimVec2(SimMath.Sin(self.FormationFacingRad), SimMath.Cos(self.FormationFacingRad));

            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (!other.IsAlive || other.Faction == self.Faction) continue;

                var d = SimVec3.DistanceXZ(self.Pos, other.Pos);
                if (d <= 2.3f)
                {
                    nearbyThreats++;
                    sumX += other.Pos.x;
                    sumZ += other.Pos.z;
                }

                var score = ScoreFormationHostile(self, other, d, anchor, faceFwd, fighters);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestDist = d;
                    best = other;
                }
            }

            self.EngagedTargetId = best != null ? best.Id : -1;
            UpdateFormationTacticalMode(self, best, bestDist, fighters);
            packCenterXZ = nearbyThreats > 0
                ? new SimVec2(sumX / nearbyThreats, sumZ / nearbyThreats)
                : (best != null ? best.Pos.XZ : self.Pos.XZ);
            return best;
        }

        private static void UpdateFormationTacticalMode(
            ArenaFighterState self,
            ArenaFighterState target,
            float targetDist,
            IReadOnlyList<ArenaFighterState> fighters)
        {
            if (!self.HasFormationSlot)
            {
                self.IsFlanking = false;
                self.FormationTacticalMode = FormationTacticalMode.None;
                return;
            }

            if (target == null)
            {
                self.IsFlanking = false;
                self.FormationTacticalMode = FormationTacticalMode.HoldSlot;
                return;
            }

            if (self.FormationRole == FormationRole.WedgeWing)
            {
                var alliesOnTarget = CountAlliesEngaging(self, target.Id, fighters);
                if (alliesOnTarget > 0)
                {
                    self.IsFlanking = true;
                    self.FormationTacticalMode = FormationTacticalMode.Flanking;
                    return;
                }

                self.IsFlanking = false;
                self.FormationTacticalMode = targetDist > 2.25f
                    ? FormationTacticalMode.Pursuing
                    : FormationTacticalMode.AdvanceSlot;
                return;
            }

            if (self.FormationMaxDriftM > 1.20f)
            {
                var livingHostiles = CountLivingHostiles(self.Faction, fighters);
                var alliesOnTarget = CountAlliesEngaging(self, target.Id, fighters);
                if (livingHostiles <= 2 && alliesOnTarget > 0)
                {
                    self.IsFlanking = true;
                    self.FormationTacticalMode = FormationTacticalMode.Flanking;
                    return;
                }

                self.IsFlanking = false;
                self.FormationTacticalMode = (livingHostiles <= 2 && targetDist > 1.95f)
                    ? FormationTacticalMode.Pursuing
                    : FormationTacticalMode.AdvanceSlot;
                return;
            }

            self.IsFlanking = false;
            self.FormationTacticalMode = FormationTacticalMode.HoldSlot;
        }

        private static float ScoreFormationHostile(
            ArenaFighterState self,
            ArenaFighterState hostile,
            float dist,
            SimVec2 anchor,
            SimVec2 faceFwd,
            IReadOnlyList<ArenaFighterState> fighters)
        {
            var score = hostile.Phase == MeleePhase.Grabbing ? dist * 0.25f : dist;
            var anchorDist = (hostile.Pos.XZ - anchor).Magnitude;

            if (self.FormationRole == FormationRole.FrontLine ||
                self.FormationRole == FormationRole.SecondRank ||
                self.FormationRole == FormationRole.CircleFlank)
            {
                score = dist * 0.55f + anchorDist * 0.55f;
                var toHostile = hostile.Pos.XZ - anchor;
                var closeBypassM = self.FormationRole == FormationRole.SecondRank ? 2.40f : 1.90f;
                // Only apply sector preference to distant threats; always engage hostiles already inside melee reach.
                if (dist > closeBypassM && toHostile.SqrMagnitude > 1e-4f)
                {
                    var sectorDot = SimVec2.Dot(toHostile.Normalized, faceFwd);
                    if (sectorDot < 0.10f) score += 2.8f;
                }
            }

            if (IsThreateningStaggeredAlly(self, hostile, fighters))
            {
                score *= 0.48f;
            }

            // Distribute melee engagement slots across living enemies; second-rank polearms intentionally double-team front pins.
            if (self.FormationRole != FormationRole.SecondRank)
            {
                var alliesOnTarget = CountAlliesEngaging(self, hostile.Id, fighters);
                if (alliesOnTarget > 0)
                {
                    score += alliesOnTarget * (self.FormationRole == FormationRole.WedgeWing ? 1.15f : 1.40f);
                }
            }

            return score;
        }

        private static bool IsThreateningStaggeredAlly(
            ArenaFighterState self,
            ArenaFighterState hostile,
            IReadOnlyList<ArenaFighterState> fighters)
        {
            for (var i = 0; i < fighters.Count; i++)
            {
                var ally = fighters[i];
                if (!ally.IsAlive || ally.Id == self.Id || ally.Faction != self.Faction) continue;
                var vulnerable = ally.Phase == MeleePhase.StaggerLight || ally.Phase == MeleePhase.StaggerHeavy ||
                                 ally.Phase == MeleePhase.GuardBroken || ally.Phase == MeleePhase.Grabbed;
                if (!vulnerable) continue;
                if (SimVec3.DistanceXZ(ally.Pos, hostile.Pos) <= 2.15f) return true;
            }
            return false;
        }

        private static int CountAlliesEngaging(
            ArenaFighterState self,
            int targetId,
            IReadOnlyList<ArenaFighterState> fighters)
        {
            var count = 0;
            for (var i = 0; i < fighters.Count; i++)
            {
                var ally = fighters[i];
                if (!ally.IsAlive || ally.Id == self.Id || ally.Faction != self.Faction) continue;
                if (ally.EngagedTargetId == targetId) count++;
            }
            return count;
        }

        private static SimVec3 ComputeFormationFootworkVel(
            ArenaFighterState self,
            ArenaFighterState target,
            in WeaponCombatSpec spec,
            SwingTraceSet traces,
            IReadOnlyList<ArenaFighterState> fighters,
            float eased,
            float late,
            IReadOnlyList<ArenaWall> walls)
        {
            var moveSpeed = 2.40f + 0.70f * eased + 0.90f * late;
            var anchor = new SimVec2(self.FormationAnchorX, self.FormationAnchorZ);
            var faceFwd = new SimVec2(SimMath.Sin(self.FormationFacingRad), SimMath.Cos(self.FormationFacingRad));
            var maxDrift = self.FormationMaxDriftM > 0.2f ? self.FormationMaxDriftM : 1.20f;

            if (self.FormationRole == FormationRole.SecondRank && self.Weapon == CombatWeaponKind.Polearm)
            {
                return ComputeSecondRankPolearmVel(self, target, anchor, faceFwd, maxDrift, moveSpeed);
            }

            if (self.FormationRole == FormationRole.FrontLine || self.FormationRole == FormationRole.CircleFlank)
            {
                var braceAnchor = ResolveBraceAnchor(self, anchor, faceFwd, maxDrift, fighters);
                return ComputeAnchoredRankVel(self, target, in spec, traces, anchor, braceAnchor, maxDrift, moveSpeed, fighters);
            }

            return ComputeWedgeFlankVel(self, target, in spec, traces, fighters, moveSpeed, walls);
        }

        private static SimVec2 ResolveBraceAnchor(
            ArenaFighterState self,
            SimVec2 anchor,
            SimVec2 faceFwd,
            float maxDrift,
            IReadOnlyList<ArenaFighterState> fighters)
        {
            if (self.FormationRole == FormationRole.CircleFlank)
            {
                // Tighten the 360 perimeter ring inward (~0.48m) so adjacent survivors brace shoulder-to-shoulder
                // and seal the interior against zombies slipping behind their backs.
                return anchor - faceFwd * 0.48f;
            }

            if (self.FormationRole == FormationRole.FrontLine && maxDrift > 0.65f && maxDrift <= 1.50f)
            {
                var sumX = 0f;
                var sumZ = 0f;
                var count = 0;
                for (var i = 0; i < fighters.Count; i++)
                {
                    var ally = fighters[i];
                    if (!ally.IsAlive || ally.Faction != self.Faction || ally.FormationRole != FormationRole.FrontLine) continue;
                    sumX += ally.FormationAnchorX;
                    sumZ += ally.FormationAnchorZ;
                    count++;
                }

                if (count >= 2)
                {
                    var center = new SimVec2(sumX / count, sumZ / count);
                    var lateral = new SimVec2(faceFwd.y, -faceFwd.x);
                    var latFromCenter = SimVec2.Dot(anchor - center, lateral);
                    var pullIn = SimMath.Clamp(latFromCenter * 0.28f, -0.44f, 0.44f);
                    return anchor - lateral * pullIn;
                }
            }

            return anchor;
        }

        private static SimVec3 ComputeSecondRankPolearmVel(
            ArenaFighterState self,
            ArenaFighterState target,
            SimVec2 anchor,
            SimVec2 faceFwd,
            float maxDrift,
            float moveSpeed)
        {
            var tightRank = maxDrift <= 0.65f;
            var maxFwd = tightRank ? SimMath.Min(0.24f, maxDrift * 0.55f) : SimMath.Min(0.65f, maxDrift * 0.65f);
            var maxBack = tightRank ? 0.16f : 0.45f;
            var maxLat = tightRank ? 0.14f : 0.35f;
            var targetDistFromAnchor = (target.Pos.XZ - anchor).Magnitude;
            var desiredPos = anchor;
            if (targetDistFromAnchor <= 3.60f)
            {
                // Step cleanly into the inter-shield lane so KI_Pole_Attack_1 reaches enemies pinned at the shield wall.
                var forwardStep = SimMath.Clamp(targetDistFromAnchor - 1.72f, -maxBack, maxFwd);
                var lateral = new SimVec2(faceFwd.y, -faceFwd.x);
                var latOffset = SimMath.Clamp(SimVec2.Dot(target.Pos.XZ - anchor, lateral), -maxLat, maxLat);
                desiredPos = anchor + faceFwd * forwardStep + lateral * latOffset;
            }

            var toDesired = desiredPos - self.Pos.XZ;
            var d = toDesired.Magnitude;
            var deadzone = tightRank ? 0.05f : 0.14f;
            if (d <= deadzone) return SimVec3.Zero;
            var dir = toDesired / d;
            var scale = tightRank ? (d < 0.18f ? 0.72f : 1.05f) : (d < 0.45f ? 0.65f : 0.92f);
            return new SimVec3(dir.x * moveSpeed * scale, 0f, dir.y * moveSpeed * scale);
        }

        private static SimVec3 ComputeAnchoredRankVel(
            ArenaFighterState self,
            ArenaFighterState target,
            in WeaponCombatSpec spec,
            SwingTraceSet traces,
            SimVec2 anchor,
            SimVec2 braceAnchor,
            float maxDrift,
            float moveSpeed,
            IReadOnlyList<ArenaFighterState> fighters)
        {
            var toTarget = target.Pos.XZ - self.Pos.XZ;
            var dist = toTarget.Magnitude;
            var anchorToTarget = target.Pos.XZ - braceAnchor;
            var targetFromAnchor = anchorToTarget.Magnitude;
            var effectiveReach = ResolveEffectiveReach(in spec, traces);
            var isPolearm = self.Weapon == CombatWeaponKind.Polearm;
            var sweetSpot = spec.IsHeavy
                ? effectiveReach * 0.94f
                : (isPolearm ? 1.66f : effectiveReach * 0.78f);
            var backMargin = spec.IsHeavy ? 0.16f : (isPolearm ? 0.18f : 0.36f);
            var livingHostiles = CountLivingHostiles(self.Faction, fighters);

            var tightPhalanx = self.FormationRole == FormationRole.FrontLine && maxDrift <= 0.65f;
            var holdDeadzone = tightPhalanx ? 0.05f : 0.14f;

            // Hold the locked brace position while enemies are still closing from beyond the rank perimeter.
            if (livingHostiles > 2 && targetFromAnchor > maxDrift + sweetSpot + (tightPhalanx ? 0.25f : 0.55f))
            {
                var toBrace = braceAnchor - self.Pos.XZ;
                var drift = toBrace.Magnitude;
                if (drift <= holdDeadzone) return SimVec3.Zero;
                var backDir = toBrace / drift;
                var recoverScale = tightPhalanx ? 1.05f : 0.85f;
                return new SimVec3(backDir.x * moveSpeed * recoverScale, 0f, backDir.y * moveSpeed * recoverScale);
            }

            // Engage within the anchor tether at true distal weapon sweet-spot without breaking rank.
            var engagePos = targetFromAnchor > 1e-3f
                ? target.Pos.XZ - (anchorToTarget / targetFromAnchor) * sweetSpot
                : braceAnchor;
            if (self.FormationRole == FormationRole.CircleFlank && livingHostiles > 3)
            {
                // Keep circle fighters near their braced ring segment while surrounded so interior stays sealed.
                engagePos = braceAnchor + (engagePos - braceAnchor) * 0.55f;
            }

            var offsetFromAnchor = engagePos - anchor;
            var offsetMag = offsetFromAnchor.Magnitude;
            var clampDrift = tightPhalanx
                ? (livingHostiles <= 2 ? maxDrift + 0.45f : SimMath.Min(0.24f, maxDrift * 0.56f))
                : (livingHostiles <= 2 ? maxDrift + 0.90f : SimMath.Max(0.45f, maxDrift * 0.88f));
            if (offsetMag > clampDrift)
            {
                engagePos = anchor + (offsetFromAnchor / offsetMag) * clampDrift;
            }

            var toEngage = engagePos - self.Pos.XZ;
            var engageDist = toEngage.Magnitude;
            var curAnchorDrift = (self.Pos.XZ - anchor).Magnitude;
            var inSweetBand = dist <= sweetSpot + 0.12f && dist >= sweetSpot - backMargin;
            if (engageDist <= holdDeadzone || (inSweetBand && curAnchorDrift <= clampDrift))
            {
                return SimVec3.Zero;
            }

            var stepDir = toEngage / engageDist;
            var stepScale = (tightPhalanx && curAnchorDrift > clampDrift) ? 1.08f : 0.90f;
            return new SimVec3(stepDir.x * moveSpeed * stepScale, 0f, stepDir.y * moveSpeed * stepScale);
        }

        private static int CountLivingHostiles(CombatFaction myFaction, IReadOnlyList<ArenaFighterState> fighters)
        {
            var count = 0;
            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (other.IsAlive && other.Faction != myFaction) count++;
            }
            return count;
        }

        private static SimVec3 ComputeWedgeFlankVel(
            ArenaFighterState self,
            ArenaFighterState target,
            in WeaponCombatSpec spec,
            SwingTraceSet traces,
            IReadOnlyList<ArenaFighterState> fighters,
            float moveSpeed,
            IReadOnlyList<ArenaWall> walls)
        {
            var effectiveReach = ResolveEffectiveReach(in spec, traces);
            var sweetSpot = spec.IsHeavy
                ? effectiveReach * 0.94f
                : (self.Weapon == CombatWeaponKind.Polearm ? 1.66f : effectiveReach * 0.76f);

            // When an ally already engages this enemy from the front, circle to their flank (> 60 deg outside block arc).
            var alliesOnTarget = CountAlliesEngaging(self, target.Id, fighters);
            var goalXZ = target.Pos.XZ;
            if (alliesOnTarget > 0)
            {
                var targetFwd = SimMath.ForwardXZFromYawDeg(target.YawDeg);
                var targetRight = new SimVec2(targetFwd.y, -targetFwd.x);
                var sideSign = (self.Id % 2 == 0) ? 1f : -1f;
                var flankDir = (targetRight * sideSign - targetFwd * 0.45f).Normalized;
                goalXZ = target.Pos.XZ + flankDir * sweetSpot;
            }

            var steered = SteerAroundWalls(self.Pos.XZ, goalXZ, walls);
            var toGoal = steered - self.Pos.XZ;
            var goalDist = toGoal.Magnitude;
            var targetDist = SimVec3.DistanceXZ(self.Pos, target.Pos);
            if (alliesOnTarget == 0 && targetDist <= sweetSpot + 0.16f)
            {
                if (self.Weapon == CombatWeaponKind.Polearm && targetDist < 1.48f)
                {
                    var back = (self.Pos.XZ - target.Pos.XZ).Normalized;
                    return new SimVec3(back.x * moveSpeed * 0.85f, 0f, back.y * moveSpeed * 0.85f);
                }
                return SimVec3.Zero;
            }

            if (goalDist <= 0.18f) return SimVec3.Zero;
            var dir = toGoal / goalDist;
            return new SimVec3(dir.x * moveSpeed, 0f, dir.y * moveSpeed);
        }

        private static bool ShouldBypassAllyArcCheck(ArenaFighterState self)
        {
            return self.HasFormationSlot &&
                   self.FormationRole == FormationRole.SecondRank &&
                   self.Weapon == CombatWeaponKind.Polearm;
        }

        private static bool IsFormationHoldRole(ArenaFighterState self)
        {
            return self.HasFormationSlot &&
                   (self.FormationRole == FormationRole.FrontLine ||
                    self.FormationRole == FormationRole.SecondRank ||
                    self.FormationRole == FormationRole.CircleFlank);
        }

        private static bool HasSupportingFormationAlly(ArenaFighterState self, IReadOnlyList<ArenaFighterState> fighters)
        {
            if (!IsFormationHoldRole(self)) return false;
            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (!other.IsAlive || other.Id == self.Id || other.Faction != self.Faction || !other.HasFormationSlot) continue;
                if (SimVec3.DistanceXZ(self.Pos, other.Pos) <= 2.45f) return true;
            }
            return false;
        }
    }
}
