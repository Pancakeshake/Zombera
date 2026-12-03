// Draws each arena shot from its muzzle and resolves the final exposure on the sampled recipient.
using System.Collections.Generic;
using Godot;
using Zombera.Combat.Firearms;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private readonly record struct ProjectileImpact(int Id, int Defender, CombatTraceEvent Hit,
            Vector3 Muzzle, Vector3 Start, Vector3 Point);

        private readonly Dictionary<int, Vector3> _battleMuzzles = new();
        private readonly List<ProjectileImpact> _projectileImpacts = new();

        private void PresentFlyingProjectiles()
        {
            for (var i = 0; i < _duel.Projectiles.Count; i++)
            {
                var shot = _duel.Projectiles[i];
                if (!shot.Alive) { _battleMuzzles.Remove(shot.Id); continue; }
                var start = BattlePoint(shot.PrevPos.x, shot.PrevPos.y, shot.PrevPos.z);
                if (!_battleMuzzles.ContainsKey(shot.Id))
                {
                    var owner = BattleFighterIndex(shot.OwnerId);
                    if (owner >= 0) start = _duelViews[owner].Muzzle?.GlobalPosition ?? start;
                    _battleMuzzles.Add(shot.Id, start);
                }
                var end = BattlePoint(shot.Pos.x, shot.Pos.y, shot.Pos.z);
                _host.Ballistics?.Vfx?.ShowBattleTracer(shot.Id, start, end);
            }
        }

        private Vector3 QueueProjectileImpact(int attacker, int defender, CombatTraceEvent hit, Vector3 point)
        {
            var fighter = _duel.Fighters[attacker];
            var muzzle = _duelViews[attacker].Muzzle?.GlobalPosition ?? BattlePoint(fighter.Pos.x, 1.35f, fighter.Pos.z);
            var start = muzzle;
            int id = -1;
            // In the two rifle rounds the simulator clips the stopped shot to the exact event position.
            foreach (var shot in _duel.Projectiles)
            {
                if (shot.Alive || shot.OwnerId != hit.AttackerId || shot.Pos.x != hit.ContactX ||
                    shot.Pos.y != hit.ContactY || shot.Pos.z != hit.ContactZ) continue;
                id = shot.Id;
                if (_battleMuzzles.TryGetValue(id, out var origin))
                {
                    muzzle = origin;
                    start = BattlePoint(shot.PrevPos.x, shot.PrevPos.y, shot.PrevPos.z);
                }
                break;
            }
            _projectileImpacts.Add(new ProjectileImpact(id, defender, hit, muzzle, start, point));
            return point - start;
        }

        private void PresentProjectileImpacts()
        {
            foreach (var impact in _projectileImpacts)
            {
                var point = impact.Point;
                var resolved = impact.Hit.Zone == BodyZone.Torso &&
                    _duelViews[impact.Defender].TryResolveTorsoContact(impact.Muzzle, impact.Point, out point);
                if (!resolved) point = impact.Point;
                var incoming = point - impact.Muzzle;
                var direction = incoming.Normalized();
                // The end may move behind the previous head when a leaning torso crosses the simulator's capsule.
                // Keep the terminal streak facing along the muzzle-to-contact line.
                var length = Mathf.Min(incoming.Length(), Mathf.Max(0.06f, (point - impact.Start).Dot(direction)));
                var start = point - direction * length;
                var vfx = _host.Ballistics?.Vfx;
                if (impact.Id >= 0) vfx?.ShowBattleTracer(impact.Id, start, point);
                vfx?.SpawnImpactBurst(point, -direction, CoverMaterialKind.None);
                _duelArena.SetMeta("projectile_hit_point", point);
                _duelArena.SetMeta("projectile_sim_point", impact.Point);
                _duelArena.SetMeta("projectile_contact_tick", impact.Hit.Tick);
                _duelArena.SetMeta("projectile_recipient", impact.Hit.DefenderId);
                _duelArena.SetMeta("projectile_surface_resolved", resolved);
            }
            _projectileImpacts.Clear();
        }

        private void ClearBattleProjectiles()
        {
            _battleMuzzles.Clear();
            _projectileImpacts.Clear();
            _host?.Ballistics?.Vfx?.ClearBattleTracers();
        }
    }
}
