// Grounded tire dust and rubber transfer at the two rear contact patches of the mounted car.
using System;
using Godot;

namespace Zombera.GodotSpike;

public enum TireSurface { None, Dirt, Gravel, Paved, WetPaved, ShallowWater }
public delegate TireSurface SampleTireGround(ref Vector3 contact);

public sealed class GodotVehicleTrackVfx
{
    private struct Track
    {
        public Transform3D Transform;
        public Vector3 Velocity;
        public float Age, Life, Strength, Seed;
        public Color Tint;
    }

    private sealed class Pool
    {
        public readonly Track[] Items;
        public readonly MultiMesh Mesh;
        public int Count;
        private int _replace;

        public Pool(Node3D parent, string name, int cap, Mesh shape, Material material)
        {
            Items = new Track[cap];
            Mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
                UseColors = true, Mesh = shape, InstanceCount = cap, VisibleInstanceCount = 0 };
            parent.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = Mesh, MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 85f });
        }

        public void Add(Track track)
        {
            if (Count < Items.Length) { Items[Count++] = track; return; }
            Items[_replace] = track;
            _replace = (_replace + 1) % Items.Length;
        }
    }

    private readonly Pool _dust, _skids;
    private readonly Node3D _parent;
    private GodotWheelSprayVfx _spray;
    private readonly Vector3[] _lastTire = new Vector3[2];
    private readonly bool[] _skidding = new bool[2];
    private readonly Random _rng = new(5113);
    private Vector3 _previous;
    private float _lastSpeed, _distance, _dustDistance;
    private bool _tracking;
    private static readonly Color Earth = new Color("b29979").SrgbToLinear(), Gravel = new Color("a49d91").SrgbToLinear();

    public GodotVehicleTrackVfx(Node3D parent)
    {
        _parent = parent;
        _dust = new Pool(parent, "VehicleTireDust", 64, new QuadMesh { Size = Vector2.One },
            GD.Load<ShaderMaterial>("res://assets/vfx/impact_dust.tres"));
        _skids = new Pool(parent, "VehicleBrakeSkids", 160, new PlaneMesh { Size = Vector2.One },
            new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/tire_rubber.gdshader") });
    }

    public void ResetMotion()
    {
        _tracking = false;
        _distance = _dustDistance = 0f;
        _skidding[0] = _skidding[1] = false;
    }

    public void Clear()
    {
        ResetMotion();
        _dust.Mesh.VisibleInstanceCount = _dust.Count = 0;
        _skids.Mesh.VisibleInstanceCount = _skids.Count = 0;
        _spray?.Clear();
    }

    public void Observe(float dt, Vector3 position, float yaw, float speed, bool braking, float halfTrack, float axle, SampleTireGround sample)
    {
        var travel = position - _previous;
        travel.Y = 0f;
        float moved = travel.Length();
        bool hardBrake = braking && speed > 2.3f && _lastSpeed - speed >= 5f * dt;
        if (!hardBrake) _skidding[0] = _skidding[1] = false;
        if (dt <= 0f || dt > 0.26f || moved > 0.45f + 30f * dt || MathF.Abs(speed) < 1.65f) ResetMotion();
        bool valid = _tracking;
        _tracking = true;
        _previous = position; _lastSpeed = speed;
        if (!valid || moved < 0.0001f) return;
        _distance += moved;
        _dustDistance += moved;
        if (_distance < 0.22f) return;
        _distance = 0f;
        bool dustDue = _dustDistance >= 0.59f;
        if (dustDue) _dustDistance %= 0.59f;
        var forward = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
        var side = new Vector3(forward.Z, 0f, -forward.X);
        var rear = position - forward * axle;
        for (int i = 0; i < 2; i++)
        {
            var tire = rear + side * (i == 0 ? -halfTrack : halfTrack);
            var surface = sample(ref tire);
            if (dustDue && MathF.Abs(speed) > 3.2f && surface is TireSurface.WetPaved or TireSurface.ShallowWater)
                (_spray ??= new GodotWheelSprayVfx(_parent)).Emit(tire, travel / moved, side * (i == 0 ? -1f : 1f), MathF.Abs(speed));
            if (dustDue && surface is TireSurface.Dirt or TireSurface.Gravel)
                Puff(tire, travel / moved, side * (i == 0 ? -1f : 1f), MathF.Abs(speed), surface);
            bool skid = hardBrake && surface is TireSurface.Paved or TireSurface.WetPaved;
            if (skid && _skidding[i]) Mark(_lastTire[i], tire, MathF.Abs(speed));
            _lastTire[i] = tire;
            _skidding[i] = skid;
        }
    }

    private void Puff(Vector3 tire, Vector3 direction, Vector3 outward, float speed, TireSurface surface)
    {
        float seed = _rng.NextSingle();
        float strength = Mathf.Clamp(speed / 13f, 0.28f, 1f);
        _dust.Add(new Track { Transform = new Transform3D(Basis.Identity, tire + Vector3.Up * 0.10f),
            Velocity = -direction * (0.28f + strength * 0.62f) + outward * (0.24f + seed * 0.32f) + Vector3.Up * (0.24f + seed * 0.28f),
            Life = 0.66f + seed * 0.53f, Seed = seed, Strength = strength, Tint = surface == TireSurface.Dirt ? Earth : Gravel });
    }

    private void Mark(Vector3 from, Vector3 to, float speed)
    {
        var delta = to - from;
        float length = delta.Length();
        if (length < 0.02f || length > 3.4f) return;
        var along = delta / length;
        var side = Vector3.Up.Cross(along).Normalized();
        var normal = along.Cross(side);
        var basis = new Basis(side * 0.205f, normal, along * (length + 0.022f));
        _skids.Add(new Track { Transform = new Transform3D(basis, (from + to) * 0.5f + normal * 0.019f),
            Life = 5.4f, Strength = Mathf.Clamp(speed / 10f, 0.42f, 0.91f) });
    }

    public void Tick(float dt)
    {
        if (dt <= 0f) return;
        Upload(_dust, dt, true);
        Upload(_skids, dt, false);
        _spray?.Tick(dt);
    }

    private static void Upload(Pool pool, float dt, bool dust)
    {
        if (pool.Count == 0) return;
        int i = 0;
        var bounds = new Aabb();
        while (i < pool.Count)
        {
            ref var p = ref pool.Items[i];
            p.Age += dt;
            if (p.Age >= p.Life) { p = pool.Items[--pool.Count]; continue; }
            float t = p.Age / p.Life;
            var tr = p.Transform;
            if (dust)
            {
                tr.Origin += p.Velocity * (p.Age / (1f + 0.65f * p.Age));
                float size = (0.28f + 1.22f * MathF.Sqrt(t)) * (0.6f + 0.55f * p.Strength);
                tr.Basis = Basis.FromScale(new Vector3(size * 1.36f, size * 0.82f, 1f));
                var linearTint = p.Tint;
                linearTint.A = (0.25f + 0.49f * p.Strength) * (1f - Mathf.SmoothStep(0.08f, 1f, t));
                pool.Mesh.SetInstanceColor(i, linearTint);
            }
            pool.Mesh.SetInstanceTransform(i, tr);
            pool.Mesh.SetInstanceCustomData(i, new Color(p.Seed, t, p.Strength, 1f));
            bounds = i == 0 ? new Aabb(tr.Origin, Vector3.Zero) : bounds.Expand(tr.Origin);
            i++;
        }
        if (pool.Count > 0) pool.Mesh.CustomAabb = bounds.Grow(2.1f);
        pool.Mesh.VisibleInstanceCount = pool.Count;
    }
}
