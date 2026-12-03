using System;
using Godot;

namespace Zombera.GodotSpike;

/// <summary>World-space timber chips, hot metal filings and low dust at active building sites.</summary>
public sealed class GodotConstructionVfx
{
    private enum Kind { Wood, Spark, Dust }

    private struct Particle
    {
        public Vector3 Position, Velocity, Size;
        public Basis Rotation;
        public Color Tint;
        public float Age, Life, Seed, Spin, Ground;
        public bool Bounced;
    }

    private sealed class Batch
    {
        public readonly Particle[] Live;
        public readonly MultiMesh Mesh;
        public int Count;
        private int _replace;

        public Batch(Node3D root, string name, int capacity, Mesh shape, Material material, bool dust)
        {
            Live = new Particle[capacity];
            Mesh = GodotDebrisGeometry.AddBatch(root, name, capacity, shape, material, dust, true);
        }

        public void Add(in Particle p)
        {
            if (Count < Live.Length) { Live[Count++] = p; return; }
            Live[_replace] = p;
            _replace = (_replace + 1) % Live.Length;
        }
    }

    private static readonly Color Sawdust = new Color("bea06e").SrgbToLinear();
    private static readonly Color Soil = new Color("beb4a5").SrgbToLinear();
    private static readonly Vector3 TumbleAxis = new Vector3(0.73f, 0.29f, 0.61f).Normalized();
    private readonly Random _random = new(6811);
    private readonly Node3D _root;
    private readonly Batch _wood, _sparks, _dust;
    private bool _active;

