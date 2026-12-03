// Fire-cell transitions: deposited extinguisher foam and the low flame front between two fuels.
using System;
using Godot;

namespace Zombera.GodotSpike.Fire;

internal sealed class GodotFireContactVfx
{
    private const int PatchLimit = 32, FrontLimit = 12, Tongues = 10;
    private struct Patch { public Transform3D Ground; public float Seed, Age; }
    private sealed class Front
    {
        public readonly Vector3[] Points = new Vector3[Tongues];
        public float Age, Seed;
    }
    private readonly Patch[] _patches = new Patch[PatchLimit];
    private readonly Front[] _fronts = new Front[FrontLimit];
    private readonly MultiMesh _foam, _flames;
    private readonly ShaderMaterial _proceduralFlame;
    private static readonly StringName SimTime = new("sim_time");
    private static readonly Color SpreadTint = new Color(1f, 0.83f, 0.57f).SrgbToLinear();
    private int _patchCount, _frontCount, _patchCursor, _frontCursor;

    public GodotFireContactVfx(Node3D parent, ShaderMaterial flame)
    {
        if (flame == null)
        {
            _proceduralFlame = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/fire_flame.gdshader") };
            _proceduralFlame.SetShaderParameter("soft_fade_dist", 0.06f);
            _proceduralFlame.SetShaderParameter("emission_boost", 1.65f);
            flame = _proceduralFlame;
        }
        _foam = Pool(parent, "SuppressionFoamDeposits", PatchLimit, new PlaneMesh { Size = Vector2.One },
            new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/suppression_foam.gdshader"), RenderPriority = 4 });
        _flames = Pool(parent, "FireSpreadFronts", FrontLimit * Tongues,
            new QuadMesh { Size = Vector2.One, CenterOffset = Vector3.Up * 0.5f }, flame);
        for (int i = 0; i < _fronts.Length; i++) _fronts[i] = new Front();
    }

    private static MultiMesh Pool(Node3D parent, string name, int count, Mesh mesh, Material material)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            UseColors = true, Mesh = mesh, InstanceCount = count, VisibleInstanceCount = 0 };
        parent.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 95f });
        return mm;
    }

    public void Deposit(FireCell cell, Vector3 dir, Func<float, float, float> ground)
    {
        float yaw = Mathf.Atan2(dir.X, dir.Z);
        var point = new Vector3(cell.WorldX, cell.WorldY, cell.WorldZ);
        var tr = GodotBloodSplatter.OnSurface(point, yaw, 1.1f, ground);
        tr.Origin += tr.Basis.Y * 0.030f;
        tr.Basis = tr.Basis.ScaledLocal(new Vector3(2.1f, 1f, 2.6f));
        var patch = new Patch { Ground = tr, Seed = cell.SeedPhase / Mathf.Tau };
        if (_patchCount < PatchLimit) { _patches[_patchCount++] = patch; return; }
        _patches[_patchCursor] = patch;
        _patchCursor = (_patchCursor + 1) % PatchLimit;
    }

    public void Spread(Vector3 origin, FireCell receiver, float clock, Func<float, float, float> ground)
    {
        receiver.SpreadVisualStart = clock;
        int slot = _frontCount;
        if (_frontCount < FrontLimit) _frontCount++;
        else { slot = _frontCursor; _frontCursor = (_frontCursor + 1) % FrontLimit; }
        var front = _fronts[slot];
        front.Age = 0f; front.Seed = receiver.SeedPhase / Mathf.Tau;
        var end = new Vector3(receiver.WorldX, receiver.WorldY, receiver.WorldZ);
        var side = Vector3.Up.Cross(end - origin).Normalized();
        for (int i = 0; i < Tongues; ++i)
        {
            float s = (i + 0.5f) / Tongues;
            var point = origin.Lerp(end, s) + side * (MathF.Sin(i * 2.37f + receiver.SeedPhase) * 0.225f);
            point.Y = ground(point.X, point.Z) + 0.035f;
            front.Points[i] = point;
        }
    }

    public void Tick(float dt, float clock)
    {
        if (_patchCount > 0) DrawFoam(dt);
        if (_frontCount == 0) return;
        _proceduralFlame?.SetShaderParameter(SimTime, clock);
        int i = 0, drawn = 0;
        var bounds = new Aabb();
        while (i < _frontCount)
        {
            var f = _fronts[i];
            f.Age += dt;
            if (f.Age >= 1.30f) { _fronts[i] = _fronts[--_frontCount]; _fronts[_frontCount] = f; continue; }
            i++;
            for (int k = 0; k < Tongues; k++)
            {
                float phase = (f.Age - 0.79f * k / (Tongues - 1)) / 0.50f;
                if (phase <= 0f || phase >= 1f) continue;
                float pulse = MathF.Sin(phase * Mathf.Pi);
                float wave = 0.5f + 0.5f * MathF.Sin(k * 4.13f + f.Seed * 19f);
                float height = (0.40f + 0.36f * wave) * (0.20f + 0.8f * pulse);
                var p = f.Points[k]; float width = 0.36f + 0.48f * pulse;
                _flames.SetInstanceTransform(drawn, new Transform3D(Basis.FromScale(new Vector3(width, height, 1f)), p));
                var linearTint = SpreadTint;
                linearTint.A = MathF.Min(1f, pulse * 1.85f);
                _flames.SetInstanceColor(drawn, linearTint);
                _flames.SetInstanceCustomData(drawn, new Color((f.Seed + k * 0.617f) % 1f, phase, 0f, 1f));
                bounds = drawn++ == 0 ? new Aabb(p, Vector3.Zero) : bounds.Expand(p);
            }
        }
        if (drawn > 0) _flames.CustomAabb = bounds.Grow(1f);
        _flames.VisibleInstanceCount = drawn;
    }

    private void DrawFoam(float dt)
    {
        int i = 0;
        var bounds = new Aabb();
        while (i < _patchCount)
        {
            ref var p = ref _patches[i];
            p.Age += dt;
            if (p.Age >= 8f) { p = _patches[--_patchCount]; continue; }
            _foam.SetInstanceTransform(i, p.Ground);
            _foam.SetInstanceCustomData(i, new Color(p.Seed, p.Age / 8f, 0f, 1f));
            bounds = i++ == 0 ? new Aabb(p.Ground.Origin, Vector3.Zero) : bounds.Expand(p.Ground.Origin);
        }
        if (_patchCount > 0) _foam.CustomAabb = bounds.Grow(1.8f);
        _foam.VisibleInstanceCount = _patchCount;
    }

    public void Clear()
    {
        _foam.VisibleInstanceCount = _flames.VisibleInstanceCount = 0;
        _patchCount = _frontCount = _patchCursor = _frontCursor = 0;
    }
}
