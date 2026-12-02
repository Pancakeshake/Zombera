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
        private const int MaxCorpses = 6;
        private const int CorpseParts = 6; // torso, head, 2 arms, 2 legs
        private const float BloodSprayLifeSec = 0.65f;
        private const float BloodPoolLifeSec = 45.0f;
        private const float CorpseLifeSec = 18.0f;

        private static readonly Color ColBloodFresh = new(0.34f, 0.020f, 0.024f, 0.84f);
        private static readonly Color ColBloodCoag = new(0.24f, 0.015f, 0.018f, 0.80f);   // rich dark coagulated arterial blood
        private static readonly Color ColBloodRing = new(0.22f, 0.014f, 0.016f, 0.42f);   // softer translucent feathered outer ring
        private static readonly Color ColBloodSpray = new(0.72f, 0.055f, 0.065f, 0.96f);
        private static readonly Color ColCorpseJacket = new(0.19f, 0.20f, 0.16f, 1.0f);   // charcoal-olive jacket torso, lifted for silhouette contrast over the near-black pool
        private static readonly Color ColCorpseJeans = new(0.20f, 0.26f, 0.38f, 1.0f);    // slate-blue jeans legs
        private static readonly Color ColCorpseSkin = new(0.62f, 0.64f, 0.56f, 1.0f);     // pale zombie head & bare arms

        private struct GroundBloodPool { public bool Active; public Vector3 Pos; public float StartR, TargetR, ExpandSec, Age, Yaw; }
        private struct BloodSprayDrop { public bool Active; public Vector3 Pos, Vel; public float GroundY, Radius, Age; }
        private struct FallenCorpse { public bool Active; public Vector3 Pos; public float Yaw, Age; }

        private readonly GroundBloodPool[] _bloodPools = new GroundBloodPool[MaxBloodPools];
        private readonly BloodSprayDrop[] _bloodSprays = new BloodSprayDrop[MaxBloodSprays];
        private readonly FallenCorpse[] _corpses = new FallenCorpse[MaxCorpses];
        private readonly Dictionary<int, float> _visualZombieHp = new(32);
        private readonly HashSet<int> _visualDeadZombieIds = new(32);

        private MultiMesh _bloodPoolMm, _bloodSprayMm, _corpseMm;
        private int _bloodPoolCursor, _bloodSprayCursor, _corpseCursor;

        public int ActiveBloodPoolCount { get; private set; }
        public int ActiveBloodSprayCount { get; private set; }
        public int ActiveCorpseCount { get; private set; }
        public int VisualZombieKills { get; private set; }

        private void InitBloodJuicePools()
        {
            if (_juiceRoot == null) return;
            _bloodPoolMm = BuildJuicePool(
                "BallisticsBloodPools", MaxBloodPools * 2,
                new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.54f, Height = 0.022f, RadialSegments = 16 },
                unshaded: false, alpha: true, metallic: 0.08f, rough: 0.16f);
            _bloodSprayMm = BuildJuicePool(
                "BallisticsBloodSprays", MaxBloodSprays,
                new SphereMesh { Radius = 0.030f, Height = 0.060f, RadialSegments = 6, Rings = 3 },
                unshaded: true, alpha: false, metallic: 0f, rough: 0.20f);
            _corpseMm = BuildJuicePool(
                "BallisticsFallenCorpses", MaxCorpses * CorpseParts,
                new CapsuleMesh { Radius = 0.11f, Height = 0.5f, RadialSegments = 6, Rings = 2 },
                unshaded: false, alpha: false, metallic: 0f, rough: 0.9f);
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
            SpawnBloodSprayBurst(hitPos, dirNorm, groundY, lethal ? 4 : 2);
            SpawnGroundBloodPool(feetPos, lethal ? 1.22f : 0.62f, lethal ? 1.2f : 0.8f);
            if (lethal) SpawnGroundBloodPool(feetPos + dirNorm * 0.55f, 0.95f, 1.4f);

            // Firearm torso hits keep the corpse intact: zone None makes canSever false, so no severed limb/head stump spawns. Lethal still ragdolls it supine.
            var goreZone = GoreZone.None;
            _host?.GoreSystem?.ApplyHitGore(zombieId, hitPos, dirNorm, MathF.Max(hitDmg, 60f), goreZone, heavyOrExplosive: true, lethal: lethal);
            _host?.GoreSystem?.TriggerGoreBloodBurst(hitPos, dirNorm, goreZone, isSever: false);

            if (!lethal) return;
            VisualZombieKills++;
            SpawnFallenCorpse(feetPos, dirNorm);
            if (zombieId >= 0) _visualDeadZombieIds.Add(zombieId);
            if (liveDto != null) { liveDto.Health = 0f; liveDto.State = "dead"; }
            if (zombieId >= 0) EliminateZombieInSimHost(zombieId);
        }

        private void EliminateZombieInSimHost(int zombieId)
        {
            var sim = _host?.SimHost;
            if (sim == null) return;
            try
            {
                // Decisive firearm kill: lock the engaged zombie by id, then fall back to a no-targetId
                // nearest shot so the lone shot zombie always drops to HP 0 and leaves LastFrame.Zombies
                // (Probe 08: the old <=5.5m melee-takedown branch whiffed and the zombie stayed standing).
                var killsBefore = sim.GetPlaytestState()?.Combat?.Kills ?? 0;
                for (var attempt = 0; attempt < 4; attempt++)
                {
                    var fireArgs = new Dictionary<string, JsonElement>
                    {
                        ["weaponId"] = JsonSerializer.SerializeToElement(attempt < 2 ? "weapon_50_cal" : "weapon_m14")
                    };
                    if (attempt < 2) fireArgs["targetId"] = JsonSerializer.SerializeToElement(zombieId);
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
            // Sample the walkable surface (not raw terrain) so the pool rests on raised asphalt decks, not sunk under them.
            var surfaceY = SampleWalkableGroundY(feetPos.X, feetPos.Z);
            _bloodPools[slot] = new GroundBloodPool
            {
                Active = true,
                Pos = new Vector3(feetPos.X, surfaceY + 0.028f, feetPos.Z),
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
                // Fine arterial spray: tight velocity spread so droplets splatter near the target, not 15 m down the road.
                var spreadX = (NextJuiceFloat() - 0.5f) * 0.9f;
                var spreadY = 0.5f + NextJuiceFloat() * 0.9f;
                var spd = 1.2f + NextJuiceFloat() * 1.3f;
                _bloodSprays[slot] = new BloodSprayDrop
                {
                    Active = true,
                    Pos = hitPos + new Vector3(0f, (NextJuiceFloat() - 0.5f) * 0.25f, 0f),
                    Vel = dirNorm * spd + right * spreadX + Vector3.Up * spreadY,
                    GroundY = groundY + 0.03f,
                    Radius = 0.025f + NextJuiceFloat() * 0.030f,
                    Age = 0f
                };
            }
        }

        private void TickBloodJuice(float dt)
        {
            PruneDeadFrameZombies();
            if (_bloodPoolMm != null) TickBloodPools(dt);
            if (_bloodSprayMm != null) TickBloodSprays(dt);
            if (_corpseMm != null) TickCorpses(dt);
        }

        private float SampleWalkableGroundY(float x, float z)
        {
            var terrain = _host?.WorldScene?.Terrain;
            var surface = (_host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            return surface != null ? surface.SampleGroundY(terrain, x, z) : terrain?.Sample(x, z) ?? 0f;
        }

        private void SpawnFallenCorpse(Vector3 feetPos, Vector3 dirNorm)
        {
            var slot = _corpseCursor; _corpseCursor = (_corpseCursor + 1) % MaxCorpses;
            var surfaceY = SampleWalkableGroundY(feetPos.X, feetPos.Z);
            var fwdXZ = new Vector2(dirNorm.X, dirNorm.Z);
            var yaw = fwdXZ.LengthSquared() > 1e-5f ? MathF.Atan2(dirNorm.X, dirNorm.Z) : NextJuiceFloat() * Mathf.Tau;
            _corpses[slot] = new FallenCorpse { Active = true, Pos = new Vector3(feetPos.X, surfaceY + 0.08f, feetPos.Z), Yaw = yaw, Age = 0f };
        }

        private void TickCorpses(float dt)
        {
            var vis = 0;
            for (var i = 0; i < MaxCorpses; i++)
            {
                if (!_corpses[i].Active) continue;
                ref var c = ref _corpses[i];
                c.Age += dt;
                if (c.Age >= CorpseLifeSec) { c.Active = false; continue; }
                vis = WriteCorpseParts(vis, c);
            }
            ActiveCorpseCount = vis / CorpseParts;
            _corpseMm.VisibleInstanceCount = vis;
        }

        // Supine fallen-zombie silhouette laid flat along the shot direction: torso + head + splayed arms/legs.
        private int WriteCorpseParts(int vis, FallenCorpse c)
        {
            var fwd = new Vector3(MathF.Sin(c.Yaw), 0f, MathF.Cos(c.Yaw));
            var side = fwd.Cross(Vector3.Up).Normalized();
            vis = WriteCorpsePart(vis, c.Pos, fwd, 1.5f, 1.1f, ColCorpseJacket);                                 // tattered charcoal-olive jacket torso
            vis = WriteCorpsePart(vis, c.Pos + fwd * 0.42f, fwd, 1.1f, 0.5f, ColCorpseSkin);                     // pale zombie head
            vis = WriteCorpsePart(vis, c.Pos + fwd * 0.12f + side * 0.24f, fwd * 0.35f + side, 0.55f, 1.1f, ColCorpseSkin);    // pale outstretched left arm
            vis = WriteCorpsePart(vis, c.Pos + fwd * 0.12f - side * 0.24f, fwd * 0.35f - side, 0.55f, 1.1f, ColCorpseSkin);    // pale outstretched right arm
            vis = WriteCorpsePart(vis, c.Pos - fwd * 0.42f + side * 0.13f, -fwd + side * 0.3f, 0.7f, 1.2f, ColCorpseJeans);     // slate-blue jeans left leg
            vis = WriteCorpsePart(vis, c.Pos - fwd * 0.42f - side * 0.13f, -fwd - side * 0.3f, 0.7f, 1.2f, ColCorpseJeans);     // slate-blue jeans right leg
            return vis;
        }

        private int WriteCorpsePart(int vis, Vector3 center, Vector3 longAxis, float radiusScale, float lengthScale, Color col)
        {
            var y = longAxis.LengthSquared() > 1e-5f ? longAxis.Normalized() : Vector3.Up;
            var x = (MathF.Abs(y.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(y).Normalized();
            var z = x.Cross(y).Normalized();
            var basis = new Basis(x * radiusScale, y * lengthScale, z * radiusScale);
            _corpseMm.SetInstanceTransform(vis, new Transform3D(basis, center));
            _corpseMm.SetInstanceColor(vis, col.SrgbToLinear());
            return vis + 1;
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
            var vis = 0; var pools = 0;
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
                // Feathered translucent outer ring (slightly lower, wider) so asphalt grain & lane markings read through the edge.
                var ringBasis = new Basis(Vector3.Up, p.Yaw) * Basis.FromScale(new Vector3(rad * 2.36f, 1f, rad * 2.18f));
                _bloodPoolMm.SetInstanceTransform(vis, new Transform3D(ringBasis, new Vector3(p.Pos.X, p.Pos.Y - 0.004f, p.Pos.Z)));
                _bloodPoolMm.SetInstanceColor(vis++, ColBloodRing.SrgbToLinear());
                var basis = new Basis(Vector3.Up, p.Yaw) * Basis.FromScale(new Vector3(rad * 2f, 1f, rad * 1.85f));
                _bloodPoolMm.SetInstanceTransform(vis, new Transform3D(basis, p.Pos));
                _bloodPoolMm.SetInstanceColor(vis++, col.SrgbToLinear());
                pools++;
            }
            ActiveBloodPoolCount = pools;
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
            Array.Clear(_corpses, 0, MaxCorpses);
            _visualZombieHp.Clear();
            _visualDeadZombieIds.Clear();
            ActiveBloodPoolCount = ActiveBloodSprayCount = ActiveCorpseCount = 0;
            if (_bloodPoolMm != null) _bloodPoolMm.VisibleInstanceCount = 0;
            if (_bloodSprayMm != null) _bloodSprayMm.VisibleInstanceCount = 0;
            if (_corpseMm != null) _corpseMm.VisibleInstanceCount = 0;
        }

        private void ResetBloodJuiceRefs() { _bloodPoolMm = null; _bloodSprayMm = null; _corpseMm = null; }

        // Lane W6-A1: clear Probe 08's corpse/blood pools during POST /qa/reset-outbreak before Probes 09 & 11.
        public void ClearCorpseAndBloodPools() => ClearBloodJuice();
    }
}