    public GodotConstructionVfx(Node3D worldParent)
    {
        _root = new Node3D { Name = "ConstructionVfx", TopLevel = true, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        worldParent.AddChild(_root);
        _root.GlobalTransform = Transform3D.Identity;
        var quad = new QuadMesh { Size = Vector2.One };
        _wood = new Batch(_root, "ConstructionWoodChips", 80, GodotDebrisGeometry.BuildShard(),
            GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Timber/rough_wood/rough_wood_rail.tres"), false);
        _sparks = new Batch(_root, "ConstructionMetalSparks", 96, quad, GD.Load<ShaderMaterial>("res://assets/vfx/impact_spark.tres"), false);
        _dust = new Batch(_root, "ConstructionDust", 48, quad, GD.Load<ShaderMaterial>("res://assets/vfx/impact_dust.tres"), true);
    }

    public void Strike(Vector3 position, Vector3 outward, bool metal, float groundY)
    {
        if (!GodotObject.IsInstanceValid(_root)) return;
        var n = outward.IsZeroApprox() ? Vector3.Up : outward.Normalized();
        var side = Tangent(n);
        var up = n.Cross(side);
        var origin = position + n * 0.035f;
        if (metal)
            ThrowSparks(origin, n, side, up, groundY);
        else
        {
            ThrowWood(origin, n, side, up, groundY);
            Puff(origin, n * 0.55f + Vector3.Up * 0.17f, Range(0.28f, 0.38f), 0.74f, Sawdust, 0.42f, groundY);
        }
        _active = true;
    }

    private void ThrowWood(Vector3 origin, Vector3 n, Vector3 side, Vector3 up, float ground)
    {
        for (int i = 0; i < 7; ++i)
        {
            var seed = _random.NextSingle();
            float longEdge = i == 0 ? 0.135f : Range(0.045f, 0.11f);
            var velocity = n * Range(0.53f, 1.35f) + side * Range(-1.25f, 1.25f)
                + up * Range(-0.65f, 0.85f) + Vector3.Up * Range(0.22f, 0.86f);
            _wood.Add(new Particle
            {
                Position = origin, Velocity = velocity, Ground = ground,
                Size = new Vector3(longEdge, longEdge * Range(0.19f, 0.41f), longEdge * Range(0.24f, 0.5f)),
                Rotation = Basis.FromEuler(new Vector3(seed * 2.4f, Range(-Mathf.Pi, Mathf.Pi), Range(-1.2f, 1.2f))),
                Life = Range(0.54f, 0.84f), Spin = Range(-17f, 17f),
            });
        }
    }

    private void ThrowSparks(Vector3 origin, Vector3 n, Vector3 side, Vector3 up, float ground)
    {
        var bias = Range(-0.8f, 0.8f);
        for (int i = 0; i < 10; ++i)
        {
            float seed = _random.NextSingle();
            var velocity = n * Range(0.75f, 2.65f) + side * (bias + Range(-1.65f, 1.65f)) + up * Range(-1.6f, 1f);
            if (i == 0) velocity *= 0.2f;
            _sparks.Add(new Particle
            {
                Position = origin, Velocity = velocity, Seed = seed, Ground = ground,
                Life = i == 0 ? 0.055f : Range(0.12f, 0.36f),
            });
        }
    }

    public void Settle(Vector3 position, Vector3 outward, float groundY)
    {
        if (!GodotObject.IsInstanceValid(_root)) return;
        var n = new Vector3(outward.X, 0f, outward.Z).Normalized();
        if (n.IsZeroApprox()) n = Vector3.Forward;
        var side = Vector3.Up.Cross(n);
        position.Y = groundY + 0.12f;
        for (int i = -1; i <= 1; ++i)
        {
            float along = i * Range(0.23f, 0.41f);
            var velocity = n * Range(0.48f, 1.15f) + side * (along * 2.25f) + Vector3.Up * Range(0.09f, 0.27f);
            Puff(position + side * along, velocity, Range(0.59f, 0.89f), Range(0.36f, 0.53f), Soil, Range(0.56f, 0.84f), groundY);
        }
        _active = true;
    }

    private void Puff(Vector3 origin, Vector3 velocity, float width, float aspect, Color tint, float life, float ground)
    {
        _dust.Add(new Particle
        {
            Position = origin, Velocity = velocity, Size = new Vector3(width, width * aspect, 1f),
            Seed = _random.NextSingle(), Tint = tint, Life = life, Ground = ground,
        });
    }

    private float Range(float lo, float hi) => Mathf.Lerp(lo, hi, _random.NextSingle());
    private static Vector3 Tangent(Vector3 axis) =>
        (MathF.Abs(axis.Y) < 0.9f ? Vector3.Up : Vector3.Right).Cross(axis).Normalized();

    public void Tick(float dt)
    {
        if (!_active || dt <= 0f || !GodotObject.IsInstanceValid(_root)) return;
        TickBatch(_wood, Kind.Wood, dt);
        TickBatch(_sparks, Kind.Spark, dt);
        TickBatch(_dust, Kind.Dust, dt);
        _active = _wood.Count + _sparks.Count + _dust.Count > 0;
    }

    private static void TickBatch(Batch batch, Kind kind, float dt)
    {
        var bounds = new Aabb();
        int i = 0;
        while (i < batch.Count)
        {
            ref var p = ref batch.Live[i];
            p.Age += dt;
            if (p.Age >= p.Life || !Move(ref p, kind, dt))
            {
                batch.Live[i] = batch.Live[--batch.Count];
                continue;
            }
            Draw(batch.Mesh, i, kind, p);
            bounds = i == 0 ? new Aabb(p.Position, Vector3.Zero) : bounds.Expand(p.Position);
            ++i;
        }
        if (batch.Count > 0) batch.Mesh.CustomAabb = bounds.Grow(1.1f);
        batch.Mesh.VisibleInstanceCount = batch.Count;
    }

    private static bool Move(ref Particle p, Kind kind, float dt)
    {
        if (kind == Kind.Dust)
        {
            p.Position += p.Velocity * dt;
            p.Velocity *= Mathf.Exp(-2.65f * dt);
            return true;
        }
        p.Position += p.Velocity * dt + Vector3.Down * (4.9f * dt * dt);
        p.Velocity.Y -= 9.8f * dt;
        if (kind == Kind.Wood) p.Rotation *= new Basis(TumbleAxis, p.Spin * dt);
        if (p.Position.Y > p.Ground + 0.012f) return true;
        if (kind == Kind.Spark) return false;
        p.Position.Y = p.Ground + 0.012f;
        if (p.Bounced) { p.Velocity = Vector3.Zero; p.Spin = 0f; return true; }
        p.Velocity *= 0.33f;
        p.Velocity.Y *= -0.62f;
        p.Spin *= 0.18f;
        p.Bounced = true;
        return true;
    }

    private static void Draw(MultiMesh mesh, int i, Kind kind, in Particle p)
    {
        float t = p.Age / p.Life;
        var pos = p.Position;
        Basis orientation;
        if (kind == Kind.Dust)
        {
            orientation = Basis.FromScale(p.Size * (0.59f + 1.32f * Mathf.Sqrt(t)));
            var linearTint = p.Tint;
            linearTint.A = (0.79f - p.Seed * 0.18f) * (1f - Mathf.SmoothStep(0.12f, 1f, t));
            mesh.SetInstanceColor(i, linearTint);
            mesh.SetInstanceCustomData(i, new Color(p.Seed, t, 0f, 1f));
        }
        else if (kind == Kind.Spark)
        {
            float speed = p.Velocity.Length();
            var direction = speed > 0.001f ? p.Velocity / speed : Vector3.Up;
            var tangent = Tangent(direction);
            float length = Mathf.Clamp(speed * 0.038f, 0.032f, 0.17f) * (1f - 0.42f * t);
            orientation = new Basis(tangent, direction.Cross(tangent), direction * length);
            pos -= direction * length * 0.5f;
            mesh.SetInstanceCustomData(i, new Color((0.85f + 0.15f * p.Seed) * (1f - t * t), 0f, 0f, 1f));
        }
        else
        {
            float fade = 1f - Mathf.SmoothStep(0.72f, 1f, t);
            orientation = p.Rotation.ScaledLocal(p.Size * fade);
        }
        mesh.SetInstanceTransform(i, new Transform3D(orientation, pos));
    }

    public void Clear()
    {
        _active = false;
        _wood.Count = _sparks.Count = _dust.Count = 0;
        if (!GodotObject.IsInstanceValid(_root)) return;
        _wood.Mesh.VisibleInstanceCount = _sparks.Mesh.VisibleInstanceCount = _dust.Mesh.VisibleInstanceCount = 0;
    }
}
