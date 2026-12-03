// Unit panel prototypes span Z, stand along Y, and instance with the measured post-to-post length.
using Godot;

namespace Zombera.GodotSpike
{
    internal static class StreetFenceMeshes
    {
        internal const string Galvanised = "res://assets/shared_surface_library/Metal/galvanised/galvanised_fence.tres";

        internal const string Sheet = "res://assets/shared_surface_library/Metal/corrugated_sheet/corrugated_sheet_fence.tres";

        internal static ArrayMesh RibbedSheet(Material finish, Material rail)
        {
            var mesh = new ArrayMesh();
            using var steel = Start(finish);
            const int ribCount = 26;
            for (int i = 0; i < ribCount; i++)
            {
                float z = i / (float)ribCount - 0.5f;
                float pitch = 1f / ribCount;
                SheetStrip(steel,z,-0.14f,z+0.34f*pitch,-0.14f);
                SheetStrip(steel,z+0.34f*pitch,-0.14f,z+0.46f*pitch,0.18f);
                SheetStrip(steel,z+0.46f*pitch,0.18f,z+0.70f*pitch,0.18f);
                SheetStrip(steel,z+0.70f*pitch,0.18f,z+0.82f*pitch,-0.14f);
                SheetStrip(steel,z+0.82f*pitch,-0.14f,z+pitch,-0.14f);
            }
            // At distance the rib relief is subpixel; keep both rolled channels and the sheet outline.
            steel.Index();
            var arrays = steel.CommitToArrays();
            var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            int a = indices[0], b = indices[1], c = indices[^2], d = indices[^1];
            var lods = new Godot.Collections.Dictionary { { 0.025f, new int[] { a, b, c, a, c, d } } };
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, lods: lods);
            mesh.SurfaceSetMaterial(0, finish);
            using var channels=Start(rail);
            Box(channels,new Vector3(0,0.475f,0),new Vector3(0.82f,0.034f,1f));
            Box(channels,new Vector3(0,-0.465f,0),new Vector3(0.72f,0.031f,1f));
            channels.Commit(mesh);
            return mesh;
        }

        private static void SheetStrip(SurfaceTool st,float z0,float depth0,float z1,float depth1)
        {
            Face(st,new Vector3(depth0,-0.465f,z0),new Vector3(depth0,0.475f,z0),
                new Vector3(depth1,0.475f,z1),new Vector3(depth1,-0.465f,z1));
        }

        internal const string Brick = "res://assets/shared_surface_library/Walls/brick_common/brick_common_fence.tres";
        internal const string PaintedSteel = "res://assets/shared_surface_library/Metal/painted_metal/painted_metal_fence.tres";

        internal static ArrayMesh Masonry(Material brick, Material coping)
        {
            var mesh = new ArrayMesh();
            using var body = Start(brick);
            Box(body, Vector3.Zero, new Vector3(0.83f, 1f, 1f));
            body.Commit(mesh);
            using var cap = Start(coping);
            Box(cap, new Vector3(0,0.48f,0), new Vector3(1f,0.065f,1f));
            cap.Commit(mesh);
            return mesh;
        }

        internal static ArrayMesh Palisade(Material steel)
        {
            var mesh = new ArrayMesh();
            using var st = Start(steel);
            Box(st,new Vector3(0.16f,-0.26f,0),new Vector3(0.44f,0.035f,1f));
            Box(st,new Vector3(0.16f,0.29f,0),new Vector3(0.44f,0.035f,1f));
            const int count = 22;
            for (int i = 0; i < count; i++)
            {
                float z = (i + 0.5f) / count - 0.5f;
                Box(st,new Vector3(-0.13f,-0.012f,z),new Vector3(0.34f,0.89f,0.009f));
                var a = new Vector3(-0.31f,0.428f,z-0.0045f);
                var b = new Vector3(0.05f,0.428f,z-0.0045f);
                var c = new Vector3(0.05f,0.428f,z+0.0045f);
                var d = new Vector3(-0.31f,0.428f,z+0.0045f);
                var tip = new Vector3(-0.13f,0.5f,z);
                Triangle(st,a,b,tip); Triangle(st,b,c,tip); Triangle(st,c,d,tip); Triangle(st,d,a,tip);
            }
            st.Commit(mesh);
            return mesh;
        }

        private static void Box(SurfaceTool surface, Vector3 center, Vector3 size)
        {
            var d = size * 0.5f;
            var p = center - d;
            var q = p + Vector3.Right * size.X;
            var u = p + Vector3.Up * size.Y;
            var v = q + Vector3.Up * size.Y;
            var z = Vector3.Back * size.Z;
            Face(surface,u,v,v+z,u+z); Face(surface,p,p+z,q+z,q);
            Face(surface,p,q,v,u); Face(surface,q+z,p+z,u+z,v+z);
            Face(surface,p,u,u+z,p+z); Face(surface,q,q+z,v+z,v);
        }

        private static void Triangle(SurfaceTool surface, Vector3 a, Vector3 b, Vector3 c)
        {
            var normal=(c-a).Cross(b-a).Normalized();
            var tangent=(b-a).Normalized();
            Add(a); Add(b); Add(c);
            void Add(Vector3 p)
            {
                surface.SetNormal(normal); surface.SetTangent(new Plane(tangent,1f));
                surface.SetUV(new Vector2(p.Z,p.Y)); surface.AddVertex(p);
            }
        }

        internal static ArrayMesh ChainLink(ShaderMaterial steel)
        {
            var mesh = new ArrayMesh();
            var weave = (ShaderMaterial)steel.Duplicate();
            weave.SetShaderParameter("wire_fabric", true);
            using var fabric = Start(weave);
            Face(fabric, new Vector3(0,-0.46f,-0.5f), new Vector3(0,0.46f,-0.5f),
                new Vector3(0,0.46f,0.5f), new Vector3(0,-0.46f,0.5f));
            fabric.Commit(mesh);
            using var rails = Start(steel);
            TubeAlongRun(rails, 0.46f, 0.65f, 0.024f);
            TubeAlongRun(rails, -0.46f, 0.55f, 0.020f);
            rails.Commit(mesh);
            return mesh;
        }

        private static SurfaceTool Start(Material material)
        {
            var outMesh = new SurfaceTool();
            outMesh.Begin(Mesh.PrimitiveType.Triangles);
            outMesh.SetMaterial(material);
            return outMesh;
        }

        private static void TubeAlongRun(SurfaceTool st, float y, float width, float height)
        {
            const int sides = 8;
            for (int i = 0; i < sides; i++)
            {
                float a = Mathf.Tau * i / sides, b = Mathf.Tau * (i + 1) / sides;
                var v = new Vector3(width * 0.5f * Mathf.Cos(a), y + height * 0.5f * Mathf.Sin(a), -0.5f);
                var w = new Vector3(width * 0.5f * Mathf.Cos(b), y + height * 0.5f * Mathf.Sin(b), -0.5f);
                Face(st,v,v+Vector3.Back,w+Vector3.Back,w);
            }
        }

        private static void Face(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var normal=(d-a).Cross(b-a).Normalized();
            var tangent=(b-a).Normalized();
            Add(a); Add(b); Add(c); Add(a); Add(c); Add(d);
            void Add(Vector3 vertex)
            {
                st.SetNormal(normal);
                st.SetTangent(new Plane(tangent,1f));
                st.SetUV(new Vector2(vertex.Z,vertex.Y));
                st.AddVertex(vertex);
            }
        }
    }
}
