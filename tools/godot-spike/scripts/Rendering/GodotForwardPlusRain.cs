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
                EmissionBoxExtents = new Vector3(45f, 2f, 45f),
                Direction = new Vector3(0.12f, -1f, 0.05f),
                Spread = 3f,
                InitialVelocityMin = 24f,
                InitialVelocityMax = 32f,
                Gravity = new Vector3(0f, -12f, 0f),
            };
            var streak = new BoxMesh { Size = new Vector3(0.03f, 0.9f, 0.03f) };
            streak.Material = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.75f, 0.85f, 0.95f, 0.42f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            };
            return Add(parent, new GpuParticles3D
            {
                Name = "StormRain", Amount = 1400, Lifetime = 1.3f, ProcessMaterial = proc, DrawPass1 = streak,
                VisibilityAabb = new Aabb(new Vector3(-60f, -45f, -60f), new Vector3(120f, 60f, 120f)),
            });
        }

        // shortcut: splashes spawn on a flat plane at the focus ground height, so on steep slopes some float or sink;
        // swap for a GPUParticlesCollisionHeightField3D if close-up storm shots show it.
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
            drop.Material = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.85f, 0.9f, 1f, 0.55f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            };
            return Add(parent, new GpuParticles3D
            {
                Name = "StormSplash", Amount = 900, Lifetime = 0.28f, ProcessMaterial = proc, DrawPass1 = drop,
                VisibilityAabb = new Aabb(new Vector3(-20f, -1f, -20f), new Vector3(40f, 3f, 40f)),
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
