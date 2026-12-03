using System;
using Godot;

namespace Zombera.GodotSpike;

/// <summary>Displaced soil follows the actual cut or fill and lands on the edited terrain.</summary>
public sealed class GodotEarthworkVfx
{
    private struct Piece
    {
        public Vector3 From, To;
        public float Age, Life, Lift, Size, Seed;
        public bool Dust;
    }

    private const int Capacity = 96;
    private readonly Piece[] _pieces = new Piece[Capacity];
    private readonly MultiMesh _clods, _dust;
    private readonly Func<float, float, float> _height;
    private readonly Random _random = new(61779);
    private static readonly Color DrySoil = new Color("a68c73").SrgbToLinear();
    private int _count, _next;

    public GodotEarthworkVfx(Node3D parent, Func<float, float, float> sampleHeight)
    {
        var root = new Node3D { Name = "EarthworkVfx", TopLevel = true };
        parent.AddChild(root);
        root.GlobalTransform = Transform3D.Identity;
        _height = sampleHeight;
        _clods = GodotDebrisGeometry.AddBatch(root, "EarthworkClods", Capacity,
            BuildClod(), GD.Load<ShaderMaterial>("res://assets/vfx/earthwork_soil.tres"));
        var powder = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/fire_smoke.gdshader") };
        powder.SetShaderParameter("soft_fade_dist", 0.23f);
        _dust = GodotDebrisGeometry.AddBatch(root, "EarthworkDust", Capacity, new QuadMesh { Size = Vector2.One },
            powder, true, true);
    }

    private static ArrayMesh BuildClod()
    {
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        var upper = new Vector3[6];
        var lower = new Vector3[6];
        for (int i = 0; i < upper.Length; i++)
        {
            float angle = Mathf.Tau * i / upper.Length;
            var rim = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            upper[i] = rim * (0.38f + 0.08f * Mathf.Sin(2.4f * i)) + Vector3.Up * (0.16f + 0.07f * Mathf.Cos(i));
            lower[i] = rim.Rotated(Vector3.Up, 0.25f) * (0.37f + 0.05f * Mathf.Cos(1.8f * i)) - Vector3.Up * 0.19f;
        }
        for (int i = 0; i < upper.Length; i++)
        {
            int next = (i + 1) % upper.Length;
            GodotDebrisGeometry.Face(surface, upper[i], upper[next], new Vector3(0.11f, 0.37f, -0.06f));
            GodotDebrisGeometry.Face(surface, upper[i], lower[i], upper[next]);
            GodotDebrisGeometry.Face(surface, upper[next], lower[i], lower[next]);
            GodotDebrisGeometry.Face(surface, lower[i], lower[next], new Vector3(-0.09f, -0.33f, 0.05f));
        }
        return surface.Commit();
    }

    public void Emit(Vector2 center, float radius, float cutVolume, float fillVolume, float wetness)
    {
        float volume = cutVolume + fillVolume;
        if (volume < 0.005f) return;
        bool cutting = cutVolume >= fillVolume;
        float extent = Mathf.Clamp(radius * 0.6f, 0.35f, 2.4f);
        int count = Mathf.Clamp(5 + Mathf.RoundToInt(Mathf.Sqrt(volume) * 2.3f), 6, 22);
        float phase = _random.NextSingle() * Mathf.Tau;
        for (int i = 0; i < count; i++)
        {
            float seed = _random.NextSingle();
            var outward = Vector2.FromAngle(phase + i * 2.4f + seed * 0.4f);
            float radial = cutting ? (0.54f + 0.42f * seed) : (0.12f + 0.72f * seed);
            var from = OnGround(center + outward * extent * radial);
            // Cut edges shed soil into the hollow. Fill rolls down the outside of the mound.
            float range = (cutting ? -0.72f : 0.94f) * extent * (0.28f + seed * 0.7f);
            var to = OnGround(new Vector2(from.X, from.Z) + outward * range);
            float size = (0.054f + seed * 0.13f) * (1f + wetness * 0.2f);
            Add(new Piece { From = from + Vector3.Up * 0.055f, To = to + Vector3.Up * size * 0.22f,
                Life = 0.54f + seed * 0.47f, Lift = (cutting ? 0.24f : 0.11f) + seed * 0.33f, Size = size, Seed = seed });
            if (i % 4 != 0 || wetness >= 0.65f) continue;
            var drift = new Vector3(outward.X, 0f, outward.Y);
            Add(new Piece { Dust = true, From = from + Vector3.Up * 0.17f, To = from + drift * 0.6f + Vector3.Up * 0.38f,
                Size = (0.54f + 0.62f * seed) * (1f - wetness), Seed = seed, Life = 0.56f + seed * 0.28f });
        }
    }

    private Vector3 OnGround(Vector2 point) => new(point.X, _height(point.X, point.Y), point.Y);
    private void Add(Piece piece)
    {
        if (_count < Capacity) { _pieces[_count++] = piece; return; }
        _pieces[_next] = piece;
        _next = (_next + 1) % Capacity;
    }

    public void Tick(float dt)
    {
        if (_count == 0 || dt <= 0f) return;
        int clods = 0, clouds = 0, i = 0;
        var bounds = new Aabb();
        while (i < _count)
        {
            ref var p = ref _pieces[i];
            p.Age += dt;
            if (p.Age >= p.Life) { _pieces[i] = _pieces[--_count]; continue; }
            float t = p.Age / p.Life;
            Vector3 position = p.Dust ? DrawDust(clouds++, p, t) : DrawClod(clods++, p, t);
            bounds = i == 0 ? new Aabb(position, Vector3.Zero) : bounds.Expand(position);
            i++;
        }
        if (_count > 0) _dust.CustomAabb = _clods.CustomAabb = bounds.Grow(1.2f);
        _clods.VisibleInstanceCount = clods;
        _dust.VisibleInstanceCount = clouds;
    }

    private Vector3 DrawClod(int i, in Piece p, float t)
    {
        float flight = Mathf.Min(1f, t / 0.8f);
        var pos = p.From.Lerp(p.To, flight) + Vector3.Up * (4f * p.Lift * flight * (1f - flight));
        var size = p.Size * (1f - Mathf.SmoothStep(0.82f, 1f, t));
        var spin = Basis.FromEuler(new Vector3(flight * 4f, p.Seed * Mathf.Tau, flight * 1.3f));
        _clods.SetInstanceTransform(i, new Transform3D(spin.ScaledLocal(new Vector3(size, size * 0.75f, size * 1.22f)), pos));
        return pos;
    }

    private Vector3 DrawDust(int i, in Piece p, float t)
    {
        var pos = p.From.Lerp(p.To, 1f - (1f - t) * (1f - t));
        float size = p.Size * (0.6f + Mathf.Sqrt(t));
        var linearTint = DrySoil;
        linearTint.A = 0.52f * (1f - Mathf.SmoothStep(0.15f, 1f, t));
        _dust.SetInstanceTransform(i, new Transform3D(Basis.FromScale(new Vector3(size, size * 0.65f, 1f)), pos));
        _dust.SetInstanceColor(i, linearTint);
        _dust.SetInstanceCustomData(i, new Color(p.Seed, t, 0f, 1f));
        return pos;
    }

    public void Clear()
    {
        _count = 0;
        _dust.VisibleInstanceCount = _clods.VisibleInstanceCount = 0;
    }
}
