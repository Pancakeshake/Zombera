// Equipment-specific guard, close-range responses and footwork for mobile human melee duelists.
using System.Collections.Generic;
using Zombera.Sim;
using Zombera.World.Population;

namespace Zombera.Combat.Melee.Actions
{
    public static partial class MeleeDuelBrain
    {
        private const float KickRange = 1.27f;
        private const float BashRange = 1.17f;
        // The starting tick integrates a full step before the dodge timer first advances.
        private const float DodgeTravel = MeleeActionRules.DodgeSpeed * (MeleeActionRules.DodgeDuration + CombatArenaSim.FixedDt);
        private const float BodyClearance = 0.34f;

        private static bool UsesDuelSpacing(ArenaFighterState self, ArenaFighterState target, int nearbyThreats) =>
            !self.HasFormationSlot && !self.HasAnchor && nearbyThreats <= 1 && target.Faction != CombatFaction.Zombie &&
            !WeaponCombatCatalog.For(target.Weapon).IsRanged &&
            (self.Weapon == CombatWeaponKind.Polearm || self.Weapon == CombatWeaponKind.SwordAndShield);

        private static bool TrySpacingResponse(ArenaFighterState self, ArenaFighterState target, float dist,
            in WeaponCombatSpec spec, IReadOnlyList<ArenaWall> walls, SwingTraceSet traces,
            float eased, float late, float now, long tick, DeterministicRng rng, List<CombatTraceEvent> events)
        {
            if (target.IsDown) return false;
            var incoming = target.Phase == MeleePhase.Windup || target.Phase == MeleePhase.Release;
            var remaining = target.Phase == MeleePhase.Release ? 0f : target.PhaseDuration - target.PhaseTimer;
            if (!spec.HasShield && TryPoleEscape(self, target, dist, incoming, remaining, walls, traces, now, tick, events))
                return true;
            if (incoming && dist <= WeaponCombatCatalog.For(target.Weapon).ReachM + 0.4f)
            {
                if (self.IsBlocking) return true;
                if (!HasReadWindup(spec.HasShield, target, eased)) return false;
                return TryRaiseGuardOrParry(self, in spec, target, remaining, 1, eased, late, now, rng, spec.HasShield);
            }
            if (!spec.HasShield || dist > BashRange || now < self.ShoveCooldownUntil || self.Stamina < 14f)
                return false;
            if (target.IsIncapacitated || target.Phase == MeleePhase.Dodge) return false;
            StartSpacingShove(self, "KI_Shield_Bash_1", traces, now, tick, events);
            return true;
        }

        private static bool HasReadWindup(bool shield, ArenaFighterState target, float eased)
        {
            if (target.Phase != MeleePhase.Windup) return true;
            // A shield can already cover an extended pole as its attack begins.
            if (shield && target.Weapon == CombatWeaponKind.Polearm && !target.IsShove) return true;
            return target.PhaseTimer >= SimMath.Lerp(0.20f, 0.12f, eased);
        }

        private static bool TryPoleEscape(ArenaFighterState self, ArenaFighterState target, float dist, bool incoming,
            float remaining, IReadOnlyList<ArenaWall> walls, SwingTraceSet traces, float now, long tick,
            List<CombatTraceEvent> events)
        {
            if (now < self.RetreatAfterKickUntil && TryDodgeAway(self, target, walls, now, tick, events))
            {
                self.RetreatAfterKickUntil = 0f;
                return true;
            }
            if (dist > KickRange) return false;
            var opening = !incoming || remaining > 0.14f;
            if (opening && now >= self.ShoveCooldownUntil && self.Stamina >= 14f && !target.IsBlocking && target.Phase != MeleePhase.Dodge)
            {
                StartSpacingShove(self, "UAL_Kick", traces, now, tick, events);
                return true;
            }
            if (!incoming || remaining > 0.18f || !TryDodgeAway(self, target, walls, now, tick, events)) return false;
            self.DodgeCooldownUntil = now + 2.15f;
            return true;
        }

        private static bool ShouldWaitForKick(ArenaFighterState self, ArenaFighterState target, float dist, float now) =>
            !target.IsBlocking && !target.IsIncapacitated && self.Stamina >= 14f && self.ShoveCooldownUntil <= now + 0.35f &&
            PredictClosingDist(self, target, dist, 0.22f) <= KickRange;

        private static void StartSpacingShove(ArenaFighterState self, string clip, SwingTraceSet traces,
            float now, long tick, List<CombatTraceEvent> events)
        {
            self.ShoveCooldownUntil = now + 2.3f;
            self.Vel = SimVec3.Zero;
            MeleeActionRules.StartAttack(self, clip, ResolveClipDirection(clip, traces), false, true, traces, now, tick, events);
        }

