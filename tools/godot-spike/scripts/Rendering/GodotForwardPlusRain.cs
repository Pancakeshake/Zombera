// GodotForwardPlusRain.cs — storm emitters for the Forward+ director: falling rain streaks above the focus and
// short-lived ground splashes around it. Both follow the camera target; the director toggles Emitting.

using Godot;

namespace Zombera.GodotSpike
{
    public static class GodotForwardPlusRain
    {
        public static GpuParticles3D BuildRain(Node3D parent)
        {
            var proc = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
                EmissionBoxExtents = new Vector3(75f, 2f, 75f),
                Direction = new Vector3(0.12f, -1f, 0.05f),
                Spread = 3f,
                InitialVelocityMin = 24f,
                InitialVelocityMax = 32f,
                Gravity = new Vector3(0f, -12f, 0f),
                // Per-streak length/depth variation so mid-distance rainfall reads as a dense storm (07 #13).
                ScaleMin = 0.7f,
                ScaleMax = 1.5f,
            };
            var streak = new BoxMesh { Size = new Vector3(0.03f, 0.9f, 0.03f) };
            streak.Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/storm_streak.gdshader") };
            return Add(parent, new GpuParticles3D
            {
                Name = "StormRain", Amount = 4800, Lifetime = 1.3f, ProcessMaterial = proc, DrawPass1 = streak,
                VisibilityAabb = new Aabb(new Vector3(-90f, -45f, -90f), new Vector3(180f, 60f, 180f)),
            });
        }

        public static GpuParticles3D BuildSplash(Node3D parent)
        {
            var proc = new ParticleProcessMaterial
            {
                EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
                EmissionBoxExtents = new Vector3(18f, 0.02f, 18f),
                Direction = Vector3.Up,
                Spread = 55f,
                InitialVelocityMin = 0.8f,
                InitialVelocityMax = 1.8f,
                Gravity = new Vector3(0f, -9.8f, 0f),
                ScaleMin = 0.6f,
                ScaleMax = 1.2f,
            };
            var drop = new QuadMesh { Size = new Vector2(0.07f, 0.07f) };
            drop.Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/storm_splash.gdshader") };
            return Add(parent, new GpuParticles3D
            {
                Name = "StormSplash", Amount = 900, Lifetime = 0.28f, ProcessMaterial = proc, DrawPass1 = drop,
                // The material projects these particles onto slopes throughout the 36 m emission box.
                VisibilityAabb = new Aabb(new Vector3(-20f, -24f, -20f), new Vector3(40f, 49f, 40f)),
            });
        }

        private static GpuParticles3D Add(Node3D parent, GpuParticles3D p)
        {
            p.Emitting = false;
            p.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            parent.AddChild(p);
            return p;
        }
    }
}
