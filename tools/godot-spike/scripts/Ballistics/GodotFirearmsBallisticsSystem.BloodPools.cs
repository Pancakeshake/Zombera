// GodotFirearmsBallisticsSystem.BloodPools.cs — Lane W2-L3: Per-zombie visual HP tracking,
// guaranteed lethal close-range SimHost kill sync, immediate crimson blood spray droplets &
// expanding ground-clamped asphalt blood pools (CastShadow=Off, .SrgbToLinear() inline).

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFirearmsBallisticsSystem
    {
        private const int MaxBloodPools = 24;
        private const int MaxBloodSprays = 64;
        private const float BloodSprayLifeSec = 0.65f;
        private const float BloodPoolLifeSec = 45.0f;

        private static readonly Color ColBloodFresh = new(0.62f, 0.045f, 0.055f, 0.94f);
        private static readonly Color ColBloodCoag = new(0.30f, 0.020f, 0.028f, 0.92f);
        private static readonly Color ColBloodSpray = new(0.72f, 0.055f, 0.065f, 0.96f);

        private struct GroundBloodPool { public bool Active; public Vector3 Pos; public float StartR, TargetR, ExpandSec, Age, Yaw; }
        private struct BloodSprayDrop { public bool Active; public Vector3 Pos, Vel; public float GroundY, Radius, Age; }

        private readonly GroundBloodPool[] _bloodPools = new GroundBloodPool[MaxBloodPools];
        private readonly BloodSprayDrop[] _bloodSprays = new BloodSprayDrop[MaxBloodSprays];
        private readonly Dictionary<int, float> _visualZombieHp = new(32);
        private readonly HashSet<int> _visualDeadZombieIds = new(32);

        private MultiMesh _bloodPoolMm, _bloodSprayMm;
        private int _bloodPoolCursor, _bloodSprayCursor;

        public int ActiveBloodPoolCount { get; private set; }
        public int ActiveBloodSprayCount { get; private set; }
        public int VisualZombieKills { get; private set; }

        private void InitBloodJuicePools()
        {
            if (_juiceRoot == null) return;
            _bloodPoolMm = BuildJuicePool(
                "BallisticsBloodPools", MaxBloodPools,
                new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.54f, Height = 0.022f, RadialSegments = 16 },
                unshaded: false, alpha: true, metallic: 0.08f, rough: 0.16f);
            _bloodSprayMm = BuildJuicePool(
                "BallisticsBloodSprays", MaxBloodSprays,
                new SphereMesh { Radius = 0.055f, Height = 0.11f, RadialSegments = 6, Rings = 3 },
                unshaded: true, alpha: false, metallic: 0f, rough: 0.20f);
        }

        private bool IsVisuallyDeadZombie(int zombieId) => zombieId >= 0 && _visualDeadZombieIds.Contains(zombieId);

        private void ApplyVisualZombieDamageAndGore(
            int zombieId, Vector3 hitPos, Vector3 dirNorm, float baseDamage, GameSimZombieDto liveDto)
        {
            var hitDmg = MathF.Max(baseDamage, 45f);
            var liveHp = liveDto != null && liveDto.Health > 0f ? liveDto.Health : 80f;
            var curHp = _visualZombieHp.TryGetValue(zombieId, out var tracked) ? MathF.Min(tracked, liveHp) : MathF.Min(liveHp, 80f);
            var nextHp = MathF.Max(0f, curHp - hitDmg);
            _visualZombieHp[zombieId] = nextHp;
            var lethal = nextHp <= 0.01f;

            var groundY = SampleGroundY(hitPos.X, hitPos.Z);
            var feetPos = new Vector3(hitPos.X, groundY, hitPos.Z);
            SpawnBloodSprayBurst(hitPos, dirNorm, groundY, lethal ? 16 : 10);
            SpawnGroundBloodPool(feetPos, lethal ? 1.22f : 0.62f, lethal ? 1.2f : 0.8f);
            if (lethal) SpawnGroundBloodPool(feetPos + dirNorm * 0.55f, 0.95f, 1.4f);

            var goreZone = lethal ? GoreZone.Head : GoreZone.LeftArm;
            _host?.GoreSystem?.ApplyHitGore(zombieId, hitPos, dirNorm, MathF.Max(hitDmg, 60f), goreZone, heavyOrExplosive: true, lethal: lethal);
            _host?.GoreSystem?.TriggerGoreBloodBurst(hitPos, dirNorm, goreZone, isSever: lethal);

            if (!lethal) return;
            VisualZombieKills++;
            if (zombieId >= 0) _visualDeadZombieIds.Add(zombieId);
            if (liveDto != null) { liveDto.Health = 0f; liveDto.State = "dead"; }
            if (zombieId >= 0) EliminateZombieInSimHost(zombieId, hitPos);
        }

        private void EliminateZombieInSimHost(int zombieId, Vector3 zombiePos)
        {
            var sim = _host?.SimHost;
            if (sim == null) return;
            try
            {
                var p = _host?.LastFrame?.Player;
                var dist = p != null ? MathF.Sqrt((zombiePos.X - p.X) * (zombiePos.X - p.X) + (zombiePos.Z - p.Z) * (zombiePos.Z - p.Z)) : 12f;
                if (dist <= 5.5f)
                {
                    var meleeArgs = new Dictionary<string, JsonElement>
                    {
                        ["targetId"] = JsonSerializer.SerializeToElement(zombieId),
                        ["heavy"] = JsonSerializer.SerializeToElement(true),
                        ["takedown"] = JsonSerializer.SerializeToElement(true)
                    };
                    sim.ExecutePlaytestAction(new PlaytestActionRequest { Action = "combat.melee", Args = meleeArgs });
                    return;
                }
                var killsBefore = sim.GetPlaytestState()?.Combat?.Kills ?? 0;
                for (var attempt = 0; attempt < 4; attempt++)
                {
                    var fireArgs = new Dictionary<string, JsonElement>
                    {
                        ["targetId"] = JsonSerializer.SerializeToElement(zombieId),
                        ["weaponId"] = JsonSerializer.SerializeToElement(attempt < 2 ? "weapon_50_cal" : "weapon_m14")
                    };
                    sim.ExecutePlaytestAction(new PlaytestActionRequest { Action = "combat.fire", Args = fireArgs });
                    if ((sim.GetPlaytestState()?.Combat?.Kills ?? 0) > killsBefore) break;
                }
            }
            catch { /* Optional SimHost sync during headless teardown */ }
        }

        private void SpawnGroundBloodPool(Vector3 feetPos, float targetRadius, float expandSec)
        {
            var slot = _bloodPoolCursor; _bloodPoolCursor = (_bloodPoolCursor + 1) % MaxBloodPools;
            var clamped = Math.Clamp(targetRadius, 0.35f, 1.45f);
            _bloodPools[slot] = new GroundBloodPool
            {
                Active = true,
                Pos = new Vector3(feetPos.X, feetPos.Y + 0.028f, feetPos.Z),
                StartR = clamped * 0.42f,
                TargetR = clamped,
                ExpandSec = MathF.Max(0.25f, expandSec),
                Age = 0f,
                Yaw = NextJuiceFloat() * Mathf.Tau
            };
        }

        private void SpawnBloodSprayBurst(Vector3 hitPos, Vector3 dirNorm, float groundY, int count)
        {
            var right = dirNorm.Cross(Vector3.Up);
            right = right.LengthSquared() > 1e-4f ? right.Normalized() : Vector3.Right;
            for (var k = 0; k < count; k++)
            {
                var slot = _bloodSprayCursor; _bloodSprayCursor = (_bloodSprayCursor + 1) % MaxBloodSprays;
                var spreadX = (NextJuiceFloat() - 0.5f) * 2.8f;
                var spreadY = 1.1f + NextJuiceFloat() * 2.2f;
                var spd = 2.6f + NextJuiceFloat() * 3.2f;
                _bloodSprays[slot] = new BloodSprayDrop
                {
                    Active = true,
                    Pos = hitPos + new Vector3(0f, (NextJuiceFloat() - 0.5f) * 0.25f, 0f),
                    Vel = dirNorm * spd + right * spreadX + Vector3.Up * spreadY,
                    GroundY = groundY + 0.03f,
                    Radius = 0.85f + NextJuiceFloat() * 0.95f,
                    Age = 0f
                };
            }
        }

        private void TickBloodJuice(float dt)
        {
            PruneDeadFrameZombies();
            if (_bloodPoolMm != null) TickBloodPools(dt);
            if (_bloodSprayMm != null) TickBloodSprays(dt);
        }

        private void PruneDeadFrameZombies()
        {
            if (_visualDeadZombieIds.Count == 0) return;
            var zombies = _host?.LastFrame?.Zombies;
            if (zombies == null) return;
            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                if (_visualDeadZombieIds.Contains(z.Id)) { z.Health = 0f; z.State = "dead"; }
            }
        }

        private void TickBloodPools(float dt)
        {
            var vis = 0;
            for (var i = 0; i < MaxBloodPools; i++)
            {
                if (!_bloodPools[i].Active) continue;
                ref var p = ref _bloodPools[i];
                p.Age += dt;
                if (p.Age >= BloodPoolLifeSec) { p.Active = false; continue; }
                var t = Math.Clamp(p.Age / p.ExpandSec, 0f, 1f);
                var eased = 1f - (1f - t) * (1f - t);
                var rad = Mathf.Lerp(p.StartR, p.TargetR, eased);
                var col = ColBloodFresh.Lerp(ColBloodCoag, Math.Clamp(p.Age / 6.0f, 0f, 1f));
                var basis = new Basis(Vector3.Up, p.Yaw) * Basis.FromScale(new Vector3(rad * 2f, 1f, rad * 1.85f));
                _bloodPoolMm.SetInstanceTransform(vis, new Transform3D(basis, p.Pos));
                _bloodPoolMm.SetInstanceColor(vis++, col.SrgbToLinear());
            }
            ActiveBloodPoolCount = vis;
            _bloodPoolMm.VisibleInstanceCount = vis;
        }

        private void TickBloodSprays(float dt)
        {
            var vis = 0;
            for (var i = 0; i < MaxBloodSprays; i++)
            {
                if (!_bloodSprays[i].Active) continue;
                ref var s = ref _bloodSprays[i];
                s.Age += dt;
                if (s.Age >= BloodSprayLifeSec) { s.Active = false; continue; }
                s.Vel.Y -= GravityMps2 * dt;
                s.Pos += s.Vel * dt;
                if (s.Pos.Y <= s.GroundY) { s.Active = false; continue; }
                var sc = s.Radius * (1f - (s.Age / BloodSprayLifeSec) * 0.45f);
                _bloodSprayMm.SetInstanceTransform(vis, new Transform3D(Basis.FromScale(Vector3.One * sc), s.Pos));
                _bloodSprayMm.SetInstanceColor(vis++, ColBloodSpray.SrgbToLinear());
            }
            ActiveBloodSprayCount = vis;
            _bloodSprayMm.VisibleInstanceCount = vis;
        }

        private void ClearBloodJuice()
        {
            Array.Clear(_bloodPools, 0, MaxBloodPools);
            Array.Clear(_bloodSprays, 0, MaxBloodSprays);
            _visualZombieHp.Clear();
            _visualDeadZombieIds.Clear();
            ActiveBloodPoolCount = ActiveBloodSprayCount = 0;
            if (_bloodPoolMm != null) _bloodPoolMm.VisibleInstanceCount = 0;
            if (_bloodSprayMm != null) _bloodSprayMm.VisibleInstanceCount = 0;
        }

        private void ResetBloodJuiceRefs() { _bloodPoolMm = null; _bloodSprayMm = null; }
    }
}
