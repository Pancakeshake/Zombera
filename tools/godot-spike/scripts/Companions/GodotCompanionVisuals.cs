// GodotCompanionVisuals.cs — Articulated 3D horse & K9 German Shepherd procedural rigs + GLB loader
// and .SrgbToLinear() MultiMesh pip builders for Milestone G37 (zero fallback cubes, zero UnityEngine refs).

using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    internal readonly struct K9SeparatingFence
    {
        public readonly bool HasFence;
        public readonly float CrossX, CrossZ, NormalX, NormalZ, DogSideSign, DistToCross;

        public K9SeparatingFence(float crossX, float crossZ, float normalX, float normalZ, float dogSideSign, float distToCross)
        {
            HasFence = true; CrossX = crossX; CrossZ = crossZ;
            NormalX = normalX; NormalZ = normalZ; DogSideSign = dogSideSign; DistToCross = distToCross;
        }
    }

    internal sealed partial class K9FenceClearanceGuard : Node
    {
        private Node3D _k9Root;
        private ZomberaMain _host;
        private float _prevX, _prevZ;
        private bool _initialized;

        public void Bind(Node3D k9Root)
        {
            _k9Root = k9Root;
            _host = k9Root?.GetParent() as ZomberaMain;
            ProcessPriority = 100;
        }

        public override void _Process(double delta)
        {
            var solver = GodotCompanionVisuals.FenceClearanceSolver;
            if (solver == null || _k9Root == null || !GodotObject.IsInstanceValid(_k9Root)) return;
            var pos = _k9Root.Position;
            if (!_initialized) { _prevX = pos.X; _prevZ = pos.Z; _initialized = true; return; }

            var k9 = _host?.K9Companion;
            if (k9 is { IsFenceLeaping: true })
            {
                // Mid-leap parabolic arc clears the 1.05m fence rail overhead; track live XZ so landing stays on the far side.
                _prevX = pos.X; _prevZ = pos.Z;
                return;
            }

            float px = pos.X, pz = pos.Z;
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (pr != null && GodotObject.IsInstanceValid(pr)) { px = pr.GlobalPosition.X; pz = pr.GlobalPosition.Z; }
            else if (_host?.LastFrame?.Player is { } pl) { px = pl.X; pz = pl.Z; }

            float dx = pos.X, dz = pos.Z;
            if ((dx - _prevX) * (dx - _prevX) + (dz - _prevZ) * (dz - _prevZ) > 36f * 36f)
            { _prevX = dx; _prevZ = dz; }

            GodotCompanionVisuals.BeginFenceQuery(px, pz);
            var pushed = solver(ref dx, ref dz, _prevX, _prevZ, px, pz);
            var sepFence = GodotCompanionVisuals.SeparatingFence;
            GodotCompanionVisuals.EndFenceQuery();

            if (pushed)
            {
                _k9Root.Position = new Vector3(dx, pos.Y, dz);
                if (k9?.Dog is { } dog) dog.Position = new Vector3(dx, dog.Position.Y, dz);
            }
            k9?.NotifyFenceState(sepFence, px, pz, (float)delta);
            _prevX = dx; _prevZ = dz;
        }
    }

    internal static class GodotCompanionVisuals
    {
        public delegate bool CompanionFenceClearanceDelegate(ref float x, ref float z, float prevX, float prevZ, float playerX, float playerZ);
        public static CompanionFenceClearanceDelegate FenceClearanceSolver { get; set; }

        private static bool _fenceQueryActive;
        private static float _fenceQueryPlayerX, _fenceQueryPlayerZ;
        internal static K9SeparatingFence SeparatingFence { get; private set; }

        internal static void BeginFenceQuery(float playerX, float playerZ)
        {
            _fenceQueryActive = true;
            _fenceQueryPlayerX = playerX;
            _fenceQueryPlayerZ = playerZ;
            SeparatingFence = default;
        }

        internal static void EndFenceQuery() => _fenceQueryActive = false;

        public static bool PushCompanionClearOfFenceSegment(
            ref float x, ref float z, float prevX, float prevZ,
            float ax, float az, float bx, float bz, float clearanceM = 0.85f)
        {
            float abx = bx - ax, abz = bz - az, lenSq = abx * abx + abz * abz;
            if (lenSq < 1e-5f) return false;
            var invL = 1f / MathF.Sqrt(lenSq);
            float nx = -abz * invL, nz = abx * invL;
            float t = Math.Clamp(((x - ax) * abx + (z - az) * abz) / lenSq, 0f, 1f);
            float cx = ax + abx * t, cz = az + abz * t;
            float dx = x - cx, dz = z - cz, d2 = dx * dx + dz * dz;

            // Detect fence-plane crossing between prev and current XZ so companion never slices through wooden fence boards.
            float prevSigned = (prevX - ax) * nx + (prevZ - az) * nz;
            float curSigned = (x - ax) * nx + (z - az) * nz;
            float tPrev = ((prevX - ax) * abx + (prevZ - az) * abz) / lenSq;
            var crossedSpan = prevSigned * curSigned < 0f && t > -0.05f && t < 1.05f && tPrev > -0.15f && tPrev < 1.15f;
            var pushed = crossedSpan || d2 < clearanceM * clearanceM;
            if (pushed)
            {
                var sideSign = MathF.Abs(prevSigned) > 0.02f ? MathF.Sign(prevSigned) : (curSigned >= 0f ? 1f : -1f);
                x = cx + nx * sideSign * (clearanceM + 0.04f);
                z = cz + nz * sideSign * (clearanceM + 0.04f);
            }
            if (_fenceQueryActive)
                TryRecordSeparatingFence(x, z, _fenceQueryPlayerX, _fenceQueryPlayerZ, ax, az, abx, abz, lenSq, nx, nz);
            return pushed;
        }

        private static void TryRecordSeparatingFence(
            float dogX, float dogZ, float playerX, float playerZ,
            float ax, float az, float abx, float abz, float lenSq, float nx, float nz)
        {
            float dogSigned = (dogX - ax) * nx + (dogZ - az) * nz;
            float playerSigned = (playerX - ax) * nx + (playerZ - az) * nz;
            if (dogSigned * playerSigned >= 0f || MathF.Abs(playerSigned) <= 0.20f) return;

            float alpha = dogSigned / (dogSigned - playerSigned);
            float crossX = dogX + (playerX - dogX) * alpha;
            float crossZ = dogZ + (playerZ - dogZ) * alpha;
            float tCross = ((crossX - ax) * abx + (crossZ - az) * abz) / lenSq;
            if (tCross < -0.08f || tCross > 1.08f) return;

            float margin = lenSq > 1.0f ? 0.08f : 0f;
            float tClamp = Math.Clamp(tCross, margin, 1f - margin);
            float railX = ax + abx * tClamp, railZ = az + abz * tClamp;
            float distToCross = MathF.Sqrt((dogX - railX) * (dogX - railX) + (dogZ - railZ) * (dogZ - railZ));
            if (SeparatingFence.HasFence && distToCross >= SeparatingFence.DistToCross) return;

            float sideSign = MathF.Abs(dogSigned) > 0.02f ? MathF.Sign(dogSigned) : -MathF.Sign(playerSigned);
            SeparatingFence = new K9SeparatingFence(railX, railZ, nx, nz, sideSign, distToCross);
        }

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
            if (string.Equals(name, "K9ScentPips", StringComparison.Ordinal))
            {
                var guard = new K9FenceClearanceGuard { Name = "K9FenceGuard" };
                guard.Bind(parent);
                parent.AddChild(guard);
            }
            for (var i = 0; i < count; i++)
            {
                mm.SetInstanceColor(i, srgbColor.SrgbToLinear());
                mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.Zero), Vector3.Zero));
            }
            return mm;
        }

        public static bool VerifyFenceLeapAndRejoinSelfTest(out float peakArcY, out float finalDistM, out bool clearedFence)
        {
            peakArcY = 0f; finalDistM = 99f; clearedFence = false;
            var k9 = new GodotK9CompanionSystem();
            k9.Dog.Order = K9Order.Follow;
            k9.Dog.Position = new Vector3(0f, 0f, -1.25f);
            var playerFar = new Vector3(0f, 0f, 3.60f);
            float prevX = 0f, prevZ = -1.25f;
            bool sawAirborne = false, clippedBoards = false;

            for (var step = 0; step < 50; step++)
            {
                const float dt = 0.04f;
                k9.StepFenceLeapOrFollowForTest(dt, playerFar);
                float dx = k9.Dog.Position.X, dz = k9.Dog.Position.Z;
                if (!k9.IsFenceLeaping)
                {
                    BeginFenceQuery(playerFar.X, playerFar.Z);
                    if (PushCompanionClearOfFenceSegment(ref dx, ref dz, prevX, prevZ, -5f, 0f, 5f, 0f, 0.88f))
                        k9.Dog.Position = new Vector3(dx, 0f, dz);
                    var sep = SeparatingFence;
                    EndFenceQuery();
                    if (MathF.Abs(dz) < 0.84f) clippedBoards = true;
                    k9.NotifyFenceState(sep, playerFar.X, playerFar.Z, dt);
                }
                else
                {
                    sawAirborne = true;
                    peakArcY = MathF.Max(peakArcY, k9.LeapArcHeightY);
                    if (MathF.Abs(dz) < 0.25f && k9.LeapArcHeightY < 1.08f) clippedBoards = true;
                }
                prevX = k9.Dog.Position.X; prevZ = k9.Dog.Position.Z;
            }
            finalDistM = MathF.Sqrt((k9.Dog.Position.X - playerFar.X) * (k9.Dog.Position.X - playerFar.X) + (k9.Dog.Position.Z - playerFar.Z) * (k9.Dog.Position.Z - playerFar.Z));
            clearedFence = sawAirborne && !clippedBoards && !k9.IsFenceLeaping && k9.Dog.Position.Z > 1.0f && peakArcY >= 1.15f && finalDistM <= GodotK9CompanionSystem.HeelDistanceM + 0.30f;
            return clearedFence;
        }

        private static StandardMaterial3D MakeMat(Color srgb, float roughness, float metallic = 0f) =>
            new() { AlbedoColor = srgb, Roughness = roughness, Metallic = metallic };

        private static void AddPart(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3 rot) =>
            parent.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos, Rotation = rot });
    }
}
