// MeleeDuelBrain.CrowdSlots.cs — Zombie choke-opening slot reservation, rear-rank holding, and ally repulsion steering.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System.Collections.Generic;
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public static partial class MeleeDuelBrain
    {
        private static SimVec2 ResolveZombieApproachTarget(
            ArenaFighterState self,
            ArenaFighterState target,
            IReadOnlyList<ArenaFighterState> fighters,
            IReadOnlyList<ArenaWall> walls,
            out bool holdWaitingRank)
        {
            holdWaitingRank = false;
            var baseTarget = SteerAroundWalls(self.Pos.XZ, target.Pos.XZ, walls, self.Id);
            var selfToTarget = SimVec2.Distance(self.Pos.XZ, target.Pos.XZ);
            var alliesAhead = CountStandingAlliesAhead(self, target.Pos.XZ, selfToTarget, fighters);
            if (alliesAhead <= 0) return baseTarget;

            // In walled chokes, cap front-row melee slots (<= 2 per defender) and hold excess attackers a full rank back.
            var inChoke = walls != null && walls.Count > 0;
            if (inChoke && alliesAhead >= 2)
            {
                holdWaitingRank = true;
                return ComputeChokeWaitingSlot(self, target.Pos.XZ, alliesAhead);
            }

            var away = (self.Pos.XZ - target.Pos.XZ).Normalized;
            if (away.SqrMagnitude <= 1e-4f) away = new SimVec2(0f, 1f);
            var perp = new SimVec2(-away.y, away.x);
            var side = (self.Id % 2 == 0) ? 1f : -1f;
            var lateral = 0.90f + ((self.Id / 2) % 2) * 0.65f;
            var depth = 0.95f * (1 + (alliesAhead - 1) / 3);
            return baseTarget + away * depth + perp * (side * lateral);
        }

        private static SimVec2 ComputeChokeWaitingSlot(ArenaFighterState self, SimVec2 targetXZ, int alliesAhead)
        {
            var rank = 1 + (alliesAhead - 2) / 3;
            var lane = (self.Id % 5) - 2; // -2, -1, 0, +1, +2 staggered holding lanes
            var holdX = SimMath.Clamp(targetXZ.x * 0.45f + lane * 1.15f, -4.6f, 4.6f);
            var holdZ = SimMath.Max(targetXZ.y + 2.35f, 3.15f) + (rank - 1) * 1.45f + (self.Id % 3) * 0.25f;
            return new SimVec2(holdX, holdZ);
        }

        private static int CountStandingAlliesAhead(
            ArenaFighterState self,
            SimVec2 targetXZ,
            float selfDistToTarget,
            IReadOnlyList<ArenaFighterState> fighters)
        {
            var count = 0;
            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (!other.IsAlive || other.IsDown || other.Id == self.Id || other.Faction != self.Faction) continue;
                var otherToTarget = SimVec2.Distance(other.Pos.XZ, targetXZ);
                if (otherToTarget >= selfDistToTarget - 0.12f) continue;
                if (SimVec2.Distance(self.Pos.XZ, other.Pos.XZ) <= 2.80f || otherToTarget <= 2.35f) count++;
            }
            return count;
        }

        private static SimVec3 ComputeZombieMoveVel(
            ArenaFighterState self,
            SimVec2 approachTargetXZ,
            float moveSpeed,
            bool holdWaitingRank,
            IReadOnlyList<ArenaFighterState> fighters)
        {
            var toSlot = approachTargetXZ - self.Pos.XZ;
            if (holdWaitingRank && toSlot.Magnitude < 0.45f) return SimVec3.Zero;

            var steer = toSlot.Normalized;
            const float avoidRadius = 1.55f;
            var repel = SimVec2.Zero;
            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (!other.IsAlive || other.IsDown || other.Id == self.Id || other.Faction != self.Faction) continue;
                var delta = self.Pos.XZ - other.Pos.XZ;
                var d = delta.Magnitude;
                if (d >= avoidRadius || d <= 1e-4f) continue;
                repel += (delta / d) * ((avoidRadius - d) / avoidRadius);
            }

            var combined = steer + repel * 1.25f;
            var dir = combined.SqrMagnitude > 1e-4f ? combined.Normalized : steer;
            var speed = holdWaitingRank ? moveSpeed * 0.65f : moveSpeed;
            return new SimVec3(dir.x * speed, 0f, dir.y * speed);
        }
    }
}
