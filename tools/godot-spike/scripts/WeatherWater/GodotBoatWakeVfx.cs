// Detached, paired surface crests laid down by the moving skiff's trailing hull corners.
using System;
using Godot;

namespace Zombera.GodotSpike.WeatherWater;

public sealed class GodotBoatWakeVfx
{
    private const int Capacity = 40;
    private struct Crest
    {
        public Vector3 Position, Forward;
        public float Strength, Seed, Age, Life;
        public bool Inland;
    }
    private readonly Crest[] _crests = new Crest[Capacity / 2];
    private readonly MultiMesh _mesh;
    public MultiMeshInstance3D Node { get; }
    private float _distance;
    private int _count, _replace, _sequence;

    public GodotBoatWakeVfx(Node3D parent)
    {
        _mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = new PlaneMesh { Size = Vector2.One, SubdivideWidth = 3, SubdivideDepth = 6 },
            InstanceCount = Capacity, VisibleInstanceCount = 0 };
        Node = new MultiMeshInstance3D { Name = "Wake", Multimesh = _mesh, Visible = false,
            MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/boat_wake.gdshader"), RenderPriority = 3 },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 70f };
        parent.AddChild(Node);
    }

    public void Observe(Vector3 position, Vector3 displacement, float speed, float waterY, bool inland)
    {
        displacement.Y = 0f;
        float moved = displacement.Length();
        if (MathF.Abs(speed) < 0.8f || moved <= 0.0001f || moved > 2.8f) { _distance = 0f; return; }
        float strength = Mathf.Clamp(MathF.Abs(speed) / 9f, 0.1f, 1f);
        _distance += moved;
        float spacing = Mathf.Lerp(0.49f, 0.92f, strength);
        if (_distance < spacing) return;
        _distance %= spacing;
        var forward = displacement / moved;
        position -= forward * 1.62f;
        position.Y = waterY + 0.024f;
        int index = _count < _crests.Length ? _count++ : _replace;
        if (_count == _crests.Length) _replace = (_replace + 1) % _crests.Length;
        _crests[index] = new Crest { Position = position, Forward = forward, Strength = strength, Inland = inland,
            Seed = (++_sequence * 0.618034f) % 1f, Life = 0.94f + strength * 1.32f };
    }

    public void Clear()
    {
        _distance = 0f;
        _count = _replace = 0;
        if (Node.Visible) { Node.Visible = false; _mesh.VisibleInstanceCount = 0; }
    }

    public void Tick(float dt, Vector2 focus, GodotFrameBudgetGovernor governor = null)
    {
        if (_count == 0 || dt <= 0f) return;
        int cap = governor?.ScalePoolCap(Capacity, 4, isWeather: false) ?? Capacity;
        int i = 0, visible = 0;
        var bounds = new Aabb();
        while (i < _count)
        {
            ref var c = ref _crests[i];
            c.Age += dt;
            if (c.Age >= c.Life) { c = _crests[--_count]; continue; }
            i++;
            if (visible + 2 > cap) continue;
            bool seen = governor?.IsPointVisible(c.Position, 4f) ?? focus.DistanceSquaredTo(new Vector2(c.Position.X, c.Position.Z)) < 74f * 74f;
            if (!seen) continue;
            bounds = visible == 0 ? new Aabb(c.Position, Vector3.Zero) : bounds.Expand(c.Position);
            Draw(c, -1f, visible++);
            Draw(c, 1f, visible++);
        }
        if (visible > 0) _mesh.CustomAabb = bounds.Grow(5.5f);
        _mesh.VisibleInstanceCount = visible;
        Node.Visible = visible > 0;
    }

    private void Draw(in Crest c, float sign, int index)
    {
        float t = c.Age / c.Life;
        var outward = new Vector3(c.Forward.Z, 0f, -c.Forward.X) * sign;
        float fan = 0.58f + c.Age * (0.52f + c.Strength * 0.85f);
        var point = c.Position + outward * fan - c.Forward * c.Age * 0.42f;
        var along = (c.Forward - outward * (0.36f + (1f - c.Strength) * 0.27f)).Normalized();
        float len = (0.78f + 0.68f * c.Strength) * (1f + 0.33f * t);
        float width = (0.20f + 0.30f * c.Strength) * (1f + 0.9f * t);
        var basis = new Basis(Vector3.Up.Cross(along) * width, Vector3.Up, along * len);
        _mesh.SetInstanceTransform(index, new Transform3D(basis, point));
        _mesh.SetInstanceCustomData(index, new Color(c.Seed, t, c.Strength, c.Inland ? 1f : 0f));
    }
}
