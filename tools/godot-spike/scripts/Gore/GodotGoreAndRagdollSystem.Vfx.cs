// GodotGoreAndRagdollSystem.Vfx.cs — Milestone G32/A11 zero-GC batched MultiMesh VFX pools
// for severed limbs, dark arterial gore stumps, 128-cap expanding ground blood pools,
// 96-droplet velocity-stretched arterial spray bursts, and 16-cap articulated corpse ragdolls.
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
        }

        private struct StumpMarker
        {
            public bool Active;
            public Vector3 Pos;
            public float Radius;
        }

        private struct BloodDecal
        {
            public bool Active;
            public Vector3 Pos;
            public float StartRadius;
            public float TargetRadius;
            public float Radius;
            public float ExpandSec;
            public float AgeSec;
            public float Yaw;
            public Color FreshTint;
            public Color CoagTint;
        }

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ArterialRed = new(0.46f, 0.026f, 0.032f);
        private static readonly Color FreshBloodPool = new(0.36f, 0.022f, 0.026f);
        private static readonly Color DarkBloodPool = new(0.18f, 0.015f, 0.020f);
        private static readonly Color DarkStumpColor = new(0.38f, 0.045f, 0.050f);

        private readonly SprayDroplet[] _sprays = new SprayDroplet[MaxSprayDroplets];
        private readonly StumpMarker[] _stumps = new StumpMarker[MaxStumpMarkers];
        private readonly BloodDecal[] _decals = new BloodDecal[MaxBloodDecals];

        private MultiMesh _limbMm, _stumpMm, _decalMm, _sprayMm, _ragdollMm;
        private int _sprayCursor, _stumpCursor, _decalCursor, _activeDecalCount;
        private bool _limbsDirty, _stumpsDirty, _decalsDirty, _spraysDirty, _ragdollsDirty;

        public int ActiveBloodDecalCount => _activeDecalCount;

        private void BuildGoreMultiMeshes(Node3D root)
        {
            _limbMm = CreateBatchedPool(root, "GoreSeveredLimbsMM", MaxSeveredLimbs,
                new CapsuleMesh { Radius = 0.46f, Height = 1.0f, RadialSegments = 8, Rings = 3 }, 0.62f, 0.04f);
            _stumpMm = CreateBatchedPool(root, "GoreStumpCapsMM", MaxStumpMarkers,
                new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.16f, RadialSegments = 8 }, 0.20f, 0.05f);
            _decalMm = CreateBatchedPool(root, "GoreBloodDecalsMM", MaxBloodDecals,
                new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.55f, Height = 0.016f, RadialSegments = 14 }, 0.14f, 0.08f);
            _sprayMm = CreateBatchedPool(root, "GoreArterialSprayMM", MaxSprayDroplets,
                new CapsuleMesh { Radius = 0.42f, Height = 1.6f, RadialSegments = 6, Rings = 2 }, 0.18f, 0.05f);
            _ragdollMm = CreateBatchedPool(root, "GoreRagdollPartsMM", MaxActiveRagdolls * ArticulatedRagdoll.PartCount,
                new BoxMesh { Size = Vector3.One }, 0.74f, 0.03f);
        }

        private static MultiMesh CreateBatchedPool(
            Node3D parent, string name, int capacity, Mesh mesh, float roughness, float metallic)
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
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = roughness, Metallic = metallic }
            });
            return mm;
        }

        private int SpawnArterialBurst(Vector3 origin, Vector3 hitDir, int count)
        {
            var dir = hitDir.LengthSquared() > 1e-4f ? hitDir.Normalized() : Vector3.Forward;
            var n = Math.Clamp(count, 4, 20);
            for (var i = 0; i < n; i++)
            {
                var slot = _sprayCursor++ % MaxSprayDroplets;
                var ang = slot * 2.39996f + i * 0.41f;
                var spread = new Vector3(MathF.Cos(ang) * 1.45f, 1.35f + (i % 4) * 0.65f, MathF.Sin(ang) * 1.45f);
                _sprays[slot] = new SprayDroplet
                {
                    Active = true,
                    Pos = origin + new Vector3(0f, 0.05f, 0f),
                    Vel = dir * (2.6f + (i % 3) * 0.9f) + spread,
                    Radius = 0.030f + (i % 3) * 0.013f,
                    Age = 0f
                };
            }
            _spraysDirty = true;
            return n;
        }

        private void SpawnSingleDroplet(Vector3 origin, Vector3 vel)
        {
            var slot = _sprayCursor++ % MaxSprayDroplets;
            _sprays[slot] = new SprayDroplet { Active = true, Pos = origin, Vel = vel, Radius = 0.028f, Age = 0f };
            _spraysDirty = true;
        }

        private void SpawnStumpMarker(Vector3 pos, GoreZone zone)
        {
            var slot = _stumpCursor++ % MaxStumpMarkers;
            _stumps[slot] = new StumpMarker
            {
                Active = true,
                Pos = pos,
                Radius = zone == GoreZone.Head ? 0.14f : 0.11f
            };
            _stumpsDirty = true;
        }

        private void RecordBloodDecal(Vector3 worldPos, float targetRadius, float expandSec = 1.4f)
        {
            var slot = _decalCursor % MaxBloodDecals;
            if (!_decals[slot].Active) _activeDecalCount = Math.Min(MaxBloodDecals, _activeDecalCount + 1);
            var gy = SampleGroundY(worldPos.X, worldPos.Z);
            var shade = 0.86f + (_decalCursor % 4) * 0.06f;
            var clampedTarget = Math.Clamp(targetRadius, 0.24f, 1.25f);
            var startRad = clampedTarget * 0.36f;
            _decals[slot] = new BloodDecal
            {
                Active = true,
                Pos = new Vector3(worldPos.X, gy + 0.022f, worldPos.Z),
                StartRadius = startRad,
                TargetRadius = clampedTarget,
                Radius = startRad,
                ExpandSec = MathF.Max(0.25f, expandSec),
                AgeSec = 0f,
                Yaw = (_decalCursor * 1.37f) % Mathf.Tau,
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
                if (!_decals[i].Active || _decals[i].AgeSec >= _decals[i].ExpandSec) continue;
                _decals[i].AgeSec = MathF.Min(_decals[i].ExpandSec, _decals[i].AgeSec + dt);
                var t = _decals[i].AgeSec / _decals[i].ExpandSec;
                var eased = 1f - (1f - t) * (1f - t);
                _decals[i].Radius = Mathf.Lerp(_decals[i].StartRadius, _decals[i].TargetRadius, eased);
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
                _sprays[i].Age += dt;
                _sprays[i].Vel.Y -= SeveredLimbPiece.GravityMps2 * dt;
                _sprays[i].Pos += _sprays[i].Vel * dt;
                var gy = SampleGroundY(_sprays[i].Pos.X, _sprays[i].Pos.Z);
                if (_sprays[i].Pos.Y <= gy + 0.02f || _sprays[i].Age >= 1.35f)
                {
                    if ((i & 3) == 0 && _sprays[i].Pos.Y <= gy + 0.04f)
                        RecordBloodDecal(_sprays[i].Pos, 0.30f, expandSec: 0.9f);
                    _sprays[i].Active = false;
                }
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
                var r = _stumps[i].Radius;
                _stumpMm.SetInstanceTransform(n, new Transform3D(Basis.FromScale(new Vector3(r * 2f, 1f, r * 2f)), _stumps[i].Pos));
                _stumpMm.SetInstanceColor(n, DarkStumpColor.SrgbToLinear());
                n++;
            }
            _stumpMm.VisibleInstanceCount = n;
        }

        private void UploadDecals()
        {
            if (_decalMm == null) return;
            var n = 0;
            for (var i = 0; i < _decals.Length; i++)
            {
                if (!_decals[i].Active) continue;
                var d = _decals[i];
                var t = d.ExpandSec > 0.01f ? Math.Clamp(d.AgeSec / d.ExpandSec, 0f, 1f) : 1f;
                var tint = d.FreshTint.Lerp(d.CoagTint, t * (1f - _currentWetness * 0.35f));
                var basis = Basis.FromEuler(new Vector3(0f, d.Yaw, 0f)) * Basis.FromScale(new Vector3(d.Radius * 2f, 1f, d.Radius * 2.15f));
                _decalMm.SetInstanceTransform(n, new Transform3D(basis, d.Pos));
                _decalMm.SetInstanceColor(n, tint.SrgbToLinear());
                n++;
            }
            _decalMm.VisibleInstanceCount = n;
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
                var xRef = MathF.Abs(yAxis.Y) < 0.92f ? Vector3.Up : Vector3.Right;
                var zAxis = xRef.Cross(yAxis).Normalized();
                var xAxis = yAxis.Cross(zAxis).Normalized();
                var basis = new Basis(xAxis, yAxis, zAxis) * Basis.FromScale(new Vector3(s.Radius * 2f, s.Radius * 2f * stretch, s.Radius * 2f));
                _sprayMm.SetInstanceTransform(n, new Transform3D(basis, s.Pos));
                _sprayMm.SetInstanceColor(n, ArterialRed.SrgbToLinear());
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
            _sprayCursor = _stumpCursor = _decalCursor = _activeDecalCount = 0;
            if (_limbMm != null) _limbMm.VisibleInstanceCount = 0;
            if (_stumpMm != null) _stumpMm.VisibleInstanceCount = 0;
            if (_decalMm != null) _decalMm.VisibleInstanceCount = 0;
            if (_sprayMm != null) _sprayMm.VisibleInstanceCount = 0;
            if (_ragdollMm != null) _ragdollMm.VisibleInstanceCount = 0;
            _limbsDirty = _stumpsDirty = _decalsDirty = _spraysDirty = _ragdollsDirty = false;
        }
    }
}
