// GodotVfxPool.Assets.cs — builds the pooled emitters (soft billboard sprites with colour ramps) and the decal ring
// with procedural radial blood / scorch textures. Runs once at startup.

using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotVfxPool
    {
        private Texture2D _bloodTex;
        private Texture2D _bloodNormal;
        private Texture2D _scorchTex;
        private Texture2D _soft;

        private readonly record struct EmitterDef(
            int Amount, float Life, float VelMin, float VelMax, float Spread, Vector3 Dir, float Gravity,
            float Size, Color From, Color To, bool Additive, bool OneShot);

        private static EmitterDef Def(Fx fx) => fx switch
        {
            Fx.Muzzle => new(10, 0.07f, 1f, 3f, 40f, Vector3.Up, 0f, 0.16f, new Color(1f, 0.85f, 0.5f), new Color(1f, 0.4f, 0.1f, 0f), true, true),
            Fx.Spark => new(3, 0.25f, 0.4f, 1.0f, 45f, Vector3.Up, -9.8f, 0.05f, new Color(0.35f, 0.26f, 0.10f), new Color(0.30f, 0.12f, 0.03f, 0f), true, true),
            Fx.Blood => new(5, 0.4f, 0.3f, 1.0f, 75f, new Vector3(0.7f, 0.25f, 0.65f), -9.8f, 0.08f, new Color(0.45f, 0.02f, 0.02f, 0.95f), new Color(0.25f, 0f, 0f, 0f), false, true),
            Fx.Fire => new(56, 0.9f, 1f, 2.5f, 15f, Vector3.Up, 1.5f, 0.6f, new Color(1f, 0.75f, 0.3f), new Color(0.8f, 0.15f, 0.05f, 0f), true, false),
            Fx.Splash => new(12, 0.25f, 1f, 2f, 60f, Vector3.Up, -9.8f, 0.06f, new Color(0.85f, 0.9f, 1f, 0.6f), new Color(0.85f, 0.9f, 1f, 0f), false, true),
            _ => new(40, 1.6f, 1f, 3f, 50f, Vector3.Up, 0.8f, 1.1f, new Color(0.25f, 0.23f, 0.22f, 0.7f), new Color(0.4f, 0.4f, 0.4f, 0f), false, true),
        };

        private void BuildPools()
        {
            _soft = Radial(new Color(1f, 1f, 1f, 1f), new Color(1f, 1f, 1f, 0f), 64);
            for (var k = 0; k < (int)Fx.Count; k++)
            {
                var fx = (Fx)k;
                var def = Def(fx);
                _pools[k] = new GpuParticles3D[fx == Fx.Fire ? FireCount : PerKind];
                var proc = ProcessMaterial(def);
                var mesh = SpriteMesh(def);
                for (var i = 0; i < _pools[k].Length; i++) _pools[k][i] = AddEmitter(fx, def, proc, mesh);
            }
        }

        private GpuParticles3D AddEmitter(Fx fx, EmitterDef def, ParticleProcessMaterial proc, Mesh mesh)
        {
            var p = new GpuParticles3D
            {
                Name = fx.ToString(), Amount = def.Amount, Lifetime = def.Life, OneShot = def.OneShot,
                Explosiveness = def.OneShot ? 0.9f : 0f, ProcessMaterial = proc, DrawPass1 = mesh, Emitting = false,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityAabb = new Aabb(new Vector3(-4f, -2f, -4f), new Vector3(8f, 8f, 8f)),
            };
            _root.AddChild(p);
            return p;
        }

        private static ParticleProcessMaterial ProcessMaterial(EmitterDef def)
        {
            var ramp = new Gradient();
            ramp.SetColor(0, def.From);
            ramp.SetColor(1, def.To);
            return new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Sphere,
                EmissionSphereRadius = 0.15f,
                Direction = def.Dir,
                Spread = def.Spread,
                InitialVelocityMin = def.VelMin,
                InitialVelocityMax = def.VelMax,
                Gravity = new Vector3(0f, def.Gravity, 0f),
                ScaleMin = 0.7f,
                ScaleMax = 1.3f,
                ColorRamp = new GradientTexture1D { Gradient = ramp },
            };
        }

        private Mesh SpriteMesh(EmitterDef def) => new QuadMesh
        {
            Size = new Vector2(def.Size, def.Size),
            Material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = def.Additive ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
                VertexColorUseAsAlbedo = true,
                AlbedoTexture = _soft,
            },
        };

        private void BuildDecals()
        {
            _bloodTex = GD.Load<Texture2D>(GodotBloodSplatter.AlbedoPath);
            _bloodNormal = GD.Load<Texture2D>(GodotBloodSplatter.NormalPath);
            _scorchTex = Radial(new Color(0.03f, 0.03f, 0.03f, 0.9f), new Color(0.1f, 0.08f, 0.06f, 0f), 128);
            for (var i = 0; i < _decals.Length; i++)
            {
                _decals[i] = new Decal
                {
                    Visible = false, CullMask = 1,
                    DistanceFadeEnabled = true, DistanceFadeBegin = 70f, DistanceFadeLength = 20f,
                };
                _root.AddChild(_decals[i]);
            }
        }

        private static GradientTexture2D Radial(Color inner, Color outer, int size)
        {
            var g = new Gradient();
            g.SetColor(0, inner);
            g.SetColor(1, outer);
            g.AddPoint(0.55f, inner.Lerp(outer, 0.3f));
            return new GradientTexture2D
            {
                Gradient = g, Width = size, Height = size,
                Fill = GradientTexture2D.FillEnum.Radial,
                FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
            };
        }
    }
}
