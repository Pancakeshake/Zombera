// GodotCompanionVisuals.cs — Articulated 3D horse & K9 German Shepherd procedural rigs + GLB loader
// and .SrgbToLinear() MultiMesh pip builders for Milestone G37 (zero fallback cubes, zero UnityEngine refs).

using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed class K9ProceduralRig
    {
        public Node3D Pelvis, Spine, Chest, Neck, Head, TailBase, TailTip;
        public readonly Node3D[] UpperLegs = new Node3D[4]; // FL, FR, RL, RR
        public readonly Node3D[] LowerLegs = new Node3D[4];
        public readonly Node3D[] Paws = new Node3D[4];
    }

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
            if (k9 != null && k9.ResolveWorldObstacles(ref dx, ref dz)) pushed = true;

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

        // Exact OBB pushout around parked/owned/traffic vehicles so K9 head & shoulders never clip into car trunks (#212830).
        public static bool PushCircleOutOfVehicleObb(
            ref float wx, ref float wz, float cx, float cz, float rightX, float rightZ, float fwdX, float fwdZ,
            float halfW = 1.62f, float halfL = 3.08f)
        {
            float dx = wx - cx, dz = wz - cz;
            float maxR = halfW + halfL;
            if (MathF.Abs(dx) > maxR || MathF.Abs(dz) > maxR) return false;
            float du = dx * rightX + dz * rightZ, dv = dx * fwdX + dz * fwdZ;
            if (MathF.Abs(du) >= halfW || MathF.Abs(dv) >= halfL) return false;
            float penU = halfW - MathF.Abs(du), penV = halfL - MathF.Abs(dv);
            if (penU <= penV) { var p = (du >= 0f ? 1f : -1f) * (penU + 0.08f); wx += rightX * p; wz += rightZ * p; }
            else { var p = (dv >= 0f ? 1f : -1f) * (penV + 0.08f); wx += fwdX * p; wz += fwdZ * p; }
            return true;
        }

        public static bool ResolveOwnedAndSimVehiclePushout(
            ref float wx, ref float wz, Node3D[] ownedVehCache, int ownedVehCount, List<WorldSimCarDto> simCars)
        {
            var moved = false;
            for (var pass = 0; pass < 2; pass++)
            {
                var hit = false;
                for (var i = 0; i < ownedVehCount; i++)
                {
                    var vn = ownedVehCache[i];
                    if (vn == null || !GodotObject.IsInstanceValid(vn) || !vn.Visible) continue;
                    var xf = vn.GlobalTransform;
                    var rx = xf.Basis.X; var fz = xf.Basis.Z;
                    float rl = MathF.Sqrt(rx.X * rx.X + rx.Z * rx.Z), fl = MathF.Sqrt(fz.X * fz.X + fz.Z * fz.Z);
                    if (rl < 1e-4f || fl < 1e-4f) continue;
                    if (PushCircleOutOfVehicleObb(ref wx, ref wz, xf.Origin.X, xf.Origin.Z, rx.X / rl, rx.Z / rl, fz.X / fl, fz.Z / fl))
                    { hit = true; moved = true; }
                }
                if (simCars != null)
                {
                    for (var i = 0; i < simCars.Count; i++)
                    {
                        var c = simCars[i];
                        float sy = MathF.Sin(c.Yaw), cy = MathF.Cos(c.Yaw);
                        if (PushCircleOutOfVehicleObb(ref wx, ref wz, c.X, c.Z, cy, -sy, sy, cy, 1.58f, 3.00f))
                        { hit = true; moved = true; }
                    }
                }
                if (!hit) break;
            }
            return moved;
        }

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

        public static K9ProceduralRig BuildArticulatedProceduralShepherd(Node3D parent)
        {
            var tanMat = MakeMat(new Color(0.68f, 0.50f, 0.28f), 0.85f);
            var blackMat = MakeMat(new Color(0.11f, 0.10f, 0.09f), 0.88f);
            var harnessMat = MakeMat(new Color(0.18f, 0.20f, 0.19f), 0.65f);
            var badgeMat = MakeMat(new Color(0.75f, 0.12f, 0.14f), 0.35f);
            var rig = new K9ProceduralRig();

            rig.Pelvis = new Node3D { Name = "K9Pelvis", Position = new Vector3(0f, 0.44f, -0.20f) }; parent.AddChild(rig.Pelvis);
            AddPart(rig.Pelvis, new CapsuleMesh { Radius = 0.12f, Height = 0.30f }, tanMat, new Vector3(0f, 0.01f, 0.02f), new Vector3(MathF.PI * 0.5f, 0f, 0f));
            rig.Spine = new Node3D { Name = "K9Spine", Position = new Vector3(0f, 0.01f, 0.18f) }; rig.Pelvis.AddChild(rig.Spine);
            AddPart(rig.Spine, new BoxMesh { Size = new Vector3(0.24f, 0.16f, 0.26f) }, blackMat, new Vector3(0f, 0.05f, 0.04f), Vector3.Zero);
            rig.Chest = new Node3D { Name = "K9Chest", Position = new Vector3(0f, 0.02f, 0.18f) }; rig.Spine.AddChild(rig.Chest);
            AddPart(rig.Chest, new CapsuleMesh { Radius = 0.14f, Height = 0.32f }, tanMat, new Vector3(0f, -0.01f, 0f), new Vector3(MathF.PI * 0.5f, 0f, 0f));
            AddPart(rig.Chest, new BoxMesh { Size = new Vector3(0.29f, 0.21f, 0.20f) }, harnessMat, new Vector3(0f, 0.02f, 0f), Vector3.Zero);
            AddPart(rig.Chest, new BoxMesh { Size = new Vector3(0.31f, 0.06f, 0.08f) }, badgeMat, new Vector3(0f, 0.05f, 0.02f), Vector3.Zero);

            rig.Neck = new Node3D { Name = "K9Neck", Position = new Vector3(0f, 0.06f, 0.14f) }; rig.Chest.AddChild(rig.Neck);
            AddPart(rig.Neck, new CapsuleMesh { Radius = 0.085f, Height = 0.22f }, tanMat, new Vector3(0f, 0.06f, 0.05f), new Vector3(-0.62f, 0f, 0f));
            rig.Head = new Node3D { Name = "K9Head", Position = new Vector3(0f, 0.11f, 0.12f) }; rig.Neck.AddChild(rig.Head);
            AddPart(rig.Head, new SphereMesh { Radius = 0.11f }, tanMat, Vector3.Zero, Vector3.Zero);
            AddPart(rig.Head, new BoxMesh { Size = new Vector3(0.085f, 0.07f, 0.17f) }, blackMat, new Vector3(0f, -0.02f, 0.12f), Vector3.Zero);
            AddPart(rig.Head, new PrismMesh { Size = new Vector3(0.05f, 0.12f, 0.04f) }, blackMat, new Vector3(-0.065f, 0.12f, -0.02f), Vector3.Zero);
            AddPart(rig.Head, new PrismMesh { Size = new Vector3(0.05f, 0.12f, 0.04f) }, blackMat, new Vector3(0.065f, 0.12f, -0.02f), Vector3.Zero);

            rig.TailBase = new Node3D { Name = "K9TailBase", Position = new Vector3(0f, 0.04f, -0.18f) }; rig.Pelvis.AddChild(rig.TailBase);
            AddPart(rig.TailBase, new CapsuleMesh { Radius = 0.036f, Height = 0.22f }, blackMat, new Vector3(0f, -0.08f, -0.07f), new Vector3(0.75f, 0f, 0f));
            rig.TailTip = new Node3D { Name = "K9TailTip", Position = new Vector3(0f, -0.16f, -0.12f) }; rig.TailBase.AddChild(rig.TailTip);
            AddPart(rig.TailTip, new CapsuleMesh { Radius = 0.028f, Height = 0.20f }, blackMat, new Vector3(0f, -0.08f, -0.04f), new Vector3(0.45f, 0f, 0f));

            var roots = new[] { rig.Chest, rig.Chest, rig.Pelvis, rig.Pelvis };
            var offs = new[] { new Vector3(0.09f, -0.04f, 0.02f), new Vector3(-0.09f, -0.04f, 0.02f), new Vector3(0.09f, -0.03f, -0.05f), new Vector3(-0.09f, -0.03f, -0.05f) };
            for (var i = 0; i < 4; i++)
            {
                var u = new Node3D { Name = $"K9Upper_{i}", Position = offs[i] }; roots[i].AddChild(u);
                AddPart(u, new CylinderMesh { TopRadius = 0.040f, BottomRadius = 0.032f, Height = 0.19f }, tanMat, new Vector3(0f, -0.095f, 0f), Vector3.Zero);
                var l = new Node3D { Name = $"K9Lower_{i}", Position = new Vector3(0f, -0.18f, 0f) }; u.AddChild(l);
                AddPart(l, new CylinderMesh { TopRadius = 0.030f, BottomRadius = 0.024f, Height = 0.16f }, tanMat, new Vector3(0f, -0.08f, 0f), Vector3.Zero);
                var pw = new Node3D { Name = $"K9Paw_{i}", Position = new Vector3(0f, -0.15f, 0f) }; l.AddChild(pw);
                AddPart(pw, new BoxMesh { Size = new Vector3(0.055f, 0.045f, 0.085f) }, blackMat, new Vector3(0f, -0.02f, 0.02f), Vector3.Zero);
                rig.UpperLegs[i] = u; rig.LowerLegs[i] = l; rig.Paws[i] = pw;
            }
            return rig;
        }

        public static void ApplyPoseToProceduralRig(K9ProceduralRig rig, in K9QuadrupedPose p)
        {
            if (rig?.Pelvis == null || !GodotObject.IsInstanceValid(rig.Pelvis)) return;
            rig.Pelvis.Position = new Vector3(p.PelvisSwayX, 0.44f + p.PelvisBobY, -0.20f);
            rig.Pelvis.Rotation = new Vector3(p.PelvisPitch, 0f, p.PelvisRoll);
            rig.Spine.Rotation = new Vector3(p.SpinePitch, p.SpineYaw, 0f);
            rig.Chest.Rotation = new Vector3(p.ChestPitch, p.ChestYaw, 0f);
            rig.Neck.Rotation = new Vector3(p.NeckPitch, p.NeckYaw, 0f);
            rig.Head.Rotation = new Vector3(p.HeadPitch, p.HeadYaw, 0f);
            rig.TailBase.Rotation = new Vector3(p.TailBasePitch, p.TailBaseYaw, 0f);
            rig.TailTip.Rotation = new Vector3(p.TailTipPitch, p.TailTipYaw, 0f);
            rig.UpperLegs[0].Rotation = new Vector3(p.FLUpper, 0f, 0f); rig.LowerLegs[0].Rotation = new Vector3(p.FLLower, 0f, 0f); rig.Paws[0].Rotation = new Vector3(p.FLPaw, 0f, 0f);
            rig.UpperLegs[1].Rotation = new Vector3(p.FRUpper, 0f, 0f); rig.LowerLegs[1].Rotation = new Vector3(p.FRLower, 0f, 0f); rig.Paws[1].Rotation = new Vector3(p.FRPaw, 0f, 0f);
            rig.UpperLegs[2].Rotation = new Vector3(p.RLUpper, 0f, 0f); rig.LowerLegs[2].Rotation = new Vector3(p.RLLower, 0f, 0f); rig.Paws[2].Rotation = new Vector3(p.RLPaw, 0f, 0f);
            rig.UpperLegs[3].Rotation = new Vector3(p.RRUpper, 0f, 0f); rig.LowerLegs[3].Rotation = new Vector3(p.RRLower, 0f, 0f); rig.Paws[3].Rotation = new Vector3(p.RRPaw, 0f, 0f);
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
            // Also verify parked sedan trunk OBB clearance (#212830): dog nose trying to enter rear trunk pushed cleanly outside!
            float vx = 10f, vz = 7.45f; // 2.55m behind sedan center at (10,10) facing +Z -> inside rear trunk!
            var carPushed = PushCircleOutOfVehicleObb(ref vx, ref vz, 10f, 10f, 1f, 0f, 0f, 1f);
            var carCleared = carPushed && vz <= 6.86f;
            clearedFence = sawAirborne && !clippedBoards && !k9.IsFenceLeaping && k9.Dog.Position.Z > 1.0f && peakArcY >= 1.15f && finalDistM <= GodotK9CompanionSystem.HeelDistanceM + 0.30f && carCleared;
            return clearedFence;
        }

        private static StandardMaterial3D MakeMat(Color srgb, float roughness, float metallic = 0f) =>
            new() { AlbedoColor = srgb, Roughness = roughness, Metallic = metallic };

        private static void AddPart(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3 rot) =>
            parent.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos, Rotation = rot });
    }
}
