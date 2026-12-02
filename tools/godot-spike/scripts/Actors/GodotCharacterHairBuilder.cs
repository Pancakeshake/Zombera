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

        // Bitmask of body regions hidden by equipped clothing: 1=Torso 2=Arms 4=Hands 8=FullLegs 16=Feet 32=Shorts.
        public static int ComputeBodyHideMask(Node actor)
        {
            var mask = 0;
            CollectHideBits(actor, ref mask);
            return mask;
        }

        private static void CollectHideBits(Node node, ref int mask)
        {
            if (node == null) return;
            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                var n = mi.Name.ToString();
                if (n.StartsWith("G_", StringComparison.OrdinalIgnoreCase))
                {
                    if (n.Contains("Jacket", StringComparison.OrdinalIgnoreCase)) mask |= 1 | 2;
                    else if (Has(n, "Chest") || Has(n, "Torso") || Has(n, "Shirt") || Has(n, "Singlet")) mask |= 1;
                    if (Has(n, "Shorts")) mask |= 32;
                    else if (Has(n, "Legs") || Has(n, "Pants")) mask |= 8;
                    if (Has(n, "Hands") || Has(n, "Glove")) mask |= 4;
                    if (Has(n, "Feet") || Has(n, "Shoe") || Has(n, "Boot")) mask |= 16;
                }
            }
            for (var i = 0; i < node.GetChildCount(); i++)
                CollectHideBits(node.GetChild(i), ref mask);
        }

        private static bool Has(string s, string sub) => s.Contains(sub, StringComparison.OrdinalIgnoreCase);

        // Apply the AAA skin shader per surface, preserving the GLB's painted eyes/brows/lips
        // (original AlbedoTexture), hiding default UMA garment surfaces under equipped outfits,
        // and passing mesh_to_actor so skinned Skeleton3D vertices map cleanly into upright actor meters.
        public static void ApplyBodySkin(MeshInstance3D mi, Color skin, int hideMask)
        {
            if (mi?.Mesh == null) return;
            var aabb = mi.Mesh.GetAabb();
            var halfW = MathF.Max(MathF.Abs(aabb.Position.X), MathF.Abs(aabb.End.X));
            var meshToActor = ComputeMeshToActorTransform(mi, out var verifiedUpright);
            var skinMask = verifiedUpright ? hideMask : 0;

            for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
            {
                var baseMat = (mi.Mesh.SurfaceGetMaterial(s) as BaseMaterial3D) ?? (mi.GetActiveMaterial(s) as BaseMaterial3D);
                var surfName = !string.IsNullOrEmpty(baseMat?.ResourceName) ? baseMat.ResourceName : (mi.Mesh is ArrayMesh am ? am.SurfaceGetName(s) ?? "" : "");
                var surfaceMask = ResolveSurfaceHideMask(surfName, hideMask, skinMask, out var keepOriginalCloth);
                if (keepOriginalCloth) continue;

                var sm = TryMakeSkinMaterial(skin);
                if (sm == null)
                {
                    mi.SetSurfaceOverrideMaterial(s, new StandardMaterial3D { AlbedoColor = skin, Roughness = 0.72f });
                    continue;
                }
                if (baseMat?.AlbedoTexture is Texture2D tex)
                {
                    sm.SetShaderParameter("albedo_tex", tex);
                    sm.SetShaderParameter("has_albedo_tex", true);
                }
                sm.SetShaderParameter("mesh_to_actor", meshToActor);
                sm.SetShaderParameter("body_hide_mask", surfaceMask);
                sm.SetShaderParameter("body_min_y", aabb.Position.Y);
                sm.SetShaderParameter("body_height", aabb.Size.Y);
                sm.SetShaderParameter("body_half_w", halfW);
                mi.SetSurfaceOverrideMaterial(s, sm);
            }
        }

        private static int ResolveSurfaceHideMask(string surfName, int hideMask, int skinMask, out bool keepOriginalCloth)
        {
            keepOriginalCloth = false;
            if (Has(surfName, "Top")) { if ((hideMask & 1) != 0) return -1; keepOriginalCloth = true; return 0; }
            if (Has(surfName, "Bottom")) { if ((hideMask & 8) != 0) return -1; if ((hideMask & 32) != 0) return skinMask & 32; keepOriginalCloth = true; return 0; }
            if (Has(surfName, "Shoes")) { if ((hideMask & 16) != 0) return -1; keepOriginalCloth = true; return 0; }
            return skinMask;
        }

        private static Transform3D ComputeMeshToActorTransform(MeshInstance3D mi, out bool verifiedUpright)
        {
            var acc = mi.Transform;
            if (mi.GetParent() is not Skeleton3D skel) { verifiedUpright = true; return acc; }
            acc = skel.Transform * acc;
            if (skel.GetParent() is Node3D rig
                && (rig.Basis.Column0.Length() < 0.25f || Has(rig.Name.ToString(), "Rig") || Has(rig.Name.ToString(), "Armature")))
                acc = rig.Transform * acc;

            var headIdx = skel.FindBone("Head");
            if (headIdx < 0) headIdx = skel.FindBone("HeadAdjust");
            if (headIdx < 0) { verifiedUpright = false; return acc; }
            var headPos = acc * skel.GetBoneGlobalRest(headIdx).Origin;
            verifiedUpright = headPos.Y >= 1.10f && headPos.Y <= 1.95f && MathF.Abs(headPos.X) < 0.30f;
            return acc;
        }

        public static void ApplyHairMaterialTint(ShaderMaterial mat, Color hair)
        {
            if (mat == null) return;
            var warmTip = new Color(
                MathF.Min(hair.R + 0.14f, 0.85f),
                MathF.Min(hair.G + 0.10f, 0.78f),
                MathF.Min(hair.B + 0.06f, 0.68f),
                1f);
            // Matte strand sheen — red-pen #212303 "NO shiny black helmet": halve the satin highlight
            // so dark hair reads as hair, not a glossy cap.
            var spec = new Color(
                Math.Clamp(hair.R * 0.18f + 0.05f, 0f, 0.16f),
                Math.Clamp(hair.G * 0.18f + 0.045f, 0f, 0.16f),
                Math.Clamp(hair.B * 0.18f + 0.04f, 0f, 0.16f),
                1f);
            mat.SetShaderParameter("hair_color", hair);
            mat.SetShaderParameter("tip_color", hair.Lerp(warmTip, 0.35f));
            mat.SetShaderParameter("spec_color", spec);
        }

        public static ShaderMaterial TryMakeHairMaterial(Color hair)
        {
            if (!ResourceLoader.Exists("res://shaders/character_hair_aaa.gdshader")) return null;
            var sh = GD.Load<Shader>("res://shaders/character_hair_aaa.gdshader");
            if (sh == null) return null;
            var m = new ShaderMaterial { Shader = sh };
            ApplyHairMaterialTint(m, hair);
            return m;
        }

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
                BoneName = boneName,
                Transform = Transform3D.Identity
            };
            skeleton.AddChild(attach);

            hairMaterial = TryMakeHairMaterial(hairTint); Material hairMat = hairMaterial != null ? (Material)hairMaterial : new StandardMaterial3D { AlbedoColor = hairTint.Lerp(new Color(0.12f, 0.08f, 0.06f), 0.3f), VertexColorUseAsAlbedo = true, Roughness = 0.92f, Metallic = 0.0f, MetallicSpecular = 0.07f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };

            var meshInst = new MeshInstance3D
            {
                Name = HairMeshName,
                Mesh = isFemale ? BuildFemaleLayeredBobMesh() : BuildMaleShortCropMesh(),
                MaterialOverride = hairMat,
                Transform = Transform3D.Identity,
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
                var crownHeight = (25.2f - partCurve * 0.85f) - equatorY;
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
            // +~13 mm outward skull clearance so the UMA scalp never pokes through the bob.
            var rx = 11.9f * ringScale + strands * (0.45f + sideAmt * 0.65f);
            var rzFront = (13.0f + 0.30f * (1f - v)) * ringScale + strands * 0.28f;
            var rzBack = (13.4f * ringScale * (v > 0.58f ? 1f - (v - 0.58f) * 0.22f : 1f)) + strands * 0.52f;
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

            // Full crown volume (+~22 mm above bare male skull crown) + fuller frontal fringe (zero pale crown poke-through).
            // +~10 mm higher front fringe (−0.010 m drop) so forehead + brows are exposed, not helmeted.
            var bottomY = 6.2f + sideAmt * 4.0f + SmoothStep(frontAmt) * 7.3f;
            var theta = v * (MathF.PI * 0.56f);
            // +~18 mm cap lift (0.018 m / 8.33 mm-per-unit) off the forehead.
            var domeY = 17.56f + MathF.Cos(theta) * (13.2f + MathF.Max(0f, -cosP) * 1.05f);
            var y = MathF.Max(bottomY, domeY);
            if (v > 0.65f) y = bottomY + (y - bottomY) * (1f - (v - 0.65f) / 0.35f);

            var sinT = MathF.Sin(MathF.Min(theta, MathF.PI * 0.5f));
            var ringScale = sinT > 1e-4f ? MathF.Pow(sinT, 0.78f) : 0f;
            var taper = v > 0.68f ? 1f - ((v - 0.68f) / 0.32f) * 0.08f : 1f;
            var grit = MathF.Sin(phi * 18f + v * 4f) * 0.18f * v;

            // Broadened upper cranium + forward forehead clearance (1 unit ~= 8.33 mm).
            var x = sinP * (12.6f * ringScale * taper + grit);
            var rz = cosP >= 0f ? 13.6f * ringScale * taper : 13.8f * ringScale * taper;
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
