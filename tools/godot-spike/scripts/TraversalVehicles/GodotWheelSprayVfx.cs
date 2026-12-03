using System;
using Godot;

namespace Zombera.GodotSpike;

/// <summary>Water leaving a tyre separates into falling droplets and a lingering veil behind the axle.</summary>
internal sealed class GodotWheelSprayVfx
{
    private struct Drop
    {
        public Vector3 Origin, Velocity;
        public float Age, Life, Seed, Size;
        public bool Mist;
    }

    private readonly Drop[] _drops = new Drop[224];
    private readonly Random _random = new(8171);
    private readonly MultiMesh _mesh;
    private int _count, _next;

    public GodotWheelSprayVfx(Node3D parent)
    {
        _mesh = GodotDebrisGeometry.AddBatch(parent, "VehicleTireSpray", _drops.Length,
            new QuadMesh { Size = Vector2.One }, new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/tire_spray.gdshader") }, false, true);
    }

    public void Emit(Vector3 contact, Vector3 travel, Vector3 outside, float speed)
    {
        float strength = Mathf.Clamp((speed - 2f) / 13f, .15f, 1f);
        int drops = 3 + Mathf.RoundToInt(strength * 4f);
        for (int i = 0; i <= drops; i++)
        {
            bool mist = i == drops;
            float seed = _random.NextSingle();
            float lift = mist ? .30f + .24f * seed : .72f + strength * (1.1f + 1.4f * seed);
            var origin = contact + travel * (_random.NextSingle() - .5f) * .4f + outside * (_random.NextSingle() * .13f) + Vector3.Up * .045f;
            var velocity = outside * (.25f + _random.NextSingle() * strength * 1.6f)
                - travel * (.55f + strength * (1.2f + _random.NextSingle())) + Vector3.Up * lift;
            int slot = _count < _drops.Length ? _count++ : _next;
            _next = (slot + 1) % _drops.Length;
            _drops[slot] = new Drop { Origin = origin, Velocity = velocity, Seed = seed, Mist = mist,
                Life = mist ? .54f + seed * .17f : 2f * lift / 9.8f,
                Size = mist ? (.35f + .32f * seed) * (.65f + .45f * strength) : .014f + seed * .019f };
        }
    }

    public void Tick(float dt)
    {
        if (dt <= 0f || _count == 0) return;
        var bounds = new Aabb();
        int i = 0;
        while (i < _count)
        {
            ref var d = ref _drops[i];
            d.Age += dt;
            if (d.Age >= d.Life) { _drops[i] = _drops[--_count]; continue; }
            float t = d.Age / d.Life;
            Vector3 pos;
            Basis shape;
            if (d.Mist)
            {
                pos = d.Origin + d.Velocity * (d.Age / (1f + d.Age * 1.2f)) + Vector3.Up * .10f;
                float size = d.Size * (.56f + 1.52f * Mathf.Sqrt(t));
                shape = Basis.FromScale(new Vector3(size * 1.40f, size * .66f, 1f));
            }
            else
            {
                pos = d.Origin + d.Velocity * d.Age + Vector3.Down * (4.9f * d.Age * d.Age);
                var velocity = d.Velocity + Vector3.Down * (9.8f * d.Age);
                var axis = velocity.Normalized();
                var side = axis.Cross(Vector3.Up).Normalized();
                shape = new Basis(side * d.Size, axis * d.Size * (1.35f + velocity.Length() * .46f), side.Cross(axis));
            }
            _mesh.SetInstanceTransform(i, new Transform3D(shape, pos));
            _mesh.SetInstanceCustomData(i, new Color(d.Seed, t, d.Mist ? 1f : 0f, 1f));
            bounds = i == 0 ? new Aabb(pos, Vector3.Zero) : bounds.Expand(pos);
            i++;
        }
        if (_count > 0) _mesh.CustomAabb = bounds.Grow(1.5f);
        _mesh.VisibleInstanceCount = _count;
    }

    public void Clear() { _count = 0; _mesh.VisibleInstanceCount = 0; }
}
