using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotBloodSplatter
    {
        public const string MeshPath = "res://assets/vfx/blood_splatter.tres";
        public const float DryAfterSeconds = 24f;
        private const string Surface = "res://assets/shared_surface_library/Decals/blood_splatter/blood_splatter";
        public const string AlbedoPath = Surface + "_albedo.png";
        public const string NormalPath = Surface + "_normal.png";

        // Sample once on contact. Ignore steps taller than the stain can reasonably follow.
        public static Transform3D OnSurface(Vector3 point, float yaw, float radius, Func<float, float, float> sampleGround)
        {
            var span = Mathf.Clamp(radius * 0.55f, 0.12f, 0.55f);
            var y = sampleGround(point.X, point.Z);
            var dx = Slope(sampleGround(point.X - span, point.Z), sampleGround(point.X + span, point.Z), y, span);
            var dz = Slope(sampleGround(point.X, point.Z - span), sampleGround(point.X, point.Z + span), y, span);
            var normal = new Vector3(-dx, 1f, -dz).Normalized();
            var forward = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            var right = normal.Cross(forward).Normalized();
            var basis = new Basis(right, normal, right.Cross(normal));
            return new Transform3D(basis, new Vector3(point.X, y, point.Z) + normal * 0.026f);
        }

        private static float Slope(float left, float right, float center, float span)
        {
            if (Mathf.Abs(left - center) > span || Mathf.Abs(right - center) > span) return 0f;
            return (right - left) / (2f * span);
        }
    }
}
