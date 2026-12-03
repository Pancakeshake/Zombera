using Godot;

namespace Zombera.GodotSpike.Wildlife;

/// <summary>Loose wing plumage drifts behind a startled bird, then tips over and settles.</summary>
internal sealed class GodotChickenFeatherVfx
{
    private struct Feather
    {
        public Vector3 Pos, Velocity; public float Age, Seed, Length, Rest, Heading; public Color Tint;
    }
    private readonly Feather[] _live = new Feather[24];
    private readonly System.Random _rng = new(438);
    private readonly MultiMesh _mesh;
    private int _count;
    public GodotChickenFeatherVfx(Node3D root)
    {
        _mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = Plume(), InstanceCount = _live.Length, VisibleInstanceCount = 0 };
        root.AddChild(new MultiMeshInstance3D
        {
            Name = "ChickenStartleFeathers",
            Multimesh = _mesh,
            VisibilityRangeEnd = 48f,
            MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/chicken_feather.gdshader") },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    public void Startle(Vector3 chicken, Vector3 travel, Color plumage)
    {
        var forward = new Vector3(travel.X, 0, travel.Z).Normalized();
        if (forward.IsZeroApprox())
            return;
        var side = Vector3.Up.Cross(forward);
        for (int i = 0; i < 5 && _count < _live.Length; i++)
        {
            float lateral = (i % 2 == 0 ? 1f : -1f) * (.30f + _rng.NextSingle() * .65f), seed = _rng.NextSingle();
            var tint = plumage.Lerp(new Color("bea06e"), .08f + .30f * seed).SrgbToLinear();
            _live[_count++] = new Feather
            {
                Pos = chicken + Vector3.Up * (.21f + .10f * seed) - forward * .11f + side * (.10f * lateral),
                Velocity = side * lateral - forward * (.28f + seed * .7f) + Vector3.Up * (.77f + .81f * _rng.NextSingle()),
                Seed = seed,
                Length = .085f + seed * .092f,
                Heading = Mathf.Atan2(forward.X, forward.Z) + lateral * .8f,
                Tint = tint
            };
        }
    }

    public void Tick(float dt, System.Func<float, float, float> ground)
    {
        if (_count == 0 || dt <= 0)
            return;
        for (int i = _count - 1; i >= 0; i--)
        {
            ref var f = ref _live[i];
            f.Age += dt;
            if (f.Rest > .82f || f.Age > 4f)
            {
                _live[i] = _live[--_count];
                continue;
            }
            if (f.Rest > 0f)
            {
                f.Rest += dt;
                continue;
            }
            var phase = f.Seed * Mathf.Tau + f.Age * 5.2f;
            var terminal = new Vector3(.30f + Mathf.Sin(phase) * .23f, -.45f, Mathf.Cos(phase) * .22f);
            f.Velocity = f.Velocity.Lerp(terminal, 1f - Mathf.Exp(-dt * 1.9f));
            f.Pos += f.Velocity * dt;
            float y = ground(f.Pos.X, f.Pos.Z) + .015f;
            if (f.Pos.Y <= y)
            {
                f.Pos.Y = y;
                f.Rest = dt;
            }
        }
        var bounds = new Aabb();
        for (int i = 0; i < _count; i++)
        {
            ref var f = ref _live[i];
            float flutter = f.Age * (5.7f + 2.2f * f.Seed) + f.Seed * Mathf.Tau;
            float airborne = f.Rest > 0f ? 0f : 1f;
            var b = Basis.FromEuler(new Vector3(Mathf.Sin(flutter) * .76f * airborne, f.Heading + f.Age * (1.4f + f.Seed), Mathf.Cos(flutter * .78f) * 1.28f * airborne));
            float scale = f.Length * (1f - Mathf.SmoothStep(.45f, .82f, f.Rest));
            _mesh.SetInstanceTransform(i, new Transform3D(b.ScaledLocal(Vector3.One * scale), f.Pos));
            _mesh.SetInstanceColor(i, f.Tint); // Plumage tint is linear from the first frame.
            bounds = i == 0 ? new Aabb(f.Pos, Vector3.Zero) : bounds.Expand(f.Pos);
        }
        if (_count > 0)
            _mesh.CustomAabb = bounds.Grow(.20f);
        _mesh.VisibleInstanceCount = _count;
    }

    public void Clear()
    {
        if (_count == 0)
            return;
        _count = 0;
        _mesh.VisibleInstanceCount = 0;
    }

    private static ArrayMesh Plume()
    {
        // Thin, asymmetrical flight feather with a bowed shaft and two small notches in its trailing vane.
        float[] widths = { .009f, .012f, .066f, .108f, .132f, .146f, .134f, .119f, .087f, .047f, .003f };
        var s = new SurfaceTool();
        s.Begin(Mesh.PrimitiveType.Triangles);
        for (int row = 0; row < widths.Length - 1; row++)
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 a = Section(row, 0, widths), b = Section(row, side, widths), c = Section(row + 1, 0, widths), d = Section(row + 1, side, widths);
                if (side < 0)
                {
                    (a, b) = (b, a);
                    (c, d) = (d, c);
                }
                Add(s, a);
                Add(s, b);
                Add(s, c);
                Add(s, c);
                Add(s, b);
                Add(s, d);
            }
        s.GenerateNormals();
        return s.Commit();
    }
    private static Vector3 Section(int row, int side, float[] widths)
    {
        float v = row * .1f, width = widths[row] * (side < 0 ? .69f : 1f);
        if (side > 0 && row is 5 or 8)
            width *= .68f;
        return new Vector3(side * width + .048f * v * v, .13f * v * v + (side == 0 ? .025f : 0f) * Mathf.Sin(v * Mathf.Pi), v - .5f);
    }
    private static void Add(SurfaceTool s, Vector3 p)
    {
        float v = p.Z + .5f;
        s.SetUV(new Vector2(.5f + (p.X - .048f * v * v) * 3.1f, v));
        s.AddVertex(p);
    }
}
