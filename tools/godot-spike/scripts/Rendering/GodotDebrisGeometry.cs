// Triangulated splinter shared by construction and material impact debris.
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotDebrisGeometry
    {
        internal static MultiMesh AddBatch(Node3D root, string name, int capacity, Mesh shape,
            Material material, bool colors = false, bool customData = false)
        {
            var mesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = colors,
                UseCustomData = customData, Mesh = shape, InstanceCount = capacity, VisibleInstanceCount = 0,
            };
            root.AddChild(new MultiMeshInstance3D
            {
                Name = name, Multimesh = mesh, MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            });
            return mesh;
        }

        internal static ArrayMesh BuildShard()
        {
            using var surface = new SurfaceTool();
            surface.Begin(Mesh.PrimitiveType.Triangles);
            var a = new Vector3(-0.50f, -0.30f, -0.24f);
            var b = new Vector3(0.46f, -0.36f, -0.07f);
            var c = new Vector3(0.02f, 0.47f, 0.08f);
            var tip = new Vector3(0.28f, 0.19f, 0.50f);
            var baseTip = new Vector3(-0.13f, 0.09f, -0.50f);
            Face(surface, a, b, tip); Face(surface, b, c, tip); Face(surface, c, a, tip);
            Face(surface, b, a, baseTip); Face(surface, c, b, baseTip); Face(surface, a, c, baseTip);
            return surface.Commit();
        }

        internal static void Face(SurfaceTool surface, Vector3 a, Vector3 b, Vector3 c)
        {
            var normal = (c - a).Cross(b - a).Normalized();
            if (normal.Dot(a) < 0f) { (b, c) = (c, b); normal = -normal; }
            surface.SetNormal(normal); surface.AddVertex(a);
            surface.SetNormal(normal); surface.AddVertex(b);
            surface.SetNormal(normal); surface.AddVertex(c);
        }
    }
}
