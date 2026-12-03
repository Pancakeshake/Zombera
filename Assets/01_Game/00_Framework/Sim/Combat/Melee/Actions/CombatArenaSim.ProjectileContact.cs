// Resolves the earliest wall or body entry along a friendly-fire projectile's fixed-step segment.
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class CombatArenaSim
    {
        private bool ResolveProjectileContact(ArenaProjectile projectile)
        {
            if (!ProjectileFriendlyFireEnabled)
                return HitWall(projectile.PrevPos, projectile.Pos) || TryHitFighterProjectile(projectile);

            var from = projectile.PrevPos;
            var delta = projectile.Pos - from;
            var first = float.PositiveInfinity;
            for (int i = 0; i < _walls.Count; i++)
            {
                if (BodyZoneContact.TestSegmentAgainstWall(from, projectile.Pos, _walls[i], out var point))
                {
                    var t = SimVec3.Dot(point - from, delta) / SimMath.Max(delta.SqrMagnitude, 1e-12f);
                    first = SimMath.Min(first, t);
                }
            }

            ArenaFighterState victim = null;
            var zone = BodyZone.None;
            for (int i = 0; i < _fighters.Count; i++)
            {
                var fighter = _fighters[i];
                if (!fighter.IsAlive || fighter.Id == projectile.OwnerId) continue;
                var down = fighter.IsDown || fighter.Stance == CombatStance.Prone;
                BodyZoneContact.BuildDefenderCapsules(fighter.Pos, down, out var legs, out var torso, out var head, fighter.YawDeg);
                var entry = first;
                UpdateProjectileEntry(from, delta, head, ref first, ref zone);
                UpdateProjectileEntry(from, delta, torso, ref first, ref zone);
                UpdateProjectileEntry(from, delta, legs, ref first, ref zone);
                if (first < entry) victim = fighter;
            }
            if (float.IsPositiveInfinity(first)) return false;
            projectile.Pos = from + delta * first;
            if (victim != null)
                ApplyProjectileContact(projectile, victim, new BodyZoneContactResult(true, false, zone, projectile.Pos, 0f, 0f));
            return true;
        }

        private static void UpdateProjectileEntry(SimVec3 from, SimVec3 delta, DefenderCapsule cap, ref float first, ref BodyZone zone)
        {
            const float projectileRadius = 0.06f;
            var radius = cap.Radius + projectileRadius;
            var offset = from - cap.A;
            var axis = (cap.B - cap.A).Normalized;
            var along = SimVec3.Dot(offset, axis);
            var axialSpeed = SimVec3.Dot(delta, axis);
            var side = SphereEntry(offset - axis * along, delta - axis * axialSpeed, radius);
            var atSide = along + side * axialSpeed;
            if (!(atSide >= 0f && atSide <= (cap.B - cap.A).Magnitude)) side = float.PositiveInfinity;
            var ends = SimMath.Min(SphereEntry(offset, delta, radius), SphereEntry(from - cap.B, delta, radius));
            var t = SimMath.Min(side, ends);
            if (t >= first || t > 1f) return;
            first = t;
            zone = cap.Zone;
        }

        private static float SphereEntry(SimVec3 offset, SimVec3 delta, float radius)
        {
            var c = offset.SqrMagnitude - radius * radius;
            if (c <= 0f) return 0f;
            var a = delta.SqrMagnitude;
            var b = SimVec3.Dot(offset, delta);
            if (a < 1e-12f || b >= 0f) return float.PositiveInfinity;
            var discriminant = b * b - a * c;
            return discriminant < 0f ? float.PositiveInfinity : c / (-b + SimMath.Sqrt(discriminant));
        }
    }
}
