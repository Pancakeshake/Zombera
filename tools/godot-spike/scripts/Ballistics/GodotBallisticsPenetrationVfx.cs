// GodotBallisticsPenetrationVfx.cs — Milestone G35 (Lane A18):
// Zero-GC pooled cover-penetration VFX emitting surface-matched wood splinters, concrete dust puffs,
// and ricochet/pierce metal sparks on both entry & exit cover faces (1-draw MultiMesh, CastShadow=Off,
// .SrgbToLinear() inline).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotBallisticsPenetrationVfx
    {
        public const int MaxDebrisParticles = 160;

        private static readonly Color WoodSplinterLight = new(0.68f, 0.49f, 0.28f, 0.96f);
        private static readonly Color WoodSplinterDark = new(0.45f, 0.30f, 0.16f, 0.92f);
        private static readonly Color ConcreteDustLight = new(0.74f, 0.73f, 0.70f, 0.74f);
        private static readonly Color ConcreteChipDark = new(0.42f, 0.42f, 0.44f, 0.92f);
        private static readonly Color MetalSparkHot = new(1.00f, 0.88f, 0.44f, 0.98f);
        private static readonly Color MetalSparkAmber = new(1.00f, 0.46f, 0.12f, 0.92f);

        private struct PenetrationDebrisParticle
        {
            public bool Active;
            public Vector3 Pos;
            public Vector3 Vel;
            public Vector3 BaseScale;
            public float SpinYaw;
            public float SpinRate;
            public float AgeSec;
            public float MaxAgeSec;
            public float GravityMul;
            public bool ExpandAsDust;
            public Color Color;
        }

        private readonly PenetrationDebrisParticle[] _particles = new PenetrationDebrisParticle[MaxDebrisParticles];
        private MultiMesh _debrisMm;
        private MultiMeshInstance3D _debrisNode;
        private int _cursor;

        public int ActiveDebrisCount { get; private set; }
        public int TotalPenetrationBursts { get; private set; }
        public bool IsShadowless => _debrisNode == null || _debrisNode.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off;

        public void Initialize(Node3D parent)
        {
            if (parent == null || _debrisNode != null) return;
            _debrisMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxDebrisParticles,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
            _debrisNode = new MultiMeshInstance3D
            {
                Name = "BallisticsCoverPenetrationDebris",
                Multimesh = _debrisMm,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            parent.AddChild(_debrisNode);
        }

        public void SpawnCoverBurst(
            Vector3 hitPos,
            Vector3 entryNormal,
            Vector3 bulletDir,
            CoverMaterialKind material,
            bool penetrated)
        {
            if (material == CoverMaterialKind.None) return;
            var n = entryNormal.LengthSquared() > 1e-4f ? entryNormal.Normalized() : Vector3.Up;
            var dir = bulletDir.LengthSquared() > 1e-4f ? bulletDir.Normalized() : -n;

            // Entry-side burst back along impact normal
            EmitMaterialSpray(hitPos + n * 0.04f, n, material, count: 6, exitBoost: 1.0f);
            // Exit-side penetration plume blowing forward along bullet trajectory!
            if (penetrated)
                EmitMaterialSpray(hitPos + dir * 0.24f, dir, material, count: 8, exitBoost: 1.38f);
            TotalPenetrationBursts++;
        }

        public void Tick(float dt)
        {
            if (_debrisMm == null || dt <= 0f) return;
            var vis = 0;
            for (var i = 0; i < MaxDebrisParticles; i++)
            {
                if (!_particles[i].Active) continue;
                ref var p = ref _particles[i];
                p.AgeSec += dt;
                if (p.AgeSec >= p.MaxAgeSec) { p.Active = false; continue; }

                p.Vel.Y -= 9.81f * p.GravityMul * dt;
                if (p.ExpandAsDust) p.Vel *= MathF.Max(0.4f, 1f - dt * 3.4f);
                p.Pos += p.Vel * dt;
                p.SpinYaw += p.SpinRate * dt;

                var t = Math.Clamp(p.AgeSec / p.MaxAgeSec, 0f, 1f);
                var sc = p.ExpandAsDust ? p.BaseScale * (1f + t * 2.25f) : p.BaseScale * (1f - t * 0.35f);
                var rot = p.ExpandAsDust
                    ? new Basis(Vector3.Up, p.SpinYaw)
                    : AlignForward(p.Vel) * new Basis(Vector3.Forward, p.SpinYaw);
                var col = new Color(p.Color.R, p.Color.G, p.Color.B, p.Color.A * (1f - t * t));

                _debrisMm.SetInstanceTransform(vis, new Transform3D(rot * Basis.FromScale(sc), p.Pos));
                _debrisMm.SetInstanceColor(vis, col.SrgbToLinear());
                vis++;
            }
            ActiveDebrisCount = vis;
            _debrisMm.VisibleInstanceCount = vis;
        }

        public void Clear()
        {
            Array.Clear(_particles, 0, MaxDebrisParticles);
            ActiveDebrisCount = 0;
            if (_debrisMm != null) _debrisMm.VisibleInstanceCount = 0;
        }

        public void Dispose()
        {
            if (_debrisNode != null && GodotObject.IsInstanceValid(_debrisNode)) _debrisNode.QueueFree();
            _debrisNode = null;
            _debrisMm = null;
        }

        private void EmitMaterialSpray(Vector3 origin, Vector3 axis, CoverMaterialKind mat, int count, float exitBoost)
        {
            var right = (MathF.Abs(axis.Y) < 0.92f ? Vector3.Up : Vector3.Right).Cross(axis).Normalized();
            var up = right.Cross(axis).Normalized();

            for (var k = 0; k < count; k++)
            {
                var idx = _cursor;
                _cursor = (_cursor + 1) % MaxDebrisParticles;
                var ang = idx * 2.39996f + k * 0.9f;
                var lateral = right * MathF.Cos(ang) + up * MathF.Sin(ang);
                var spread = 0.45f + ((k % 4) * 0.28f);

                _particles[idx] = mat switch
                {
                    CoverMaterialKind.WoodFence => MakeWoodSplinter(origin, axis, lateral, spread, exitBoost, k),
                    CoverMaterialKind.SheetMetal => MakeMetalSpark(origin, axis, lateral, spread, exitBoost, k),
                    _ => MakeConcreteDust(origin, axis, lateral, spread, exitBoost, k)
                };
            }
        }

        private static PenetrationDebrisParticle MakeWoodSplinter(
            Vector3 origin, Vector3 axis, Vector3 lateral, float spread, float boost, int k)
        {
            var isDust = k % 3 == 2;
            return new PenetrationDebrisParticle
            {
                Active = true,
                Pos = origin,
                Vel = (axis * (3.2f + (k % 3) * 1.1f) + lateral * spread * 2.4f + new Vector3(0f, 1.3f, 0f)) * boost,
                BaseScale = isDust ? new Vector3(0.11f, 0.11f, 0.11f) : new Vector3(0.028f, 0.022f, 0.22f),
                SpinYaw = k * 0.8f,
                SpinRate = isDust ? 2.5f : 14f,
                MaxAgeSec = isDust ? 0.36f : 0.48f,
                GravityMul = isDust ? 0.18f : 0.95f,
                ExpandAsDust = isDust,
                Color = isDust ? new Color(0.72f, 0.58f, 0.38f, 0.58f) : ((k & 1) == 0 ? WoodSplinterLight : WoodSplinterDark)
            };
        }

        private static PenetrationDebrisParticle MakeConcreteDust(
            Vector3 origin, Vector3 axis, Vector3 lateral, float spread, float boost, int k)
        {
            var isCloud = k % 3 != 0;
            return new PenetrationDebrisParticle
            {
                Active = true,
                Pos = origin,
                Vel = (axis * (isCloud ? 2.1f : 4.2f) + lateral * spread * (isCloud ? 1.8f : 2.6f) + new Vector3(0f, isCloud ? 0.7f : 1.6f, 0f)) * boost,
                BaseScale = isCloud ? new Vector3(0.15f, 0.15f, 0.15f) : new Vector3(0.05f, 0.04f, 0.06f),
                SpinYaw = k * 1.1f,
                SpinRate = isCloud ? 1.8f : 12f,
                MaxAgeSec = isCloud ? 0.52f : 0.42f,
                GravityMul = isCloud ? 0.08f : 1.05f,
                ExpandAsDust = isCloud,
                Color = isCloud ? ConcreteDustLight : ConcreteChipDark
            };
        }

        private static PenetrationDebrisParticle MakeMetalSpark(
            Vector3 origin, Vector3 axis, Vector3 lateral, float spread, float boost, int k) =>
            new()
            {
                Active = true,
                Pos = origin,
                Vel = (axis * (5.6f + (k % 3) * 1.8f) + lateral * spread * 3.8f + new Vector3(0f, 1.8f, 0f)) * boost,
                BaseScale = new Vector3(0.020f, 0.020f, 0.28f),
                SpinYaw = k * 0.6f,
                SpinRate = 8f,
                MaxAgeSec = 0.26f + (k % 3) * 0.05f,
                GravityMul = 0.72f,
                ExpandAsDust = false,
                Color = (k & 1) == 0 ? MetalSparkHot : MetalSparkAmber
            };

        private static Basis AlignForward(Vector3 vel)
        {
            var z = vel.LengthSquared() > 1e-5f ? vel.Normalized() : Vector3.Forward;
            var x = (MathF.Abs(z.Y) < 0.92f ? Vector3.Up : Vector3.Right).Cross(z).Normalized();
            return new Basis(x, z.Cross(x).Normalized(), z);
        }
    }
}
