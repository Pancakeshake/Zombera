// GodotFirearmsBallisticsSystem.Gunfire.cs — W11-C3: civilian gunfire reactions (#213026) and
// the live gun-tip tactical aim sight driver (#212638). Reacts the bound crowd pool on every shot
// and streams the muzzle-socket tip + barrel direction into the VFX aim sight each frame.
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Zombera.Combat.Firearms;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFirearmsBallisticsSystem
    {
        private const float AimSightRangeM = 60f;
        private GodotTier1CrowdPool _crowd;

        public void BindCrowdPool(GodotTier1CrowdPool crowd) => _crowd = crowd;

        // Panic nearby civilians on the shot; a direct hit puffs blood, downs the victim (inside the
        // crowd pool), panics witnesses, and escalates Wanted heat to Assault.
        private void ReactCivilians(Vector3 muzzle, Vector3 dir)
        {
            var crowd = _crowd ?? (_host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.Tier1Crowd;
            if (crowd == null) return;
            crowd.NotifyGunshot(muzzle, 38f);
            if (!crowd.TryHitCivilian(muzzle, dir, CurrentProfile.MaxRangeM, out var hitPos, out _)) return;
            _vfx.SpawnImpactBurst(hitPos, -dir, CoverMaterialKind.None);
            var sim = _host?.SimHost;
            if (sim == null) return;
            try
            {
                var args = new Dictionary<string, JsonElement> { ["crime"] = JsonSerializer.SerializeToElement("Assault") };
                sim.ExecutePlaytestAction(new PlaytestActionRequest { Action = "wanted.commit", Args = args });
            }
            catch { /* optional SimHost sync during headless teardown */ }
        }

        private void DriveAimSight()
        {
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            var fb = pr != null && GodotObject.IsInstanceValid(pr) ? pr.GlobalPosition + Vector3.Up * 1.35f : Vector3.Zero;
            _ = ResolveLiveMuzzleOrigin(fb, Vector3.Forward); // resolve/cache the live MuzzleSocket
            var socket = _cachedMuzzleSocket;
            if (socket == null || !GodotObject.IsInstanceValid(socket)) { _vfx.HideAimSight(); return; }
            var tip = socket.GlobalPosition;
            var dir = -socket.GlobalTransform.Basis.Z;
            if (dir.LengthSquared() < 1e-6f) { _vfx.HideAimSight(); return; }
            _vfx.UpdateAimSight(tip, tip + dir.Normalized() * AimSightRangeM, true);
        }
    }
}
