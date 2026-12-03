using Godot;

namespace Zombera.GodotSpike;

/// <summary>Small lit silhouettes circling the actual streetlamp heads on mild nights.</summary>
public sealed class GodotLampMoths
{
    private const int PerLamp = 6;
    private readonly MultiMesh _wings;
    private float _clock;

    public GodotLampMoths(Node3D root)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/lamp_moth.gdshader") };
        _wings = GodotDebrisGeometry.AddBatch(root, "StreetlampMoths", PerLamp * 2, BuildWings(), material, false, true);
    }

    public void Tick(float dt, OmniLight3D[] lamps, Vector2 focus, bool active)
    {
        if (!active) { _wings.VisibleInstanceCount = 0; return; }
        if (dt <= 0f) return;
        _clock = (_clock + dt) % 3600f;
        int count = 0;
        var bounds = new Aabb();
        for (int lamp = 0; lamp < Mathf.Min(2, lamps.Length); lamp++)
        {
            var light = lamps[lamp];
            if (!light.Visible || light.LightEnergy <= 0f) continue;
            var head = light.GlobalPosition;
            if (new Vector2(head.X, head.Z).DistanceSquaredTo(focus) > 36f * 36f) continue;
            bounds = count == 0 ? new Aabb(head, Vector3.Zero) : bounds.Expand(head);
            var seed = Mathf.PosMod(head.X * 0.11f + head.Z * 0.071f, Mathf.Tau);
            for (int i = 0; i < PerLamp; i++) Fly(count++, head, seed + i * 2.39996f, i);
        }
        if (count > 0) _wings.CustomAabb = bounds.Grow(2f);
        _wings.VisibleInstanceCount = count;
    }

    private void Fly(int instance, Vector3 head, float phase, int i)
    {
        float t = _clock * (1.65f + 0.21f * i) + phase;
        float orbit = t + 0.52f * Mathf.Sin(t * 1.73f);
        float radius = 0.24f + i * 0.105f + 0.095f * Mathf.Sin(2.72f * t + phase);
        float y = -0.42f - i * 0.085f + 0.22f * Mathf.Sin(t * 1.56f) + 0.09f * Mathf.Sin(t * 3.18f + phase);
        var pos = head + new Vector3(Mathf.Cos(orbit) * radius, y, Mathf.Sin(orbit) * radius * 0.84f);
        var rotation = Basis.FromEuler(new Vector3(0.22f * Mathf.Cos(t), -orbit, 0.56f * Mathf.Sin(t * 2.3f)));
        var wingspan = 0.052f + 0.008f * i;
        _wings.SetInstanceTransform(instance, new Transform3D(rotation.ScaledLocal(Vector3.One * wingspan), pos));
        float flap = Mathf.Sin(_clock * (38f + i * 2f) + phase);
        _wings.SetInstanceCustomData(instance, new Color(flap * 0.5f + 0.5f, i / (float)PerLamp, 0f, 1f));
    }

    private static ArrayMesh BuildWings()
    {
        using var s = new SurfaceTool();
        s.Begin(Mesh.PrimitiveType.Triangles);
        foreach (float side in new[] { -1f, 1f })
        {
            var tip = new Vector3(side * 0.50f, 0f, 0.22f);
            var back = new Vector3(side * 0.34f, 0f, -0.23f);
            var root = new Vector3(0f, 0f, 0.10f);
            var tail = new Vector3(side * 0.065f, 0f, -0.19f);
            s.AddVertex(root); s.AddVertex(tip); s.AddVertex(back);
            s.AddVertex(root); s.AddVertex(back); s.AddVertex(tail);
        }
        return s.Commit();
    }
}
