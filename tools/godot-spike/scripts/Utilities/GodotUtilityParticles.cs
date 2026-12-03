// Fixed-capacity diesel plumes and crop residue in the player-built camp.
using System;
using Godot;

namespace Zombera.GodotSpike;

internal sealed class GodotUtilityParticles
{
    private struct Particle
    {
        public Vector3 Position, Velocity;
        public float Age, Life, Size, Phase, Floor;
        public Color Tint;
    }

    private sealed class Batch
    {
        public readonly Particle[] Items;
        public readonly MultiMesh Mesh;
        public int Count;

        public Batch(Node3D root, string name, int capacity, Mesh geometry, Material material)
        {
            Items = new Particle[capacity];
            Mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true, UseCustomData = true, InstanceCount = capacity, VisibleInstanceCount = 0, Mesh = geometry };
            root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = Mesh, MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
    }

    private readonly Node3D _root;
    private readonly Random _rng = new(703);
    private Batch _smoke, _leaves;

    public GodotUtilityParticles(Node3D root) => _root = root;

    public float Exhaust(Vector3 outlet)
    {
        _smoke ??= new Batch(_root, "CampGeneratorExhaust", 64, new QuadMesh { Size = Vector2.One },
            GD.Load<ShaderMaterial>("res://assets/vfx/impact_dust.tres"));
        if (_smoke.Count < _smoke.Items.Length)
        {
            float phase = _rng.NextSingle();
            _smoke.Items[_smoke.Count++] = new Particle { Position = outlet, Velocity = new Vector3(0.10f + phase * 0.14f, 0.56f + phase * 0.26f, -0.08f),
                Size = 0.16f + phase * 0.08f, Phase = phase, Life = 1.25f + phase * 0.62f,
                Tint = new Color("5c6263").Lerp(new Color("858885"), phase).SrgbToLinear() };
        }
        return 0.11f + _rng.NextSingle() * 0.045f;
    }

    public void Harvest(Vector3 bed, string crop)
    {
        _leaves ??= new Batch(_root, "CampHarvestChaff", 80, BuildHusk(), new StandardMaterial3D {
            VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled, Roughness = 0.93f });
        var straw = crop?.Contains("wheat", StringComparison.OrdinalIgnoreCase) == true || crop?.Contains("corn", StringComparison.OrdinalIgnoreCase) == true;
        for (var i = 0; i < 19 && _leaves.Count < _leaves.Items.Length; i++)
        {
            var phase = _rng.NextSingle();
            var angle = _rng.NextSingle() * Mathf.Tau;
            var radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            var tint = straw ? new Color("856533").Lerp(new Color("dcc892"), phase) : new Color("53653b").Lerp(new Color("b0a265"), phase);
            _leaves.Items[_leaves.Count++] = new Particle { Position = bed + Vector3.Up * (0.26f + phase * 0.14f) + radial * (0.05f + phase * 0.22f),
                Velocity = radial * (0.45f + _rng.NextSingle() * 0.70f) + Vector3.Up * (0.92f + _rng.NextSingle() * 1.20f),
                Life = 0.95f + phase * 0.48f, Floor = bed.Y + 0.12f, Phase = phase, Size = 0.065f + _rng.NextSingle() * 0.085f, Tint = tint.SrgbToLinear() };
        }
    }

