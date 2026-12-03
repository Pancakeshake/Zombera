// Routes simulated contacts, shots and per-pair shield impacts to the live arena actors.
using System.Collections.Generic;
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private readonly record struct ClashPair(int Shield, int Pole, GodotNpcShieldClash Clash);
        private readonly List<ClashPair> _clashPairs = new();

        private static bool IsShieldBash(ArenaFighterState state) =>
            state.IsAlive && state.ActiveClip == "KI_Shield_Bash_1";

        private void PresentShieldBashPose(int index, ArenaFighterState state, double dt, double time)
        {
            var view = _duelViews[index];
            if (view.StartingBash(state.SwingSerial))
            {
                int target = BattleFighterIndex(MeleeDuelBrain.CurrentMeleeTargetId(state, _duel.Fighters));
                view.BeginShieldBash(state, target >= 0 ? _duelViews[target] : null, time, DuelFrameSeconds);
            }
            view.SampleShieldBash(state, time, dt);
        }

        private void ApplyShieldBashes(double dt)
        {
            for (int i = 0; i < _duelViews.Length; i++)
                _duelViews[i].PlaceShieldBash(IsShieldBash(_duel.Fighters[i]), dt);
            for (int i = 0; i < _duelViews.Length; i++)
                _duelViews[i].PresentShieldPressure(_duel.Fighters[i], dt);
        }

        private int BattleFighterIndex(int id)
        {
            for (int i = 0; i < _duel.Fighters.Count; i++)
                if (_duel.Fighters[i].Id == id) return i;
            return -1;
        }

        private Vector3 BattlePoint(float x, float y, float z)
        {
            var world = _duelArena.ToGlobal(new Vector3(x, 0, z));
            world.Y = DuelGround(world.X, world.Z) + y;
            return world;
        }

        private void PresentBattleEvents(int firstEvent)
        {
            for (int i = firstEvent; i < _duel.Events.Count; i++) RouteBattleEvent(_duel.Events[i]);
            PresentFlyingProjectiles();
        }

        private void RouteBattleEvent(CombatTraceEvent e)
        {
            int a = BattleFighterIndex(e.AttackerId);
            if (a < 0) return;
            var point = BattlePoint(e.ContactX, e.ContactY, e.ContactZ);
            if (e.Kind == CombatEventKind.ReleaseStart)
            {
                PresentMeleeRelease(a);
                return;
            }
            if (e.Kind == CombatEventKind.ProjectileFired)
            {
                _duelArena.SetMeta("shots", ++_shotCount);
                var socket = _duelViews[a].Muzzle;
                var muzzle = socket?.GlobalPosition ?? point;
                PlayDojoCue("rifle_shot", muzzle);
                _host.Ballistics?.Vfx?.TriggerMuzzleFlash(muzzle, false, socket);
                return;
            }
            int d = BattleFighterIndex(e.DefenderId);
            if (d < 0) return;
            switch (e.Kind)
            {
                case CombatEventKind.Death:
                    if (_duel.Fighters[a].Weapon == CombatWeaponKind.Polearm && !_duel.Fighters[a].IsShove &&
                        _duel.Fighters[d].Faction == CombatFaction.Zombie &&
                        _shownPhase[d] is MeleePhase.StaggerLight or MeleePhase.StaggerHeavy)
                        _duelViews[d].CarryPoseIntoImpact(e.Tick * DuelFrameSeconds, restart: true);
                    return;
                case CombatEventKind.Blocked:
                case CombatEventKind.Parried:
                    if (!_duel.Fighters[a].IsShove) QueueShieldClash(a, d, e);
                    PlayDojoCue("melee_parry", point);
                    break;
                case CombatEventKind.ProjectileHit:
                    InterruptSwordRebound(d, e.Tick);
                    RelinquishSwordGuard(d);
                    var incoming = QueueProjectileImpact(a, d, e, point);
                    ReactToProjectileHit(d, e, incoming);
                    _duelArena.SetMeta("friendly_fire_hits", _duel.FriendlyProjectileHits);
                    break;
                case CombatEventKind.TraceHit:
                case CombatEventKind.TraceGraze:
                    PresentBodyHit(a, d, e, point);
                    PlayDojoCue("melee_hit", point);
                    break;
                case CombatEventKind.GrabBite:
                    PlayDojoCue("melee_hit", point);
                    break;
                default: return;
            }
            _duelArena.SetMeta("last_contact_tick", e.Tick);
            _duelArena.SetMeta("last_contact", e.Kind.ToString());
            _duelArena.SetMeta("last_attacker", e.AttackerId);
            _duelArena.SetMeta("last_defender", e.DefenderId);
        }

        private void PresentBodyHit(int attacker, int defender, CombatTraceEvent hit, Vector3 point)
        {
            InterruptSwordRebound(defender, hit.Tick);
            RelinquishSwordGuard(defender);
            if (IsPolearmKick(_duel.Fighters[attacker]) && _duel.Fighters[defender].Weapon == CombatWeaponKind.SwordAndShield &&
                hit.Zone == BodyZone.Head) PresentKickImpact(attacker, defender, hit.Tick);
            QueueSpearBodyContact(attacker, defender, hit, point);
            QueueSwordBodyCut(attacker, defender, hit, point);
            if (hit.ClipName != "KI_Shield_Bash_1" || hit.Zone != BodyZone.Torso) return;
            var time = hit.Tick * DuelFrameSeconds;
            var view = _duelViews[defender];
            _duelViews[attacker].ConfirmShieldBash(_duel.Fighters[attacker].SwingSerial, view, point, time);
            if (_duel.Fighters[defender].LastReactionEnteredTick == hit.Tick)
                view.CarryPoseIntoImpact(time, restart: true, duration: 0.14);
        }

        private void PresentMeleeRelease(int attacker)
        {
            var source = _duel.Fighters[attacker];
            if (IsPolearmKick(source))
                BindKickTarget(attacker, BattleFighterIndex(MeleeDuelBrain.CurrentMeleeTargetId(source, _duel.Fighters)));
            PlayDojoCue("melee_swing", _duelViews[attacker].Root.GlobalPosition + Vector3.Up);
        }

        private void BindKickTarget(int attacker, int defender)
        {
            if (defender < 0 || _duel.Fighters[defender].Weapon != CombatWeaponKind.SwordAndShield) return;
            var source = _duel.Fighters[attacker];
            var separation = (source.Pos.XZ - _duel.Fighters[defender].Pos.XZ).Magnitude;
            _duelViews[attacker].KickAim?.Begin(source.SwingSerial, defender, separation);
        }

        private void PresentKickImpact(int attacker, int defender, long tick)
        {
            var state = _duel.Fighters[defender];
            var source = _duelViews[attacker];
            var recipient = _duelViews[defender];
            var aim = source.KickAim;
            if (aim != null && (aim.Swing != _duel.Fighters[attacker].SwingSerial || aim.Target != defender))
                BindKickTarget(attacker, defender);
            aim?.Confirm(source.Root.GlobalBasis, recipient.HeadPosition);
            if (state.LastReactionEnteredTick == tick && state.Phase is MeleePhase.StaggerLight or MeleePhase.StaggerHeavy)
                recipient.CarryPoseIntoImpact(tick * DuelFrameSeconds, restart: true, duration: 0.14);
        }

        private void ReactToProjectileHit(int defender, CombatTraceEvent hit, Vector3 incoming)
        {
            var state = _duel.Fighters[defender];
            if (state.LastReactionEnteredTick != hit.Tick ||
                state.Phase is not (MeleePhase.StaggerLight or MeleePhase.StaggerHeavy)) return;
            incoming.Y = 0f;
            incoming = incoming.Normalized();
            var yaw = Mathf.DegToRad(state.YawDeg);
            var forward = _duelArena.GlobalBasis * new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            bool zombie = state.Faction == CombatFaction.Zombie;
            bool directionalChestHit = hit.Zone == BodyZone.Torso && state.Phase == MeleePhase.StaggerLight &&
                state.ActiveClip == "UAL_Hit_Chest" && !incoming.IsZeroApprox() && (zombie || incoming.Dot(forward) > 0.5f);
            double time = hit.Tick * DuelFrameSeconds;
            var view = _duelViews[defender];
            if (directionalChestHit)
            {
                foreach (var pair in _clashPairs)
                    if (pair.Shield == defender || pair.Pole == defender) pair.Clash?.Cancel();
                view.BeginTorsoHit(incoming, time, hit.Tick);
            }
            if (zombie) view.BeginProjectileStep(time, directionalChestHit);
        }

        private void QueueShieldClash(int attacker, int defender, CombatTraceEvent hit)
        {
            bool shieldDefends = _duel.Fighters[defender].Weapon == CombatWeaponKind.SwordAndShield;
            if (shieldDefends && IsHandheldSword(_duel.Fighters[attacker].Weapon))
            {
                QueueSwordParry(attacker, defender, hit);
                return;
            }
            RelinquishSwordGuard(defender);
            if (shieldDefends && hit.Kind == CombatEventKind.Blocked && _duel.Fighters[attacker].Weapon == CombatWeaponKind.ZombieLunge)
            {
                foreach (var pair in _clashPairs)
                    if (pair.Shield == defender) pair.Clash?.Cancel();
                _duelViews[defender].BeginZombieBlock(hit.Tick * DuelFrameSeconds, hit.Tick);
                return;
            }
            int shield = shieldDefends ? defender : attacker;
            int pole = shieldDefends ? attacker : defender;
            if (_duel.Fighters[shield].Weapon != CombatWeaponKind.SwordAndShield ||
                _duel.Fighters[pole].Weapon != CombatWeaponKind.Polearm) return;
            _duelViews[shield].CancelZombieBlock();
            FindShieldClash(shield, pole, confirmed: true)?.QueueContact(shieldDefends, hit.Kind == CombatEventKind.Parried);
        }

        private GodotNpcShieldClash FindShieldClash(int shield, int pole, bool confirmed)
        {
            GodotNpcShieldClash selected = null;
            bool bound = false;
            foreach (var pair in _clashPairs)
            {
                if (pair.Shield == shield && pair.Pole == pole) { selected = pair.Clash; bound = true; }
                else if (pair.Shield == shield || pair.Pole == pole)
                {
                    if (!confirmed && pair.Clash?.Active == true) return null;
                    pair.Clash?.Cancel();
                }
            }
            if (!bound)
            {
                selected = GodotNpcShieldClash.Bind(_duelViews[shield].Root, _duelViews[pole].Root);
                _clashPairs.Add(new ClashPair(shield, pole, selected));
            }
            return selected;
        }

        private void ApplyShieldClashes(float alpha, double dt)
        {
            if (!_duelFinished)
                for (var i = 0; i < _duelViews.Length; i++) TrackIncomingSpear(i, alpha, dt);
            foreach (var pair in _clashPairs)
                pair.Clash?.Apply(dt);
        }

        private void TrackIncomingSpear(int index, float alpha, double dt)
        {
            var pole = _duel.Fighters[index];
            if (pole.Weapon != CombatWeaponKind.Polearm || pole.IsShove ||
                pole.Phase is not (MeleePhase.Windup or MeleePhase.Release)) return;
            var target = BattleFighterIndex(MeleeDuelBrain.CurrentMeleeTargetId(pole, _duel.Fighters));
            if (target < 0) return;
            var shield = _duel.Fighters[target];
            if (shield.Weapon != CombatWeaponKind.SwordAndShield || !shield.IsBlocking ||
                MeleeDuelBrain.CurrentMeleeTargetId(shield, _duel.Fighters) != pole.Id) return;
            FindShieldClash(target, index, confirmed: false)?.TrackGuard(RenderClipTime(pole, index, alpha), dt);
        }

        private void ClearShieldClashes()
        {
            foreach (var pair in _clashPairs) pair.Clash?.Cancel();
            _clashPairs.Clear();
        }
    }
}
