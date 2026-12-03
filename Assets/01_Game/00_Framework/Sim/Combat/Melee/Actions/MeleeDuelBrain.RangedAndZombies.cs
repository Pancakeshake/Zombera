// MeleeDuelBrain.RangedAndZombies.cs — Zombie AI, ranged gunners/archers/grenadiers, and spatial target queries.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Sim;
using Zombera.World.Population;

namespace Zombera.Combat.Melee.Actions
{
    public static partial class MeleeDuelBrain
    {
        private static void TickZombieAI(
            ArenaFighterState self,
            IReadOnlyList<ArenaFighterState> fighters,
            IReadOnlyList<ArenaWall> walls,
            SwingTraceSet traces,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events)
        {
            var target = FindNearestHostile(self, fighters, out var dist);
            if (target == null)
            {
                self.Vel = SimVec3.Zero;
                return;
            }

            var moveTargetXZ = ResolveZombieApproachTarget(self, target, fighters, walls, out var holdWaitingRank);
            var lookTarget = holdWaitingRank ? (target.Pos.XZ - self.Pos.XZ) : (moveTargetXZ - self.Pos.XZ);
            if (lookTarget.SqrMagnitude > 1e-4f)
            {
                self.YawDeg = SimMath.YawDegFromXZ(lookTarget.x, lookTarget.y);
            }

            if (self.Phase != MeleePhase.Ready)
            {
                self.Vel = self.Phase == MeleePhase.Release ? self.Vel * 0.85f : SimVec3.Zero;
                return;
            }

            var spec = WeaponCombatCatalog.For(self.Weapon);
            var moveSpeed = self.Weapon == CombatWeaponKind.ZombieLunge ? 2.80f : 2.55f;
            if (holdWaitingRank || dist > spec.ReachM * 0.88f)
            {
                self.Vel = ComputeZombieMoveVel(self, moveTargetXZ, moveSpeed, holdWaitingRank, fighters);
                return;
            }

            self.Vel = SimVec3.Zero;
            if (nowSec < self.NextDecisionTime) return;

            var directToTarget = target.Pos.XZ - self.Pos.XZ;
            self.YawDeg = SimMath.YawDegFromXZ(directToTarget.x, directToTarget.y);
            var clip = spec.AttackClips[rng.NextInt(spec.AttackClips.Length)];
            MeleeActionRules.StartAttack(self, clip, ResolveClipDirection(clip, traces), false, false, traces, nowSec, tick, events);
            self.NextDecisionTime = nowSec + 0.30f + rng.Range(0f, 0.22f);
        }

        private static void TickRangedAI(
            ArenaFighterState self,
            in WeaponCombatSpec spec,
            IReadOnlyList<ArenaFighterState> fighters,
            IReadOnlyList<ArenaWall> walls,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events,
            List<ArenaProjectile> projectiles,
            ref int nextProjectileId)
        {
            var target = FindNearestHostile(self, fighters, out var dist);
            if (target == null)
            {
                self.Vel = SimVec3.Zero;
                return;
            }

            var toTarget = target.Pos.XZ - self.Pos.XZ;
            self.YawDeg = SimMath.YawDegFromXZ(toTarget.x, toTarget.y);

            if (self.Phase == MeleePhase.Reloading || self.Phase == MeleePhase.Firing || self.Phase == MeleePhase.Throwing)
            {
                self.Vel = SimVec3.Zero;
                return;
            }

            UpdateRangedPositioning(self, toTarget, dist);

            if (self.Weapon == CombatWeaponKind.Grenade)
            {
                TickGrenadierAttack(self, in spec, target, fighters, nowSec, tick, rng, events, projectiles, ref nextProjectileId);
                return;
            }

            if (self.Ammo <= 0)
            {
                StartReload(self, in spec);
                return;
            }

            if (dist > spec.RangeM || nowSec < self.NextDecisionTime) return;
            if (!HasClearShot(self, target, fighters, walls)) return;

            FireRangedShot(self, in spec, target, nowSec, tick, rng, events, projectiles, ref nextProjectileId);
        }

        private static void UpdateRangedPositioning(ArenaFighterState self, SimVec2 toTarget, float dist)
        {
            if (dist < 2.8f)
            {
                var away = (-toTarget).Normalized;
                self.Vel = new SimVec3(away.x * 2.9f, 0f, away.y * 2.9f);
                return;
            }

            if (self.HasAnchor && SimVec2.Distance(self.Pos.XZ, self.AnchorPos.XZ) > 1.2f)
            {
                var back = (self.AnchorPos.XZ - self.Pos.XZ).Normalized;
                self.Vel = new SimVec3(back.x * 2.4f, 0f, back.y * 2.4f);
                return;
            }

            self.Vel = SimVec3.Zero;
        }

