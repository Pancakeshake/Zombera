// A single connected cloud-to-ground channel and four stepped forks at the weather system's actual strike.
using System;
using Godot;

namespace Zombera.GodotSpike.WeatherWater;

internal sealed class GodotStormChannelVfx
{
    private const int Trunk = 22, Branches = 4, Steps = 7;
    private readonly Vector3[] _path = new Vector3[Trunk + 1];
    private readonly Random _random = new(50201);
    private readonly MultiMesh _segments;
    private readonly ShaderMaterial _material;
    private static readonly StringName Envelope = new("envelope");
    private float _age;
    private int _written;
    private Aabb _bounds;

    public GodotStormChannelVfx(Node3D parent)
    {
        _segments = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = Trunk + Branches * Steps, VisibleInstanceCount = 0 };
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/storm_channel.gdshader") };
        parent.AddChild(new MultiMeshInstance3D { Name = "StormLightningChannels", Multimesh = _segments,
            MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    public void Strike(Vector3 ground)
    {
        _written = 0; _age = 0f;
        float height = 74f + 31f * _random.NextSingle();
        var drift = new Vector3(Signed(), 0f, Signed()) * (height * 0.23f);
        var jog = Vector3.Zero;
        _path[0] = ground;
        _bounds = new Aabb(ground, Vector3.Zero);
        for (int i = 1; i <= Trunk; ++i)
        {
            float f = (float)i / Trunk;
            jog = jog * 0.56f + new Vector3(Signed(), 0f, Signed()) * (height * 0.038f);
            _path[i] = ground + Vector3.Up * (height * f) + drift * f + jog;
            Segment(_path[i - 1], _path[i], 0.94f - 0.23f * f, 1f);
        }
        for (int k = 0; k < Branches; ++k) Fork(_path[6 + k * 4], height, k);
        _segments.CustomAabb = _bounds.Grow(1.8f);
        _segments.VisibleInstanceCount = _written;
        _material.SetShaderParameter(Envelope, 1f);
    }

    private void Fork(Vector3 origin, float height, int k)
    {
        float angle = (k + _random.NextSingle() * 0.66f) * Mathf.Tau / Branches;
        var drift = new Vector3(MathF.Cos(angle) * 0.71f, -0.83f, MathF.Sin(angle) * 0.71f);
        var point = origin;
        float length = height * (0.020f + _random.NextSingle() * 0.017f);
        for (int i = 0; i < Steps; ++i)
        {
            var next = point + (drift + new Vector3(Signed() * 0.77f, Signed() * 0.30f, Signed() * 0.77f)) * length;
            float t = (float)i / Steps;
            Segment(point, next, 0.49f - 0.32f * t, 0.64f - 0.43f * t);
            point = next;
        }
    }

    private void Segment(Vector3 a, Vector3 b, float width, float energy)
    {
        var delta = b - a;
        var tangent = delta.Normalized();
        var side = Vector3.Right.Cross(tangent).Normalized();
        _segments.SetInstanceTransform(_written, new Transform3D(new Basis(side, tangent.Cross(side), delta), (a + b) * 0.5f));
        _segments.SetInstanceCustomData(_written++, new Color(width, energy, 0f, 1f));
        _bounds = _bounds.Expand(b);
    }

    public void Tick(float dt)
    {
        if (_written == 0 || dt <= 0f) return;
        _age += dt;
        if (_age >= 0.41f) { Clear(); return; }
        float energy = Mathf.Exp(-_age * 8.5f) * (1f - Mathf.SmoothStep(0.19f, 0.41f, _age));
        _material.SetShaderParameter(Envelope, energy);
    }

    public void Clear()
    {
        if (_written == 0) return;
        _segments.VisibleInstanceCount = _written = 0;
    }

    private float Signed() => _random.NextSingle() * 2f - 1f;
}