        private static void TryShieldLight(ArenaFighterState self, ArenaFighterState target, float dist,
            IReadOnlyList<ArenaFighterState> fighters, SwingTraceSet traces, float now, long tick,
            DeterministicRng rng, List<CombatTraceEvent> events)
        {
            if (dist > 1.18f || self.Stamina < 8f || target.IsDown || target.Phase == MeleePhase.Dodge) return;
            if (IsRecoilingFromContact(target)) return;
            HasAllyInArc(self, fighters, dist, 0.40f, out var allyAhead);
            if (allyAhead) return;
            var clip = dist > 1.12f ? "KI_1H_Slash_R2" : (rng.Chance(0.5f) ? "KI_1H_Slash_R1" : "KI_1H_Slash_R3");
            MeleeActionRules.StartAttack(self, clip, ResolveClipDirection(clip, traces), false, false, traces, now, tick, events);
        }

        private static SimVec3 ComputeDuelSpacingVel(ArenaFighterState self, ArenaFighterState target,
            in WeaponCombatSpec spec, SwingTraceSet traces, float eased, float late, IReadOnlyList<ArenaWall> walls)
        {
            var offset = target.Pos.XZ - self.Pos.XZ;
            var dist = offset.Magnitude;
            if (dist < 0.001f) return SimVec3.Zero;
            var preferred = spec.HasShield ? 1.02f : ResolveEffectiveReach(in spec, traces);
            var speed = 2.4f + 0.7f * eased + 0.9f * late;
            if (dist < preferred - 0.12f)
            {
                var back = ChooseRetreat(self, -offset / dist, walls, 0.5f);
                return new SimVec3(back.x, 0f, back.y) * (speed * 0.56f);
            }
            // Hold position through initial knockback before deciding whether to close again.
            if (spec.HasShield && IsRecoilingFromContact(target)) return SimVec3.Zero;
            var lookahead = spec.HasShield ? 0f : 0.22f;
            if (PredictClosingDist(self, target, dist, lookahead) <= preferred + 0.10f) return SimVec3.Zero;
            var toward = (SteerAroundWalls(self.Pos.XZ, target.Pos.XZ, walls, self.Id) - self.Pos.XZ).Normalized;
            return new SimVec3(toward.x, 0f, toward.y) * speed;
        }

        private static bool IsRecoilingFromContact(ArenaFighterState target) =>
            target.Phase is (MeleePhase.StaggerLight or MeleePhase.StaggerHeavy) && target.PhaseTimer < 0.34f;

        private static bool TryDodgeAway(ArenaFighterState self, ArenaFighterState target, IReadOnlyList<ArenaWall> walls,
            float now, long tick, List<CombatTraceEvent> events)
        {
            if (now < self.DodgeCooldownUntil || self.Stamina < MeleeDefenseRules.DodgeStaminaCost(self.Agility)) return false;
            var away = (self.Pos.XZ - target.Pos.XZ).Normalized;
            var dir = ChooseRetreat(self, away, walls, DodgeTravel);
            if (dir.SqrMagnitude < 0.01f) return false;
            MeleeActionRules.StartDodge(self, dir, now, tick, events);
            self.Vel = new SimVec3(dir.x, 0f, dir.y) * MeleeActionRules.DodgeSpeed;
            return true;
        }

        private static SimVec2 ChooseRetreat(ArenaFighterState self, SimVec2 away, IReadOnlyList<ArenaWall> walls, float travel)
        {
            if (HasRetreatLane(self.Pos, away, walls, travel)) return away;
            var side = new SimVec2(-away.y, away.x) * (self.Id % 2 == 0 ? 1f : -1f);
            var diagonal = (away * 0.5f + side).Normalized;
            if (HasRetreatLane(self.Pos, diagonal, walls, travel)) return diagonal;
            diagonal = (away * 0.5f - side).Normalized;
            if (HasRetreatLane(self.Pos, diagonal, walls, travel)) return diagonal;
            if (HasRetreatLane(self.Pos, side, walls, travel)) return side;
            return HasRetreatLane(self.Pos, -side, walls, travel) ? -side : SimVec2.Zero;
        }

        private static bool HasRetreatLane(SimVec3 pos, SimVec2 dir, IReadOnlyList<ArenaWall> walls, float travel)
        {
            var end = pos + new SimVec3(dir.x, 0f, dir.y) * travel;
            const float edge = CombatArenaSim.ArenaHalfExtent - BodyClearance;
            if (SimMath.Abs(end.x) > edge || SimMath.Abs(end.z) > edge) return false;
            if (walls == null) return true;
            for (var i = 0; i < walls.Count; ++i)
            {
                var w = walls[i];
                var padded = new ArenaWall(w.MinX - BodyClearance, w.MinZ - BodyClearance,
                    w.MaxX + BodyClearance, w.MaxZ + BodyClearance, w.HeightY);
                if (BodyZoneContact.TestSegmentAgainstWall(pos, end, padded, out _)) return false;
            }
            return true;
        }
    }
}
