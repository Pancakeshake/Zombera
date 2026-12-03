// Draws contact dust, tumbling fragments and hot metal streaks from the same bounded particle pool.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotBallisticsPenetrationVfx
    {
        public const int MaxDebrisParticles = 160;

        private enum ParticleKind { Chip, Dust, Spark }

        private struct Particle
        {
            public bool Active;
            public ParticleKind Kind;
            public Vector3 Position, Velocity, Size;
            public Basis Orientation;
            public Color Color;
            public float Age, Lifetime, Seed, Spin;
        }

        private static readonly Color ConcreteChip = Color.FromHtml("847f7a").SrgbToLinear();
        private static readonly Color ConcreteDust = Color.FromHtml("c4bfb1").SrgbToLinear();
        private static readonly Color TimberEndGrain = Color.FromHtml("bea06e").SrgbToLinear();
        private static readonly Color TimberBark = Color.FromHtml("957558").SrgbToLinear();
        private static readonly Color TimberDust = Color.FromHtml("c2a98a").SrgbToLinear();
        private static readonly Vector3 TumbleAxis = new Vector3(0.71f, 0.66f, 0.24f).Normalized();

        private readonly Particle[] _particles = new Particle[MaxDebrisParticles];
        private MultiMeshInstance3D _chips, _dust, _sparks;
        private int _cursor;
        private bool _needsUpdate;
        private uint _randomState = 0x2B831A3Bu;

        public int ActiveDebrisCount { get; private set; }
        public int TotalPenetrationBursts { get; private set; }
        public bool IsShadowless => _chips == null ||
            (_chips.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off &&
             _dust.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off &&
             _sparks.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off);

        public void Initialize(Node3D parent)
        {
            if (parent == null || _chips != null) return;
            var stoneAndWood = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.91f };
            _chips = AddBatch(parent, "BallisticsCoverPenetrationDebris", GodotDebrisGeometry.BuildShard(), stoneAndWood, true, false);
            var quad = new QuadMesh { Size = Vector2.One, CustomAabb = new Aabb(-0.5f, -0.5f, -0.5f, 1f, 1f, 1f) };
            _dust = AddBatch(parent, "BallisticsImpactDust", quad,
                GD.Load<ShaderMaterial>("res://assets/vfx/impact_dust.tres"), true, true);
            _sparks = AddBatch(parent, "BallisticsImpactSparks", quad,
                GD.Load<ShaderMaterial>("res://assets/vfx/impact_spark.tres"), false, true);
        }

        private static MultiMeshInstance3D AddBatch(Node3D parent, string name, Mesh mesh, Material material,
            bool colors, bool customData)
        {
            var batch = new MultiMeshInstance3D
            {
                Name = name, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
                Multimesh = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = colors,
                    UseCustomData = customData, Mesh = mesh, InstanceCount = MaxDebrisParticles, VisibleInstanceCount = 0
                }
            };
            parent.AddChild(batch);
            return batch;
        }

        public void SpawnCoverBurst(Vector3 hitPos, Vector3 entryNormal, Vector3 bulletDir,
            CoverMaterialKind material, bool penetrated)
        {
            if (material == CoverMaterialKind.None) return;
            var normal = entryNormal.LengthSquared() > 0.0001f ? entryNormal.Normalized() : Vector3.Up;
            var travel = bulletDir.LengthSquared() > 0.0001f ? bulletDir.Normalized() : -normal;
            var axis = material == CoverMaterialKind.SheetMetal
                ? (normal + travel.Bounce(normal) * 0.75f).Normalized() : normal;
            EmitSpray(hitPos + normal * 0.025f, axis, material, false);
            if (penetrated) EmitSpray(hitPos + travel * 0.24f, travel, material, true);
            TotalPenetrationBursts++;
            _needsUpdate = true;
        }

        private void EmitSpray(Vector3 origin, Vector3 axis, CoverMaterialKind material, bool exit)
        {
            var frame = AlignForward(axis);
            var phase = Random01() * Mathf.Tau;
            var count = material == CoverMaterialKind.SheetMetal ? 9 : 10;
            for (var i = 0; i < count; i++)
            {
                var angle = phase + 2.39996f * i + (Random01() - 0.5f) * 0.62f;
                var side = frame.X * MathF.Cos(angle) + frame.Y * MathF.Sin(angle);
                ref var particle = ref _particles[_cursor];
                _cursor = (_cursor + 1) % MaxDebrisParticles;
                particle = MakeParticle(material, i, out var speed);
                particle.Active = true;
                particle.Seed = Random01();
                particle.Spin = (Random01() - 0.5f) * 26f;
                var spread = Mathf.Lerp(0.18f, exit ? 0.82f : 1.65f, Random01());
                var direction = (axis + side * spread).Normalized();
                particle.Position = origin + direction * (Random01() * 0.045f);
                particle.Orientation = AlignForward(direction) * new Basis(Vector3.Back, angle);
                particle.Velocity = direction * speed * (exit ? 1.18f : 1f);
            }
        }

        private Particle MakeParticle(CoverMaterialKind material, int index, out float speed)
        {
            var variation = Random01();
            if (material == CoverMaterialKind.SheetMetal)
            {
                speed = index == 0 ? 1.1f : Mathf.Lerp(2.6f, 7.8f, variation);
                return new Particle
                {
                    Kind = ParticleKind.Spark,
                    Lifetime = index == 0 ? 0.045f : Mathf.Lerp(0.105f, 0.245f, Random01())
                };
            }

            var wood = material == CoverMaterialKind.WoodFence;
            if (index < (wood ? 2 : 5))
            {
                var width = Mathf.Lerp(0.22f, wood ? 0.35f : 0.51f, variation);
                speed = Mathf.Lerp(0.55f, 2.1f, Random01());
                return new Particle
                {
                    Kind = ParticleKind.Dust,
                    Size = new Vector3(width, width * (0.72f + Random01() * 0.24f), 1f),
                    Color = wood ? TimberDust : ConcreteDust,
                    Lifetime = Mathf.Lerp(0.34f, wood ? 0.51f : 0.69f, variation)
                };
            }

            speed = Mathf.Lerp(1.6f, 4.4f, Random01());
            var size = wood ? new Vector3(0.039f, 0.026f, 0.175f) : new Vector3(0.072f, 0.051f, 0.085f);
            return new Particle
            {
                Kind = ParticleKind.Chip,
                Size = size * Mathf.Lerp(0.47f, 1.23f, variation),
                Color = wood ? TimberBark.Darkened(0.23f).Lerp(TimberEndGrain, variation * variation) : ConcreteChip.Lightened(variation * 0.10f),
                Lifetime = Mathf.Lerp(0.26f, 0.51f, Random01())
            };
        }

        public void Tick(float dt)
        {
            if (!_needsUpdate || _chips == null || dt <= 0f) return;
            var chipBatch = _chips.Multimesh;
            var dustBatch = _dust.Multimesh;
            var sparkBatch = _sparks.Multimesh;
            var chips = 0;
            var dust = 0;
            var sparks = 0;
            for (var i = 0; i < _particles.Length; i++)
            {
                ref var p = ref _particles[i];
                if (!p.Active) continue;
                var t = p.Age / p.Lifetime;
                switch (p.Kind)
                {
                    case ParticleKind.Dust: WriteDust(dustBatch, dust++, in p, t); break;
                    case ParticleKind.Spark: WriteSpark(sparkBatch, sparks++, in p, t); break;
                    default: WriteChip(chipBatch, chips++, in p, t); break;
                }
                Advance(ref p, dt);
            }
            chipBatch.VisibleInstanceCount = chips;
            dustBatch.VisibleInstanceCount = dust;
            sparkBatch.VisibleInstanceCount = sparks;
            ActiveDebrisCount = chips + dust + sparks;
            _needsUpdate = ActiveDebrisCount > 0;
        }

        private static void Advance(ref Particle p, float dt)
        {
            p.Age += dt;
            p.Active = p.Age < p.Lifetime;
            if (!p.Active) return;
            if (p.Kind == ParticleKind.Dust)
            {
                p.Velocity *= MathF.Exp(-4.8f * dt);
                p.Velocity.Y += 0.28f * dt;
            }
            else p.Velocity.Y -= 9.81f * dt;
            p.Position += p.Velocity * dt;
        }

        private static void WriteChip(MultiMesh batch, int i, in Particle p, float t)
        {
            var size = p.Size * (1f - Mathf.SmoothStep(0.64f, 1f, t));
            var spin = p.Orientation * new Basis(TumbleAxis, p.Spin * p.Age);
            batch.SetInstanceTransform(i, new Transform3D(spin * Basis.FromScale(size), p.Position));
            batch.SetInstanceColor(i, p.Color); // Chip colours come from the linear material palette.
        }

        private static void WriteDust(MultiMesh batch, int i, in Particle p, float t)
        {
            var size = p.Size * (0.68f + 1.44f * MathF.Sqrt(t));
            var linearColor = p.Color;
            linearColor.A = (0.86f - 0.22f * p.Seed) * (1f - Mathf.SmoothStep(0.10f, 1f, t));
            batch.SetInstanceTransform(i, new Transform3D(Basis.FromScale(size), p.Position));
            batch.SetInstanceColor(i, linearColor);
            batch.SetInstanceCustomData(i, new Color(p.Seed, t, 0f, 1f));
        }

        private static void WriteSpark(MultiMesh batch, int i, in Particle p, float t)
        {
            var speed = p.Velocity.Length();
            var dir = p.Velocity / MathF.Max(0.001f, speed);
            var length = Mathf.Clamp(speed * 0.038f, 0.046f, 0.28f) * (1f - t * 0.63f);
            var basis = AlignForward(dir) * Basis.FromScale(new Vector3(1f, 1f, length));
            var middle = p.Position - dir * (length * 0.5f);
            batch.SetInstanceTransform(i, new Transform3D(basis, middle));
            batch.SetInstanceCustomData(i, new Color((1f - t * t) * (0.81f + 0.19f * p.Seed), 0f, 0f, 1f));
        }

        public void Clear()
        {
            Array.Clear(_particles);
            ActiveDebrisCount = 0;
            _needsUpdate = false;
            if (_chips == null) return;
            _chips.Multimesh.VisibleInstanceCount = _dust.Multimesh.VisibleInstanceCount = _sparks.Multimesh.VisibleInstanceCount = 0;
        }

        public void Dispose()
        {
            if (GodotObject.IsInstanceValid(_chips)) _chips.QueueFree();
            if (GodotObject.IsInstanceValid(_dust)) _dust.QueueFree();
            if (GodotObject.IsInstanceValid(_sparks)) _sparks.QueueFree();
            _chips = _dust = _sparks = null;
            Clear();
        }

        private float Random01()
        {
            _randomState ^= _randomState << 13;
            _randomState ^= _randomState >> 17;
            _randomState ^= _randomState << 5;
            return (_randomState >> 8) * (1f / 16777216f);
        }

        private static Basis AlignForward(Vector3 z)
        {
            var x = (MathF.Abs(z.Y) < 0.92f ? Vector3.Up : Vector3.Right).Cross(z).Normalized();
            return new Basis(x, z.Cross(x), z);
        }
    }
}