    public void Tick(float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0f) return;
        UpdateBatch(_smoke, dt, true);
        UpdateBatch(_leaves, dt, false);
    }

    private static void UpdateBatch(Batch batch, float dt, bool smoke)
    {
        if (batch == null || batch.Count == 0) return;
        var bounds = new Aabb(batch.Items[0].Position, Vector3.Zero);
        var kept = 0;
        for (var i = 0; i < batch.Count; i++)
        {
            var p = batch.Items[i];
            p.Age += dt;
            if (p.Age >= p.Life) continue;
            var t = p.Age / p.Life;
            var basis = smoke ? AdvanceSmoke(ref p, dt, t) : AdvanceLeaf(ref p, dt, t);
            batch.Mesh.SetInstanceTransform(kept, new Transform3D(basis, p.Position));
            var linearTint = p.Tint;
            if (smoke) linearTint.A = 0.63f * Mathf.SmoothStep(0f, 0.10f, t) * (1f - Mathf.SmoothStep(0.28f, 1f, t));
            batch.Mesh.SetInstanceColor(kept, linearTint);
            batch.Mesh.SetInstanceCustomData(kept, new Color(p.Phase, t, 0f, 1f));
            bounds = bounds.Expand(p.Position);
            batch.Items[kept++] = p;
        }
        batch.Count = kept;
        batch.Mesh.CustomAabb = bounds.Grow(0.65f);
        batch.Mesh.VisibleInstanceCount = kept;
    }

    private static Basis AdvanceSmoke(ref Particle p, float dt, float t)
    {
        p.Velocity.X += dt * 0.24f;
        p.Velocity.Y *= MathF.Exp(-0.42f * dt);
        p.Position += p.Velocity * dt;
        p.Position.Z += MathF.Sin(t * 4.5f + p.Phase * Mathf.Tau) * 0.07f * dt;
        var width = p.Size + t * (0.62f + p.Phase * 0.28f);
        return Basis.Identity.Scaled(new Vector3(width, width * 1.10f, width));
    }

    private static Basis AdvanceLeaf(ref Particle p, float dt, float t)
    {
        p.Velocity.Y -= dt * 3.9f;
        var flutter = MathF.Sin(t * 16f + p.Phase * Mathf.Tau);
        p.Position += (p.Velocity + new Vector3(0.18f * flutter, 0f, 0f)) * dt;
        if (p.Position.Y <= p.Floor)
        {
            p.Position.Y = p.Floor;
            p.Velocity = Vector3.Zero;
        }
        var size = p.Size * (1f - Mathf.SmoothStep(0.76f, 1f, t));
        var basis = Basis.FromEuler(new Vector3(0.42f + flutter * 1.25f, p.Phase * 6f + t * 4f, t * 5f));
        return basis.Scaled(new Vector3(size, size, size));
    }

    private static ArrayMesh BuildHusk()
    {
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        var v = new[] { new Vector3(0,-0.64f,0), new Vector3(-0.27f,0.11f,0), new Vector3(0,0.08f,0.15f), new Vector3(0.23f,0.03f,0), new Vector3(0.09f,0.69f,0.07f) };
        foreach (var i in new[] {0,1,2, 0,2,3, 1,4,2, 2,4,3}) surface.AddVertex(v[i]);
        surface.GenerateNormals();
        return surface.Commit();
    }

    internal static ArrayMesh BuildCropCanopy(bool cereal)
    {
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        for (int plant = 0; plant < 6; plant++)
        {
            var foot = new Vector3((plant % 3 - 1) * .39f, 0f, (plant / 3 - .5f) * .43f);
            if (cereal) AddStalk(surface, foot, plant);
            for (int leaf = 0; leaf < 7; leaf++)
                AddLeaf(surface, foot, plant * 1.73f + leaf * 2.4f, leaf, cereal);
        }
        surface.GenerateNormals();
        return surface.Commit();
    }

    private static void AddLeaf(SurfaceTool s, Vector3 foot, float angle, int leaf, bool cereal)
    {
        var axis = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle));
        var side = axis.Cross(Vector3.Up) * (cereal ? .035f : .052f);
        if (cereal) foot += Vector3.Up * (.07f + leaf * .065f);
        float height = (cereal ? .22f : .35f) * (0.66f + leaf * .05f);
        var ridge = foot + Vector3.Up * height + axis * .12f;
        var tip = foot + Vector3.Up * (height * .70f) + axis * (cereal ? .28f : .23f);
        var left = ridge - side - Vector3.Up * .029f;
        var right = ridge + side - Vector3.Up * .029f;
        foreach (var v in new[] { foot, ridge, left, foot, right, ridge, left, ridge, tip, ridge, right, tip }) s.AddVertex(v);
    }

    private static void AddStalk(SurfaceTool s, Vector3 foot, int index)
    {
        var top = foot + new Vector3(.02f * MathF.Sin(index), .65f + .035f * MathF.Sin(index * 2f), 0f);
        for (int side = 0; side < 5; side++)
        {
            float a = side * Mathf.Tau / 5f, b = (side + 1) * Mathf.Tau / 5f;
            var left = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * .015f;
            var right = new Vector3(MathF.Cos(b), 0, MathF.Sin(b)) * .015f;
            foreach (var v in new[] { foot+left, foot+right, top+left*.46f, top+left*.46f, foot+right, top+right*.46f }) s.AddVertex(v);
        }
    }

    internal static ArrayMesh BuildSeedbed()
    {
        using var s = new SurfaceTool();
        s.Begin(Mesh.PrimitiveType.Triangles);
        for (int z = 0; z < 8; z++)
        for (int x = 0; x < 10; x++)
            AddSoilCell(s, x, z);
        s.GenerateNormals();
        s.GenerateTangents();
        return s.Commit();
    }

    private static void AddSoilCell(SurfaceTool s, int x, int z)
    {
        var a = SoilPoint(x, z); var b = SoilPoint(x+1, z);
        var c = SoilPoint(x, z+1); var d = SoilPoint(x+1, z+1);
        foreach (var point in new[] { a, b, c, b, d, c })
        {
            s.SetUV(new Vector2(point.X, point.Z));
            s.AddVertex(point);
        }
    }

    private static Vector3 SoilPoint(int x, int z)
    {
        bool edge = x == 0 || x == 10 || z == 0 || z == 8;
        float variation = MathF.Sin(x * 11.2f + z * 4.1f);
        float h = edge ? .012f : .077f + .028f * MathF.Cos(z * 1.63f) + variation * .012f;
        return new Vector3((x-5) * .168f + variation * .018f, h, (z-4) * .163f + MathF.Cos(x*2f+z)*.017f);
    }

    public void Clear()
    {
        if (_smoke is { Count: >0 }) { _smoke.Count = 0; _smoke.Mesh.VisibleInstanceCount = 0; }
        if (_leaves is { Count: >0 }) { _leaves.Count = 0; _leaves.Mesh.VisibleInstanceCount = 0; }
    }
}

