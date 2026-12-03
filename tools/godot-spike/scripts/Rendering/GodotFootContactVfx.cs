using System;
using Godot;

namespace Zombera.GodotSpike;

public enum FootContactSurface { Dirt, Gravel, ShallowWater }

/// <summary>Short-lived, world-space scuffs and splashes from planted feet.</summary>
public sealed class GodotFootContactVfx
{
    private enum Kind { Dust, Grit, Drop, Ripple }

    private static readonly Color Soil = new("bea06e"), PaleSoil = new("beb4a5"), RoadDust = new("b0a494");
    private static readonly Color DarkStone = new("69645a"), WaterBlue = new("bbcfcf"), WaterLight = new("e0e3db");

    private struct Particle
    {
        public Vector3 Position, Velocity, Scale;
        public Color Tint;
        public float Age, Lifetime, Seed, Heading, Strength, Floor;
        public bool Inland;
    }

    private sealed class Batch
    {
        public readonly Particle[] Items;
        public readonly MultiMesh Mesh;
        public int Count;

        public Batch(Node3D parent, string name, int capacity, Mesh mesh, Material material)
        {
            Items = new Particle[capacity];
            Mesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true, UseCustomData = true, Mesh = mesh,
                InstanceCount = capacity, VisibleInstanceCount = 0,
            };
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = name, Multimesh = Mesh, MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
    }

    private readonly Batch[] _batches = new Batch[4];
    private readonly Random _random = new(71831);
    private Node3D _root;
    private bool _active;

