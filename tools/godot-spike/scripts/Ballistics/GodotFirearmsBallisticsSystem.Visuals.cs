// GodotFirearmsBallisticsSystem.Visuals.cs — Lane L4: Exact tracer-to-target-hit convergence,
// live RightHand barrel muzzle resolution, zero-GC pooled muzzle starburst + gunpowder smoke puff +
// brass shell casing ejection arc (CastShadow=Off, .SrgbToLinear() inline), and KI_Gun_Reload sync.

using System;
using Godot;
using Zombera.Combat.Firearms;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFirearmsBallisticsSystem
    {
        private const int MaxJuiceFlashes = 8;
        private const int MaxSmokePuffs = 32;
        private const int MaxBrassCasings = 48;
        private const float MuzzleBurstLifeSec = 0.06f;
        private const float SmokePuffLifeSec = 0.30f;
        private const float BrassCasingLifeSec = 2.60f;
        private const float ZombieAimHeightM = 1.35f;

        private static readonly Aabb JuiceBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColBurstCore = new(1.00f, 0.94f, 0.68f, 1.0f);
        private static readonly Color ColBurstOuter = new(1.00f, 0.64f, 0.18f, 1.0f);
        private static readonly Color ColSmokeWarm = new(0.68f, 0.66f, 0.63f, 0.24f);
        private static readonly Color ColBrassGold = new(0.92f, 0.74f, 0.28f, 1.0f);
        private static readonly string[] PistolReloadAnimClips = { "combat/KI_Gun_Reload", "combat/KI_Rifle_Reload", "Reload" };
        private static readonly string[] RifleReloadAnimClips = { "combat/KI_Rifle_Reload", "combat/KI_AR_Reload", "combat/KI_Gun_Reload", "Reload" };

        private struct MuzzleBurstParticle { public bool Active, Suppressed; public Vector3 Pos, Dir; public float Age, Life; }
        private struct SmokePuffParticle { public bool Active; public Vector3 Pos, Vel; public float Age, Life, StartScale; }
        private struct BrassCasingArc { public bool Active; public Vector3 Pos, Vel, Euler, Spin; public float GroundY, Age, Life; }

        private readonly MuzzleBurstParticle[] _bursts = new MuzzleBurstParticle[MaxJuiceFlashes];
        private readonly SmokePuffParticle[] _smokePuffs = new SmokePuffParticle[MaxSmokePuffs];
        private readonly BrassCasingArc[] _brassCasings = new BrassCasingArc[MaxBrassCasings];

        private Node3D _juiceRoot;
        private MultiMesh _burstMm, _smokeMm, _brassMm;
        private Skeleton3D _cachedPlayerSkel;
        private Node3D _cachedMuzzleSocket;
        private int _cachedRightHandBone = -1;
        private int _burstCursor, _smokeCursor, _brassCursor;
        private int _lastObservedOverlayMag = -1;
        private bool _wasSimReloading;
        private float _simReloadPollTimer;
        private uint _juiceRng = 0xB411571Cu;

        public Vector3 LastTracerStart { get; private set; }
        public Vector3 LastTracerEnd { get; private set; }
        public Vector3 LastHitTargetPos { get; private set; }
        public float LastTracerHitDeltaM { get; private set; }
        public bool ReloadAnimTriggered { get; private set; }
        public int ReloadAnimTriggerCount { get; private set; }
        public int ActiveSmokePuffCount { get; private set; }
        public int ActiveBrassCasingCount { get; private set; }
        public int TotalMuzzleBursts { get; private set; }

        public void FireVisualShot(Vector3 muzzlePos, Vector3 aimDir, float rangeM = 32f)
        {
            if (_slots == null) return;
            var slot = _slots[_equippedIdx];
            var p = slot.Profile;
            var dirNorm = aimDir.LengthSquared() > 1e-6f ? aimDir.Normalized() : Vector3.Forward;
            var maxRange = Math.Clamp(rangeM, 2f, 64f);
            var exactMuzzle = ResolveLiveMuzzleOrigin(muzzlePos, dirNorm);
            ReactCivilians(exactMuzzle, dirNorm);

            Vector3 endPos;
            if (TryResolveVisualZombieHit(exactMuzzle, ref dirNorm, maxRange, out var hitPos, out var zombieId, out var liveZombie))
            {
                endPos = hitPos;
                TotalZombieHits++; LastHitDamage = MathF.Max(p.BaseDamage, 45f); LastHitZone = HitZoneKind.Torso;
                _vfx.SpawnHitmarker();
                _vfx.SpawnImpactBurst(hitPos, -dirNorm, CoverMaterialKind.None);
                ApplyVisualZombieDamageAndGore(zombieId, hitPos, dirNorm, p.BaseDamage, liveZombie);
            }
            else if (TryResolveVisualCoverOrBuildingHit(exactMuzzle, dirNorm, maxRange, out var coverPos, out var coverNorm, out var coverMat))
            {
                endPos = coverPos;
                _vfx.SpawnImpactBurst(coverPos, coverNorm, coverMat);
            }
            else
            {
                endPos = exactMuzzle + dirNorm * maxRange;
            }

            LastTracerStart = exactMuzzle;
            LastTracerEnd = endPos;
            LastHitTargetPos = endPos;
            LastTracerHitDeltaM = LastTracerEnd.DistanceTo(LastHitTargetPos);

            var right = dirNorm.Cross(Vector3.Up);
            var ejectDir = (right.LengthSquared() > 1e-4f ? right.Normalized() : Vector3.Right) - dirNorm * 0.25f;
            var groundY = SampleGroundY(exactMuzzle.X, exactMuzzle.Z);
            _vfx.TriggerMuzzleFlash(exactMuzzle, p.IsSuppressed);
            _vfx.SpawnShellCasing(exactMuzzle, ejectDir, p.Caliber, groundY);
            SpawnShotJuice(exactMuzzle, dirNorm, p.IsSuppressed, groundY);

            if (!slot.Magazine.IsEmpty) slot.Magazine.TryConsumeRound();
            if (slot.Magazine.IsEmpty && slot.Magazine.Reserve > 0 && !slot.Reload.IsReloading)
                HandleEmptyTrigger(slot, CurrentConeHalfAngleDeg);
        }

        private Vector3 ResolveLiveMuzzleOrigin(Vector3 fallbackMuzzle, Vector3 dirNorm)
        {
            var playerRoot = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (playerRoot == null || !GodotObject.IsInstanceValid(playerRoot)) return fallbackMuzzle;
            if (fallbackMuzzle.DistanceSquaredTo(playerRoot.GlobalPosition) > 9.0f) return fallbackMuzzle;

            // Primary: the live weapon's own barrel socket, searched across the WHOLE player subtree
            // (it reparents under the active weapon when the gun swaps). Re-resolve each shot; a stale
            // node from the previous weapon is freed, so IsInstanceValid falls through to a fresh search.
            if (_cachedMuzzleSocket == null || !GodotObject.IsInstanceValid(_cachedMuzzleSocket))
                _cachedMuzzleSocket = playerRoot.FindChild("MuzzleSocket", true, false) as Node3D;
            if (_cachedMuzzleSocket != null && GodotObject.IsInstanceValid(_cachedMuzzleSocket))
                return _cachedMuzzleSocket.GlobalPosition;

            // Fallback: right-hand bone offset down the aim axis — keeps the origin at the hand, never the eye/camera.
            if (_cachedPlayerSkel == null || !GodotObject.IsInstanceValid(_cachedPlayerSkel))
            {
                _cachedPlayerSkel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(playerRoot);
                _cachedRightHandBone = _cachedPlayerSkel != null ? _cachedPlayerSkel.FindBone("RightHand") : -1;
            }
            if (_cachedPlayerSkel != null && _cachedRightHandBone >= 0)
                return _cachedPlayerSkel.ToGlobal(_cachedPlayerSkel.GetBoneGlobalPose(_cachedRightHandBone).Origin) + dirNorm * 0.24f;
            return fallbackMuzzle;
        }

        private bool TryResolveVisualZombieHit(
            Vector3 muzzlePos, ref Vector3 dirNorm, float maxRange, out Vector3 hitPos, out int zombieId, out ZomberaOrchHub.WorldSim.GameSimZombieDto liveZombie)
        {
            hitPos = Vector3.Zero; zombieId = -1; liveZombie = null;
            var aimXZ = new Vector2(dirNorm.X, dirNorm.Z);
            if (aimXZ.LengthSquared() < 1e-6f) return false;
            aimXZ = aimXZ.Normalized();

            float bestScore = float.MaxValue, capRange = MathF.Min(maxRange, 36f);
            var zombies = _host?.LastFrame?.Zombies;
            if (zombies != null)
            {
                for (var i = 0; i < zombies.Count; i++)
                {
                    var z = zombies[i];
                    if (z.Health <= 0f || IsVisuallyDeadZombie(z.Id) || string.Equals(z.State, "dead", StringComparison.OrdinalIgnoreCase)) continue;
                    if (EvaluateZombieCandidate(muzzlePos, aimXZ, capRange, z.X, SampleGroundY(z.X, z.Z) + ZombieAimHeightM, z.Z, ref bestScore, out var candPos))
                    { hitPos = candPos; zombieId = z.Id; liveZombie = z; }
                }
            }
            for (var i = 0; i < _syntheticZombies.Count; i++)
            {
                var z = _syntheticZombies[i];
                if (EvaluateZombieCandidate(muzzlePos, aimXZ, capRange, z.X, z.Y + ZombieAimHeightM, z.Z, ref bestScore, out var candPos))
                { hitPos = candPos; zombieId = -(i + 2); liveZombie = null; }
            }

            if (bestScore >= float.MaxValue * 0.5f && !TryPickFrontHemisphereZombie(muzzlePos, aimXZ, MathF.Min(maxRange, 36f), out hitPos, out zombieId, out liveZombie))
                return false;
            var delta = hitPos - muzzlePos;
            if (delta.LengthSquared() > 1e-6f) dirNorm = delta.Normalized();
            return true;
        }

        private bool TryPickFrontHemisphereZombie(
            Vector3 muzzlePos, Vector2 aimXZ, float maxRange, out Vector3 hitPos, out int zombieId, out ZomberaOrchHub.WorldSim.GameSimZombieDto liveZombie)
        {
            hitPos = Vector3.Zero; zombieId = -1; liveZombie = null;
            var zombies = _host?.LastFrame?.Zombies;
            if (zombies == null) return false;
            var bestDist = maxRange;
            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                if (z.Health <= 0f || IsVisuallyDeadZombie(z.Id) || string.Equals(z.State, "dead", StringComparison.OrdinalIgnoreCase)) continue;
                var toXZ = new Vector2(z.X - muzzlePos.X, z.Z - muzzlePos.Z);
                var dist = toXZ.Length();
                if (dist < 0.35f || dist >= bestDist) continue;
                if (dist > 14f && aimXZ.Dot(toXZ / dist) < -0.25f) continue;
                bestDist = dist; zombieId = z.Id; liveZombie = z;
                hitPos = new Vector3(z.X, SampleGroundY(z.X, z.Z) + ZombieAimHeightM, z.Z);
            }
            return zombieId >= 0;
        }

        private static bool EvaluateZombieCandidate(
            Vector3 muzzlePos, Vector2 aimXZ, float capRange, float zx, float zy, float zz,
            ref float bestScore, out Vector3 hitPos)
        {
            hitPos = Vector3.Zero;
            var toXZ = new Vector2(zx - muzzlePos.X, zz - muzzlePos.Z);
            var dist = toXZ.Length();
            if (dist < 0.35f || dist > capRange) return false;
            var dot = aimXZ.Dot(toXZ / dist);
            var perpDist = MathF.Abs(aimXZ.X * toXZ.Y - aimXZ.Y * toXZ.X);
            if (dot < 0.35f && !(dot > 0.1f && perpDist <= 2.2f)) return false;
            var score = dist * (1.20f - dot) + perpDist * 0.35f;
            if (score >= bestScore) return false;
            bestScore = score;
            hitPos = new Vector3(zx, zy, zz);
            return true;
        }

        private bool TryResolveVisualCoverOrBuildingHit(
            Vector3 origin, Vector3 dir, float maxRange, out Vector3 hitPos, out Vector3 normal, out CoverMaterialKind material)
        {
            hitPos = Vector3.Zero; normal = Vector3.Up; material = CoverMaterialKind.None;
            var bestT = maxRange;
            for (var i = 0; i < _coverSlabs.Count; i++)
            {
                var s = _coverSlabs[i];
                if (IntersectSegmentAabb(origin, dir, bestT, s.Center - s.HalfExtents, s.Center + s.HalfExtents, out var t, out var n) && t < bestT)
                { bestT = t; hitPos = origin + dir * t; normal = n; material = s.Material; }
            }
            var bldgs = _coverSlabs.Count == 0 ? _host?.LastFrame?.NearbyBuildings : null;
            if (bldgs != null)
            {
                for (var i = 0; i < bldgs.Count; i++)
                {
                    var b = bldgs[i];
                    var half = new Vector3(MathF.Max(1.5f, b.Width * 0.5f), MathF.Max(1.5f, b.Height * 0.5f), MathF.Max(1.5f, b.Depth * 0.5f));
                    var ctr = new Vector3(b.X, b.Y + half.Y, b.Z);
                    if (IntersectSegmentAabb(origin, dir, bestT, ctr - half, ctr + half, out var t, out var n) && t < bestT)
                    { bestT = t; hitPos = origin + dir * t; normal = n; material = CoverMaterialKind.ConcreteWall; }
                }
            }
            return material != CoverMaterialKind.None;
        }

        private void NotifyReloadStarted(FirearmBallisticsProfile profile, float reloadDurationSec)
        {
            ReloadAnimTriggered = true;
            ReloadAnimTriggerCount++;
            var dur = Math.Clamp(reloadDurationSec, 1.6f, 2.0f);
            if (_host?.Subsystems?.ActorSystem is GodotRealActorSystem realActors)
            {
                var isRifle = profile.FirearmClass is FirearmClass.Rifle or FirearmClass.Shotgun;
                realActors.TriggerOneShotActionClip(isRifle ? RifleReloadAnimClips : PistolReloadAnimClips, dur);
            }
            if (_host?.Subsystems?.GameplaySystem is GodotPlaytestController pt)
                pt.UnitBars?.TriggerLeaderAction("RELOADING", dur, new Color(0.98f, 0.78f, 0.24f, 0.96f));
        }

        private void SyncExternalReloadFromOverlay(WeaponSlot slot, float dt)
        {
            var ov = _host?.LastFrame?.PlaytestOverlay;
            if (ov == null || ov.MagCapacity <= 0) return;
            var curMag = ov.MagRounds;
            var simReloading = PollSimReloading(curMag, ov.MagCapacity, dt);

            if (simReloading && !_wasSimReloading)
            {
                var dur = Math.Clamp(slot.Profile.ReloadSec, 1.6f, 2.0f);
                if (slot.Magazine.IsFull) slot.Magazine.TryConsumeRound();
                if (!slot.Reload.IsReloading && slot.Magazine.Reserve > 0) slot.Reload.TryStart(_clockSec, dur);
                NotifyReloadStarted(slot.Profile, dur);
            }
            else if (!simReloading && _wasSimReloading)
            {
                if (slot.Reload.IsReloading) slot.Reload.Tick(_clockSec + slot.Profile.ReloadSec + 0.5f);
            }
            else if (_lastObservedOverlayMag >= 0 && curMag > _lastObservedOverlayMag && !slot.Reload.IsReloading && !simReloading)
            {
                NotifyReloadStarted(slot.Profile, Math.Clamp(slot.Profile.ReloadSec, 1.6f, 2.0f));
            }
            else if (curMag == 0 && ov.ReserveRounds > 0 && !slot.Reload.IsReloading && !simReloading)
            {
                TryReload();
            }

            _wasSimReloading = simReloading;
            _lastObservedOverlayMag = curMag;
        }

        private bool PollSimReloading(int magRounds, int magCapacity, float dt)
        {
            if (!_wasSimReloading && magRounds >= magCapacity) { _simReloadPollTimer = 0f; return false; }
            _simReloadPollTimer -= dt;
            if (_simReloadPollTimer > 0f) return _wasSimReloading;
            _simReloadPollTimer = 0.20f;
            return _host?.SimHost?.GetPlaytestState()?.Combat?.IsReloading == true;
        }

        private void InitShotJuicePools(Node3D parent)
        {
            if (parent == null || _juiceRoot != null) return;
            _juiceRoot = new Node3D { Name = "BallisticsShotJuice" };
            parent.AddChild(_juiceRoot);
            _burstMm = BuildJuicePool("MuzzleStarbursts", MaxJuiceFlashes * 2, new BoxMesh { Size = Vector3.One }, unshaded: true, alpha: false, metallic: 0f, rough: 0.15f);
            _smokeMm = BuildJuicePool("MuzzleSmokePuffs", MaxSmokePuffs, new SphereMesh { Radius = 0.12f, Height = 0.24f, RadialSegments = 8, Rings = 4 }, unshaded: false, alpha: true, metallic: 0f, rough: 0.92f);
            _brassMm = BuildJuicePool("BrassCasingsArc", MaxBrassCasings, new CylinderMesh { TopRadius = 0.014f, BottomRadius = 0.014f, Height = 0.042f, RadialSegments = 6, Rings = 1 }, unshaded: false, alpha: false, metallic: 0.82f, rough: 0.24f);
            InitBloodJuicePools();
        }

        private void SpawnShotJuice(Vector3 muzzlePos, Vector3 dirNorm, bool suppressed, float groundY)
        {
            TotalMuzzleBursts++;
            var bSlot = _burstCursor; _burstCursor = (_burstCursor + 1) % MaxJuiceFlashes;
            _bursts[bSlot] = new MuzzleBurstParticle { Active = true, Suppressed = suppressed, Pos = muzzlePos, Dir = dirNorm, Age = 0f, Life = suppressed ? MuzzleBurstLifeSec * 0.6f : MuzzleBurstLifeSec };

            var right = dirNorm.Cross(Vector3.Up);
            right = right.LengthSquared() > 1e-4f ? right.Normalized() : Vector3.Right;
            for (var k = 0; k < 3; k++)
            {
                var sSlot = _smokeCursor; _smokeCursor = (_smokeCursor + 1) % MaxSmokePuffs;
                var drift = dirNorm * (0.85f + k * 0.45f) + right * ((NextJuiceFloat() - 0.5f) * 0.45f) + Vector3.Up * (0.55f + k * 0.28f);
                _smokePuffs[sSlot] = new SmokePuffParticle { Active = true, Pos = muzzlePos + dirNorm * (0.08f + k * 0.06f), Vel = drift, Age = 0f, Life = SmokePuffLifeSec * (0.85f + k * 0.15f), StartScale = suppressed ? 0.45f : 0.72f };
            }

            var cSlot = _brassCursor; _brassCursor = (_brassCursor + 1) % MaxBrassCasings;
            var breech = muzzlePos - dirNorm * 0.14f + right * 0.06f;
            var vel = right * (2.1f + NextJuiceFloat() * 0.8f) + Vector3.Up * (1.9f + NextJuiceFloat() * 0.6f) - dirNorm * (0.35f + NextJuiceFloat() * 0.25f);
            _brassCasings[cSlot] = new BrassCasingArc { Active = true, Pos = breech, Vel = vel, Euler = new Vector3(0.4f, 0.8f, 0.2f), Spin = new Vector3(14f, 18f, 12f), GroundY = groundY + 0.018f, Age = 0f, Life = BrassCasingLifeSec };
        }

        private void TickShotJuice(float dt)
        {
            if (_juiceRoot == null) return;
            TickBursts(dt);
            TickSmokePuffs(dt);
            TickBrassCasings(dt);
            TickBloodJuice(dt);
        }

        private void TickBursts(float dt)
        {
            var vis = 0;
            for (var i = 0; i < MaxJuiceFlashes; i++)
            {
                if (!_bursts[i].Active) continue;
                ref var b = ref _bursts[i];
                b.Age += dt;
                if (b.Age >= b.Life) { b.Active = false; continue; }
                var s = (b.Suppressed ? 0.045f : 0.08f) * (1f - (b.Age / b.Life) * 0.65f);
                var basis = BuildAlignedBasis(b.Dir);
                _burstMm.SetInstanceTransform(vis, new Transform3D(basis * Basis.FromScale(new Vector3(s, s * 0.28f, s * 1.65f)), b.Pos + b.Dir * (s * 0.45f)));
                _burstMm.SetInstanceColor(vis++, ColBurstCore.SrgbToLinear());
                _burstMm.SetInstanceTransform(vis, new Transform3D(basis * Basis.FromScale(new Vector3(s * 0.28f, s, s * 1.35f)), b.Pos + b.Dir * (s * 0.35f)));
                _burstMm.SetInstanceColor(vis++, ColBurstOuter.SrgbToLinear());
            }
            _burstMm.VisibleInstanceCount = vis;
        }

        private void TickSmokePuffs(float dt)
        {
            var vis = 0;
            for (var i = 0; i < MaxSmokePuffs; i++)
            {
                if (!_smokePuffs[i].Active) continue;
                ref var p = ref _smokePuffs[i];
                p.Age += dt;
                if (p.Age >= p.Life) { p.Active = false; continue; }
                p.Pos += p.Vel * dt;
                p.Vel *= MathF.Max(0.1f, 1f - 2.4f * dt);
                var t = p.Age / p.Life;
                var sc = p.StartScale * (0.46f + t * 1.39f);
                var col = new Color(ColSmokeWarm.R, ColSmokeWarm.G, ColSmokeWarm.B, ColSmokeWarm.A * (1f - t));
                _smokeMm.SetInstanceTransform(vis, new Transform3D(Basis.FromScale(Vector3.One * sc), p.Pos));
                _smokeMm.SetInstanceColor(vis++, col.SrgbToLinear());
            }
            ActiveSmokePuffCount = vis;
            _smokeMm.VisibleInstanceCount = vis;
        }

        private void TickBrassCasings(float dt)
        {
            var vis = 0;
            for (var i = 0; i < MaxBrassCasings; i++)
            {
                if (!_brassCasings[i].Active) continue;
                ref var c = ref _brassCasings[i];
                c.Age += dt;
                if (c.Age >= c.Life) { c.Active = false; continue; }
                c.Vel.Y -= GravityMps2 * dt;
                c.Pos += c.Vel * dt;
                if (c.Pos.Y <= c.GroundY)
                {
                    c.Pos.Y = c.GroundY;
                    c.Vel.Y = MathF.Abs(c.Vel.Y) > 0.4f ? -c.Vel.Y * 0.35f : 0f;
                    c.Vel.X *= 0.58f; c.Vel.Z *= 0.58f; c.Spin *= 0.35f;
                }
                c.Euler += c.Spin * dt;
                _brassMm.SetInstanceTransform(vis, new Transform3D(Basis.FromEuler(c.Euler), c.Pos));
                _brassMm.SetInstanceColor(vis++, ColBrassGold.SrgbToLinear());
            }
            ActiveBrassCasingCount = vis;
            _brassMm.VisibleInstanceCount = vis;
        }

        private void ClearShotJuice()
        {
            Array.Clear(_bursts, 0, MaxJuiceFlashes); Array.Clear(_smokePuffs, 0, MaxSmokePuffs); Array.Clear(_brassCasings, 0, MaxBrassCasings);
            ActiveSmokePuffCount = ActiveBrassCasingCount = 0;
            if (_burstMm != null) _burstMm.VisibleInstanceCount = 0;
            if (_smokeMm != null) _smokeMm.VisibleInstanceCount = 0;
            if (_brassMm != null) _brassMm.VisibleInstanceCount = 0;
            ClearBloodJuice();
        }

        private void DisposeShotJuice()
        {
            ClearShotJuice();
            if (_juiceRoot != null && GodotObject.IsInstanceValid(_juiceRoot)) { _juiceRoot.GetParent()?.RemoveChild(_juiceRoot); _juiceRoot.QueueFree(); }
            _juiceRoot = null; _burstMm = null; _smokeMm = null; _brassMm = null;
            ResetBloodJuiceRefs();
            _cachedPlayerSkel = null; _cachedMuzzleSocket = null; _cachedRightHandBone = -1;
        }

        private MultiMesh BuildJuicePool(string name, int cap, Mesh mesh, bool unshaded, bool alpha, float metallic, float rough)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = cap, VisibleInstanceCount = 0, Mesh = mesh };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true, Roughness = rough, Metallic = metallic,
                ShadingMode = unshaded ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
                Transparency = alpha ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled
            };
            _juiceRoot.AddChild(new MultiMeshInstance3D
            {
                Name = name, Multimesh = mm, CustomAabb = JuiceBoundsAabb,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = mat,
                VisibilityRangeEnd = 0f, IgnoreOcclusionCulling = true
            });
            return mm;
        }

        private static Basis BuildAlignedBasis(Vector3 dir)
        {
            var fwd = dir.LengthSquared() > 1e-4f ? dir.Normalized() : Vector3.Forward;
            var up = MathF.Abs(fwd.Y) > 0.92f ? Vector3.Right : Vector3.Up;
            var right = up.Cross(fwd).Normalized();
            return new Basis(right, fwd.Cross(right).Normalized(), fwd);
        }

        private float NextJuiceFloat()
        {
            _juiceRng ^= _juiceRng << 13; _juiceRng ^= _juiceRng >> 17; _juiceRng ^= _juiceRng << 5;
            return (_juiceRng & 0x00FFFFFFu) / 16777216f;
        }
    }
}
