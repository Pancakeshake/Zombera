// GodotCompanionVisuals.cs — Articulated 3D horse & K9 German Shepherd procedural rigs + GLB loader
// and .SrgbToLinear() MultiMesh pip builders for Milestone G37 (zero fallback cubes, zero UnityEngine refs).

using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotCompanionVisuals
    {
        public static bool TryAttachExternalGlb(ZomberaMain host, Node3D parent, string pattern)
        {
            var root = host?.AssetPaths?.RepoRoot;
            if (string.IsNullOrWhiteSpace(root)) return false;
            var dir = Path.Combine(root, "artifacts", "orch", "gamesim-assets");
            if (!Directory.Exists(dir)) return false;
            var glbs = Directory.GetFiles(dir, pattern, SearchOption.AllDirectories);
            if (glbs.Length == 0) return false;
            var doc = new GltfDocument();
            var state = new GltfState();
            if (doc.AppendFromFile(glbs[0], state) != Error.Ok) return false;
            var scene = doc.GenerateScene(state);
            if (scene == null) return false;
            parent.AddChild(scene);
            return true;
        }

        public static void BuildProceduralHorse(Node3D parent, Node3D[] legPivots)
        {
            var coatMat = MakeMat(new Color(0.42f, 0.23f, 0.12f), 0.78f);
            var maneMat = MakeMat(new Color(0.11f, 0.08f, 0.06f), 0.90f);
            var saddleMat = MakeMat(new Color(0.24f, 0.13f, 0.07f), 0.62f);
            var metalMat = MakeMat(new Color(0.68f, 0.68f, 0.70f), 0.30f, 0.8f);

            AddPart(parent, new CapsuleMesh { Radius = 0.42f, Height = 1.65f }, coatMat, new Vector3(0f, 1.25f, 0f), new Vector3(MathF.PI * 0.5f, 0f, 0f));
            AddPart(parent, new CapsuleMesh { Radius = 0.22f, Height = 0.82f }, coatMat, new Vector3(0f, 1.62f, 0.78f), new Vector3(-0.55f, 0f, 0f));
            AddPart(parent, new CapsuleMesh { Radius = 0.16f, Height = 0.58f }, coatMat, new Vector3(0f, 1.94f, 1.14f), new Vector3(1.10f, 0f, 0f));
            AddPart(parent, new PrismMesh { Size = new Vector3(0.08f, 0.16f, 0.08f) }, coatMat, new Vector3(-0.09f, 2.13f, 0.98f), Vector3.Zero);
            AddPart(parent, new PrismMesh { Size = new Vector3(0.08f, 0.16f, 0.08f) }, coatMat, new Vector3(0.09f, 2.13f, 0.98f), Vector3.Zero);
            AddPart(parent, new BoxMesh { Size = new Vector3(0.10f, 0.55f, 0.18f) }, maneMat, new Vector3(0f, 1.72f, 0.66f), new Vector3(-0.55f, 0f, 0f));
            AddPart(parent, new CapsuleMesh { Radius = 0.07f, Height = 0.75f }, maneMat, new Vector3(0f, 1.05f, -0.92f), new Vector3(0.32f, 0f, 0f));
            AddPart(parent, new BoxMesh { Size = new Vector3(0.54f, 0.14f, 0.62f) }, saddleMat, new Vector3(0f, 1.66f, 0.04f), Vector3.Zero);
            AddPart(parent, new BoxMesh { Size = new Vector3(0.18f, 0.30f, 0.38f) }, saddleMat, new Vector3(-0.46f, 1.40f, -0.26f), Vector3.Zero);
            AddPart(parent, new BoxMesh { Size = new Vector3(0.18f, 0.30f, 0.38f) }, saddleMat, new Vector3(0.46f, 1.40f, -0.26f), Vector3.Zero);
            AddPart(parent, new CylinderMesh { TopRadius = 0.015f, BottomRadius = 0.015f, Height = 0.95f }, metalMat, new Vector3(0f, 1.75f, 0.62f), new Vector3(1.25f, 0f, 0f));

            var legOffsets = new[] { new Vector3(-0.24f, 0.96f, 0.56f), new Vector3(0.24f, 0.96f, 0.56f), new Vector3(-0.24f, 0.96f, -0.58f), new Vector3(0.24f, 0.96f, -0.58f) };
            for (var i = 0; i < 4; i++)
            {
                var pivot = new Node3D { Name = $"HorseLeg_{i}", Position = legOffsets[i] };
                parent.AddChild(pivot);
                AddPart(pivot, new CylinderMesh { TopRadius = 0.09f, BottomRadius = 0.06f, Height = 0.92f }, coatMat, new Vector3(0f, -0.46f, 0f), Vector3.Zero);
                AddPart(pivot, new CylinderMesh { TopRadius = 0.065f, BottomRadius = 0.075f, Height = 0.12f }, maneMat, new Vector3(0f, -0.92f, 0f), Vector3.Zero);
                legPivots[i] = pivot;
            }
        }

        public static Node3D BuildProceduralShepherd(Node3D parent, Node3D[] legPivots)
        {
            var tanMat = MakeMat(new Color(0.68f, 0.50f, 0.28f), 0.85f);
            var blackMat = MakeMat(new Color(0.11f, 0.10f, 0.09f), 0.88f);
            var harnessMat = MakeMat(new Color(0.18f, 0.20f, 0.19f), 0.65f);
            var badgeMat = MakeMat(new Color(0.75f, 0.12f, 0.14f), 0.35f);

            AddPart(parent, new CapsuleMesh { Radius = 0.16f, Height = 0.72f }, tanMat, new Vector3(0f, 0.52f, 0f), new Vector3(MathF.PI * 0.5f, 0f, 0f));
            AddPart(parent, new BoxMesh { Size = new Vector3(0.30f, 0.14f, 0.42f) }, blackMat, new Vector3(0f, 0.61f, -0.04f), Vector3.Zero);
            AddPart(parent, new BoxMesh { Size = new Vector3(0.33f, 0.24f, 0.24f) }, harnessMat, new Vector3(0f, 0.54f, 0.16f), Vector3.Zero);
            AddPart(parent, new BoxMesh { Size = new Vector3(0.35f, 0.07f, 0.09f) }, badgeMat, new Vector3(0f, 0.57f, 0.18f), Vector3.Zero);
            AddPart(parent, new SphereMesh { Radius = 0.14f }, tanMat, new Vector3(0f, 0.74f, 0.44f), Vector3.Zero);
            AddPart(parent, new BoxMesh { Size = new Vector3(0.11f, 0.09f, 0.22f) }, blackMat, new Vector3(0f, 0.71f, 0.58f), Vector3.Zero);
            AddPart(parent, new PrismMesh { Size = new Vector3(0.06f, 0.14f, 0.05f) }, blackMat, new Vector3(-0.08f, 0.89f, 0.41f), Vector3.Zero);
            AddPart(parent, new PrismMesh { Size = new Vector3(0.06f, 0.14f, 0.05f) }, blackMat, new Vector3(0.08f, 0.89f, 0.41f), Vector3.Zero);

            var tailPivot = new Node3D { Name = "K9Tail", Position = new Vector3(0f, 0.56f, -0.38f) };
            parent.AddChild(tailPivot);
            AddPart(tailPivot, new CapsuleMesh { Radius = 0.045f, Height = 0.38f }, blackMat, new Vector3(0f, -0.10f, -0.16f), new Vector3(1.1f, 0f, 0f));

            var legs = new[] { new Vector3(-0.11f, 0.42f, 0.26f), new Vector3(0.11f, 0.42f, 0.26f), new Vector3(-0.11f, 0.42f, -0.26f), new Vector3(0.11f, 0.42f, -0.26f) };
            for (var i = 0; i < 4; i++)
            {
                var pivot = new Node3D { Name = $"K9Leg_{i}", Position = legs[i] };
                parent.AddChild(pivot);
                AddPart(pivot, new CylinderMesh { TopRadius = 0.042f, BottomRadius = 0.032f, Height = 0.42f }, tanMat, new Vector3(0f, -0.21f, 0f), Vector3.Zero);
                legPivots[i] = pivot;
            }
            return tailPivot;
        }

        public static MultiMesh CreateColoredPipMultiMesh(
            Node3D parent, string name, int count, float radius, Color srgbColor, bool unshaded, out MultiMeshInstance3D instance)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = count,
                Mesh = new SphereMesh { Radius = radius, Height = radius * 1.8f, RadialSegments = 8, Rings = 4 }
            };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Roughness = 1f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = unshaded ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel
            };
            instance = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            parent.AddChild(instance);
            for (var i = 0; i < count; i++)
            {
                mm.SetInstanceColor(i, srgbColor.SrgbToLinear());
                mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.Zero), Vector3.Zero));
            }
            return mm;
        }

        private static StandardMaterial3D MakeMat(Color srgb, float roughness, float metallic = 0f) =>
            new() { AlbedoColor = srgb, Roughness = roughness, Metallic = metallic };

        private static void AddPart(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3 rot) =>
            parent.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos, Rotation = rot });
    }
}
