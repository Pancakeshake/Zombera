using System;
using Godot;

namespace Zombera.GodotSpike.WeatherWater;

/// <summary>Bounded leaves shed by the nearest live deciduous crown, with flutter, drift and ground contact.</summary>
public sealed class GodotAutumnLeafVfx
{
    private struct Leaf
    {
        public Vector3 Position, Velocity; public float Phase, Size, Age, Rest, Heading; public Color Tint;
    }
    private readonly Leaf[] _leaves = new Leaf[42];
    private readonly Random _random = new(819);
    private readonly MultiMesh _mesh;
    private readonly MultiMeshInstance3D _node;
    private int _count;
    private float _nextLeaf;
    private static readonly Color[] Pigments = { new("bea06e"), new("a3683c"), new("8c553a"), new("dcbe5a") };

    public GodotAutumnLeafVfx(Node3D parent)
    {
        _mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = LeafMesh(),
            InstanceCount = _leaves.Length,
            VisibleInstanceCount = 0
        };
        _node = new MultiMeshInstance3D
        {
            Name = "AutumnLeaves",
            Multimesh = _mesh,
            Visible = false,
            MaterialOverride = GD.Load<Material>("res://assets/vfx/autumn_leaf.tres"),
            VisibilityRangeEnd = 42f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        parent.AddChild(_node);
    }

    public void Tick(float dt, bool sheds, Vector3 canopy, Vector3 wind, Func<float, float, float> ground)
    {
        if (dt <= 0f)
            return;
        if (sheds && (_nextLeaf -= dt) <= 0f)
        {
            Spawn(canopy, wind);
            _nextLeaf = (.16f + _random.NextSingle() * .29f) / Mathf.Clamp(wind.Length(), .8f, 1.8f);
        }
        if (!sheds)
            _nextLeaf = 0f;
        if (_count == 0)
            return;
        for (int i = _count - 1; i >= 0; i--)
        {
            ref var leaf = ref _leaves[i];
            leaf.Age += dt;
            if (leaf.Age > 11f || leaf.Rest >= 1.8f)
            {
                _leaves[i] = _leaves[--_count];
                continue;
            }
            Advance(ref leaf, dt, wind, ground);
        }
        for (int i = 0; i < _count; i++)
            Draw(i);
        _mesh.VisibleInstanceCount = _count;
        _node.Visible = _count > 0;
    }

    public void Clear()
    {
        _nextLeaf = 0f;
        if (_count == 0)
            return;
        _count = 0;
        _mesh.VisibleInstanceCount = 0;
        _node.Visible = false;
    }

    private void Spawn(Vector3 canopy, Vector3 wind)
    {
        if (_count >= _leaves.Length)
            return;
        float angle = _random.NextSingle() * Mathf.Tau, radius = .85f * Mathf.Sqrt(_random.NextSingle());
        _leaves[_count++] = new Leaf
        {
            Position = canopy + new Vector3(Mathf.Cos(angle) * radius, -_random.NextSingle() * .37f, Mathf.Sin(angle) * radius),
            Velocity = wind * .4f + Vector3.Down * .5f,
            Phase = angle,
            Size = .095f + _random.NextSingle() * .074f,
            Heading = _random.NextSingle() * Mathf.Tau,
            Tint = Pigments[_random.Next(Pigments.Length)].SrgbToLinear()
        };
    }

    private static void Advance(ref Leaf leaf, float dt, Vector3 wind, Func<float, float, float> ground)
    {
        if (leaf.Rest > 0f)
        {
            leaf.Rest += dt;
            return;
        }
        float phase = leaf.Phase + leaf.Age * (3.8f + leaf.Size * 8f);
        var airflow = wind * .76f + new Vector3(Mathf.Cos(phase) * .64f, -.72f - .20f * Mathf.Abs(Mathf.Sin(phase)), Mathf.Sin(phase) * .59f);
        leaf.Velocity = leaf.Velocity.Lerp(airflow, 1f - Mathf.Exp(-dt * 2.7f));
        leaf.Position += leaf.Velocity * dt;
        float surface = ground(leaf.Position.X, leaf.Position.Z) + .014f;
        if (leaf.Position.Y <= surface)
        {
            leaf.Position.Y = surface;
            leaf.Rest = dt;
        }
    }

    private void Draw(int i)
    {
        ref var leaf = ref _leaves[i];
        float t = leaf.Age;
        float phase = leaf.Phase + t * 4.2f;
        float pitch = leaf.Rest > 0f ? .06f : Mathf.Sin(phase) * .84f;
        float roll = leaf.Rest > 0f ? .04f : Mathf.Sin(phase * .6f) * 1.19f;
        var basis = Basis.FromEuler(new Vector3(pitch, leaf.Heading + t * 1.2f, roll));
        float scale = leaf.Size * (1f - Mathf.SmoothStep(1.2f, 1.8f, leaf.Rest));
        _mesh.SetInstanceTransform(i, new Transform3D(basis.Scaled(Vector3.One * scale), leaf.Position));
        _mesh.SetInstanceColor(i, leaf.Tint); // The leaf picks its linear pigment at spawn.
    }

    private static ArrayMesh LeafMesh()
    {
        // An ovate, pointed blade with a folded midrib. Geometry supplies the outline at every mip level.
        float[] widths = { .012f, .17f, .29f, .33f, .22f, .095f, .007f };
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        for (int row = 0; row < widths.Length - 1; row++)
            for (int side = -1; side <= 1; side += 2)
                AddLeafStrip(surface, row, side, widths);
        surface.GenerateNormals();
        surface.GenerateTangents();
        return surface.Commit();
    }

    private static void AddLeafStrip(SurfaceTool s, int row, int side, float[] widths)
    {
        float v = row / 6f, v1 = (row + 1) / 6f;
        var a = new Vector3(0, .08f * Mathf.Sin(v * Mathf.Pi), v - .5f);
        var b = new Vector3(side * widths[row], -.04f * Mathf.Sin(v * Mathf.Pi), v - .5f);
        var c = new Vector3(0, .08f * Mathf.Sin(v1 * Mathf.Pi), v1 - .5f);
        var d = new Vector3(side * widths[row + 1], -.04f * Mathf.Sin(v1 * Mathf.Pi), v1 - .5f);
        if (side < 0)
        {
            (a, b) = (b, a);
            (c, d) = (d, c);
        }
        AddVertex(s, a);
        AddVertex(s, b);
        AddVertex(s, c);
        AddVertex(s, c);
        AddVertex(s, b);
        AddVertex(s, d);
    }

    private static void AddVertex(SurfaceTool s, Vector3 p)
    {
        s.SetUV(new Vector2(.5f + p.X * 1.5f, .5f + p.Z));
        s.AddVertex(p);
    }
}
