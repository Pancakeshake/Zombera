using Godot;

namespace Zombera.GodotSpike.WeatherWater;

/// <summary>World-space exhalations that expand after leaving the mouth and disperse into the wind.</summary>
public sealed class GodotColdBreathVfx
{
    private struct Wisp
    {
        public Vector3 Position, Velocity; public float Age, Life, Seed, Opacity;
    }
    private readonly Wisp[] _wisps = new Wisp[12];
    private readonly MultiMesh _mesh;
    private readonly MultiMeshInstance3D _node;
    private readonly System.Random _random = new(714);
    private int _count, _remaining;
    private float _timer;

    public GodotColdBreathVfx(Node3D parent)
    {
        _mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            UseCustomData = true,
            Mesh = new QuadMesh(),
            InstanceCount = _wisps.Length,
            VisibleInstanceCount = 0
        };
        _node = new MultiMeshInstance3D
        {
            Name = "Breath",
            Multimesh = _mesh,
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = 42f,
            MaterialOverride = GD.Load<Material>("res://assets/vfx/impact_dust.tres")
        };
        parent.AddChild(_node);
    }

    public void Tick(float dt, float temperature, bool exposed, Vector3 mouth, Vector3 forward, Vector3 wind, bool exerting)
    {
        if (dt <= 0f)
            return;
        if (!exposed || temperature >= 5f || !mouth.IsFinite() || forward.IsZeroApprox())
        {
            Clear();
            return;
        }
        _timer -= dt;
        if (_timer <= 0f)
        {
            if (_remaining == 0)
                _remaining = 3;
            Emit(mouth, forward.Normalized(), Mathf.Clamp((5f - temperature) / 9f, 0f, 1f));
            _remaining--;
            _timer = _remaining > 0 ? .11f : (exerting ? .9f : 1.85f) + .30f * _random.NextSingle();
        }
        for (int i = _count - 1; i >= 0; i--)
        {
            ref var w = ref _wisps[i];
            w.Age += dt;
            if (w.Age >= w.Life)
            {
                _wisps[i] = _wisps[--_count];
                continue;
            }
            w.Velocity = w.Velocity.Lerp(wind * .29f + Vector3.Up * .21f, 1f - Mathf.Exp(-dt * 2.4f));
            w.Position += w.Velocity * dt;
        }
        for (int i = 0; i < _count; i++)
            Draw(i);
        _mesh.VisibleInstanceCount = _count;
        _node.Visible = _count > 0;
    }

    private void Emit(Vector3 mouth, Vector3 forward, float density)
    {
        if (_count == _wisps.Length)
            return;
        var right = forward.Cross(Vector3.Up);
        float seed = _random.NextSingle();
        _wisps[_count++] = new Wisp
        {
            Position = mouth + right * (seed - .5f) * .025f,
            Velocity = forward * (.62f + seed * .29f) + right * (_random.NextSingle() - .5f) * .11f + Vector3.Up * .055f,
            Seed = seed,
            Life = .72f + .25f * seed,
            Opacity = density * (.41f + .14f * seed)
        };
    }

    private void Draw(int i)
    {
        ref var w = ref _wisps[i];
        float t = w.Age / w.Life;
        float width = Mathf.Lerp(.075f, .43f + w.Seed * .13f, t);
        float alpha = w.Opacity * Mathf.SmoothStep(0f, .1f, t) * (1f - Mathf.SmoothStep(.21f, 1f, t));
        _mesh.SetInstanceTransform(i, new Transform3D(Basis.FromScale(new Vector3(width, width * .80f, 1f)), w.Position));
        _mesh.SetInstanceColor(i, new Color(.81f, .86f, .88f, alpha).SrgbToLinear());
        _mesh.SetInstanceCustomData(i, new Color(w.Seed, t, 0f, 0f));
    }

    internal bool RunResponseCheck()
    {
        Clear();
        Tick(.02f, -3f, true, Vector3.Up, Vector3.Forward, Vector3.Zero, false);
        bool formed = _count == 1 && _wisps[0].Position.Z < 0f;
        Tick(.02f, 12f, true, Vector3.Up, Vector3.Forward, Vector3.Zero, false);
        return formed && _count == 0 && _mesh.VisibleInstanceCount == 0;
    }

    public void Clear()
    {
        _remaining = 0;
        _timer = 0f;
        if (_count == 0)
            return;
        _count = 0;
        _mesh.VisibleInstanceCount = 0;
        _node.Visible = false;
    }
}
