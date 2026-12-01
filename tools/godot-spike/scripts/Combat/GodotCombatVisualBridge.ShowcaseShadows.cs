// GodotCombatVisualBridge.ShowcaseShadows.cs — Single batched 1-draw-call contact & ground
// shadow system (ShowcaseContactShadowsMM) for combat showcase fighters: feathered stance AO
// ellipses, exact skeleton LeftFoot/RightFoot boot-sole contact shadows, and directional sun
// ground shadow stretches (CastShadow = Off, .SrgbToLinear() inline, zero extra lights).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatVisualBridge
    {
        private const int MaxShowcaseContactShadows = 32;

        private readonly Node3D[] _showcaseStandingRoots = new Node3D[6];
        private readonly Skeleton3D[] _showcaseStandingSkels = new Skeleton3D[6];
        private int _showcaseStandingCount;
        private MultiMesh _showcaseShadowMm;

        private void InitializeShowcaseContactShadows()
        {
            if (_combatRoot == null || _showcaseShadowMm != null) return;
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxShowcaseContactShadows,
                VisibleInstanceCount = 0,
                Mesh = new PlaneMesh { Size = Vector2.One }
            };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), SparkWorldAabb);
            var mat = new StandardMaterial3D
            {
                AlbedoTexture = CreateShowcaseContactShadowTexture(),
                VertexColorUseAsAlbedo = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                RenderPriority = 0
            };
            _combatRoot.AddChild(new MultiMeshInstance3D
            {
                Name = "ShowcaseContactShadowsMM",
                Multimesh = mm,
                CustomAabb = SparkWorldAabb,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            _showcaseShadowMm = mm;
        }

        private void ClearShowcaseContactShadows()
        {
            _showcaseStandingCount = 0;
            Array.Clear(_showcaseStandingRoots, 0, _showcaseStandingRoots.Length);
            Array.Clear(_showcaseStandingSkels, 0, _showcaseStandingSkels.Length);
            if (_showcaseShadowMm != null) _showcaseShadowMm.VisibleInstanceCount = 0;
        }

        private void RegisterShowcaseShadowActor(Node3D root, bool supine)
        {
            if (supine || root == null || _showcaseStandingCount >= _showcaseStandingRoots.Length) return;
            _showcaseStandingRoots[_showcaseStandingCount] = root;
            _showcaseStandingSkels[_showcaseStandingCount] = FindFirstSkeleton(root);
            _showcaseStandingCount++;
        }

        private void UploadBatchedShowcaseContactShadows()
        {
            if (_showcaseShadowMm == null) return;
            var vis = 0;
            var sunDir = ResolveSunShadowDirXZ();
            var sunYaw = MathF.Atan2(sunDir.X, sunDir.Y);

            for (var i = 0; i < _showcaseStandingCount; i++)
            {
                var root = _showcaseStandingRoots[i];
                if (root == null || !GodotObject.IsInstanceValid(root) || !root.IsInsideTree()) continue;
                var pos = root.GlobalPosition;
                var yaw = root.Rotation.Y;
                var skel = _showcaseStandingSkels[i];

                // 1. Directional soft body drop-shadow stretching across asphalt along sun shadow vector.
                var sx = pos.X + sunDir.X * 0.48f;
                var sz = pos.Z + sunDir.Y * 0.48f;
                EmitContactShadowQuad(ref vis, sx, sz, pos.Y, 0.015f, sunYaw, 0.72f, 1.36f, 0.44f);

                // 2. Broad feathered stance ambient-occlusion ellipse anchoring the fighter to asphalt.
                EmitContactShadowQuad(ref vis, pos.X, pos.Z, pos.Y, 0.019f, yaw, 0.94f, 0.72f, 0.58f);

                // 3. Crisp tight boot-sole contact shadows directly under exact LeftFoot & RightFoot world XZ.
                var lFoot = ResolveFootWorldXZ(skel, "LeftFoot", "LeftToeBase", pos, yaw, -0.17f, 0.14f);
                var rFoot = ResolveFootWorldXZ(skel, "RightFoot", "RightToeBase", pos, yaw, 0.17f, -0.12f);
                EmitContactShadowQuad(ref vis, lFoot.X, lFoot.Y, pos.Y, 0.022f, yaw, 0.36f, 0.28f, 0.78f);
                EmitContactShadowQuad(ref vis, rFoot.X, rFoot.Y, pos.Y, 0.022f, yaw, 0.36f, 0.28f, 0.78f);
            }

            if (_activeShowcase == "melee")
            {
                var supW = _showcaseAnchor + _showcaseSupineLocal;
                EmitContactShadowQuad(ref vis, supW.X, supW.Z, supW.Y, 0.016f, 0.55f, 0.76f, 1.56f, 0.68f);
            }
            _showcaseShadowMm.VisibleInstanceCount = vis;
        }

        private void EmitContactShadowQuad(
            ref int vis, float wx, float wz, float fallbackY, float yLift, float yawRad, float widthM, float lengthM, float alpha)
        {
            if (vis >= MaxShowcaseContactShadows) return;
            var gy = SampleWalkableY(wx, wz, fallbackY) + yLift;
            var basis = Basis.FromEuler(new Vector3(0f, yawRad, 0f)) * Basis.FromScale(new Vector3(widthM, 1f, lengthM));
            _showcaseShadowMm.SetInstanceTransform(vis, new Transform3D(basis, new Vector3(wx, gy, wz)));
            _showcaseShadowMm.SetInstanceColor(vis++, new Color(1f, 1f, 1f, alpha).SrgbToLinear());
        }

        private static Vector2 ResolveFootWorldXZ(
            Skeleton3D skel, string ankleBone, string toeBone, Vector3 rootPos, float yawRad, float fallbackLocalX, float fallbackLocalZ)
        {
            if (skel != null && GodotObject.IsInstanceValid(skel) && skel.IsInsideTree())
            {
                var aIdx = skel.FindBone(ankleBone);
                if (aIdx >= 0)
                {
                    var xf = skel.GlobalTransform;
                    var ankleW = xf * skel.GetBoneGlobalPose(aIdx).Origin;
                    var tIdx = skel.FindBone(toeBone);
                    var footW = tIdx >= 0 ? ankleW.Lerp(xf * skel.GetBoneGlobalPose(tIdx).Origin, 0.45f) : ankleW;
                    var dx = footW.X - rootPos.X; var dz = footW.Z - rootPos.Z;
                    if (dx * dx + dz * dz <= 1.25f * 1.25f) return new Vector2(footW.X, footW.Z);
                }
            }
            var c = MathF.Cos(yawRad); var s = MathF.Sin(yawRad);
            return new Vector2(rootPos.X + fallbackLocalX * c + fallbackLocalZ * s, rootPos.Z - fallbackLocalX * s + fallbackLocalZ * c);
        }

        private Vector2 ResolveSunShadowDirXZ()
        {
            var sun = FindFirstDirectionalLight(_host);
            if (sun != null)
            {
                var lightDir = -sun.GlobalTransform.Basis.Z;
                var xz = new Vector2(lightDir.X, lightDir.Z);
                if (xz.LengthSquared() > 1e-4f) return xz.Normalized();
            }
            return new Vector2(0.55f, -0.835f);
        }

        private static DirectionalLight3D FindFirstDirectionalLight(Node node)
        {
            if (node == null) return null;
            if (node is DirectionalLight3D dl && dl.Visible) return dl;
            for (var i = 0; i < node.GetChildCount(); i++)
            {
                var found = FindFirstDirectionalLight(node.GetChild(i));
                if (found != null) return found;
            }
            return null;
        }

        private static ImageTexture CreateShowcaseContactShadowTexture()
        {
            const int size = 64;
            var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
            var half = (size - 1) * 0.5f;
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var nx = (x - half) / half; var ny = (y - half) / half;
                    var r2 = nx * nx + ny * ny;
                    var a = r2 >= 1f ? 0f : MathF.Pow(1f - r2, 1.85f);
                    img.SetPixel(x, y, new Color(0.012f, 0.014f, 0.020f, a));
                }
            return ImageTexture.CreateFromImage(img);
        }

        private static void SetShadowCastingRecursive(Node node, GeometryInstance3D.ShadowCastingSetting mode)
        {
            if (node is GeometryInstance3D gi) gi.CastShadow = mode;
            for (var i = 0; i < node.GetChildCount(); i++) SetShadowCastingRecursive(node.GetChild(i), mode);
        }
    }
}