    public void Initialize(Node3D parent)
    {
        if (GodotObject.IsInstanceValid(_root) || !GodotObject.IsInstanceValid(parent)) return;
        _root = new Node3D { Name = "FootContactVfx", TopLevel = true,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        parent.AddChild(_root);
        _root.GlobalTransform = Transform3D.Identity;
        _batches[(int)Kind.Dust] = new Batch(_root, "FootContactDust", 24,
            new QuadMesh { Size = Vector2.One }, GD.Load<ShaderMaterial>("res://assets/vfx/impact_dust.tres"));
        _batches[(int)Kind.Grit] = new Batch(_root, "FootContactGrit", 48,
            new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 5, Rings = 1 },
            new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.94f });
        _batches[(int)Kind.Drop] = new Batch(_root, "FootContactDrops", 64,
            new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 8, Rings = 3 },
            new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/foot_contact_drop.gdshader"), RenderPriority = 3 });
        _batches[(int)Kind.Ripple] = new Batch(_root, "FootContactRipples", 12,
            new PlaneMesh { Size = Vector2.One, SubdivideWidth = 14, SubdivideDepth = 14 },
            GD.Load<ShaderMaterial>("res://assets/vfx/foot_contact_ripple.tres"));
    }

    public void Emit(Vector3 sole, Vector3 travelDirection, FootContactSurface surface, float strength, bool inlandWater = false)
    {
        if (!GodotObject.IsInstanceValid(_root) || !sole.IsFinite()) return;
        var forward = new Vector3(travelDirection.X, 0f, travelDirection.Z).Normalized();
        if (forward.IsZeroApprox()) forward = Vector3.Forward;
        strength = Mathf.Clamp(strength, 0f, 1f);
        var side = forward.Cross(Vector3.Up);
        if (surface == FootContactSurface.ShallowWater)
        {
            Splash(sole, forward, side, strength, inlandWater);
        }
        else
        {
            bool gravel = surface == FootContactSurface.Gravel;
            Scuff(sole, forward, side, strength, gravel);
            if (gravel) ScatterGrit(sole, forward, side, strength);
        }
        _active = true;
    }

    private void Scuff(Vector3 sole, Vector3 forward, Vector3 side, float strength, bool gravel)
    {
        int count = 1 + (strength > 0.48f ? 1 : 0) + (strength > 0.83f && !gravel ? 1 : 0);
        for (int i = 0; i < count; ++i)
        {
            float size = Range(0.24f, 0.37f) * (0.88f + strength) * (gravel ? 0.76f : 1f);
            var tint = gravel ? RoadDust : Soil.Lerp(PaleSoil, Range(0.25f, 0.78f));
            tint = tint.Darkened(0.12f);
            tint.A = (0.61f + 0.28f * strength) * (gravel ? 0.78f : 1f);
            Add(Kind.Dust, new Particle
            {
                Position = sole + Vector3.Up * (0.048f + size * 0.12f) - forward * Range(0.025f, 0.12f) + side * Range(-0.08f, 0.08f),
                Velocity = -forward * Range(0.24f, 0.67f) * (0.55f + strength) + side * Range(-0.26f, 0.26f) + Vector3.Up * Range(0.09f, 0.19f),
                Scale = new Vector3(size * Range(1.2f, 1.55f), size * Range(0.62f, 0.88f), size), Tint = tint.SrgbToLinear(),
                Seed = _random.NextSingle(), Lifetime = Range(0.40f, 0.58f) + strength * 0.14f,
            });
        }
    }

    private void ScatterGrit(Vector3 sole, Vector3 forward, Vector3 side, float strength)
    {
        int count = 2 + Mathf.RoundToInt(strength * 4f);
        for (int i = 0; i < count; ++i)
        {
            float size = Range(0.014f, 0.038f) * (0.80f + strength * 0.46f);
            Add(Kind.Grit, new Particle
            {
                Position = sole + side * Range(-0.07f, 0.07f) + Vector3.Up * 0.025f,
                Velocity = (side * Range(-1f, 1f) - forward * Range(0.1f, 0.95f)) * (0.45f + strength * 0.65f)
                    + Vector3.Up * Range(0.42f, 0.95f) * (0.8f + strength),
                Scale = new Vector3(size * 1.3f, size * Range(0.49f, 0.79f), size),
                Tint = DarkStone.Lerp(PaleSoil, _random.NextSingle()).SrgbToLinear(),
                Seed = _random.NextSingle(), Heading = Range(-Mathf.Pi, Mathf.Pi), Floor = sole.Y + size * 0.27f,
                Lifetime = Range(0.29f, 0.47f),
            });
        }
    }

    private void Splash(Vector3 sole, Vector3 forward, Vector3 side, float strength, bool inlandWater)
    {
        float diameter = 0.61f + 0.69f * strength;
        Add(Kind.Ripple, new Particle
        {
            Position = sole + Vector3.Up * 0.012f, Scale = new Vector3(diameter * 0.83f, 1f, diameter),
            Heading = Mathf.Atan2(forward.X, forward.Z), Strength = strength, Seed = _random.NextSingle(),
            Lifetime = 0.53f + 0.32f * strength, Tint = Colors.White, Inland = inlandWater,
        });
        int count = 3 + Mathf.RoundToInt(strength * 7f);
        float offset = Range(-Mathf.Pi, Mathf.Pi);
        for (int i = 0; i < count; ++i)
        {
            float angle = offset + i * 2.4f + Range(-0.32f, 0.32f);
            var radial = side * Mathf.Cos(angle) + forward * Mathf.Sin(angle);
            float size = Range(0.017f, 0.032f) * (0.76f + strength * 0.75f);
            Add(Kind.Drop, new Particle
            {
                Position = sole + radial * Range(0.06f, 0.11f) + Vector3.Up * 0.042f,
                Velocity = radial * Range(0.46f, 1.1f) * (0.58f + strength * 0.77f) - forward * 0.15f
                    + Vector3.Up * Range(0.82f, 1.55f) * (0.75f + strength * 0.94f),
                Scale = new Vector3(size, size * Range(1.4f, 2.4f), size),
                Tint = WaterBlue.Lerp(WaterLight, _random.NextSingle()).SrgbToLinear(),
                Seed = _random.NextSingle(), Floor = sole.Y, Lifetime = 0.72f,
            });
        }
    }

    private float Range(float min, float max) => Mathf.Lerp(min, max, _random.NextSingle());

    private void Add(Kind kind, Particle particle)
    {
        var batch = _batches[(int)kind];
        if (batch.Count < batch.Items.Length)
        {
            batch.Items[batch.Count++] = particle;
            return;
        }
        // If many feet land together, recycle the particle nearest the end of its life.
        int oldest = 0;
        for (int i = 1; i < batch.Count; ++i)
            if (batch.Items[i].Age / batch.Items[i].Lifetime > batch.Items[oldest].Age / batch.Items[oldest].Lifetime) oldest = i;
        batch.Items[oldest] = particle;
    }

    public void Tick(float dt)
    {
        if (!_active || dt <= 0f || !GodotObject.IsInstanceValid(_root)) return;
        _active = false;
        for (int i = 0; i < _batches.Length; ++i)
        {
            TickBatch((Kind)i, _batches[i], dt);
            _active |= _batches[i].Count > 0;
        }
    }

    private static void TickBatch(Kind kind, Batch batch, float dt)
    {
        int i = 0;
        var bounds = new Aabb();
        while (i < batch.Count)
        {
            ref var p = ref batch.Items[i];
            p.Age += dt;
            if (p.Age >= p.Lifetime || !Advance(kind, ref p, dt))
            {
                batch.Items[i] = batch.Items[--batch.Count];
                continue;
            }
            float age = p.Age / p.Lifetime;
            var linearTint = p.Tint;
            var basis = Pose(kind, p, age, ref linearTint);
            batch.Mesh.SetInstanceTransform(i, new Transform3D(basis, p.Position));
            batch.Mesh.SetInstanceColor(i, linearTint);
            batch.Mesh.SetInstanceCustomData(i, new Color(p.Seed, age, p.Strength, p.Inland ? 1f : 0f));
            bounds = i == 0 ? new Aabb(p.Position, Vector3.Zero) : bounds.Expand(p.Position);
            ++i;
        }
        // Only live feet contribute to culling and transparent sorting, even after a world warp.
        if (batch.Count > 0) batch.Mesh.CustomAabb = bounds.Grow(1f);
        if (batch.Mesh.VisibleInstanceCount != batch.Count) batch.Mesh.VisibleInstanceCount = batch.Count;
    }

    private static bool Advance(Kind kind, ref Particle p, float dt)
    {
        if (kind == Kind.Ripple) return true;
        if (kind == Kind.Dust)
        {
            p.Position += p.Velocity * dt;
            p.Velocity *= Mathf.Exp(-2.2f * dt);
            return true;
        }
        p.Position += p.Velocity * dt + Vector3.Down * (4.9f * dt * dt);
        p.Velocity.Y -= 9.8f * dt;
        if (p.Position.Y > p.Floor) return true;
        if (kind == Kind.Drop) return false;
        p.Position.Y = p.Floor;
        p.Velocity = Vector3.Zero;
        return true;
    }

    private static Basis Pose(Kind kind, in Particle p, float age, ref Color tint)
    {
        switch (kind)
        {
            case Kind.Dust:
                tint.A *= (1f - Mathf.SmoothStep(0.16f, 1f, age)) * Mathf.Lerp(0.55f, 1f, Mathf.SmoothStep(0f, 0.08f, age));
                return Basis.Identity.Scaled(p.Scale * (0.62f + 1.18f * age));
            case Kind.Grit:
                return Basis.FromEuler(new Vector3(0.4f + p.Seed, p.Heading + Mathf.Min(p.Age, 0.19f) * 7f, p.Seed * 2f))
                    .ScaledLocal(p.Scale * (1f - Mathf.SmoothStep(0.68f, 1f, age)));
            case Kind.Drop:
                var up = p.Velocity.Normalized();
                var right = up.Cross(Vector3.Forward);
                if (right.LengthSquared() < 0.0001f) right = up.Cross(Vector3.Right);
                right = right.Normalized();
                return new Basis(right, up, right.Cross(up)).ScaledLocal(p.Scale);
            default:
                return new Basis(Vector3.Up, p.Heading).ScaledLocal(p.Scale);
        }
    }

    public void Clear()
    {
        _active = false;
        if (!GodotObject.IsInstanceValid(_root)) return;
        foreach (var batch in _batches)
        {
            batch.Count = 0;
            batch.Mesh.VisibleInstanceCount = 0;
        }
    }
}
