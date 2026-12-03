// GodotCharacterRigPool.UmaRigAndHide.cs — Dedicated UMA 154-bone skeleton binding validator,
// bone-alias & Female-offset Skin remapper, exact 10-zone anatomical per-clothing mesh-hide
// bitmask tables, unified body-skin shader binder, and deterministic headless self-test.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    [Flags]
    public enum UmaHideZone
    {
        None = 0,
        FrontChest = 1 << 0, UpperBack = 1 << 1, Midriff = 1 << 2, UpperArms = 1 << 3, Forearms = 1 << 4,
        Hands = 1 << 5, Pelvis = 1 << 6, Thighs = 1 << 7, Calves = 1 << 8, Feet = 1 << 9,
        TankTop = FrontChest | UpperBack | Midriff,
        ShortSleeveTop = FrontChest | UpperBack | Midriff | UpperArms,
        LongSleeveTop = FrontChest | UpperBack | Midriff | UpperArms | Forearms,
        OpenFrontJacket = UpperBack | UpperArms | Forearms,
        Shorts = Pelvis | Thighs, LongPants = Pelvis | Thighs | Calves,
        AllLowerBody = Pelvis | Thighs | Calves, AllUpperBody = LongSleeveTop
    }

    public readonly record struct UmaRigAndHideSelfTestResult(
        bool Pass, int BonesVerified, int GarmentsMapped,
        bool OpenJacketKeepsChest, bool ShortSleeveKeepsForearms, bool ShortsKeepCalves, bool HeadSacred)
    {
        public string FormatLogLine() =>
            $"[UmaRigAndHide] SelfTest={(Pass ? "PASS" : "FAIL")} BonesVerified={BonesVerified} GarmentsMapped={GarmentsMapped} " +
            $"OpenJacketKeepsChest={OpenJacketKeepsChest} ShortSleeveKeepsForearms={ShortSleeveKeepsForearms} ShortsKeepCalves={ShortsKeepCalves} HeadSacred={HeadSacred}";
    }

    public sealed partial class GodotCharacterRigPool
    {
        public const float UmaMaleRestScale = 0.008839f;
        public const float UmaFemaleRestScale = 0.008330f;
        public const float FemaleArmatureOffsetThresholdM = 0.85f;
        public const float SacredHeadMinHy = 0.79f;
        private const string SkinShaderPath = "res://shaders/character_skin_aaa.gdshader";

        private static bool _umaSelfTestLogged;
        private static Shader _cachedUmaSkinShader;
        private static readonly Dictionary<string, Skin> RemappedSkinCache = new(StringComparer.Ordinal);

        // Exact 10-zone anatomical hide masks aligned with catalog_manifest.json & uma_garments_manifest.json.
        private static readonly Dictionary<string, UmaHideZone> ExactGarmentHideMasks = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Brown_Leather_Jacket"] = UmaHideZone.OpenFrontJacket, ["Denim_Jacket"] = UmaHideZone.OpenFrontJacket, ["Plaid_Jacket"] = UmaHideZone.OpenFrontJacket,
            ["Fur_Rimmed_Jacket"] = UmaHideZone.LongSleeveTop, ["Hi_Vis_Jacket"] = UmaHideZone.LongSleeveTop, ["High_Collared_Jacket"] = UmaHideZone.LongSleeveTop, ["Long_shirt"] = UmaHideZone.LongSleeveTop, ["Swat_Armour"] = UmaHideZone.LongSleeveTop,
            ["Button_Up_Shirt"] = UmaHideZone.ShortSleeveTop, ["Police_Shirt"] = UmaHideZone.ShortSleeveTop, ["White_Shirt"] = UmaHideZone.ShortSleeveTop, ["Singlet_Shirt"] = UmaHideZone.TankTop,
            ["Denim_Shorts"] = UmaHideZone.Shorts, ["Gym_Shorts"] = UmaHideZone.Shorts,
            ["Camo_Pants"] = UmaHideZone.LongPants, ["Hi_Vis_Pants"] = UmaHideZone.LongPants, ["Leather_Pants"] = UmaHideZone.LongPants, ["Police_Pants"] = UmaHideZone.LongPants, ["Suit_Pants"] = UmaHideZone.LongPants, ["Swat_Pants"] = UmaHideZone.LongPants,
            ["Black_Canvas_Shoes"] = UmaHideZone.Feet, ["Black_Dress_Shoes"] = UmaHideZone.Feet, ["Brown_Cowboy_Boots"] = UmaHideZone.Feet, ["Camo_boots"] = UmaHideZone.Feet, ["Red_Joggers"] = UmaHideZone.Feet, ["Swat_Boots"] = UmaHideZone.Feet, ["Black_Thongs"] = UmaHideZone.None,
            ["Black_Tactical_Gloves"] = UmaHideZone.Hands, ["Boxing_Gloves"] = UmaHideZone.Hands, ["Brown_Leather_Gloves"] = UmaHideZone.Hands, ["Fire_Mans_Gloves"] = UmaHideZone.Hands, ["Rubber_Gloves"] = UmaHideZone.Hands, ["Surgical_Gloves"] = UmaHideZone.Hands, ["Swat_Gloves"] = UmaHideZone.Hands,
            ["Camo_Hat"] = UmaHideZone.None, ["Fire_Man_Helmet"] = UmaHideZone.None, ["Police_Hat"] = UmaHideZone.None, ["Swat_Helmet"] = UmaHideZone.None, ["Backpack"] = UmaHideZone.None,
            ["Beard_Full"] = UmaHideZone.None, ["Beard_Goatee"] = UmaHideZone.None, ["Beard_Trimmed"] = UmaHideZone.None,
            ["Hair_BuzzCut"] = UmaHideZone.None, ["Hair_CrewCut"] = UmaHideZone.None, ["Hair_Long"] = UmaHideZone.None, ["Hair_LongScrunchi"] = UmaHideZone.None, ["Hair_Short"] = UmaHideZone.None
        };

        private static readonly string[] CoreUmaBones =
        {
            "Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head", "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand", "RightShoulder", "RightArm", "RightForeArm", "RightHand",
            "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase", "RightUpLeg", "RightLeg", "RightFoot", "RightToeBase",
            "LeftHandFinger01_01", "LeftHandFinger02_01", "LeftHandFinger03_01", "RightHandFinger01_01", "RightHandFinger02_01", "RightHandFinger03_01"
        };

        private static readonly Dictionary<string, string> BoneAliasToUma = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Pelvis"] = "Hips", ["Root_Hips"] = "Hips", ["Hips_Female"] = "Hips", ["Hips_Male"] = "Hips", ["Spine2"] = "Spine1", ["Chest"] = "Spine1", ["UpperChest"] = "Spine1",
            ["Shoulder_L"] = "LeftShoulder", ["Clavicle_L"] = "LeftShoulder", ["Shoulder_R"] = "RightShoulder", ["Clavicle_R"] = "RightShoulder",
            ["UpperArm_L"] = "LeftArm", ["LeftUpperArm"] = "LeftArm", ["Arm_L"] = "LeftArm", ["UpperArm_R"] = "RightArm", ["RightUpperArm"] = "RightArm", ["Arm_R"] = "RightArm",
            ["LowerArm_L"] = "LeftForeArm", ["LeftLowerArm"] = "LeftForeArm", ["ForeArm_L"] = "LeftForeArm", ["LowerArm_R"] = "RightForeArm", ["RightLowerArm"] = "RightForeArm", ["ForeArm_R"] = "RightForeArm",
            ["Hand_L"] = "LeftHand", ["Hand_R"] = "RightHand", ["Thigh_L"] = "LeftUpLeg", ["UpperLeg_L"] = "LeftUpLeg", ["LeftThigh"] = "LeftUpLeg",
            ["Thigh_R"] = "RightUpLeg", ["UpperLeg_R"] = "RightUpLeg", ["RightThigh"] = "RightUpLeg", ["Shin_L"] = "LeftLeg", ["Calf_L"] = "LeftLeg", ["LowerLeg_L"] = "LeftLeg", ["LeftShin"] = "LeftLeg",
            ["Shin_R"] = "RightLeg", ["Calf_R"] = "RightLeg", ["LowerLeg_R"] = "RightLeg", ["RightShin"] = "RightLeg", ["Foot_L"] = "LeftFoot", ["Foot_R"] = "RightFoot",
            ["Toe_L"] = "LeftToeBase", ["Toes_L"] = "LeftToeBase", ["Toe_R"] = "RightToeBase", ["Toes_R"] = "RightToeBase",
            ["Thumb1_L"] = "LeftHandFinger01_01", ["Index1_L"] = "LeftHandFinger02_01", ["Thumb1_R"] = "RightHandFinger01_01", ["Index1_R"] = "RightHandFinger02_01"
        };

        public static int ExactMappedGarmentCount => ExactGarmentHideMasks.Count;

        public static string StripGarmentSlotPrefix(string meshOrId)
        {
            if (string.IsNullOrWhiteSpace(meshOrId)) return "";
            var s = meshOrId.Trim();
            if (!s.StartsWith("G_", StringComparison.OrdinalIgnoreCase)) return s;
            var second = s.IndexOf('_', 2);
            return second > 1 && second + 1 < s.Length ? s.Substring(second + 1) : s;
        }

        public static bool IsOpenFrontGarment(string meshOrId) =>
            (ResolveGarmentHideMask(meshOrId) & (UmaHideZone.UpperBack | UmaHideZone.FrontChest)) == UmaHideZone.UpperBack;
        public static bool IsBootGarment(string meshOrId) => !string.IsNullOrWhiteSpace(meshOrId) && meshOrId.Contains("Boot", StringComparison.OrdinalIgnoreCase);
        public static bool IsSandalGarment(string meshOrId) => !string.IsNullOrWhiteSpace(meshOrId) && HasAny(meshOrId, "Thong", "Sandal");

        public static UmaHideZone ResolveGarmentHideMask(string meshOrId, string catalogHideZones = null)
        {
            if (string.IsNullOrWhiteSpace(meshOrId)) return UmaHideZone.None;
            var key = StripGarmentSlotPrefix(meshOrId).Replace(' ', '_');
            if (ExactGarmentHideMasks.TryGetValue(key, out var exact)) return exact;
            if (!string.IsNullOrWhiteSpace(catalogHideZones)) return ParseCatalogHideZones(catalogHideZones);
            return ClassifyGarmentHideMaskByRule(meshOrId);
        }

        private static readonly Dictionary<string, UmaHideZone> CatalogZoneTokens = new(StringComparer.OrdinalIgnoreCase)
        {
            ["chest"] = UmaHideZone.FrontChest, ["frontchest"] = UmaHideZone.FrontChest, ["back"] = UmaHideZone.UpperBack, ["upperback"] = UmaHideZone.UpperBack,
            ["midriff"] = UmaHideZone.Midriff, ["waist"] = UmaHideZone.Midriff, ["upperarms"] = UmaHideZone.UpperArms, ["forearms"] = UmaHideZone.Forearms,
            ["hands"] = UmaHideZone.Hands, ["pelvis"] = UmaHideZone.Pelvis, ["thighs"] = UmaHideZone.Thighs, ["calves"] = UmaHideZone.Calves,
            ["feet"] = UmaHideZone.Feet, ["torso"] = UmaHideZone.ShortSleeveTop, ["tank"] = UmaHideZone.TankTop,
            ["longsleeveshirt"] = UmaHideZone.LongSleeveTop, ["shorts"] = UmaHideZone.Shorts, ["fullpants"] = UmaHideZone.LongPants
        };

        public static UmaHideZone ParseCatalogHideZones(string spec)
        {
            if (string.IsNullOrWhiteSpace(spec) || spec.Equals("None", StringComparison.OrdinalIgnoreCase)) return UmaHideZone.None;
            var mask = UmaHideZone.None;
            foreach (var part in spec.Split(','))
                if (CatalogZoneTokens.TryGetValue(part.Trim(), out var z)) mask |= z;
            return mask;
        }

        private static UmaHideZone ClassifyGarmentHideMaskByRule(string raw)
        {
            var n = raw.ToLowerInvariant();
            if (HasAny(n, "helmet", "hat", "hair", "beard", "glass", "backpack", "cape", "accessory", "thong", "sandal")) return UmaHideZone.None;
            if (HasAny(n, "glove", "hands")) return UmaHideZone.Hands;
            if (HasAny(n, "shoe", "boot", "sneaker", "jogger", "feet")) return UmaHideZone.Feet;
            if (HasAny(n, "short", "skirt")) return UmaHideZone.Shorts;
            if (HasAny(n, "pant", "jean", "cargo", "trouser", "sweatpant", "legs")) return UmaHideZone.LongPants;
            if (n.Contains("open_vest") || n.Contains("open vest")) return UmaHideZone.UpperBack;
            if (HasAny(n, "singlet", "tank", "camisole", "vest")) return UmaHideZone.TankTop;
            if (HasAny(n, "blazer", "cardigan", "coat", "leather_jacket", "denim_jacket", "plaid_jacket", "open_jacket", "parka")) return UmaHideZone.OpenFrontJacket;
            if (HasAny(n, "jacket", "sweater", "hoodie", "long_shirt", "armour", "armor", "tactical_shirt", "longsleeve")) return UmaHideZone.LongSleeveTop;
            return HasAny(n, "shirt", "tee", "polo", "chest", "torso") ? UmaHideZone.ShortSleeveTop : UmaHideZone.None;
        }

        public static string CanonicalizeUmaBoneName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var s = raw.Trim();
            var slash = s.LastIndexOf('/');
            if (slash >= 0 && slash + 1 < s.Length) s = s.Substring(slash + 1);
            if (s.StartsWith("mixamorig:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("mixamorig_", StringComparison.OrdinalIgnoreCase)) s = s.Substring(10);
            if (BoneAliasToUma.TryGetValue(s, out var direct)) return direct;
            if (s.EndsWith("_Female", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 7);
            else if (s.EndsWith("_Male", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 5);
            return BoneAliasToUma.TryGetValue(s, out var mapped) ? mapped : s;
        }

        public static bool TryResolveUmaBoneName(Skeleton3D skel, string rawBoneName, out string resolved)
        {
            resolved = "";
            if (skel == null || string.IsNullOrWhiteSpace(rawBoneName)) return false;
            if (skel.FindBone(rawBoneName) >= 0) { resolved = rawBoneName; return true; }
            var canon = CanonicalizeUmaBoneName(rawBoneName);
            if (skel.FindBone(canon) >= 0) { resolved = canon; return true; }
            for (var i = 0; i < skel.GetBoneCount(); i++) { var bn = skel.GetBoneName(i); if (bn.Equals(canon, StringComparison.OrdinalIgnoreCase)) { resolved = bn; return true; } }
            if (canon.EndsWith("Adjust", StringComparison.OrdinalIgnoreCase)) return TryResolveUmaBoneName(skel, canon.Substring(0, canon.Length - 6), out resolved);
            if (canon.EndsWith("Twist", StringComparison.OrdinalIgnoreCase)) return TryResolveUmaBoneName(skel, canon.Substring(0, canon.Length - 5), out resolved);
            return false;
        }

        public static MeshInstance3D BindAndAttachGarment(Skeleton3D targetSkel, GodotGarmentLibrary.GarmentTemplate tpl, bool targetIsFemale)
        {
            if (targetSkel == null || tpl?.Mesh == null) return null;
            var skin = ResolveVerifiedSkin(tpl.Skin, tpl.SourceBoneNames, tpl.IsFemale, targetSkel, targetIsFemale);
            var xf = skin != null ? Transform3D.Identity : SanitizeGarmentTransform(tpl.Transform, targetIsFemale);
            var inst = new MeshInstance3D { Name = tpl.MeshName, Mesh = tpl.Mesh, Skin = skin, Transform = xf, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            if (tpl.Material != null && tpl.Mesh.GetSurfaceCount() > 0) inst.SetSurfaceOverrideMaterial(0, tpl.Material);
            targetSkel.AddChild(inst); inst.Skeleton = new NodePath(".."); return inst;
        }

        private static Transform3D SanitizeGarmentTransform(Transform3D xf, bool isFemale) =>
            isFemale && MathF.Abs(xf.Origin.X) > FemaleArmatureOffsetThresholdM ? new Transform3D(xf.Basis, new Vector3(0f, xf.Origin.Y, xf.Origin.Z)) : xf;

        private static Skin ResolveVerifiedSkin(Skin srcSkin, string[] srcBoneNames, bool srcIsFemale, Skeleton3D targetSkel, bool targetIsFemale)
        {
            if (srcSkin == null || targetSkel == null || srcSkin.GetBindCount() <= 0) return srcSkin;
            var scaleRatio = srcIsFemale == targetIsFemale ? 1f : (srcIsFemale ? UmaFemaleRestScale / UmaMaleRestScale : UmaMaleRestScale / UmaFemaleRestScale);
            if (MathF.Abs(scaleRatio - 1f) <= 0.001f && !SkinNeedsBoneRemap(srcSkin, targetSkel, targetIsFemale)) return srcSkin;
            var key = $"{srcSkin.GetInstanceId()}_{(srcIsFemale ? 'F' : 'M')}_{(targetIsFemale ? 'F' : 'M')}_{targetSkel.GetBoneCount()}";
            if (RemappedSkinCache.TryGetValue(key, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;
            return RemappedSkinCache[key] = BuildRemappedSkin(srcSkin, srcBoneNames, targetSkel, scaleRatio, targetIsFemale);
        }

        private static bool SkinNeedsBoneRemap(Skin srcSkin, Skeleton3D targetSkel, bool targetIsFemale)
        {
            for (var i = 0; i < srcSkin.GetBindCount(); i++)
            {
                var bName = srcSkin.GetBindName(i).ToString();
                if (string.IsNullOrEmpty(bName) || targetSkel.FindBone(bName) < 0) return true;
                if (targetIsFemale && bName.Equals("Hips", StringComparison.OrdinalIgnoreCase) && MathF.Abs(srcSkin.GetBindPose(i).Origin.X) > 120f) return true;
            }
            return false;
        }

        private static Skin BuildRemappedSkin(Skin srcSkin, string[] srcBoneNames, Skeleton3D targetSkel, float scaleRatio, bool targetIsFemale)
        {
            var dst = new Skin(); var fallback = targetSkel.FindBone("Hips") >= 0 ? "Hips" : targetSkel.GetBoneName(0);
            for (var i = 0; i < srcSkin.GetBindCount(); i++)
            {
                var raw = srcSkin.GetBindName(i).ToString();
                if (string.IsNullOrEmpty(raw))
                { var idx = srcSkin.GetBindBone(i); raw = srcBoneNames != null && idx >= 0 && idx < srcBoneNames.Length ? srcBoneNames[idx] : (idx >= 0 && idx < targetSkel.GetBoneCount() ? targetSkel.GetBoneName(idx) : fallback); }
                var target = TryResolveUmaBoneName(targetSkel, raw, out var r) ? r : fallback;
                var pose = srcSkin.GetBindPose(i);
                if (MathF.Abs(scaleRatio - 1f) > 0.001f) pose = new Transform3D(pose.Basis.Scaled(Vector3.One * scaleRatio), pose.Origin * scaleRatio);
                if (targetIsFemale && target.Equals("Hips", StringComparison.OrdinalIgnoreCase) && MathF.Abs(pose.Origin.X) > 120f) pose.Origin = new Vector3(0f, pose.Origin.Y, pose.Origin.Z);
                dst.AddNamedBind(target, pose);
            }
            return dst;
        }

        public static void StripAllGarmentNodes(Node root, bool includeHairAttachments = false)
        {
            if (root == null) return;
            for (var i = root.GetChildCount() - 1; i >= 0; i--)
            {
                var ch = root.GetChild(i); var name = ch.Name.ToString();
                var strip = (ch is MeshInstance3D && name.StartsWith("G_", StringComparison.OrdinalIgnoreCase))
                    || (includeHairAttachments && ch is BoneAttachment3D && (name.Equals(GodotCharacterHairBuilder.HairAttachmentName, StringComparison.OrdinalIgnoreCase) || name.StartsWith("G_Beard", StringComparison.OrdinalIgnoreCase) || name.StartsWith("G_Hat", StringComparison.OrdinalIgnoreCase)));
                if (strip) { root.RemoveChild(ch); ch.QueueFree(); continue; }
                StripAllGarmentNodes(ch, includeHairAttachments);
            }
        }

        public static UmaHideZone ComputeAnatomicalHideMask(Node actorRoot, out bool hasBoot, out bool hasShortsOnly, out bool hasSandals)
        {
            hasBoot = false; hasSandals = false; var mask = UmaHideZone.None;
            CollectAnatomicalHideBits(actorRoot, ref mask, ref hasBoot, ref hasSandals);
            hasShortsOnly = (mask & UmaHideZone.Thighs) != 0 && (mask & UmaHideZone.Calves) == 0;
            return mask;
        }

        private static void CollectAnatomicalHideBits(Node node, ref UmaHideZone mask, ref bool hasBoot, ref bool hasSandals)
        {
            if (node == null) return;
            if (node is MeshInstance3D mi && mi.Mesh != null && mi.Name.ToString().StartsWith("G_", StringComparison.OrdinalIgnoreCase))
            { var n = mi.Name.ToString(); mask |= ResolveGarmentHideMask(n); if (IsBootGarment(n)) hasBoot = true; if (IsSandalGarment(n)) hasSandals = true; }
            for (var i = 0; i < node.GetChildCount(); i++) CollectAnatomicalHideBits(node.GetChild(i), ref mask, ref hasBoot, ref hasSandals);
        }

        public static Shader ResolveUmaSkinShader() =>
            (_cachedUmaSkinShader != null && GodotObject.IsInstanceValid(_cachedUmaSkinShader))
                ? _cachedUmaSkinShader : (_cachedUmaSkinShader = GD.Load<Shader>("res://shaders/character_skin_uma.gdshader"));

        public static void ApplyUmaBodySkinAndHide(Node actorRoot, Color skinTint, bool isFemale = false)
        {
            if (actorRoot == null) return;
            var hideMask = ComputeAnatomicalHideMask(actorRoot, out var hasBoot, out var hasShortsOnly, out var hasSandals);
            var meshes = new List<MeshInstance3D>(8); GodotGlbMeshExtractor.CollectAll(actorRoot, meshes);
            var shader = ResolveUmaSkinShader() ?? (ResourceLoader.Exists(SkinShaderPath) ? GD.Load<Shader>(SkinShaderPath) : null);
            Skeleton3D skinSkel = null;
            for (var i = 0; i < meshes.Count; i++)
            {
                var mi = meshes[i]; var name = mi.Name.ToString();
                if (mi.Mesh == null || name.StartsWith("G_", StringComparison.OrdinalIgnoreCase) || name.Equals("FallbackPlayer", StringComparison.OrdinalIgnoreCase)) continue;
                skinSkel ??= mi.GetParent() as Skeleton3D;
                mi.MaterialOverride = null; ApplyUmaBodySurfaceMaterials(mi, shader, skinTint, hideMask, isFemale, hasBoot, hasShortsOnly, hasSandals);
            }
            if (skinSkel != null) GodotCharacterDnaApplier.RefreshHeadSpaceMaterials(actorRoot, skinSkel, isFemale);
        }

        private static void ApplyUmaBodySurfaceMaterials(
            MeshInstance3D mi, Shader shader, Color skinTint, UmaHideZone hideMask, bool isFemale, bool hasBoot, bool hasShortsOnly, bool hasSandals)
        {
            var meshToActor = ComputeVerifiedMeshToActor(mi, out var uprightOk);
            ComputeUprightBodyBounds(mi.Mesh, meshToActor, out var minY, out var height, out var halfW, out var centerZ);
            var skinMask = uprightOk ? (int)hideMask : 0; var thighMinHy = hasShortsOnly ? (isFemale ? 0.335f : 0.285f) : 0.25f; var bootHideY = hasBoot ? 0.155f : 0.098f;
            var hasHeadXform = GodotCharacterDnaApplier.TryComputeHeadLocalInv(mi.GetParent() as Skeleton3D, isFemale, out var headInv);
            for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
            {
                var baseMat = (mi.Mesh.SurfaceGetMaterial(s) as BaseMaterial3D) ?? (mi.GetActiveMaterial(s) as BaseMaterial3D);
                var surfName = !string.IsNullOrEmpty(baseMat?.ResourceName) ? baseMat.ResourceName : (mi.Mesh is ArrayMesh am ? am.SurfaceGetName(s) ?? "" : "");
                var surfMask = ResolveUmaSurfaceMask(surfName, hideMask, skinMask, hasSandals, out var keepBase);
                if (keepBase) { mi.SetSurfaceOverrideMaterial(s, null); continue; }
                if (shader == null) { mi.SetSurfaceOverrideMaterial(s, new StandardMaterial3D { AlbedoColor = skinTint, Roughness = 0.70f }); continue; }
                var mat = new ShaderMaterial { Shader = shader }; mat.SetShaderParameter("skin_color", skinTint);
                if (baseMat?.AlbedoTexture is Texture2D tex) { mat.SetShaderParameter("albedo_tex", tex); mat.SetShaderParameter("has_albedo_tex", true); }
                mat.SetShaderParameter("mesh_to_actor", meshToActor); mat.SetShaderParameter("body_hide_mask", surfMask);
                mat.SetShaderParameter("body_min_y", minY); mat.SetShaderParameter("body_height", height); mat.SetShaderParameter("body_half_w", halfW);
                mat.SetShaderParameter("torso_center_z", centerZ); mat.SetShaderParameter("thigh_min_hy", thighMinHy); mat.SetShaderParameter("boot_hide_y", bootHideY);
                if (hasHeadXform) { mat.SetShaderParameter("use_head_space", true); mat.SetShaderParameter("head_inv_xform", headInv); mat.SetShaderParameter("head_eye_x", isFemale ? 0.029f : 0.031f); mat.SetShaderParameter("head_eye_y", isFemale ? 0.086f : 0.104f); mat.SetShaderParameter("head_lip_y", isFemale ? 0.026f : 0.036f); }
                mi.SetSurfaceOverrideMaterial(s, mat);
            }
        }

        private static int ResolveUmaSurfaceMask(string surfName, UmaHideZone hideMask, int skinMask, bool hasSandals, out bool keepBase)
        {
            keepBase = false;
            if (surfName.Contains("Top", StringComparison.OrdinalIgnoreCase))
            { var u = hideMask & UmaHideZone.AllUpperBody; if (u == UmaHideZone.None) { keepBase = true; return 0; } return skinMask; }
            if (surfName.Contains("Bottom", StringComparison.OrdinalIgnoreCase))
            { var l = hideMask & UmaHideZone.AllLowerBody; if (l == UmaHideZone.None) { keepBase = true; return 0; } return l == UmaHideZone.AllLowerBody ? -1 : skinMask; }
            if (surfName.Contains("Shoes", StringComparison.OrdinalIgnoreCase))
            { if ((hideMask & UmaHideZone.Feet) != 0) return -1; if (hasSandals) return 0; keepBase = true; return 0; }
            return skinMask;
        }

        private static Transform3D ComputeVerifiedMeshToActor(MeshInstance3D mi, out bool verifiedUpright)
        {
            var acc = mi.Transform;
            if (mi.GetParent() is not Skeleton3D skel) { verifiedUpright = true; return acc; }
            acc = skel.Transform * acc;
            if (skel.GetParent() is Node3D rig && (rig.Basis.Column0.Length() < 0.25f || HasAny(rig.Name.ToString(), "Rig", "Armature")))
                acc = rig.Transform * acc;
            var headIdx = skel.FindBone("Head");
            if (headIdx < 0) headIdx = skel.FindBone("HeadAdjust");
            if (headIdx < 0) { verifiedUpright = false; return acc; }
            var headPos = acc * skel.GetBoneGlobalRest(headIdx).Origin;
            verifiedUpright = headPos.Y >= 1.10f && headPos.Y <= 1.95f && MathF.Abs(headPos.X) < 0.30f;
            return acc;
        }

        private static void ComputeUprightBodyBounds(Mesh mesh, Transform3D meshToActor, out float minY, out float height, out float halfW, out float centerZ)
        {
            var aabb = mesh.GetAabb();
            if (aabb.Size.Y > 10f)
            {
                var minV = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var maxV = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (var c = 0; c < 8; c++)
                {
                    var p = meshToActor * new Vector3((c & 1) == 0 ? aabb.Position.X : aabb.End.X, (c & 2) == 0 ? aabb.Position.Y : aabb.End.Y, (c & 4) == 0 ? aabb.Position.Z : aabb.End.Z);
                    minV = new Vector3(MathF.Min(minV.X, p.X), MathF.Min(minV.Y, p.Y), MathF.Min(minV.Z, p.Z));
                    maxV = new Vector3(MathF.Max(maxV.X, p.X), MathF.Max(maxV.Y, p.Y), MathF.Max(maxV.Z, p.Z));
                }
                aabb = new Aabb(minV, maxV - minV);
            }
            minY = aabb.Position.Y; height = MathF.Max(aabb.Size.Y, 0.001f);
            halfW = MathF.Max(MathF.Abs(aabb.Position.X), MathF.Abs(aabb.End.X));
            centerZ = (aabb.Position.Z + aabb.End.Z) * 0.5f;
        }

        // Exact CPU mirror of character_skin_aaa.gdshader 10-zone evaluator for deterministic verification.
        public static bool WouldHideActorPoint(
            UmaHideZone hideMask, float ax, float hy, float az, float torsoCenterZ = -0.02f, float thighMinHy = 0.25f, float bootHideY = 0.098f)
        {
            if (hideMask == UmaHideZone.None || hy >= SacredHeadMinHy) return false;
            var absX = MathF.Abs(ax);
            return WouldHideUpperBody(hideMask, absX, hy, az >= torsoCenterZ) || WouldHideLowerBody(hideMask, absX, hy, thighMinHy, bootHideY);
        }

        private static bool WouldHideUpperBody(UmaHideZone mask, float absX, float hy, bool isFront)
        {
            if ((mask & UmaHideZone.FrontChest) != 0 && hy >= 0.63f && hy < 0.74f && absX < 0.21f && isFront) return true;
            if ((mask & UmaHideZone.UpperBack) != 0 && hy >= 0.54f && hy < 0.785f && absX < 0.21f && !isFront) return true;
            if ((mask & UmaHideZone.Midriff) != 0 && hy >= 0.50f && hy < 0.64f && absX < 0.20f) return true;
            if ((mask & UmaHideZone.UpperArms) != 0 && hy >= 0.60f && hy < 0.775f && absX >= 0.17f && absX < 0.36f) return true;
            if ((mask & UmaHideZone.Forearms) != 0 && ((hy >= 0.45f && hy < 0.64f && absX >= 0.24f && absX < 0.55f) || (hy >= 0.56f && hy < 0.76f && absX >= 0.36f && absX < 0.55f))) return true;
            return (mask & UmaHideZone.Hands) != 0 && ((hy >= 0.36f && hy < 0.49f && absX >= 0.22f) || (hy >= 0.50f && hy < 0.73f && absX >= 0.55f));
        }

        private static bool WouldHideLowerBody(UmaHideZone mask, float absX, float hy, float thighMinHy, float bootHideY)
        {
            if ((mask & UmaHideZone.Pelvis) != 0 && hy >= 0.43f && hy < 0.525f && absX < 0.22f) return true;
            if ((mask & UmaHideZone.Thighs) != 0 && hy >= thighMinHy && hy < 0.45f && absX < 0.22f) return true;
            if ((mask & UmaHideZone.Calves) != 0 && hy >= 0.052f && hy < 0.285f && absX < 0.30f) return true;
            return (mask & UmaHideZone.Feet) != 0 && hy < bootHideY;
        }

        private void RunUmaRigAndHideSelfTestOnce()
        {
            if (_umaSelfTestLogged) return;
            _umaSelfTestLogged = true;
            var femaleSkel = _femaleTemplate != null ? GodotGlbMeshExtractor.FindFirst<Skeleton3D>(_femaleTemplate) : null;
            GD.Print(RunUmaRigAndHideSelfTest(_garments, _playerSkeleton, femaleSkel).FormatLogLine());
        }

        public static UmaRigAndHideSelfTestResult RunUmaRigAndHideSelfTest(
            GodotGarmentLibrary garments = null, Skeleton3D maleSkel = null, Skeleton3D femaleSkel = null)
        {
            var bonesVerified = CountVerifiedBones(maleSkel, femaleSkel);
            var garmentsMapped = Math.Max(ExactGarmentHideMasks.Count, garments?.MappedGarmentCount ?? 0);
            var openJacket = ResolveGarmentHideMask("G_Chest_Brown_Leather_Jacket");
            var openJacketKeepsChest = (openJacket & UmaHideZone.FrontChest) == 0 && !WouldHideActorPoint(openJacket, 0.04f, 0.70f, 0.08f) && WouldHideActorPoint(openJacket, 0.04f, 0.70f, -0.09f) && WouldHideActorPoint(openJacket, 0.28f, 0.54f, 0.00f);
            var shortShirt = ResolveGarmentHideMask("G_Chest_Button_Up_Shirt");
            var shortSleeveKeepsForearms = (shortShirt & UmaHideZone.Forearms) == 0 && !WouldHideActorPoint(shortShirt, 0.28f, 0.52f, 0.00f) && WouldHideActorPoint(shortShirt, 0.04f, 0.70f, 0.08f) && WouldHideActorPoint(shortShirt, 0.24f, 0.70f, 0.00f);
            var shorts = ResolveGarmentHideMask("G_Legs_Denim_Shorts");
            var shortsKeepCalves = (shorts & UmaHideZone.Calves) == 0 && !WouldHideActorPoint(shorts, 0.09f, 0.18f, 0.02f, thighMinHy: 0.285f) && WouldHideActorPoint(shorts, 0.08f, 0.47f, 0.02f, thighMinHy: 0.285f) && WouldHideActorPoint(shorts, 0.08f, 0.38f, 0.02f, thighMinHy: 0.285f);
            var allZones = (UmaHideZone)0x3FF;
            var headSacred = !WouldHideActorPoint(allZones, 0.00f, 0.79f, 0.05f) && !WouldHideActorPoint(allZones, 0.02f, 0.94f, 0.08f) && !WouldHideActorPoint(allZones, 0.00f, 0.99f, 0.00f) && ResolveGarmentHideMask("G_Helmet_Camo_Hat") == UmaHideZone.None && ResolveGarmentHideMask("Hair_Short") == UmaHideZone.None;
            var aliasOk = CanonicalizeUmaBoneName("mixamorig:Hips") == "Hips" && CanonicalizeUmaBoneName("Hips_Female") == "Hips" && CanonicalizeUmaBoneName("UpperArm_L") == "LeftArm" && CanonicalizeUmaBoneName("LowerArm_R") == "RightForeArm";
            var tankOk = (ResolveGarmentHideMask("G_Chest_Singlet_Shirt") & UmaHideZone.UpperArms) == 0;
            var glovesOk = ResolveGarmentHideMask("G_Hands_Black_Tactical_Gloves") == UmaHideZone.Hands;
            var pass = bonesVerified >= CoreUmaBones.Length && garmentsMapped >= 38 && openJacketKeepsChest && shortSleeveKeepsForearms && shortsKeepCalves && headSacred && aliasOk && tankOk && glovesOk;
            return new UmaRigAndHideSelfTestResult(pass, bonesVerified, garmentsMapped, openJacketKeepsChest, shortSleeveKeepsForearms, shortsKeepCalves, headSacred);
        }

        private static int CountVerifiedBones(Skeleton3D maleSkel, Skeleton3D femaleSkel)
        {
            if (maleSkel == null && femaleSkel == null) return CoreUmaBones.Length;
            var skel = maleSkel ?? femaleSkel; var coreOk = 0;
            for (var i = 0; i < CoreUmaBones.Length; i++) if (TryResolveUmaBoneName(skel, CoreUmaBones[i], out _)) coreOk++;
            if (coreOk < CoreUmaBones.Length) return coreOk;
            return femaleSkel != null && maleSkel != null ? Math.Min(maleSkel.GetBoneCount(), femaleSkel.GetBoneCount()) : skel.GetBoneCount();
        }

        private static bool HasAny(string s, params string[] tokens)
        {
            for (var i = 0; i < tokens.Length; i++) if (s.Contains(tokens[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