        private static void TickGrenadierAttack(
            ArenaFighterState self,
            in WeaponCombatSpec spec,
            ArenaFighterState fallbackTarget,
            IReadOnlyList<ArenaFighterState> fighters,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events,
            List<ArenaProjectile> projectiles,
            ref int nextProjectileId)
        {
            if (nowSec < self.NextDecisionTime) return;

            if (self.GrenadesLeft > 0 && TryFindGrenadeCluster(self, fighters, out var aimPos))
            {
                LaunchGrenade(self, in spec, aimPos, nowSec, tick, events, projectiles, ref nextProjectileId);
                return;
            }

            var pistol = WeaponCombatCatalog.For(CombatWeaponKind.Pistol);
            if (SimVec3.DistanceXZ(self.Pos, fallbackTarget.Pos) <= pistol.RangeM)
            {
                FireRangedShot(self, in pistol, fallbackTarget, nowSec, tick, rng, events, projectiles, ref nextProjectileId);
            }
        }

        private static void LaunchGrenade(
            ArenaFighterState self,
            in WeaponCombatSpec spec,
            SimVec3 aimPos,
            float nowSec,
            long tick,
            List<CombatTraceEvent> events,
            List<ArenaProjectile> projectiles,
            ref int nextProjectileId)
        {
            self.GrenadesLeft--;
            var toAim = aimPos.XZ - self.Pos.XZ;
            self.YawDeg = SimMath.YawDegFromXZ(toAim.x, toAim.y);
            var horizDist = SimMath.Max(2.0f, toAim.Magnitude);
            var flightTime = SimMath.Clamp(horizDist / spec.ProjectileSpeed, 0.55f, 1.15f);
            var dirXZ = toAim.Normalized;
            var launchOrigin = self.Pos + new SimVec3(0f, 1.45f, 0f);
            var vel = new SimVec3(dirXZ.x * (horizDist / flightTime), 4.9f * flightTime, dirXZ.y * (horizDist / flightTime));

            projectiles.Add(new ArenaProjectile
            {
                Id = nextProjectileId++,
                OwnerId = self.Id,
                OwnerFaction = self.Faction,
                WeaponKind = CombatWeaponKind.Grenade,
                Pos = launchOrigin,
                PrevPos = launchOrigin,
                Vel = vel,
                Damage = spec.Damage,
                BlastRadius = spec.BlastRadius,
                FuseTimer = flightTime,
                LifeRemaining = flightTime + 0.5f,
                IsGrenade = true,
                Alive = true
            });

            self.Phase = MeleePhase.Throwing;
            self.PhaseTimer = 0f;
            self.PhaseDuration = 0.65f;
            self.ActiveClip = "KI_Grenade_Throw";
            self.ClipDuration = 0.80f;
            self.ClipNormTime = 0f;
            self.NextDecisionTime = nowSec + spec.FireIntervalSec;
            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.ProjectileFired, self.Id, -1,
                BodyZone.None, SwingDirection.Overhead, spec.Damage, launchOrigin, 0f, "KI_Grenade_Throw", 0.45f));
        }

        private static void StartReload(ArenaFighterState self, in WeaponCombatSpec spec)
        {
            self.Phase = MeleePhase.Reloading;
            self.PhaseTimer = 0f;
            self.PhaseDuration = spec.ReloadSec;
            self.ActiveClip = string.IsNullOrEmpty(spec.ReloadClip) ? spec.IdleClip : spec.ReloadClip;
            self.ClipDuration = spec.ReloadSec;
            self.ClipNormTime = 0f;
        }

        private static void FireRangedShot(
            ArenaFighterState self,
            in WeaponCombatSpec spec,
            ArenaFighterState target,
            float nowSec,
            long tick,
            DeterministicRng rng,
            List<CombatTraceEvent> events,
            List<ArenaProjectile> projectiles,
            ref int nextProjectileId)
        {
            if (self.Ammo > 0) self.Ammo--;

            var eased = SkillProgressionCurve.Eased(self.SkillLevel);
            var muzzle = self.Pos + new SimVec3(0f, 1.38f, 0f);
            var aimPt = target.Pos + new SimVec3(0f, 1.22f, 0f);
            var dir = (aimPt - muzzle).Normalized;
            var spread = SimMath.Lerp(0.06f, 0.01f, eased);
            dir = (dir + new SimVec3(rng.Range(-spread, spread), rng.Range(-spread * 0.5f, spread * 0.5f), rng.Range(-spread, spread))).Normalized;

            projectiles.Add(new ArenaProjectile
            {
                Id = nextProjectileId++,
                OwnerId = self.Id,
                OwnerFaction = self.Faction,
                WeaponKind = spec.Kind,
                Pos = muzzle,
                PrevPos = muzzle,
                Vel = dir * spec.ProjectileSpeed,
                Damage = spec.Damage * SimMath.Lerp(0.85f, 1.25f, eased),
                BlastRadius = 0f,
                FuseTimer = 0f,
                LifeRemaining = 1.6f,
                IsGrenade = false,
                Alive = true
            });

            self.Phase = MeleePhase.Firing;
            self.PhaseTimer = 0f;
            self.PhaseDuration = SimMath.Min(0.22f, spec.FireIntervalSec * 0.65f);
            self.ActiveClip = spec.AttackClips[0];
            self.ClipDuration = self.PhaseDuration;
            self.ClipNormTime = 0f;
            self.NextDecisionTime = nowSec + spec.FireIntervalSec;
            events.Add(new CombatTraceEvent(
                tick, nowSec, CombatEventKind.ProjectileFired, self.Id, target.Id,
                BodyZone.None, SwingDirection.Thrust, spec.Damage, muzzle, 0f, self.ActiveClip, 0.25f));
        }

        public static int CurrentMeleeTargetId(ArenaFighterState self, IReadOnlyList<ArenaFighterState> fighters) =>
            self.HasFormationSlot ? self.EngagedTargetId : PickPriorityMeleeTarget(self, fighters, out _, out _, out _)?.Id ?? -1;

        private static ArenaFighterState PickPriorityMeleeTarget(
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

                var score = other.Phase == MeleePhase.Grabbing ? d * 0.25f : d;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestDist = d;
                    best = other;
                }
            }

            packCenterXZ = nearbyThreats > 0
                ? new SimVec2(sumX / nearbyThreats, sumZ / nearbyThreats)
                : (best != null ? best.Pos.XZ : self.Pos.XZ);
            return best;
        }

        private static ArenaFighterState FindNearestHostile(
            ArenaFighterState self,
            IReadOnlyList<ArenaFighterState> fighters,
            out float bestDist)
        {
            ArenaFighterState best = null;
            bestDist = float.MaxValue;
            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (!other.IsAlive || other.Faction == self.Faction) continue;
                var d = SimVec3.DistanceXZ(self.Pos, other.Pos);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = other;
                }
            }
            return best;
        }

        private static ArenaFighterState FindMostUrgentAttacker(
            ArenaFighterState self,
            IReadOnlyList<ArenaFighterState> fighters,
            out float soonestTimeToHit,
            out int attackingCount)
        {
            ArenaFighterState urgent = null;
            soonestTimeToHit = float.MaxValue;
            attackingCount = 0;

            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (!other.IsAlive || other.Faction == self.Faction) continue;
                if (other.Phase != MeleePhase.Windup && other.Phase != MeleePhase.Release) continue;

                var otherSpec = WeaponCombatCatalog.For(other.Weapon);
                if (SimVec3.DistanceXZ(self.Pos, other.Pos) > otherSpec.ReachM + 0.65f) continue;

                attackingCount++;
                var tHit = other.Phase == MeleePhase.Release ? 0.02f : SimMath.Max(0.02f, other.PhaseDuration - other.PhaseTimer);
                if (tHit < soonestTimeToHit)
                {
                    soonestTimeToHit = tHit;
                    urgent = other;
                }
            }
            return urgent;
        }

        private static bool HasAllyInArc(
            ArenaFighterState self,
            IReadOnlyList<ArenaFighterState> fighters,
            float range,
            float centerLineHalfWidth,
            out bool allyDeadAhead)
        {
            allyDeadAhead = false;
            var anyInArc = false;
            var fwd = SimMath.ForwardXZFromYawDeg(self.YawDeg);

            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (!other.IsAlive || other.Id == self.Id || other.Faction != self.Faction) continue;

                var delta = other.Pos.XZ - self.Pos.XZ;
                var along = SimVec2.Dot(delta, fwd);
                if (along <= 0.1f || along > range) continue;

                var lateral = SimMath.Abs(delta.x * fwd.y - delta.y * fwd.x);
                if (lateral <= centerLineHalfWidth) allyDeadAhead = true;
                if (lateral <= 1.05f) anyInArc = true;
            }
            return anyInArc;
        }

        private static bool HasClearShot(
            ArenaFighterState self,
            ArenaFighterState target,
            IReadOnlyList<ArenaFighterState> fighters,
            IReadOnlyList<ArenaWall> walls)
        {
            var p0 = self.Pos + new SimVec3(0f, 1.38f, 0f);
            var p1 = target.Pos + new SimVec3(0f, 1.25f, 0f);
            for (var i = 0; i < walls.Count; i++)
            {
                if (BodyZoneContact.TestSegmentAgainstWall(p0, p1, walls[i], out _)) return false;
            }

            for (var i = 0; i < fighters.Count; i++)
            {
                var ally = fighters[i];
                if (!ally.IsAlive || ally.Id == self.Id || ally.Faction != self.Faction) continue;
                if (BodyZoneContact.TestProjectileSegment(p0, p1, ally.Pos, ally.IsDown, ally.YawDeg, 0.05f).Hit) return false;
            }
            return true;
        }

        private static bool TryFindGrenadeCluster(
            ArenaFighterState self,
            IReadOnlyList<ArenaFighterState> fighters,
            out SimVec3 bestPos)
        {
            bestPos = SimVec3.Zero;
            var bestCount = 0;
            for (var i = 0; i < fighters.Count; i++)
            {
                var cand = fighters[i];
                if (!cand.IsAlive || cand.Faction == self.Faction) continue;
                var dSelf = SimVec3.DistanceXZ(self.Pos, cand.Pos);
                if (dSelf < 4.0f || dSelf > 12.5f) continue;
                if (IsAnyAllyNear(self.Faction, cand.Pos, fighters, 3.3f)) continue;

                var count = CountHostilesNear(self.Faction, cand.Pos, fighters, 3.2f);
                if (count > bestCount)
                {
                    bestCount = count;
                    bestPos = cand.Pos;
                }
            }
            return bestCount >= 3;
        }

        private static bool IsAnyAllyNear(CombatFaction faction, SimVec3 center, IReadOnlyList<ArenaFighterState> fighters, float radius)
        {
            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (other.IsAlive && other.Faction == faction && SimVec3.DistanceXZ(other.Pos, center) <= radius) return true;
            }
            return false;
        }

        private static int CountHostilesNear(CombatFaction myFaction, SimVec3 center, IReadOnlyList<ArenaFighterState> fighters, float radius)
        {
            var count = 0;
            for (var i = 0; i < fighters.Count; i++)
            {
                var other = fighters[i];
                if (other.IsAlive && other.Faction != myFaction && SimVec3.DistanceXZ(other.Pos, center) <= radius) count++;
            }
            return count;
        }

        private static SimVec2 SteerAroundWalls(SimVec2 from, SimVec2 to, IReadOnlyList<ArenaWall> walls, int fighterId = 0)
        {
            if (walls == null || walls.Count == 0) return to;

            var p0 = new SimVec3(from.x, 1.0f, from.y);
            var p1 = new SimVec3(to.x, 1.0f, to.y);
            for (var i = 0; i < walls.Count; i++)
            {
                if (BodyZoneContact.TestSegmentAgainstWall(p0, p1, walls[i], out _))
                {
                    var laneX = fighterId > 0 ? ((fighterId % 5) - 2) * 0.42f : 0f;
                    return new SimVec2(laneX, SimMath.Lerp(from.y, to.y, 0.45f));
                }
            }
            return to;
        }

        private static string FindClipByDirection(string[] clips, SwingTraceSet traces, SwingDirection preferred, SwingDirection fallback)
        {
            string secondBest = null;
            for (var i = 0; i < clips.Length; i++)
            {
                var d = ResolveClipDirection(clips[i], traces);
                if (d == preferred) return clips[i];
                if (d == fallback && secondBest == null) secondBest = clips[i];
            }
            return secondBest;
        }

        private static SwingDirection ResolveClipDirection(string clipName, SwingTraceSet traces)
        {
            if (traces != null && traces.TryGet(clipName, out var clip) && clip.Direction != SwingDirection.None)
            {
                return clip.Direction;
            }
            return SwingDirection.Right;
        }
    }
}
