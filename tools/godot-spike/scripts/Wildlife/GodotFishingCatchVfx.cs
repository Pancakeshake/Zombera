using Godot;

namespace Zombera.GodotSpike.Wildlife;

// The successful reel pulls an asymmetric sheet of drops toward shore, leaving three successive water crests.
internal sealed class GodotFishingCatchVfx
{
    private const int Drops = 16;
    private const float Duration = 1.05f;
    private readonly MultiMesh _crests, _drops;
    private readonly Vector3[] _initialVelocity = new Vector3[Drops];
    private readonly Vector3[] _origins = new Vector3[Drops];
    private readonly float[] _diameters = new float[Drops];
    private readonly System.Random _random = new(437);
    private Vector3 _center, _forward;
    private float _age = Duration, _strength, _seed, _angle;
    private bool _inland;

    public GodotFishingCatchVfx(Node3D root)
    {
        _crests = Batch(root, "FishingCatchCrests", 3,
            new PlaneMesh { Size = Vector2.One, SubdivideWidth = 14, SubdivideDepth = 14 },
            GD.Load<Material>("res://assets/vfx/foot_contact_ripple.tres"));
        _drops = Batch(root, "FishingCatchDrops", Drops,
            new SphereMesh { Radius = .5f, Height = 1, RadialSegments = 8, Rings = 3 },
            new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/foot_contact_drop.gdshader"), RenderPriority = 3 });
    }

    private static MultiMesh Batch(Node3D root, string name, int cap, Mesh shape, Material material)
    {
        var mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            UseCustomData = true,
            Mesh = shape,
            InstanceCount = cap,
            VisibleInstanceCount = 0
        };
        root.AddChild(new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = mesh,
            MaterialOverride = material,
            VisibilityRangeEnd = 68f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
        return mesh;
    }

    public void SurfaceBreak(Vector3 water, Vector3 pull, float weight, bool inland)
    {
        _age = 0;
        _center = water;
        _inland = inland;
        _forward = new Vector3(pull.X, 0, pull.Z).Normalized();
        if (_forward.IsZeroApprox())
            _forward = Vector3.Forward;
        _strength = Mathf.Clamp(.55f + .23f * weight, .58f, 1.15f);
        _angle = Mathf.Atan2(_forward.X, _forward.Z);
        _seed = _random.NextSingle();
        var side = Vector3.Up.Cross(_forward);
        for (int i = 0; i < Drops; i++)
        {
            float fan = Mathf.Lerp(-1f, 1f, (i + _random.NextSingle()) / Drops);
            float flick = _random.NextSingle();
            _origins[i] = water + side * fan * .11f + _forward * (flick * .08f) + Vector3.Up * .055f;
            _initialVelocity[i] = (_forward * (.48f + flick * .93f) + side * (fan * 1.8f) + Vector3.Up * (1.35f + flick * 1.32f)) * _strength;
            _diameters[i] = Mathf.Lerp(.014f, .043f, flick) * _strength;
        }
        var bounds = new Aabb(water - new Vector3(1.7f, .5f, 1.7f), new Vector3(3.4f, 2.4f, 3.4f));
        _drops.CustomAabb = bounds;
        _crests.CustomAabb = bounds;
        Tick(0);
    }

    public void Tick(float dt)
    {
        if (_age >= Duration)
            return;
        _age += Mathf.Max(dt, 0f);
        int n = 0;
        for (int i = 0; i < Drops; i++)
        {
            var pos = _origins[i] + _initialVelocity[i] * _age + Vector3.Down * (4.905f * _age * _age);
            if (pos.Y <= _center.Y)
                continue;
            var velocity = _initialVelocity[i] + Vector3.Down * (9.81f * _age);
            var up = velocity.Normalized();
            var right = up.Cross(Vector3.Forward);
            if (right.LengthSquared() < .0001f)
                right = up.Cross(Vector3.Right);
            right = right.Normalized();
            var basis = new Basis(right, up, right.Cross(up));
            float size = _diameters[i];
            _drops.SetInstanceTransform(n, new Transform3D(basis.ScaledLocal(new Vector3(size, size * (1.3f + .5f * velocity.Length()), size)), pos));
            _drops.SetInstanceColor(n++, new Color(.70f, .84f, .90f, .85f).SrgbToLinear());
        }
        _drops.VisibleInstanceCount = n;
        int rings = 0;
        for (int i = 0; i < 3; i++)
        {
            float phase = (_age - i * .125f) / (.79f - i * .035f);
            if (phase < 0 || phase >= 1f)
                continue;
            float width = (1.19f - i * .17f) * _strength;
            var basis = new Basis(Vector3.Up, _angle).ScaledLocal(new Vector3(width, 1, width * (.86f + i * .14f)));
            var pos = _center + _forward * (i * .21f * _strength) + Vector3.Up * (.013f + i * .001f);
            _crests.SetInstanceTransform(rings, new Transform3D(basis, pos));
            _crests.SetInstanceColor(rings, Colors.White);
            _crests.SetInstanceCustomData(rings++, new Color(Mathf.PosMod(_seed + .23f * i, 1f), phase, _strength, _inland ? 1f : 0f));
        }
        _crests.VisibleInstanceCount = rings;
    }

    public void Clear()
    {
        if (_age >= Duration)
            return;
        _age = Duration;
        _drops.VisibleInstanceCount = 0;
        _crests.VisibleInstanceCount = 0;
    }
}
