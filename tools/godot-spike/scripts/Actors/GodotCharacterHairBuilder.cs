// GodotCharacterHairBuilder.cs — Sculpted procedural hair mesh generator (fitted to UMA
// Head bone local coordinates) and open-front jacket fitted inner tactical tank helpers,
// shared across Character Creator preview and live playable rigs with zero static Resource leaks.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public static class GodotCharacterHairBuilder
    {
        public const string UndershirtMeshName = "G_Chest_Singlet_Shirt";
        public const string HairAttachmentName = "G_HairAttachment";
        public const string HairMeshName = "G_Hair_Sculpted";

        private static readonly Color TacticalTankColor = new(0.14f, 0.16f, 0.19f);

        public static bool IsOpenFrontJacket(string meshName) =>
            !string.IsNullOrWhiteSpace(meshName)
            && meshName.Contains("Jacket", StringComparison.OrdinalIgnoreCase);

        public static bool IsUndershirtMesh(MeshInstance3D mi) =>
            mi != null && mi.Name.ToString().Equals(UndershirtMeshName, StringComparison.OrdinalIgnoreCase);

        public static void EnsureUndershirtAttached(
            Skeleton3D skeleton,
            GodotGarmentLibrary garments,
            bool isFemale,
            List<MeshInstance3D> attached)
        {
            if (skeleton == null || garments == null || attached == null) return;

            var hasJacket = false;
            var hasUndershirt = false;
            for (var i = 0; i < attached.Count; i++)
            {
                var name = attached[i]?.Name.ToString() ?? "";
                if (IsOpenFrontJacket(name)) hasJacket = true;
                if (name.Equals(UndershirtMeshName, StringComparison.OrdinalIgnoreCase)) hasUndershirt = true;
            }
            if (!hasJacket && !isFemale) return;

            if (!hasUndershirt)
                garments.AttachOutfit(skeleton, isFemale, new[] { UndershirtMeshName }, attached);

            for (var i = 0; i < attached.Count; i++)
                if (IsUndershirtMesh(attached[i]))
                    StyleUndershirtMaterial(attached[i]);
        }

        public static void StyleUndershirtMaterial(MeshInstance3D mi)
        {
            if (mi?.Mesh == null || mi.Mesh.GetSurfaceCount() == 0) return;
            var mat = new StandardMaterial3D
            {
                AlbedoColor = TacticalTankColor,
                Roughness = 0.86f,
                Metallic = 0.04f
            };
            for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                mi.SetSurfaceOverrideMaterial(s, mat);
        }

        public static void StripHairAttachment(Skeleton3D skeleton)
        {
            if (skeleton == null) return;
            for (var i = skeleton.GetChildCount() - 1; i >= 0; i--)
            {
                var ch = skeleton.GetChild(i);
                if (ch.Name.ToString().Equals(HairAttachmentName, StringComparison.OrdinalIgnoreCase))
                {
                    skeleton.RemoveChild(ch);
                    ch.QueueFree();
                }
            }
        }

        public static ShaderMaterial TryMakeSkinMaterial(Color skin) { if (!ResourceLoader.Exists("res://shaders/character_skin_aaa.gdshader")) return null; var sh = GD.Load<Shader>("res://shaders/character_skin_aaa.gdshader"); if (sh == null) return null; var m = new ShaderMaterial { Shader = sh }; m.SetShaderParameter("skin_color", skin); return m; }

        public static ShaderMaterial TryMakeHairMaterial(Color hair) { if (!ResourceLoader.Exists("res://shaders/character_hair_aaa.gdshader")) return null; var sh = GD.Load<Shader>("res://shaders/character_hair_aaa.gdshader"); if (sh == null) return null; var m = new ShaderMaterial { Shader = sh }; m.SetShaderParameter("hair_color", hair); m.SetShaderParameter("tip_color", hair.Lerp(Colors.White, 0.18f)); return m; }

        public static MeshInstance3D AttachHairToSkeleton(
            Skeleton3D skeleton,
            bool isFemale,
            Color hairTint,
            out ShaderMaterial hairMaterial)
        {
            hairMaterial = null;
            if (skeleton == null) return null;

            StripHairAttachment(skeleton);
            var boneName = skeleton.FindBone("Head") >= 0 ? "Head" : (skeleton.FindBone("HeadAdjust") >= 0 ? "HeadAdjust" : "");
            if (string.IsNullOrEmpty(boneName)) return null;

            var attach = new BoneAttachment3D
            {
                Name = HairAttachmentName,
                BoneName = boneName
            };
            skeleton.AddChild(attach);

            hairMaterial = TryMakeHairMaterial(hairTint); Material hairMat = hairMaterial != null ? (Material)hairMaterial : new StandardMaterial3D { AlbedoColor = hairTint, VertexColorUseAsAlbedo = true, Roughness = 0.54f, Metallic = 0.04f, MetallicSpecular = 0.36f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };

            var meshInst = new MeshInstance3D
            {
                Name = HairMeshName,
                Mesh = isFemale ? BuildFemaleLayeredBobMesh() : BuildMaleShortCropMesh(),
                MaterialOverride = hairMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            attach.AddChild(meshInst);
            return meshInst;
        }

        public static ArrayMesh BuildCrowdHairMesh(bool isFemale)
        {
            var segU = isFemale ? 16 : 14;
            var segV = isFemale ? 8 : 6;
            var grid = new Vector3[segV + 1, segU + 1];
            var cols = new Color[segV + 1, segU + 1];
            for (var iv = 0; iv <= segV; iv++)
            {
                var v = (float)iv / segV;
                for (var iu = 0; iu <= segU; iu++)
                {
                    var phi = ((float)iu / segU - 0.5f) * Mathf.Tau;
                    grid[iv, iu] = isFemale ? EvalFemaleBobPoint(phi, v) : EvalMaleCropPoint(phi, v);
                    cols[iv, iu] = EvalHairShade(phi, v);
                }
            }
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            for (var iv = 0; iv < segV; iv++)
                for (var iu = 0; iu < segU; iu++)
                {
                    // Outward-facing Godot CW winding so single-sided Tier-1 MultiMesh never backface-culls hair.
                    EmitTri(st, grid[iv, iu], cols[iv, iu], grid[iv, iu + 1], cols[iv, iu + 1], grid[iv + 1, iu + 1], cols[iv + 1, iu + 1]);
                    EmitTri(st, grid[iv, iu], cols[iv, iu], grid[iv + 1, iu + 1], cols[iv + 1, iu + 1], grid[iv + 1, iu], cols[iv + 1, iu]);
                }
            st.GenerateNormals();
            return st.Commit();
        }

        public static bool TryComputeHeadRestTransform(Node3D bodyRoot, out Transform3D headXform)
        {
            headXform = Transform3D.Identity;
            if (bodyRoot == null) return false;
            var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(bodyRoot);
            if (skel == null) return false;
            var headIdx = skel.FindBone("Head");
            if (headIdx < 0) headIdx = skel.FindBone("HeadAdjust");
            if (headIdx < 0) return false;

            var acc = Transform3D.Identity;
            Node cur = skel;
            while (cur != null)
            {
                if (cur is Node3D n3) acc = n3.Transform * acc;
                if (cur == bodyRoot) break;
                cur = cur.GetParent();
            }
            var rawRest = skel.GetBoneGlobalRest(headIdx);
            headXform = acc * rawRest;
            if (headXform.Origin.Y > 10f)
                headXform = new Transform3D(headXform.Basis.Scaled(Vector3.One * 0.01f), headXform.Origin * 0.01f);
            var basisScale = headXform.Basis.Column0.Length();
            if (basisScale > 0.05f || basisScale < 0.002f)
                headXform = new Transform3D(headXform.Basis.Orthonormalized().Scaled(Vector3.One * 0.00833f), headXform.Origin);
            return headXform.Origin.Y >= 1.10f && headXform.Origin.Y <= 1.95f;
        }

        private static ArrayMesh BuildFemaleLayeredBobMesh()
        {
            // UMA Head bone local coordinates (1 unit ~= 8.33 mm):
            // +X = character right, +Y = up toward crown (~21.5 bare skull), -Z = forward face (eyes Y=9.15, Z=-11.45).
            const int segU = 40;
            const int segV = 20;
            var grid = new Vector3[segV + 1, segU + 1];
            var cols = new Color[segV + 1, segU + 1];

            for (var iv = 0; iv <= segV; iv++)
            {
                var v = (float)iv / segV;
                for (var iu = 0; iu <= segU; iu++)
                {
                    var u = (float)iu / segU;
                    var phi = (u - 0.5f) * Mathf.Tau; // 0 = back (+Z), +/-PI/2 = sides, +/-PI = front forehead (-Z)
                    grid[iv, iu] = EvalFemaleBobPoint(phi, v);
                    cols[iv, iu] = EvalHairShade(phi, v);
                }
            }
            return BuildGridArrayMesh(grid, cols, segU, segV);
        }

        private static Vector3 EvalFemaleBobPoint(float phi, float v)
        {
            var sinP = MathF.Sin(phi);
            var cosP = MathF.Cos(phi);
            var frontAmt = Math.Clamp((-cosP - 0.10f) / 0.90f, 0f, 1f);
            var frontBlend = SmoothStep(frontAmt);
            var sideAmt = MathF.Abs(sinP);

            // Asymmetric side-parted hairline arch (lifted at off-center part x=-3, sweeping down over right temple).
            var sidePartX = -0.34f;
            var partCurve = MathF.Exp(-MathF.Pow((sinP - sidePartX) * 4.2f, 2f));
            var partArchLift = MathF.Exp(-MathF.Pow((sinP - sidePartX) * 3.0f, 2f)) * 2.25f;
            var rightSweepDrop = MathF.Max(0f, sinP - sidePartX) * 2.15f;
            var frontBottomY = 13.8f + partArchLift - rightSweepDrop;
            var hemLayers = MathF.Sin(phi * 11f) * 0.95f + MathF.Sin(phi * 19f + 0.7f) * 0.45f;
            var backSideBottomY = -6.4f + sideAmt * 2.1f + hemLayers;
            var bottomY = backSideBottomY + (frontBottomY - backSideBottomY) * frontBlend;

            // Sleek ellipsoidal scalp dome centered on UMA cranium (Z=-1.25) with natural side-part silhouette.
            var equatorY = 13.0f + frontBlend * 2.4f;
            const float crownSplitV = 0.46f;
            float y, ringScale;
            if (v <= crownSplitV)
            {
                var theta = (v / crownSplitV) * (MathF.PI * 0.5f);
                var crownHeight = (24.35f - partCurve * 0.85f) - equatorY;
                y = equatorY + MathF.Cos(theta) * crownHeight;
                ringScale = MathF.Sin(theta);
            }
            else
            {
                var d = (v - crownSplitV) / (1f - crownSplitV);
                y = equatorY + (bottomY - equatorY) * d;
                ringScale = 1f + MathF.Sin(d * MathF.PI) * 0.06f - d * 0.08f;
            }

            var strands = (MathF.Sin(phi * 13f + v * 2.1f) * 0.40f + MathF.Sin(phi * 23f - v * 2.8f) * 0.18f) * SmoothStep(v);
            var rx = 10.65f * ringScale + strands * (0.45f + sideAmt * 0.65f);
            var rzFront = (11.85f + 0.30f * (1f - v)) * ringScale + strands * 0.28f;
            var rzBack = (12.25f * ringScale * (v > 0.58f ? 1f - (v - 0.58f) * 0.22f : 1f)) + strands * 0.52f;
            var rz = cosP >= 0f ? rzBack : rzFront;

            var x = sinP * rx;
            var z = -1.25f + cosP * rz;

            // Gently sweep cheek/jaw locks back beside the face while keeping bangs cleanly over the forehead.
            if (v > crownSplitV && frontAmt > 0.14f && frontAmt < 0.78f)
                z += ((v - crownSplitV) / (1f - crownSplitV)) * 3.1f * (1f - frontAmt);

            return new Vector3(x, y, z);
        }

        private static ArrayMesh BuildMaleShortCropMesh()
        {
            const int segU = 32;
            const int segV = 14;
            var grid = new Vector3[segV + 1, segU + 1];
            var cols = new Color[segV + 1, segU + 1];

            for (var iv = 0; iv <= segV; iv++)
            {
                var v = (float)iv / segV;
                for (var iu = 0; iu <= segU; iu++)
                {
                    var u = (float)iu / segU;
                    var phi = (u - 0.5f) * Mathf.Tau;
                    grid[iv, iu] = EvalMaleCropPoint(phi, v);
                    cols[iv, iu] = EvalHairShade(phi, v);
                }
            }
            return BuildGridArrayMesh(grid, cols, segU, segV);
        }

        private static Vector3 EvalMaleCropPoint(float phi, float v)
        {
            var sinP = MathF.Sin(phi);
            var cosP = MathF.Cos(phi);
            var frontAmt = Math.Clamp((-cosP - 0.12f) / 0.88f, 0f, 1f);
            var sideAmt = MathF.Abs(sinP);

            var bottomY = 6.4f + sideAmt * 4.4f + SmoothStep(frontAmt) * 8.4f;
            var theta = v * (MathF.PI * 0.56f);
            var domeY = 13.4f + MathF.Cos(theta) * (11.8f + MathF.Max(0f, -cosP) * 0.55f);
            var y = MathF.Max(bottomY, domeY);
            if (v > 0.65f) y = bottomY + (y - bottomY) * (1f - (v - 0.65f) / 0.35f);

            var ringScale = MathF.Sin(MathF.Min(theta, MathF.PI * 0.5f));
            var taper = v > 0.68f ? 1f - ((v - 0.68f) / 0.32f) * 0.08f : 1f;
            var grit = MathF.Sin(phi * 18f + v * 4f) * 0.18f * v;

            var x = sinP * (10.55f * ringScale * taper + grit);
            var rz = cosP >= 0f ? 11.9f * ringScale * taper : 11.6f * ringScale * taper;
            var z = -1.25f + cosP * (rz + grit * 0.5f);
            return new Vector3(x, y, z);
        }

        private static Color EvalHairShade(float phi, float v)
        {
            // Subtle root-to-tip & strand shading multiplied against AlbedoColor (HairTint).
            var strand = 0.94f + 0.09f * MathF.Sin(phi * 17f + v * 2.2f);
            var sheen = 0.86f + 0.22f * MathF.Exp(-MathF.Pow((v - 0.34f) * 4.2f, 2f));
            var tipDarken = 1f - 0.18f * MathF.Max(0f, (v - 0.72f) / 0.28f);
            var luma = Math.Clamp(strand * sheen * tipDarken, 0.70f, 1.12f);
            return new Color(luma, luma * 0.99f, luma * 0.97f, 1f);
        }

        private static ArrayMesh BuildGridArrayMesh(Vector3[,] grid, Color[,] cols, int segU, int segV)
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            for (var iv = 0; iv < segV; iv++)
            {
                for (var iu = 0; iu < segU; iu++)
                {
                    var p00 = grid[iv, iu];
                    var p10 = grid[iv + 1, iu];
                    var p11 = grid[iv + 1, iu + 1];
                    var p01 = grid[iv, iu + 1];

                    EmitTri(st, p00, cols[iv, iu], p10, cols[iv + 1, iu], p11, cols[iv + 1, iu + 1]);
                    EmitTri(st, p00, cols[iv, iu], p11, cols[iv + 1, iu + 1], p01, cols[iv, iu + 1]);
                }
            }
            st.GenerateNormals();
            return st.Commit();
        }

        private static void EmitTri(SurfaceTool st, Vector3 a, Color ca, Vector3 b, Color cb, Vector3 c, Color cc)
        {
            st.SetColor(ca); st.AddVertex(a);
            st.SetColor(cb); st.AddVertex(b);
            st.SetColor(cc); st.AddVertex(c);
        }

        private static float SmoothStep(float x)
        {
            var t = Math.Clamp(x, 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }
}
