// GodotMountedDrivingController.TrafficAndHijack.cs — Solid on-foot traffic & parked vehicle OBB
// collision solver, speed-scaled moving-car impact damage, knockback, camera trauma shake, and
// 2.2s traffic braking pause so players can never walk through or get multi-tick killed by cars.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public readonly struct OnFootVehicleCollisionReport
    {
        public readonly bool Blocked;
        public readonly bool HitByMovingCar;
        public readonly int DamageHp;
        public readonly float ImpactSpeedMps;
        public readonly float KnockbackDistM;
        public readonly string HitCarKind;
        public readonly Vector2 PushNormalXZ;
        public readonly string Toast;

        public OnFootVehicleCollisionReport(
            bool blocked, bool hitByMovingCar, int damageHp, float impactSpeedMps,
            float knockbackDistM, string hitCarKind, Vector2 pushNormalXZ, string toast)
        {
            Blocked = blocked; HitByMovingCar = hitByMovingCar; DamageHp = damageHp;
            ImpactSpeedMps = impactSpeedMps; KnockbackDistM = knockbackDistM;
            HitCarKind = hitCarKind ?? ""; PushNormalXZ = pushNormalXZ; Toast = toast ?? "";
        }
    }

    public sealed partial class GodotMountedDrivingController
    {
        private const float PlayerOnFootRadiusM = 0.42f;
        private const float MovingCarImpactMinSpeedMps = 2.2f;
        private const float VehicleImpactInvulnSec = 0.85f;
        private const float TrafficImpactBrakeSec = 2.2f;
        private const float ImpactKnockbackDurationSec = 0.20f;

        private struct BrakedTrafficSlot
        {
            public AutonomousTrafficAgent Agent;
            public float SavedTargetSpeed;
            public float RemainingSec;
        }

        private readonly Dictionary<int, Vector2> _prevTrafficPos = new(64);
        private readonly List<BrakedTrafficSlot> _brakedTraffic = new(8);

        private float _vehicleImpactCooldownSec, _knockbackRemainingSec;
        private float _cameraShakeRemainingSec, _cameraShakeIntensity, _cameraShakeClock;
        private Vector2 _knockbackVelXZ;

        public float VehicleImpactCooldownSec => _vehicleImpactCooldownSec;
        public int ActiveBrakedTrafficCount => _brakedTraffic.Count;

        public bool ResolveTrafficAndParkedCarCollision(
            ref float playerX, ref float playerZ, float dt,
            IReadOnlyList<WorldSimCarDto> simCars,
            IReadOnlyList<AutonomousTrafficAgent> trafficAgents,
            GodotWalkableSurfaceSampler surface,
            out OnFootVehicleCollisionReport report)
        {
            var clampedDt = Math.Clamp(dt, 0.001f, 0.1f);
            if (_vehicleImpactCooldownSec > 0f)
                _vehicleImpactCooldownSec = MathF.Max(0f, _vehicleImpactCooldownSec - clampedDt);
            TickBrakedTrafficAgents(clampedDt);

            var moved = ApplyPendingKnockback(ref playerX, ref playerZ, clampedDt);
            var hitMoving = false;
            var hitSpeed = 0f;
            var hitKind = "";
            var hitNormal = Vector2.Zero;
            var hitFwd = Vector2.Zero;
            AutonomousTrafficAgent hitAgent = null;

            for (var pass = 0; pass < 2; pass++)
            {
                var recordSpeeds = pass == 0;
                moved |= ResolveSimCarsPass(ref playerX, ref playerZ, clampedDt, recordSpeeds, simCars, ref hitMoving, ref hitSpeed, ref hitKind, ref hitNormal, ref hitFwd);
                moved |= ResolveAutonomousAgentsPass(ref playerX, ref playerZ, clampedDt, recordSpeeds, trafficAgents, ref hitMoving, ref hitSpeed, ref hitKind, ref hitNormal, ref hitFwd, ref hitAgent);
                moved |= ResolveRegisteredParkedPass(ref playerX, ref playerZ);
            }
            if (surface != null && surface.ResolveStaticParkedVehiclePushout(ref playerX, ref playerZ))
                moved = true;

            if (hitMoving && _vehicleImpactCooldownSec <= 0f)
            {
                report = TriggerMovingVehicleImpact(ref playerX, ref playerZ, hitSpeed, hitKind, hitNormal, hitFwd, hitAgent, simCars, trafficAgents);
                return true;
            }

            report = new OnFootVehicleCollisionReport(moved, false, 0, hitSpeed, 0f, hitKind, hitNormal, "");
            return moved;
        }

        public void TickCameraImpactShake(ZomberaCameraController camera, float dt)
        {
            var cam = camera?.Camera;
            if (cam == null || !GodotObject.IsInstanceValid(cam)) return;
            if (_cameraShakeRemainingSec <= 0f)
            {
                if (MathF.Abs(cam.HOffset) > 1e-4f || MathF.Abs(cam.VOffset) > 1e-4f)
                { cam.HOffset = 0f; cam.VOffset = 0f; }
                return;
            }
            _cameraShakeRemainingSec = MathF.Max(0f, _cameraShakeRemainingSec - Math.Clamp(dt, 0.001f, 0.1f));
            _cameraShakeClock += dt * 42f;
            var env = Math.Clamp(_cameraShakeRemainingSec / 0.34f, 0f, 1f);
            var amp = _cameraShakeIntensity * env * env;
            cam.HOffset = MathF.Sin(_cameraShakeClock) * amp;
            cam.VOffset = MathF.Cos(_cameraShakeClock * 1.37f) * amp * 0.72f;
        }

        private bool ResolveSimCarsPass(
            ref float px, ref float pz, float dt, bool recordSpeeds, IReadOnlyList<WorldSimCarDto> simCars,
            ref bool hitMoving, ref float hitSpeed, ref string hitKind, ref Vector2 hitNormal, ref Vector2 hitFwd)
        {
            if (simCars == null) return false;
            var moved = false;
            for (var i = 0; i < simCars.Count; i++)
            {
                var c = simCars[i];
                if (_suppressedSimCarIds.Contains(c.Id)) continue;
                var speed = EstimateCarSpeed(c.Id, c.X, c.Z, c.Speed, dt, recordSpeeds);
                ResolveVehicleHalfExtents(c.Kind, out var hw, out var hl);
                if (!TryPushOutRotatedObb(ref px, ref pz, c.X, c.Z, c.Yaw, hw, hl, PlayerOnFootRadiusM, out var normal)) continue;
                moved = true;
                if (speed >= MovingCarImpactMinSpeedMps && speed > hitSpeed)
                {
                    hitMoving = true; hitSpeed = speed; hitKind = c.Kind ?? "svp_sedan1";
                    hitNormal = normal; hitFwd = new Vector2(MathF.Sin(c.Yaw), MathF.Cos(c.Yaw));
                }
            }
            return moved;
        }

        private bool ResolveAutonomousAgentsPass(
            ref float px, ref float pz, float dt, bool recordSpeeds, IReadOnlyList<AutonomousTrafficAgent> agents,
            ref bool hitMoving, ref float hitSpeed, ref string hitKind, ref Vector2 hitNormal, ref Vector2 hitFwd,
            ref AutonomousTrafficAgent hitAgent)
        {
            if (agents == null) return false;
            var moved = false;
            for (var i = 0; i < agents.Count; i++)
            {
                var a = agents[i];
                var speed = EstimateCarSpeed(a.AgentId + 100000, a.X, a.Z, a.CurrentSpeedMps, dt, recordSpeeds);
                ResolveVehicleHalfExtents(a.VehicleKind, out var hw, out var hl);
                if (!TryPushOutRotatedObb(ref px, ref pz, a.X, a.Z, a.YawRad, hw, hl, PlayerOnFootRadiusM, out var normal)) continue;
                moved = true;
                if (speed >= MovingCarImpactMinSpeedMps && speed > hitSpeed)
                {
                    hitMoving = true; hitSpeed = speed; hitKind = a.VehicleKind ?? "svp_sedan1";
                    hitNormal = normal; hitFwd = new Vector2(MathF.Sin(a.YawRad), MathF.Cos(a.YawRad));
                    hitAgent = a;
                }
            }
            return moved;
        }

        private bool ResolveRegisteredParkedPass(ref float px, ref float pz)
        {
            var moved = false;
            for (var i = 0; i < _parkedVehicles.Count; i++)
            {
                var v = _parkedVehicles[i];
                if (v.IsCurrentlyDriven) continue;
                ResolveVehicleHalfExtents(v.Kind, out var hw, out var hl);
                if (TryPushOutRotatedObb(ref px, ref pz, v.Position.X, v.Position.Z, v.YawRad, hw, hl, PlayerOnFootRadiusM, out _))
                    moved = true;
            }
            return moved;
        }

        private OnFootVehicleCollisionReport TriggerMovingVehicleImpact(
            ref float px, ref float pz, float speed, string kind, Vector2 normal, Vector2 carFwd,
            AutonomousTrafficAgent hitAgent, IReadOnlyList<WorldSimCarDto> simCars, IReadOnlyList<AutonomousTrafficAgent> agents)
        {
            _vehicleImpactCooldownSec = VehicleImpactInvulnSec;
            var damageHp = Math.Clamp((int)MathF.Round(speed * 2.4f), 8, 45);
            var knockDist = Math.Clamp(1.4f + (speed - MovingCarImpactMinSpeedMps) * 0.16f, 1.4f, 2.8f);
            var knockDir = normal * 0.74f + carFwd * 0.44f;
            knockDir = knockDir.LengthSquared() > 1e-4f ? knockDir.Normalized() : (normal.LengthSquared() > 1e-4f ? normal : Vector2.Right);

            float prevX = px, prevZ = pz;
            var immediateShove = knockDist * 0.58f;
            px += knockDir.X * immediateShove;
            pz += knockDir.Y * immediateShove;
            ResolveObstaclesForPoint(ref px, ref pz, prevX, prevZ, 0.45f);
            EnsureOutsideVehiclesQuick(ref px, ref pz, simCars, agents);

            var slideDist = knockDist - immediateShove;
            _knockbackVelXZ = knockDir * (slideDist / ImpactKnockbackDurationSec);
            _knockbackRemainingSec = ImpactKnockbackDurationSec;

            _cameraShakeRemainingSec = 0.34f;
            _cameraShakeIntensity = Math.Clamp(0.28f + speed * 0.03f, 0.30f, 0.72f);
            if (hitAgent != null) BrakeTrafficAgent(hitAgent, TrafficImpactBrakeSec);

            return new OnFootVehicleCollisionReport(true, true, damageHp, speed, knockDist, kind, normal, $"Struck by vehicle! -{damageHp} HP");
        }

        private bool ApplyPendingKnockback(ref float px, ref float pz, float dt)
        {
            if (_knockbackRemainingSec <= 0f) return false;
            var step = MathF.Min(dt, _knockbackRemainingSec);
            _knockbackRemainingSec = MathF.Max(0f, _knockbackRemainingSec - step);
            float prevX = px, prevZ = pz;
            px += _knockbackVelXZ.X * step;
            pz += _knockbackVelXZ.Y * step;
            ResolveObstaclesForPoint(ref px, ref pz, prevX, prevZ, 0.45f);
            return true;
        }

        private void EnsureOutsideVehiclesQuick(ref float px, ref float pz, IReadOnlyList<WorldSimCarDto> simCars, IReadOnlyList<AutonomousTrafficAgent> agents)
        {
            if (simCars != null)
                for (var i = 0; i < simCars.Count; i++)
                {
                    if (_suppressedSimCarIds.Contains(simCars[i].Id)) continue;
                    ResolveVehicleHalfExtents(simCars[i].Kind, out var hw, out var hl);
                    TryPushOutRotatedObb(ref px, ref pz, simCars[i].X, simCars[i].Z, simCars[i].Yaw, hw, hl, PlayerOnFootRadiusM, out _);
                }
            if (agents != null)
                for (var i = 0; i < agents.Count; i++)
                {
                    ResolveVehicleHalfExtents(agents[i].VehicleKind, out var hw, out var hl);
                    TryPushOutRotatedObb(ref px, ref pz, agents[i].X, agents[i].Z, agents[i].YawRad, hw, hl, PlayerOnFootRadiusM, out _);
                }
        }

        private float EstimateCarSpeed(int key, float x, float z, float reportedSpeed, float dt, bool recordPos)
        {
            if (recordPos && _prevTrafficPos.Count > 256) _prevTrafficPos.Clear();
            var deltaSpeed = 0f;
            if (_prevTrafficPos.TryGetValue(key, out var prev) && dt > 0.001f)
            {
                var dist = MathF.Sqrt((x - prev.X) * (x - prev.X) + (z - prev.Y) * (z - prev.Y));
                if (dist < 10f) deltaSpeed = dist / dt;
            }
            if (recordPos) _prevTrafficPos[key] = new Vector2(x, z);
            return MathF.Max(MathF.Abs(reportedSpeed), deltaSpeed);
        }

        private void BrakeTrafficAgent(AutonomousTrafficAgent agent, float durationSec)
        {
            for (var i = 0; i < _brakedTraffic.Count; i++)
            {
                if (!ReferenceEquals(_brakedTraffic[i].Agent, agent)) continue;
                var existing = _brakedTraffic[i];
                existing.RemainingSec = MathF.Max(existing.RemainingSec, durationSec);
                _brakedTraffic[i] = existing;
                agent.TargetSpeedMps = 0f; agent.CurrentSpeedMps = 0f; agent.YieldReason = TrafficYieldReason.VehicleAhead;
                return;
            }
            var saved = agent.TargetSpeedMps > 1f ? agent.TargetSpeedMps : 8.2f;
            _brakedTraffic.Add(new BrakedTrafficSlot { Agent = agent, SavedTargetSpeed = saved, RemainingSec = durationSec });
            agent.TargetSpeedMps = 0f; agent.CurrentSpeedMps = 0f; agent.YieldReason = TrafficYieldReason.VehicleAhead;
        }

        private void TickBrakedTrafficAgents(float dt)
        {
            for (var i = _brakedTraffic.Count - 1; i >= 0; i--)
            {
                var slot = _brakedTraffic[i];
                slot.RemainingSec -= dt;
                if (slot.RemainingSec <= 0f)
                {
                    if (slot.Agent != null) slot.Agent.TargetSpeedMps = MathF.Max(6.5f, slot.SavedTargetSpeed);
                    _brakedTraffic.RemoveAt(i);
                }
                else
                {
                    if (slot.Agent != null) { slot.Agent.TargetSpeedMps = 0f; slot.Agent.CurrentSpeedMps = 0f; slot.Agent.YieldReason = TrafficYieldReason.VehicleAhead; }
                    _brakedTraffic[i] = slot;
                }
            }
        }

        public static bool TryPushOutRotatedObb(
            ref float px, ref float pz, float cx, float cz, float yawRad,
            float halfW, float halfL, float padRadius, out Vector2 pushNormal)
        {
            pushNormal = Vector2.Zero;
            var extW = halfW + padRadius;
            var extL = halfL + padRadius;
            float dx = px - cx, dz = pz - cz;
            var boundR = extW + extL;
            if (MathF.Abs(dx) > boundR || MathF.Abs(dz) > boundR) return false;

            float fx = MathF.Sin(yawRad), fz = MathF.Cos(yawRad);
            float rx = MathF.Cos(yawRad), rz = -MathF.Sin(yawRad);
            float du = dx * rx + dz * rz;
            float dv = dx * fx + dz * fz;
            if (MathF.Abs(du) >= extW || MathF.Abs(dv) >= extL) return false;

            float penU = extW - MathF.Abs(du);
            float penV = extL - MathF.Abs(dv);
            if (penU <= penV)
            {
                var s = du >= 0f ? 1f : -1f;
                var push = s * (penU + 0.06f);
                px += rx * push; pz += rz * push;
                pushNormal = new Vector2(rx * s, rz * s);
            }
            else
            {
                var s = dv >= 0f ? 1f : -1f;
                var push = s * (penV + 0.06f);
                px += fx * push; pz += fz * push;
                pushNormal = new Vector2(fx * s, fz * s);
            }
            return true;
        }
    }
}
