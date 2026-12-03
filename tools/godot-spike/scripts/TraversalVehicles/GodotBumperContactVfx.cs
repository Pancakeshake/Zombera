using System;
using Godot;

namespace Zombera.GodotSpike;

/// <summary>Short-lived metal flakes thrown sideways from a moving vehicle's contact with a barrier.</summary>
public sealed class GodotBumperContactVfx
{
    private struct Flake
    {
        public Vector3 Position, Velocity;
        public float Floor, Age, Life, Seed, Width;
        public bool Bounced;
    }

    private readonly Flake[] _flakes = new Flake[56];
    private readonly Random _rng = new(7181);
    private readonly MultiMesh _mesh;
    private int _count, _next;

    public GodotBumperContactVfx(Node3D root)
    {
        _mesh = GodotDebrisGeometry.AddBatch(root, "BumperContactFlakes", _flakes.Length,
            GodotDebrisGeometry.BuildShard(), GD.Load<Material>("res://assets/shared_surface_library/Metal/steel_plate/steel_plate_rail.tres"));
    }

    public void Emit(GodotMountedDrivingController.BumperContact hit, float ground)
    {
        float force = Mathf.Clamp(hit.NormalSpeed / 14f, 0.24f, 1f);
        int amount = Mathf.RoundToInt(5f + 11f * force);
        var side = hit.Normal.Cross(Vector3.Up);
        var center = hit.Position + hit.Normal * 0.10f;
        center.Y = Mathf.Max(center.Y, ground + 0.25f);
        for (int i = 0; i < amount; i++)
        {
            float s = _rng.NextSingle();
            int slot = _count < _flakes.Length ? _count++ : _next;
            _next = (slot + 1) % _flakes.Length;
            _flakes[slot] = new Flake {
                Position = center + side * ((_rng.NextSingle() - 0.5f) * 0.36f),
                Velocity = hit.Normal * (0.38f + s * force * 1.8f) + side * ((_rng.NextSingle() - 0.5f) * (2f + 5f * force))
                    + Vector3.Up * (0.48f + _rng.NextSingle() * (1.1f + 1.3f * force)),
                Seed = s, Floor = ground + 0.014f, Life = 0.77f + 0.46f * s,
                Width = 0.038f + force * (0.041f + s * 0.084f)
            };
        }
    }

    public void Tick(float dt)
    {
        if (_count == 0 || dt <= 0f) return;
        var bounds = new Aabb();
        int i = 0;
        while (i < _count)
        {
            ref var p = ref _flakes[i];
            p.Age += dt;
            if (p.Age >= p.Life) { _flakes[i] = _flakes[--_count]; continue; }
            p.Velocity.Y -= 8.9f * dt;
            p.Position += p.Velocity * dt;
            if (p.Position.Y <= p.Floor)
            {
                p.Position.Y = p.Floor;
                p.Velocity *= 0.54f;
                p.Velocity.Y = p.Bounced ? 0f : -p.Velocity.Y * 0.58f;
                p.Bounced = true;
            }
            float w = p.Width * (1f - Mathf.SmoothStep(0.82f, 1f, p.Age / p.Life));
            float spin = p.Seed * 5f + (p.Bounced ? 0f : p.Age * 13f);
            var rot = Basis.FromEuler(new Vector3(spin * 0.7f, spin, p.Bounced ? 0.10f : spin * 0.3f));
            _mesh.SetInstanceTransform(i, new Transform3D(rot.ScaledLocal(new Vector3(w, w * 0.19f, w * 0.72f)), p.Position));
            bounds = i == 0 ? new Aabb(p.Position, Vector3.Zero) : bounds.Expand(p.Position);
            i++;
        }
        if (_count > 0) _mesh.CustomAabb = bounds.Grow(0.25f);
        _mesh.VisibleInstanceCount = _count;
    }

    public void Clear() { _count = 0; _mesh.VisibleInstanceCount = 0; }
}
