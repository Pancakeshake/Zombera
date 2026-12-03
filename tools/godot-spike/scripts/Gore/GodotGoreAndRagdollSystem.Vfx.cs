// GodotGoreAndRagdollSystem.Vfx.cs — Milestone G32/L13 zero-GC batched MultiMesh VFX pools
// for severed limbs, oriented closed arterial gore stumps + bone-marrow cores, 128-cap expanding
// ground blood pools, 96-droplet velocity-stretched arterial spray bursts, and 16-cap ragdolls.
// All MultiMeshInstance3D nodes use CastShadow=Off and inline .SrgbToLinear() color conversion.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotGoreAndRagdollSystem
    {
        private struct SprayDroplet
        {
            public bool Active;
            public Vector3 Pos;
            public Vector3 Vel;
            public float Radius;
            public float Age;
            public float GroundY;
            public Color Tint;
        }

        private struct StumpMarker
        {
            public bool Active;
            public GoreZone Zone;
            public Vector3 Pos;
            public Vector3 Normal;
            public float Radius;
            public float BoneRadius;
            public float AgeSec;
        }

        private struct BloodDecal
        {
            public bool Active;
            public Transform3D Surface;
            public float StartRadius;
            public float TargetRadius;
            public float Radius;
            public float ExpandSec;
            public float AgeSec;
            public Color FreshTint;
            public Color CoagTint;
        }

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ArterialRed = new(0.50f, 0.025f, 0.032f);
        private static readonly Color DarkSprayRed = new(0.28f, 0.018f, 0.022f);
        private static readonly Color FreshBloodPool = new(0.36f, 0.022f, 0.026f);
        private static readonly Color DarkBloodPool = new(0.18f, 0.015f, 0.020f);
        private static readonly Color FreshStumpColor = new(0.46f, 0.032f, 0.038f);
        private static readonly Color DarkStumpColor = new(0.22f, 0.018f, 0.024f);
        private static readonly Color BoneMarrowColor = new(0.84f, 0.78f, 0.68f);

        private readonly SprayDroplet[] _sprays = new SprayDroplet[MaxSprayDroplets];
        private readonly StumpMarker[] _stumps = new StumpMarker[MaxStumpMarkers];
        private readonly BloodDecal[] _decals = new BloodDecal[MaxBloodDecals];

        private MultiMesh _limbMm, _stumpMm, _stumpBoneMm, _decalMm, _sprayMm, _ragdollMm;
        private int _sprayCursor, _stumpCursor, _decalCursor, _activeDecalCount, _activeStumpCount;
        private bool _limbsDirty, _stumpsDirty, _decalsDirty, _spraysDirty, _ragdollsDirty;

        public int ActiveBloodDecalCount => _activeDecalCount;
        public int ActiveStumpCount => _activeStumpCount;
        public int ActiveBoneCoreCount => _stumpBoneMm?.VisibleInstanceCount ?? 0;

        private void BuildGoreMultiMeshes(Node3D root)
        {
            _limbMm = CreateBatchedPool(root, "GoreSeveredLimbsMM", MaxSeveredLimbs,
                new CapsuleMesh { Radius = 0.46f, Height = 1.0f, RadialSegments = 8, Rings = 3 }, 0.62f, 0.04f);
            _stumpMm = CreateBatchedPool(root, "GoreStumpCapsMM", MaxStumpMarkers,
                new CylinderMesh { TopRadius = 0.46f, BottomRadius = 0.52f, Height = 0.14f, RadialSegments = 10 }, 0.16f, 0.06f);
            _stumpBoneMm = CreateBatchedPool(root, "GoreStumpBoneCoresMM", MaxStumpMarkers,
                new CylinderMesh { TopRadius = 0.44f, BottomRadius = 0.48f, Height = 0.18f, RadialSegments = 8 }, 0.48f, 0.02f);
            _decalMm = CreateBatchedPool(root, "GoreBloodDecalsMM", MaxBloodDecals,
                GD.Load<PlaneMesh>(GodotBloodSplatter.MeshPath), 0.14f, 0f);
            _sprayMm = CreateBatchedPool(root, "GoreArterialSprayMM", MaxSprayDroplets,
                new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 8, Rings = 4 }, 0.38f, 0f);
            _ragdollMm = CreateBatchedPool(root, "GoreRagdollPartsMM", MaxActiveRagdolls * ArticulatedRagdoll.PartCount,
                new BoxMesh { Size = Vector3.One }, 0.74f, 0.03f);
        }

        private static MultiMesh CreateBatchedPool(
            Node3D parent, string name, int capacity, PrimitiveMesh mesh, float roughness, float metallic)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
                Mesh = mesh
            };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = name, Multimesh = mm, CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = mesh?.Material ?? new StandardMaterial3D
                    { VertexColorUseAsAlbedo = true, Roughness = roughness, Metallic = metallic }
            });
            return mm;
        }

        private int SpawnArterialBurst(Vector3 origin, Vector3 hitDir, int count, GoreBurstKind kind = GoreBurstKind.StandardHit)
        {
            var dir = hitDir.LengthSquared() > 1e-4f ? hitDir.Normalized() : Vector3.Forward;
            var n = Math.Clamp(count, 4, 24);
            var speedMul = ResolveBurstSpeedScale(kind);
            var groundY = SampleSplatterGroundY(origin.X, origin.Z);
            var coneSpread = kind == GoreBurstKind.Explosive ? 2.4f : (kind == GoreBurstKind.Decapitation ? 1.85f : 1.45f);
            for (var i = 0; i < n; i++)
            {
                var slot = _sprayCursor++ % MaxSprayDroplets;
                var ang = slot * 2.39996f + i * 0.41f;
                var lift = (kind == GoreBurstKind.Decapitation ? 2.15f : 1.35f) + (i % 4) * 0.62f;
                var spread = new Vector3(MathF.Cos(ang) * coneSpread, lift, MathF.Sin(ang) * coneSpread);
                var tint = (i & 1) == 0 ? ArterialRed : DarkSprayRed;
                _sprays[slot] = new SprayDroplet
                {
                    Active = true,
                    Pos = origin + new Vector3(0f, 0.05f, 0f),
                    Vel = (dir * (2.6f + (i % 3) * 0.9f) + spread) * speedMul,
                    Radius = 0.008f + (i % 5) * 0.0025f,
                    Age = 0f,
                    GroundY = groundY,
                    Tint = tint
                };
            }
            _spraysDirty = true;
            return n;
        }

        private static float ResolveBurstSpeedScale(GoreBurstKind kind) => kind switch
        {
            GoreBurstKind.Explosive => 1.42f,
            GoreBurstKind.Decapitation => 1.32f,
            GoreBurstKind.LimbSever => 1.18f,
            GoreBurstKind.HeavyLaceration => 1.06f,
            _ => 0.92f
        };

        private void SpawnSingleDroplet(Vector3 origin, Vector3 vel)
        {
            var slot = _sprayCursor++ % MaxSprayDroplets;
            _sprays[slot] = new SprayDroplet
            {
                Active = true, Pos = origin, Vel = vel, Radius = 0.026f, Age = 0f,
                GroundY = SampleSplatterGroundY(origin.X, origin.Z), Tint = DarkSprayRed
            };
            _spraysDirty = true;
        }

        private void SpawnStumpMarker(Vector3 pos, GoreZone zone, Vector3? cutNormal = null)
        {
            var slot = _stumpCursor % MaxStumpMarkers;
            if (!_stumps[slot].Active) _activeStumpCount = Math.Min(MaxStumpMarkers, _activeStumpCount + 1);
            var normal = cutNormal.HasValue && cutNormal.Value.LengthSquared() > 1e-4f
                ? cutNormal.Value.Normalized()
                : GoreZoneGeometry.ResolveStumpCutNormal(zone);
            _stumps[slot] = new StumpMarker
            {
                Active = true,
                Zone = zone,
                Pos = pos,
                Normal = normal,
                Radius = GoreZoneGeometry.ResolveStumpRadius(zone),
                BoneRadius = GoreZoneGeometry.ResolveBoneRadius(zone),
                AgeSec = 0f
            };
            _stumpCursor++;
            _stumpsDirty = true;
        }

        private void TickStumpCoagulation(float dt)
        {
            const float coagSec = 6.0f;
            var any = false;
            for (var i = 0; i < _stumps.Length; i++)
            {
                if (!_stumps[i].Active || _stumps[i].AgeSec >= coagSec) continue;
                _stumps[i].AgeSec = MathF.Min(coagSec, _stumps[i].AgeSec + dt);
                any = true;
            }
            if (any) _stumpsDirty = true;
        }

        internal void EmitMeleeSplatter(Vector3 contact, Vector3 direction, float damage)
        {
            var intensity = Mathf.Clamp(damage / 50f, 0f, 1f);
            SpawnArterialBurst(contact, direction, 4 + Mathf.RoundToInt(intensity * 5f));
            RecordBloodDecal(contact, Mathf.Lerp(0.34f, 0.72f, intensity), 0.32f, direction);
        }

        private void RecordBloodDecal(Vector3 worldPos, float targetRadius, float expandSec = 1.4f, Vector3 direction = default)
        {
            var slot = _decalCursor % MaxBloodDecals;
            if (!_decals[slot].Active) _activeDecalCount = Math.Min(MaxBloodDecals, _activeDecalCount + 1);
            var shade = 0.86f + (_decalCursor % 4) * 0.06f;
            var clampedTarget = Math.Clamp(targetRadius, 0.065f, 1.25f);
            var startRad = clampedTarget * 0.36f;
            var yaw = direction.X * direction.X + direction.Z * direction.Z > 1e-5f
                ? MathF.Atan2(direction.X, direction.Z) : (_decalCursor * 1.37f) % Mathf.Tau;
            _decals[slot] = new BloodDecal
            {
                Active = true,
                Surface = GodotBloodSplatter.OnSurface(worldPos, yaw, clampedTarget, _splatterGroundSampler),
                StartRadius = startRad,
                TargetRadius = clampedTarget,
                Radius = startRad,
                ExpandSec = MathF.Max(0.25f, expandSec),
                AgeSec = 0f,
                FreshTint = new Color(FreshBloodPool.R * shade, FreshBloodPool.G * shade, FreshBloodPool.B * shade),
                CoagTint = new Color(DarkBloodPool.R * shade, DarkBloodPool.G * shade, DarkBloodPool.B * shade)
            };
            _decalCursor++;
            _decalsDirty = true;
        }

        private void TickExpandingBloodPools(float dt)
        {
            var any = false;
            for (var i = 0; i < _decals.Length; i++)
            {
                ref var decal = ref _decals[i];
                if (!decal.Active || decal.AgeSec >= GodotBloodSplatter.DryAfterSeconds) continue;
                decal.AgeSec = MathF.Min(GodotBloodSplatter.DryAfterSeconds, decal.AgeSec + dt);
                var t = MathF.Min(1f, decal.AgeSec / decal.ExpandSec);
                var eased = 1f - (1f - t) * (1f - t);
                decal.Radius = Mathf.Lerp(decal.StartRadius, decal.TargetRadius, eased);
                any = true;
            }
            if (any) _decalsDirty = true;
        }

        private void TickSprayDroplets(float dt)
        {
            var any = false;
            for (var i = 0; i < _sprays.Length; i++)
            {
                if (!_sprays[i].Active) continue;
                any = true;
                ref var drop = ref _sprays[i];
                drop.Age += dt;
                drop.Vel.Y -= SeveredLimbPiece.GravityMps2 * dt;
                drop.Pos += drop.Vel * dt;
                // Resolve the walkable deck at contact, keeping flying droplets off the surface-query path.
                if (drop.Pos.Y <= drop.GroundY + 0.10f)
                    drop.GroundY = SampleSplatterGroundY(drop.Pos.X, drop.Pos.Z);
                if (drop.Pos.Y > drop.GroundY + 0.02f && drop.Age < 1.35f) continue;
                if ((i & 3) == 0 && drop.Pos.Y <= drop.GroundY + 0.04f)
                    RecordBloodDecal(drop.Pos, drop.Radius * 5f, 0.28f, drop.Vel);
                drop.Active = false;
            }
            if (any) _spraysDirty = true;
        }

        private void FlushAllVfxMultiMeshes()
        {
            if (_limbsDirty) { UploadLimbs(); _limbsDirty = false; }
            if (_stumpsDirty) { UploadStumps(); _stumpsDirty = false; }
            if (_decalsDirty) { UploadDecals(); _decalsDirty = false; }
            if (_spraysDirty) { UploadSprays(); _spraysDirty = false; }
            if (_ragdollsDirty) { UploadRagdolls(); _ragdollsDirty = false; }
        }

        private void UploadLimbs()
        {
            if (_limbMm == null) return;
            var n = 0;
            for (var i = 0; i < _limbs.Length; i++)
            {
                var l = _limbs[i];
                if (!l.Active) continue;
                var rot = Basis.FromEuler(l.RotationEuler) * Basis.FromScale(l.Scale);
                _limbMm.SetInstanceTransform(n, new Transform3D(rot, l.Position));
                _limbMm.SetInstanceColor(n, l.TintColor.SrgbToLinear());
                n++;
            }
            _limbMm.VisibleInstanceCount = n;
        }

        private void UploadStumps()
        {
            if (_stumpMm == null) return;
            var n = 0;
            for (var i = 0; i < _stumps.Length; i++)
            {
                if (!_stumps[i].Active) continue;
                var st = _stumps[i];
                var coagT = Math.Clamp(st.AgeSec / 6.0f, 0f, 1f);
                var meatTint = FreshStumpColor.Lerp(DarkStumpColor, coagT * (1f - _currentWetness * 0.3f));
                var boneTint = BoneMarrowColor.Lerp(FreshStumpColor, 0.24f);
                var align = BuildAlignedBasis(st.Normal);
                var meatBasis = align * Basis.FromScale(new Vector3(st.Radius * 2f, 1f, st.Radius * 2f));
                _stumpMm.SetInstanceTransform(n, new Transform3D(meatBasis, st.Pos));
                _stumpMm.SetInstanceColor(n, meatTint.SrgbToLinear());

                if (_stumpBoneMm != null)
                {
                    var boneBasis = align * Basis.FromScale(new Vector3(st.BoneRadius * 2f, 1f, st.BoneRadius * 2f));
                    _stumpBoneMm.SetInstanceTransform(n, new Transform3D(boneBasis, st.Pos + st.Normal * 0.018f));
                    _stumpBoneMm.SetInstanceColor(n, boneTint.SrgbToLinear());
                }
                n++;
            }
            _stumpMm.VisibleInstanceCount = n;
            if (_stumpBoneMm != null) _stumpBoneMm.VisibleInstanceCount = n;
        }

        private static Basis BuildAlignedBasis(Vector3 upNormal)
        {
            var yAxis = upNormal.LengthSquared() > 1e-4f ? upNormal.Normalized() : Vector3.Up;
            var xRef = MathF.Abs(yAxis.Y) < 0.92f ? Vector3.Up : Vector3.Right;
            var zAxis = xRef.Cross(yAxis).Normalized();
            var xAxis = yAxis.Cross(zAxis).Normalized();
            return new Basis(xAxis, yAxis, zAxis);
        }

        private void UploadDecals()
        {
            if (_decalMm == null) return;
            var n = 0;
            for (var i = 0; i < _decals.Length; i++)
            {
                if (!_decals[i].Active) continue;
                var d = _decals[i];
                var t = d.AgeSec / GodotBloodSplatter.DryAfterSeconds;
                var tint = d.FreshTint.Lerp(d.CoagTint, t * (1f - _currentWetness * 0.35f));
                var basis = d.Surface.Basis * Basis.FromScale(new Vector3(d.Radius * 2f, 1f, d.Radius * 2.15f));
                _decalMm.SetInstanceTransform(n, new Transform3D(basis, d.Surface.Origin));
                _decalMm.SetInstanceColor(n, tint.SrgbToLinear());
                n++;
            }
            _decalMm.VisibleInstanceCount = n;
        }

        private bool UsesSharedSplatterMaterial()
        {
            var batch = _root?.GetNodeOrNull<MultiMeshInstance3D>("GoreBloodDecalsMM");
            return _decalMm?.Mesh is PlaneMesh mesh && mesh.ResourcePath == GodotBloodSplatter.MeshPath
                && mesh.Material is ShaderMaterial && batch?.MaterialOverride == mesh.Material;
        }

        private void UploadSprays()
        {
            if (_sprayMm == null) return;
            var n = 0;
            for (var i = 0; i < _sprays.Length; i++)
            {
                if (!_sprays[i].Active) continue;
                var s = _sprays[i];
                var speed = s.Vel.Length();
                var stretch = Math.Clamp(1.0f + speed * 0.28f, 1.0f, 3.2f);
                var yAxis = speed > 0.05f ? s.Vel / speed : Vector3.Up;
                var basis = BuildAlignedBasis(yAxis) * Basis.FromScale(new Vector3(s.Radius * 2f, s.Radius * 2f * stretch, s.Radius * 2f));
                _sprayMm.SetInstanceTransform(n, new Transform3D(basis, s.Pos));
                _sprayMm.SetInstanceColor(n, s.Tint.SrgbToLinear());
                n++;
            }
            _sprayMm.VisibleInstanceCount = n;
        }

        private void UploadRagdolls()
        {
            if (_ragdollMm == null) return;
            var n = 0;
            for (var r = 0; r < _ragdolls.Length; r++)
            {
                var rag = _ragdolls[r];
                if (!rag.Active) continue;
                for (var p = 0; p < ArticulatedRagdoll.PartCount; p++)
                {
                    if (!rag.PartVisible[p]) continue;
                    var col = p == 2 ? rag.SkinColor : (p == 5 ? rag.PantsColor : rag.OutfitColor);
                    var basis = Basis.FromEuler(rag.PartRot[p]) * Basis.FromScale(ArticulatedRagdoll.PartSizes[p]);
                    _ragdollMm.SetInstanceTransform(n, new Transform3D(basis, rag.PartPos[p]));
                    _ragdollMm.SetInstanceColor(n, col.SrgbToLinear());
                    n++;
                }
            }
            _ragdollMm.VisibleInstanceCount = n;
        }

        private void ClearVfxArrays()
        {
            Array.Clear(_sprays, 0, _sprays.Length);
            Array.Clear(_stumps, 0, _stumps.Length);
            Array.Clear(_decals, 0, _decals.Length);
            _sprayCursor = _stumpCursor = _decalCursor = _activeDecalCount = _activeStumpCount = 0;
            if (_limbMm != null) _limbMm.VisibleInstanceCount = 0;
            if (_stumpMm != null) _stumpMm.VisibleInstanceCount = 0;
            if (_stumpBoneMm != null) _stumpBoneMm.VisibleInstanceCount = 0;
            if (_decalMm != null) _decalMm.VisibleInstanceCount = 0;
            if (_sprayMm != null) _sprayMm.VisibleInstanceCount = 0;
            if (_ragdollMm != null) _ragdollMm.VisibleInstanceCount = 0;
            _limbsDirty = _stumpsDirty = _decalsDirty = _spraysDirty = _ragdollsDirty = false;
        }
    }
}
