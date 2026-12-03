// A single replacement opening in kit space. The city retains its authored frame, sill and mullions.
using System;
using Godot;
using Finish = Zombera.GodotSpike.GodotKitLibrary.Finish;

namespace Zombera.GodotSpike
{
    internal static class ShopWindowDamage
    {
        // Inner contour in aperture coordinates, going from the bottom edge counterclockwise.
        // A corner retains a large attached shard while the opposite edge has mostly released.
        private static readonly Vector2[] BrokenEdge =
        {
            new(.12f,.17f), new(.24f,.24f), new(.34f,.045f), new(.62f,.11f), new(.74f,.04f),
            new(.88f,.095f), new(.94f,.19f), new(.79f,.34f), new(.965f,.58f), new(.93f,.77f),
            new(.89f,.86f), new(.75f,.79f), new(.61f,.955f), new(.39f,.90f), new(.29f,.72f),
            new(.15f,.83f), new(.05f,.76f), new(.18f,.62f), new(.035f,.41f), new(.075f,.26f)
        };

        private static readonly Color Timber = Color.Color8(149, 117, 88).SrgbToLinear(); // palette wood_1
        private static readonly Color Fastener = Color.Color8(60, 60, 62).SrgbToLinear(); // palette charcoal

        internal static void MaskGlass(ShaderMaterial material, Transform3D kit, KitEntrance pane)
        {
            if (pane == null)
            {
                material.SetShaderParameter("damaged_shop_frame", Vector4.Zero);
                return;
            }
            var across = kit.Basis * new Vector3(pane.Nz, 0f, -pane.Nx);
            var normal = across.Cross(kit.Basis.Y).Normalized();
            material.SetShaderParameter("damaged_shop_sill", kit * new Vector3(pane.X, pane.Y, pane.Z));
            material.SetShaderParameter("damaged_shop_frame", new Vector4(normal.X, normal.Z,
                pane.Width * across.Length() * 0.5f, pane.Height * kit.Basis.Y.Length()));
        }

        internal static Transform3D PaneFrame(KitEntrance pane)
        {
            var outDir = new Vector3(pane.Nx, 0f, pane.Nz).Normalized();
            return new Transform3D(new Basis(Vector3.Up.Cross(outDir), Vector3.Up, outDir),
                new Vector3(pane.X, pane.Y, pane.Z));
        }

        internal static MeshInstance3D Build(KitEntrance pane, int plankCount) => new()
        {
            Name = "DamagedShopWindow",
            Mesh = BuildMesh(PaneFrame(pane), pane.Width, pane.Height, plankCount, 0)
        };

        internal static Mesh BuildMesh(Transform3D frame, float width, float height, int plankCount, int variant)
        {
            using var surface = new SurfaceTool();
            surface.Begin(Mesh.PrimitiveType.Triangles);
            surface.SetMaterial(GD.Load<ShaderMaterial>("res://assets/house_surfaces/building.tres"));
            AddGlass(surface, frame, width, height, variant);
            int boards = Math.Clamp(plankCount, 0, EnterableWindowRecord.MaxPlanks);
            if (boards > 0) AddBoards(surface, frame, width, height, boards, variant);
            surface.Index();
            return surface.Commit();
        }

        private static Vector2 Turn(Vector2 uv, int variant) => variant switch
        {
            1 => new(1f - uv.Y, uv.X),
            2 => Vector2.One - uv,
            3 => new(uv.Y, 1f - uv.X),
            _ => uv
        };

        private static void AddGlass(SurfaceTool surface, Transform3D frame, float width, float height, int variant)
        {
            Vector3 Point(Vector2 uv, float depth)
            {
                uv = Turn(uv, variant);
                return frame * new Vector3((uv.X - 0.5f) * width, uv.Y * height, depth);
            }
            var thickness = frame.Basis.Z * 0.020f;
            for (int i = 0; i < BrokenEdge.Length; i++)
            {
                int next = (i + 1) % BrokenEdge.Length;
                var a = Point(Outside(i), 0.010f);
                var b = Point(Outside(next), 0.010f);
                var c = Point(BrokenEdge[next], 0.010f);
                var d = Point(BrokenEdge[i], 0.010f);
                SetFinish(surface, Finish.Glass, 9, Colors.White);
                Quad(surface, a, d, c, b);
                Quad(surface, b - thickness, c - thickness, d - thickness, a - thickness);

                // The chipped bevel has a different normal than the sheet. It catches grazing light.
                var towardHole = frame.Basis.Z.Cross(c - d).Normalized() * 0.012f;
                var e = c + towardHole - thickness * 0.65f;
                var f = d + towardHole - thickness * 0.65f;
                SetFinish(surface, Finish.Glass, 6, Colors.White);
                Quad(surface, c, d, f, e);
                Quad(surface, e, f, d - thickness, c - thickness);
            }
        }

        private static Vector2 Outside(int index)
        {
            float t = (index % 5) / 5f;
            return (index / 5) switch
            {
                0 => new(t, 0f),
                1 => new(1f, t),
                2 => new(1f - t, 1f),
                _ => new(0f, 1f - t)
            };
        }

        private static void AddBoards(SurfaceTool surface, Transform3D frame, float width, float height, int count, int variant)
        {
            ReadOnlySpan<float> levels = [0.42f, 0.65f, 0.20f, 0.84f];
            ReadOnlySpan<float> angles = [0.080f, -0.045f, -0.070f, 0.035f];
            using var box = new BoxMesh { Size = Vector3.One };
            using var arrays = box.SurfaceGetArrays(0);
            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            for (int i = 0; i < count; i++)
            {
                float tilt = (variant % 2 == 0 ? 1f : -1f) * angles[i];
                float level = variant >= 2 ? 1f - levels[i] : levels[i];
                var plank = frame * new Transform3D(new Basis(Vector3.Back, tilt),
                    new Vector3(0f, height * level, 0.084f));
                float boardHeight = MathF.Min(0.36f, height * 0.17f) * (1f - 0.045f * (i % 3));
                SetFinish(surface, Finish.WeatheredWood, 7, Timber);
                Box(plank, new Vector3(width + 0.15f, boardHeight, 0.058f));
                SetFinish(surface, Finish.Galvanised, 7, Fastener);
                for (int side = -1; side <= 1; side += 2)
                {
                    var nail = plank.TranslatedLocal(new Vector3(side * (width * 0.5f + 0.026f), 0f, 0.032f));
                    Box(nail, new Vector3(0.030f, 0.030f, 0.009f));
                }
            }

            void Box(Transform3D transform, Vector3 size)
            {
                foreach (int index in indices)
                {
                    surface.SetNormal(transform.Basis * normals[index]);
                    surface.AddVertex(transform * (vertices[index] * size));
                }
            }
        }

        private static void SetFinish(SurfaceTool surface, Finish finish, int role, Color linear)
        {
            surface.SetColor(new Color(linear.R, linear.G, linear.B, 0f));
            surface.SetUV(new Vector2(0.7f, 0f));
            surface.SetUV2(new Vector2((int)finish + 1, role));
        }

        private static void Quad(SurfaceTool surface, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            surface.SetNormal((c - a).Cross(b - a).Normalized());
            surface.AddVertex(a); surface.AddVertex(b); surface.AddVertex(c);
            surface.AddVertex(a); surface.AddVertex(c); surface.AddVertex(d);
        }
    }
}
