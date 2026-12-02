// GodotFirearmsBallisticsSystem.cs — Milestone G35: Tier-1 Firearms/Core ballistic runtime
// featuring swept gravity-drop projectiles, multi-pellet shotgun spread, cover penetration
// (WoodFence 0.65x / ConcreteWall stop vs rifle + G24 DestructibleBuildings damage), magazine/reload
// & jam/dry-click states, dynamic recoil bloom, and OutbreakHeatmap acoustic horde noise aggro.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Combat;
using Zombera.Combat.Firearms;
using Zombera.Core;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFirearmsBallisticsSystem
    {
        private const int MaxProjectiles = GodotBallisticsVfxAndReticle.PoolCapacity;
        private const float GravityMps2 = 9.81f;
        private const float DefaultZombieHeightM = 1.78f;
        private const float DefaultZombieRadiusM = 0.38f;

        private sealed class WeaponSlot
        {
            public readonly FirearmBallisticsProfile Profile;
            public readonly MagazineState Magazine;
            public readonly ReloadState Reload;
            public FireCadence Cadence;
            public RecoilBloom Bloom;
            public bool IsJammed;

            public WeaponSlot(FirearmBallisticsProfile profile, int? initialRounds = null, int? initialReserve = null)
            {
                Profile = profile;
                Magazine = new MagazineState(profile.MagSize, initialRounds ?? profile.MagSize, initialReserve ?? profile.InitialReserve);
                Reload = new ReloadState(Magazine);
                Cadence = new FireCadence(profile.FireMode, profile.RoundsPerMinute, burstCount: 1);
            }
        }

        private readonly BallisticProjectile[] _projectiles = new BallisticProjectile[MaxProjectiles];
        private readonly List<BallisticCoverSlab> _coverSlabs = new(16);
        private readonly List<Vector3> _syntheticZombies = new(16);
        private readonly FirearmAccuracyTuning _accuracyTuning = new();
        private readonly SystemRandomSource _rng = new(35035);
        private readonly GodotBallisticsVfxAndReticle _vfx = new();

        private WeaponSlot[] _slots;
        private GunshotNoiseThrottle _noiseThrottle;
        private ZomberaMain _host;
        private int _equippedIdx;
        private int _projCursor;
        private double _clockSec;
        private float _dryFlashTimer;

        public FirearmBallisticsProfile CurrentProfile => _slots[_equippedIdx].Profile;
        public MagazineState CurrentMagazine => _slots[_equippedIdx].Magazine;
        public ReloadState CurrentReload => _slots[_equippedIdx].Reload;
        public float CurrentBloomDeg => _slots[_equippedIdx].Bloom.Degrees;
        public float CurrentConeHalfAngleDeg { get; private set; } = 2.0f;
        public bool IsJammed => _slots[_equippedIdx].IsJammed;
        public int ActiveProjectileCount { get; private set; }
        public int DryClickCount { get; private set; }
        public int TotalPenetrations { get; private set; }
        public int TotalCoverStops { get; private set; }
        public int TotalZombieHits { get; private set; }
        public int TotalBuildingWallHits { get; private set; }
        public int LastAlertedZombies { get; private set; }
        public float LastHitDamage { get; private set; }
        public HitZoneKind LastHitZone { get; private set; }
        public GodotBallisticsVfxAndReticle Vfx => _vfx;

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            _slots = new WeaponSlot[FirearmBallisticsCatalog.WeaponCount];
            for (var i = 0; i < _slots.Length; i++)
                _slots[i] = new WeaponSlot(FirearmBallisticsCatalog.All[i]);
            _equippedIdx = 0;
            _vfx.Initialize(host);
            UpdateAimCone(false, 0f, false, FirearmStance.Upright);
        }

        public void EquipWeapon(FirearmArchetypeId id)
        {
            var next = (int)id;
            if (_slots == null || next < 0 || next >= _slots.Length) return;
            _slots[_equippedIdx].Reload.Cancel();
            _equippedIdx = next;
            UpdateAimCone(false, 0f, false, FirearmStance.Upright);
        }

        public void CycleWeapon(int delta)
        {
            if (_slots == null || _slots.Length == 0) return;
            EquipWeapon((FirearmArchetypeId)(((_equippedIdx + delta) % _slots.Length + _slots.Length) % _slots.Length));
        }

        public bool TryReload()
        {
            var slot = _slots[_equippedIdx];
            if (slot.IsJammed) { slot.IsJammed = false; return true; }
            return slot.Reload.TryStart(_clockSec, slot.Profile.ReloadSec);
        }

        public BallisticsFireResult FireShot(
            Vector3 muzzlePos, Vector3 aimDir, bool isAiming = false, float moveSpeedRatio = 0f,
            bool isSprinting = false, FirearmStance stance = FirearmStance.Upright,
            bool forceNoJam = false, bool injectNoise = true)
        {
            var slot = _slots[_equippedIdx];
            var p = slot.Profile;
            var coneDeg = UpdateAimCone(isAiming, moveSpeedRatio, isSprinting, stance);

            if (slot.Reload.IsReloading)
                return new BallisticsFireResult(false, 0, false, false, false, 0f, 0, coneDeg);

            if (slot.IsJammed)
            {
                DryClickCount++; _dryFlashTimer = 0.25f;
                return new BallisticsFireResult(false, 0, true, true, false, 0f, 0, coneDeg);
            }

            if (slot.Magazine.IsEmpty)
                return HandleEmptyTrigger(slot, coneDeg);

            if (!forceNoJam && _rng.NextFloat01() < p.JamChance)
            {
                slot.IsJammed = true; _dryFlashTimer = 0.35f;
                return new BallisticsFireResult(false, 0, true, true, false, 0f, 0, coneDeg);
            }

            slot.Magazine.TryConsumeRound();
            var dirNorm = aimDir.LengthSquared() > 1e-6f ? aimDir.Normalized() : Vector3.Forward;
            var spawned = SpawnPellets(muzzlePos, dirNorm, p, coneDeg);
            slot.Bloom.AddShot(p.RecoilPerShotDeg, p.MaxBloomDeg);
            coneDeg = UpdateAimCone(isAiming, moveSpeedRatio, isSprinting, stance);

            var right = dirNorm.Cross(Vector3.Up);
            var ejectDir = (right.LengthSquared() > 1e-4f ? right.Normalized() : Vector3.Right) - dirNorm * 0.25f;
            _vfx.TriggerMuzzleFlash(muzzlePos, p.IsSuppressed);
            _vfx.SpawnShellCasing(muzzlePos, ejectDir, p.Caliber, SampleGroundY(muzzlePos.X, muzzlePos.Z));

            var alerted = EmitAcousticImpulse(muzzlePos, p, injectNoise);
            return new BallisticsFireResult(true, spawned, false, false, false, p.NoiseRadiusM, alerted, coneDeg);
        }

        public void Tick(float dt)
        {
            if (_slots == null || dt <= 0f) return;
            var stepDt = Math.Clamp(dt, 0.001f, 0.10f);
            _clockSec += stepDt;
            if (_dryFlashTimer > 0f) _dryFlashTimer = MathF.Max(0f, _dryFlashTimer - stepDt);

            var slot = _slots[_equippedIdx];
            slot.Reload.Tick(_clockSec);
            slot.Bloom.Decay(stepDt, slot.Profile.BloomRecoveryDegPerSec);

            var player = _host?.LastFrame?.Player;
            var moveRatio = player != null ? Math.Clamp(player.Speed / 6.0f, 0f, 1f) : 0f;
            UpdateAimCone(false, moveRatio, moveRatio > 0.85f, FirearmStance.Upright);

            StepProjectiles(stepDt);
            PushReticleState(stepDt, slot);
        }

        private void PushReticleState(float stepDt, WeaponSlot slot)
        {
            var ov = _host?.LastFrame?.PlaytestOverlay;
            if (ov != null)
            {
                var wName = ov.EquippedWeapon ?? "";
                var unarmed = string.IsNullOrWhiteSpace(wName)
                    || wName.Equals("Unarmed", StringComparison.OrdinalIgnoreCase)
                    || wName.Equals("None", StringComparison.OrdinalIgnoreCase);
                var melee = !unarmed && (ov.MagCapacity <= 0 || IsLikelyMeleeWeaponName(wName));
                if (unarmed || melee)
                {
                    _vfx.Update(stepDt, 1.2f, melee ? "MELEE" : "", -1, 0, 0, false, 0f, false, false);
                    return;
                }
                var tag = ResolveFirearmShortTag(wName, slot.Profile.ShortTag);
                _vfx.Update(
                    stepDt, CurrentConeHalfAngleDeg, tag,
                    ov.MagRounds, ov.MagCapacity, ov.ReserveRounds,
                    slot.Reload.IsReloading, slot.Reload.Progress01(_clockSec), slot.IsJammed, _dryFlashTimer > 0f);
                return;
            }
            _vfx.Update(
                stepDt, CurrentConeHalfAngleDeg, slot.Profile.ShortTag,
                slot.Magazine.Rounds, slot.Magazine.Capacity, slot.Magazine.Reserve,
                slot.Reload.IsReloading, slot.Reload.Progress01(_clockSec), slot.IsJammed, _dryFlashTimer > 0f);
        }

        private static bool IsLikelyMeleeWeaponName(string name)
        {
            var n = name.ToLowerInvariant();
            return n.Contains("axe") || n.Contains("hatchet") || n.Contains("machete") || n.Contains("knife")
                || n.Contains("blade") || n.Contains("katana") || n.Contains("sword") || n.Contains("bat")
                || n.Contains("club") || n.Contains("crowbar") || n.Contains("spear") || n.Contains("lance")
                || n.Contains("hammer") || n.Contains("sledge") || n.Contains("pan") || n.Contains("cue")
                || n.Contains("pipe") || n.Contains("wrench") || n.Contains("shovel") || n.Contains("melee");
        }

        private static string ResolveFirearmShortTag(string weaponName, string fallbackTag)
        {
            var n = (weaponName ?? "").ToLowerInvariant();
            if (n.Contains("shotgun") || n.Contains("12g")) return "12G";
            if (n.Contains("sniper") || n.Contains("50") || n.Contains("308") || n.Contains("m14") || n.Contains("rifle")) return ".308";
            if (n.Contains("smg") || n.Contains("uzi") || n.Contains("mp5")) return "SMG";
            if (n.Contains("22") || n.Contains("suppressed")) return ".22";
            if (n.Contains("revolver") || n.Contains("magnum")) return ".357";
            if (n.Contains("crossbow") || n.Contains("bow")) return "BOLT";
            return fallbackTag;
        }

        public void Dispose() => _vfx.Dispose();

        public void FireVisualShot(Vector3 muzzlePos, Vector3 aimDir, float rangeM = 32f)
        {
            if (_slots == null) return;
            var p = _slots[_equippedIdx].Profile;
            var dirNorm = aimDir.LengthSquared() > 1e-6f ? aimDir.Normalized() : Vector3.Forward;
            var maxRange = Math.Clamp(rangeM, 2f, 64f);
            var endPos = muzzlePos + dirNorm * maxRange;
            if (TryResolveVisualZombieHit(muzzlePos, ref dirNorm, maxRange, out var hitPos, out var zombieId))
            {
                endPos = hitPos; TotalZombieHits++; LastHitDamage = p.BaseDamage; LastHitZone = HitZoneKind.Torso;
                var lethal = (TotalZombieHits % 3) == 0;
                _vfx.SpawnHitmarker();
                _vfx.SpawnImpactBurst(hitPos, -dirNorm, CoverMaterialKind.None);
                _host?.GoreSystem?.ApplyHitGore(zombieId, hitPos, dirNorm, p.BaseDamage, lethal ? GoreZone.Head : GoreZone.LeftArm, false, lethal);
            }
            var right = dirNorm.Cross(Vector3.Up);
            var ejectDir = (right.LengthSquared() > 1e-4f ? right.Normalized() : Vector3.Right) - dirNorm * 0.25f;
            _vfx.TriggerMuzzleFlash(muzzlePos, p.IsSuppressed);
            _vfx.SpawnTracer(muzzlePos, endPos, p.IsSuppressed);
            _vfx.SpawnShellCasing(muzzlePos, ejectDir, p.Caliber, SampleGroundY(muzzlePos.X, muzzlePos.Z));
        }

        private bool TryResolveVisualZombieHit(Vector3 muzzlePos, ref Vector3 dirNorm, float maxRange, out Vector3 hitPos, out int zombieId)
        {
            hitPos = Vector3.Zero; zombieId = -1;
            var zombies = _host?.LastFrame?.Zombies;
            var aimXZ = new Vector2(dirNorm.X, dirNorm.Z);
            if (zombies == null || zombies.Count == 0 || aimXZ.LengthSquared() < 1e-6f) return false;
            aimXZ = aimXZ.Normalized();
            float bestScore = float.MaxValue, capRange = MathF.Min(maxRange, 24f);
            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                var toXZ = new Vector2(z.X - muzzlePos.X, z.Z - muzzlePos.Z);
                var dist = toXZ.Length();
                if (dist < 0.4f || dist > capRange) continue;
                var dot = aimXZ.Dot(toXZ / dist);
                if (dot < 0.65f) continue;
                var score = dist * (1.35f - dot);
                if (score >= bestScore) continue;
                bestScore = score; zombieId = z.Id; hitPos = new Vector3(z.X, SampleGroundY(z.X, z.Z) + 1.32f, z.Z);
            }
            if (zombieId < 0) return false;
            var delta = hitPos - muzzlePos;
            if (delta.LengthSquared() > 1e-6f) dirNorm = delta.Normalized();
            return true;
        }

        private BallisticsFireResult HandleEmptyTrigger(WeaponSlot slot, float coneDeg)
        {
            var attempt = EmptyMagazineResponse.ShouldAttemptReload(true, slot.Magazine.IsFull, slot.Reload.IsReloading, slot.Magazine.Reserve);
            var reloaded = attempt && slot.Reload.TryStart(_clockSec, slot.Profile.ReloadSec);
            var dry = EmptyMagazineResponse.ShouldPublishDryFire(reloaded, slot.Reload.IsReloading);
            if (dry) { DryClickCount++; _dryFlashTimer = 0.25f; }
            return new BallisticsFireResult(false, 0, dry, false, reloaded, 0f, 0, coneDeg);
        }

        private float UpdateAimCone(bool isAiming, float moveSpeedRatio, bool isSprinting, FirearmStance stance)
        {
            var slot = _slots[_equippedIdx];
            var preset = FirearmAccuracyPresets.For(slot.Profile.FirearmClass);
            var inputs = new FirearmAccuracyInputs(
                0.45f, 0.50f, preset?.BaseSpreadDegrees ?? 2.0f, moveSpeedRatio, isSprinting,
                stance, 0.85f, isAiming, slot.Bloom.Degrees);
            CurrentConeHalfAngleDeg = preset != null
                ? FirearmAccuracyModel.ComputeConeHalfAngleDegrees(in inputs, preset, _accuracyTuning)
                : FirearmAccuracyModel.ComputeConeHalfAngleDegrees(in inputs, _accuracyTuning);
            return CurrentConeHalfAngleDeg;
        }

        private int SpawnPellets(Vector3 muzzlePos, Vector3 aimDir, FirearmBallisticsProfile p, float coneDeg)
        {
            var centre = ShotPattern.SampleCentre(_rng, coneDeg);
            var aimAxis = new Float3(aimDir.X, aimDir.Y, aimDir.Z);
            var count = Math.Max(1, p.PelletCount);

            for (var i = 0; i < count; i++)
            {
                var pelletLocal = count > 1
                    ? ShotPattern.SamplePellet(_rng, centre, p.PelletSpreadDeg)
                    : new Float3(centre.X, centre.Y, centre.Z);
                var w = ShotGeometry.RotateOntoAxis(new ConeDirection(pelletLocal.X, pelletLocal.Y, pelletLocal.Z), aimAxis).Normalized();
                var dir = new Vector3(w.X, w.Y, w.Z);
                SpawnProjectile(muzzlePos, dir, p);
                _vfx.SpawnTracer(muzzlePos, muzzlePos + dir * MathF.Min(16f, p.MuzzleVelocityMps * 0.035f), p.IsSuppressed);
            }
            return count;
        }

        private void SpawnProjectile(Vector3 origin, Vector3 dir, FirearmBallisticsProfile p)
        {
            var idx = _projCursor;
            _projCursor = (_projCursor + 1) % MaxProjectiles;
            _projectiles[idx] = new BallisticProjectile
            {
                Active = true, Pos = origin, PrevPos = origin, Vel = dir * p.MuzzleVelocityMps,
                BaseDamage = p.BaseDamage, DamageScale = 1.0f, RemainingPenetration = p.PenetrationPower,
                EffectiveRangeM = p.EffectiveRangeM, MaxRangeM = p.MaxRangeM, MinFalloffMult = p.MinFalloffMult,
                MaxLifeSec = Math.Clamp(p.MaxRangeM / MathF.Max(60f, p.MuzzleVelocityMps), 0.35f, 2.5f),
                GravityScale = p.GravityScale, Archetype = p.Id
            };
        }

        private void StepProjectiles(float dt)
        {
            var active = 0;
            for (var i = 0; i < MaxProjectiles; i++)
            {
                if (!_projectiles[i].Active) continue;
                if (StepOneProjectile(ref _projectiles[i], dt)) active++;
            }
            ActiveProjectileCount = active;
        }

        private bool StepOneProjectile(ref BallisticProjectile pr, float dt)
        {
            pr.AgeSec += dt;
            if (pr.AgeSec >= pr.MaxLifeSec || pr.DistanceTraveledM >= pr.MaxRangeM) { pr.Active = false; return false; }

            pr.PrevPos = pr.Pos;
            pr.Vel.Y -= GravityMps2 * pr.GravityScale * dt;
            var seg = pr.Vel * dt;
            var segLen = seg.Length();
            if (segLen < 1e-4f) { pr.Active = false; return false; }
            var nextPos = pr.Pos + seg;
            var dir = seg / segLen;

            if (TryResolveCoverStep(ref pr, pr.PrevPos, dir, segLen) && !pr.Active) return false;
            if (TryResolveZombieStep(ref pr, pr.PrevPos, dir, segLen)) { pr.Active = false; return false; }

            var floorY = SampleGroundY(nextPos.X, nextPos.Z);
            if (nextPos.Y <= floorY)
            {
                _vfx.SpawnImpactBurst(new Vector3(nextPos.X, floorY, nextPos.Z), Vector3.Up, CoverMaterialKind.None);
                pr.Active = false;
                return false;
            }

            pr.Pos = nextPos;
            pr.DistanceTraveledM += segLen;
            _vfx.SpawnTracer(pr.PrevPos, pr.Pos, FirearmBallisticsCatalog.For(pr.Archetype).IsSuppressed);
            return true;
        }

        private bool TryResolveCoverStep(ref BallisticProjectile pr, Vector3 origin, Vector3 dir, float segLen)
        {
            for (var i = 0; i < _coverSlabs.Count; i++)
            {
                var slab = _coverSlabs[i];
                if (!IntersectSegmentAabb(origin, dir, segLen, slab.Center - slab.HalfExtents, slab.Center + slab.HalfExtents, out var tHit, out var normal))
                    continue;
                ApplyCoverHit(ref pr, origin + dir * tHit, normal, slab.Material, slab.BuildingIndex);
                return true;
            }
            return _coverSlabs.Count == 0 && TryResolveNearbyBuildingStep(ref pr, origin, dir, segLen);
        }

        private bool TryResolveNearbyBuildingStep(ref BallisticProjectile pr, Vector3 origin, Vector3 dir, float segLen)
        {
            var buildings = _host?.LastFrame?.NearbyBuildings;
            if (buildings == null || buildings.Count == 0) return false;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var half = new Vector3(MathF.Max(1.5f, b.Width * 0.5f), MathF.Max(1.5f, b.Height * 0.5f), MathF.Max(1.5f, b.Depth * 0.5f));
                var center = new Vector3(b.X, b.Y + half.Y, b.Z);
                if (!IntersectSegmentAabb(origin, dir, segLen, center - half, center + half, out var tHit, out var normal))
                    continue;
                ApplyCoverHit(ref pr, origin + dir * tHit, normal, CoverMaterialKind.ConcreteWall, b.BuildingIdx);
                return true;
            }
            return false;
        }

        private void ApplyCoverHit(ref BallisticProjectile pr, Vector3 hitPos, Vector3 normal, CoverMaterialKind mat, int bldgIdx)
        {
            _vfx.SpawnImpactBurst(hitPos, normal, mat);
            if (mat == CoverMaterialKind.ConcreteWall && _host?.DestructibleBuildings != null)
            {
                var wallDmg = pr.BaseDamage * pr.DamageScale * 0.45f;
                var ev = bldgIdx >= 0
                    ? _host.DestructibleBuildings.DamageBuildingByIndex(bldgIdx, StructuralPartKind.WallNorth, wallDmg, BuildingDamageSource.Firearm, hitPos)
                    : _host.DestructibleBuildings.DamageBuildingAtPoint(hitPos, wallDmg, BuildingDamageSource.Firearm);
                if (ev.HasValue) TotalBuildingWallHits++;
            }

            var penetrated = BallisticsCoverRules.EvaluatePenetration(mat, pr.RemainingPenetration, pr.DamageScale, out var nextDmg, out var nextPen);
            _vfx.SpawnCoverPenetrationBurst(hitPos, normal, pr.Vel, mat, penetrated);
            if (penetrated)
            {
                pr.DamageScale = nextDmg; pr.RemainingPenetration = nextPen; pr.Penetrations++;
                TotalPenetrations++;
                return;
            }
            pr.Active = false; TotalCoverStops++;
        }

        private bool TryResolveZombieStep(ref BallisticProjectile pr, Vector3 origin, Vector3 dir, float segLen)
        {
            var zombies = _host?.LastFrame?.Zombies;
            if (zombies == null || zombies.Count == 0) return false;
            var fOrigin = new Float3(origin.X, origin.Y, origin.Z);
            var fDir = new Float3(dir.X, dir.Y, dir.Z);

            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                if (!ShotGeometry.TryIntersectCapsule(fOrigin, fDir, new Float3(z.X, z.Y, z.Z), DefaultZombieHeightM, DefaultZombieRadiusM, out var dist))
                    continue;
                if (dist > segLen) continue;
                var hitPos = origin + dir * dist;
                var zone = BallisticsCoverRules.ResolveHitZone(hitPos.Y, z.Y, DefaultZombieHeightM);
                var falloff = FirearmDamageFalloff.Multiplier(pr.DistanceTraveledM + dist, pr.EffectiveRangeM, pr.MaxRangeM, pr.MinFalloffMult);
                LastHitDamage = pr.BaseDamage * pr.DamageScale * falloff * BallisticsCoverRules.HitZoneMultiplier(zone);
                LastHitZone = zone; TotalZombieHits++; _vfx.SpawnHitmarker();
                _vfx.SpawnImpactBurst(hitPos, -dir, CoverMaterialKind.None);
                return true;
            }
            return false;
        }

        private int EmitAcousticImpulse(Vector3 pos, FirearmBallisticsProfile p, bool injectNoise)
        {
            if (injectNoise && _host?.OutbreakHeatmap != null && _noiseThrottle.TryPublish(_clockSec, p.NoiseRadiusM, 0.12f, out _))
                _host.OutbreakHeatmap.TriggerNoiseEvent(pos.X, pos.Z, p.NoiseDecibels, $"Gunshot {p.ShortTag}");

            var rSq = p.NoiseRadiusM * p.NoiseRadiusM;
            var alerted = CountInRadius(_syntheticZombies, pos, rSq);
            var liveZombies = _host?.LastFrame?.Zombies;
            if (liveZombies != null)
            {
                for (var i = 0; i < liveZombies.Count; i++)
                {
                    var dx = liveZombies[i].X - pos.X; var dz = liveZombies[i].Z - pos.Z;
                    if (dx * dx + dz * dz <= rSq) alerted++;
                }
            }
            LastAlertedZombies = alerted;
            return alerted;
        }

        private static int CountInRadius(List<Vector3> pts, Vector3 origin, float rSq)
        {
            var n = 0;
            for (var i = 0; i < pts.Count; i++) { float dx = pts[i].X - origin.X, dz = pts[i].Z - origin.Z; if (dx * dx + dz * dz <= rSq) n++; }
            return n;
        }

        private float SampleGroundY(float x, float z) => _host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f;

        private static bool IntersectSegmentAabb(
            Vector3 origin, Vector3 dir, float segLen, Vector3 min, Vector3 max, out float tHit, out Vector3 normal)
        {
            tHit = 0f; normal = Vector3.Up;
            float tMin = 0f, tMax = segLen;
            var hitNormal = Vector3.Up;
            if (!ClipSlabAxis(origin.X, dir.X, min.X, max.X, Vector3.Right, ref tMin, ref tMax, ref hitNormal)) return false;
            if (!ClipSlabAxis(origin.Y, dir.Y, min.Y, max.Y, Vector3.Up, ref tMin, ref tMax, ref hitNormal)) return false;
            if (!ClipSlabAxis(origin.Z, dir.Z, min.Z, max.Z, Vector3.Back, ref tMin, ref tMax, ref hitNormal)) return false;
            tHit = tMin; normal = hitNormal;
            return tHit >= 0f && tHit <= segLen;
        }

        private static bool ClipSlabAxis(
            float o, float d, float lo, float hi, Vector3 axis, ref float tMin, ref float tMax, ref Vector3 hitNormal)
        {
            if (MathF.Abs(d) < 1e-6f) return o >= lo && o <= hi;
            var inv = 1f / d;
            var t1 = (lo - o) * inv; var t2 = (hi - o) * inv; var sign = -1f;
            if (t1 > t2) { (t1, t2) = (t2, t1); sign = 1f; }
            if (t1 > tMin) { tMin = t1; hitNormal = axis * sign; }
            if (t2 < tMax) tMax = t2;
            return tMin <= tMax;
        }
    }
}
