// GodotLiveCharacterStudio.cs — Real 3D UMA SubViewport studio headshots (#04 A3, #07, #08 A1)
// and interactive full-body F2 Equipment Paperdoll (#09 A1) that visibly attaches/removes
// GodotGarmentLibrary outfits and GodotBoughtWeaponVisuals weapons per equipped slot.

using System;
using System.Collections.Generic;
using System.Text;
using Godot;

namespace Zombera.GodotSpike.AtlasUiParity
{
    public static class GodotLiveCharacterStudio
    {
        private static readonly Color[] SkinPalette =
            { new(0.94f, 0.81f, 0.71f), new(0.88f, 0.71f, 0.58f), new(0.78f, 0.57f, 0.42f), new(0.61f, 0.42f, 0.29f), new(0.41f, 0.27f, 0.19f) };
        private static readonly Color[] HairPalette =
            { new(0.12f, 0.10f, 0.09f), new(0.32f, 0.20f, 0.12f), new(0.68f, 0.56f, 0.34f), new(0.52f, 0.22f, 0.14f), new(0.56f, 0.58f, 0.62f) };
        private static readonly Color[] JacketPalette =
            { new(0.24f, 0.30f, 0.25f), new(0.20f, 0.22f, 0.26f), new(0.46f, 0.18f, 0.18f), new(0.32f, 0.26f, 0.20f) };
        private static readonly (string Key, string[] Tokens)[] BoughtWeaponRules =
        {
            ("glock", new[] { "glock", "pistol", "9mm" }), ("revolver", new[] { "revolver", "magnum" }),
            ("shotgun", new[] { "shotgun", "12g" }), ("uzi", new[] { "uzi", "smg" }),
            ("m14", new[] { "m14", "rifle", "carbine" }), ("lmg", new[] { "lmg" }),
            ("50_cal", new[] { "50", "sniper" }), ("crossbow", new[] { "crossbow", "bow" }),
            ("fire_axe", new[] { "fire_axe", "axe", "hatchet" }), ("katana", new[] { "katana", "sword" }),
            ("sledgehammer", new[] { "sledge", "hammer" }), ("fryingpan", new[] { "pan" }), ("pool_cue", new[] { "cue" })
        };

        private static GodotGarmentLibrary _sharedGarments;
        private static string _garmentsManifestLoaded = "";
        private static ZomberaAssetPaths _cachedPaths;

        public static bool IsHeadless =>
            string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        public static void ResetCache() { _sharedGarments = null; _garmentsManifestLoaded = ""; _cachedPaths = null; }

        public static ZomberaAssetPaths ResolvePaths(ZomberaAssetPaths paths, Node host = null)
        {
            if (paths != null && !string.IsNullOrEmpty(paths.PlayerGlbPath)) return paths;
            if (host is ZomberaMain main && main.AssetPaths != null) return main.AssetPaths;
            return _cachedPaths ??= ZomberaWorldLocator.Resolve();
        }

        public static GodotGarmentLibrary GetSharedGarments(ZomberaAssetPaths paths)
        {
            var resolved = ResolvePaths(paths);
            var mf = resolved?.GarmentsManifestPath ?? "";
            if (_sharedGarments != null && string.Equals(_garmentsManifestLoaded, mf, StringComparison.OrdinalIgnoreCase))
                return _sharedGarments;
            var lib = new GodotGarmentLibrary();
            lib.Initialize(resolved);
            _sharedGarments = lib;
            _garmentsManifestLoaded = mf;
            return lib;
        }

        public static Color ResolveSkinColor(GodotSurvivorDraft d) =>
            SkinPalette[Math.Abs(d?.SkinTintIdx ?? 1) % SkinPalette.Length].Darkened(0.16f);

        public static Color ResolveHairColor(GodotSurvivorDraft d) =>
            GodotCharacterCreatorBridge.ParseHexOrDefault(d?.HairColorHex, HairPalette[Math.Abs(d?.HairTintIdx ?? 0) % HairPalette.Length]);

        public static Color ResolveJacketColor(GodotSurvivorDraft d) =>
            GodotCharacterCreatorBridge.ParseHexOrDefault(d?.JacketColorHex, JacketPalette[Math.Abs(d?.JacketIdx ?? 0) % JacketPalette.Length]);

        public static string ComputeDraftKey(GodotSurvivorDraft d, int slotIdx)
        {
            if (d == null) return $"slot{slotIdx}_default";
            var h = d.BodyDna != null && d.BodyDna.Length > 0 ? (int)(d.BodyDna[0] * 50f) : 25;
            var b = d.BodyDna != null && d.BodyDna.Length > 1 ? (int)(d.BodyDna[1] * 50f) : 25;
            return $"s{slotIdx}_{(d.IsFemale ? 'F' : 'M')}_{d.SkinTintIdx}_{d.HairTintIdx}_{d.HairColorHex}_{d.JacketIdx}_{d.JacketColorHex}_{d.PantsIdx}_{h}_{b}_{d.Name}";
        }

        public static GodotSurvivorDraft SynthesizeDraftFromHash(string unitId, int appearanceHash)
        {
            var h = Math.Abs(appearanceHash);
            return new GodotSurvivorDraft
            {
                Name = string.IsNullOrWhiteSpace(unitId) ? "Survivor" : unitId,
                IsFemale = (h & 1) == 1, SkinTintIdx = (h / 2) % SkinPalette.Length,
                HairTintIdx = (h / 10) % HairPalette.Length, JacketIdx = (h / 50) % JacketPalette.Length,
                PantsIdx = (h / 200) % GodotCharacterCreatorBridge.PantsPresetMeshes.Length
            };
        }

        /// <summary>Creates a live 3D UMA studio headshot widget (never black; freezes after 4 frames for 0ms GPU cost).</summary>
        public static GodotLiveHeadshotWidget CreateLiveHeadshotControl(
            GodotSurvivorDraft draft, ZomberaAssetPaths paths = null, int sizePx = 128)
        {
            var widget = new GodotLiveHeadshotWidget();
            widget.Configure(draft, paths, sizePx);
            return widget;
        }

        public static SubViewport CreateHeadshotSubViewport(
            GodotSurvivorDraft draft, ZomberaAssetPaths paths, int sizePx, Action<ImageTexture> onSnapshotReady = null)
        {
            var sz = Math.Clamp(sizePx, 48, 512);
            var vp = new SubViewport
            {
                Name = "LiveHeadshotVp", Size = new Vector2I(sz, sz), OwnWorld3D = true,
                TransparentBg = false, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.Always
            };
            var root = new Node3D { Name = "HeadshotRigRoot" }; vp.AddChild(root);
            AddStudioLighting(root, new Color(0.055f, 0.058f, 0.075f));

            var actorHost = new Node3D { Name = "ActorHost" }; root.AddChild(actorHost);
            var cam = new Camera3D { Name = "HeadshotCamera", Fov = 32f, Current = true }; root.AddChild(cam);
            var headY = PopulateHeadshotActor(actorHost, draft ?? new GodotSurvivorDraft(), ResolvePaths(paths));
            FrameHeadshotCamera(cam, headY);

            var gov = new HeadshotRenderGovernor { Name = "HeadshotGov" };
            gov.Bind(vp, onSnapshotReady); vp.AddChild(gov);
            return vp;
        }

        public static bool IsImageNonBlack(Image img)
        {
            if (img == null || img.IsEmpty()) return false;
            int w = img.GetWidth(), h = img.GetHeight(), lit = 0;
            if (w <= 0 || h <= 0) return false;
            var peak = 0f;
            for (var gy = 1; gy <= 8; gy++)
            for (var gx = 1; gx <= 8; gx++)
            {
                var c = img.GetPixel((gx * w) / 9, (gy * h) / 9);
                var lum = c.R * 0.299f + c.G * 0.587f + c.B * 0.114f;
                if (lum > peak) peak = lum;
                if (lum > 0.035f) lit++;
            }
            return peak > 0.05f && lit >= 4;
        }

        internal static void FrameHeadshotCamera(Camera3D cam, float headY)
        {
            var eye = new Vector3(0.08f, headY - 0.02f, 0.64f);
            cam.Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, headY - 0.05f, 0f) - eye).Normalized(), Vector3.Up), eye);
        }

        internal static void AddStudioLighting(Node3D root, Color bgColor)
        {
            root.AddChild(new WorldEnvironment { Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = bgColor,
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.36f, 0.38f, 0.44f),
                AmbientLightEnergy = 0.36f, TonemapMode = Godot.Environment.ToneMapper.Aces
            }});
            AddDirLight(root, new(1.0f, 0.94f, 0.86f), 1.05f, new(-0.66f, -0.42f, -0.62f));
            AddDirLight(root, new(0.68f, 0.78f, 0.96f), 0.38f, new(0.74f, -0.18f, -0.64f));
            AddDirLight(root, new(0.92f, 0.24f, 0.28f), 0.92f, new(0.66f, 0.16f, 0.73f));
        }

        private static void AddDirLight(Node3D root, Color col, float energy, Vector3 dir) =>
            root.AddChild(new DirectionalLight3D { LightColor = col, LightEnergy = energy, ShadowEnabled = false,
                Transform = new Transform3D(Basis.LookingAt(dir.Normalized(), Vector3.Up), Vector3.Zero) });

        internal static float PopulateHeadshotActor(Node3D host, GodotSurvivorDraft draft, ZomberaAssetPaths paths)
        {
            var isFemale = draft.IsFemale;
            var glb = isFemale ? paths?.FemaleGlbPath : paths?.PlayerGlbPath;
            var actor = !string.IsNullOrEmpty(glb) ? GodotGlbMeshExtractor.LoadScene(glb) : null;
            if (actor == null) { BuildFallbackSculptedBust(host, draft); return 1.59f; }

            host.AddChild(actor);
            PlayIdleIfAvailable(actor);
            var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(actor);
            if (skel != null)
            {
                var garments = GetSharedGarments(paths);
                var attached = new List<MeshInstance3D>(4);
                garments.AttachOutfit(skel, isFemale, new[] { GodotCharacterCreatorBridge.ResolveChestMesh(draft.JacketIdx) }, attached);
                GodotCharacterHairBuilder.EnsureUndershirtAttached(skel, garments, isFemale, attached);
                TintNonUndershirtGarments(attached, ResolveJacketColor(draft));
                GodotCharacterHairBuilder.AttachHairToSkeleton(skel, isFemale, ResolveHairColor(draft), out _);
            }
            ApplySkinTone(actor, ResolveSkinColor(draft), isFemale);
            SyncHeadSpaceOnSkinMaterials(actor, skel, isFemale);
            return GodotCharacterHairBuilder.TryComputeHeadRestTransform(actor, out var headXf)
                ? headXf.Origin.Y + 0.06f : (isFemale ? 1.54f : 1.62f);
        }

        private static void BuildFallbackSculptedBust(Node3D host, GodotSurvivorDraft d)
        {
            var skin = Mat(ResolveSkinColor(d), 0.68f); var hair = Mat(ResolveHairColor(d), 0.56f); var coat = Mat(ResolveJacketColor(d), 0.76f);
            AddPart(host, new SphereMesh { Radius = 0.112f, Height = 0.245f }, skin, new(0f, 1.59f, 0f));
            AddPart(host, new SphereMesh { Radius = 0.124f, Height = 0.172f }, hair, new(0f, 1.665f, -0.010f));
            AddPart(host, new CylinderMesh { TopRadius = 0.046f, BottomRadius = 0.056f, Height = 0.11f }, skin, new(0f, 1.45f, 0f));
            AddPart(host, new CapsuleMesh { Radius = 0.165f, Height = 0.44f }, coat, new(0f, 1.28f, -0.01f), new(0f, 0f, 90f));
        }

        internal static void ApplySkinTone(Node node, Color skin, bool isFemale = false) =>
            GodotCharacterRigPool.ApplyUmaBodySkinAndHide(node, skin, isFemale);

        internal static void SyncHeadSpaceOnSkinMaterials(Node actorRoot, Skeleton3D skel, bool isFemale)
        {
            if (actorRoot == null || skel == null) return;
            var headIdx = skel.FindBone("Head"); if (headIdx < 0) headIdx = skel.FindBone("HeadAdjust");
            if (headIdx < 0) return;
            var sc = isFemale ? GodotCharacterRigPool.UmaFemaleRestScale : GodotCharacterRigPool.UmaMaleRestScale;
            var headInv = Transform3D.Identity.Scaled(Vector3.One * sc) * skel.GetBoneGlobalPose(headIdx).AffineInverse();
            SetHeadSpaceRecursive(actorRoot, headInv, isFemale ? 0.029f : 0.031f, isFemale ? 0.086f : 0.104f, isFemale ? 0.026f : 0.036f);
        }

        private static void SetHeadSpaceRecursive(Node node, in Transform3D headInv, float eyeX, float eyeY, float lipY)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null && !mi.Name.ToString().StartsWith("G_", StringComparison.OrdinalIgnoreCase))
                for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                    if (mi.GetSurfaceOverrideMaterial(s) is ShaderMaterial sm)
                    { sm.SetShaderParameter("use_head_space", true); sm.SetShaderParameter("head_inv_xform", headInv); sm.SetShaderParameter("head_eye_x", eyeX); sm.SetShaderParameter("head_eye_y", eyeY); sm.SetShaderParameter("head_lip_y", lipY); }
            for (var i = 0; i < node.GetChildCount(); i++) SetHeadSpaceRecursive(node.GetChild(i), in headInv, eyeX, eyeY, lipY);
        }

        internal static void TintNonUndershirtGarments(List<MeshInstance3D> attached, Color tint)
        {
            var blended = Colors.White.Lerp(tint, 0.44f);
            for (var i = 0; i < attached.Count; i++)
            {
                var mi = attached[i];
                if (mi?.Mesh == null || GodotCharacterHairBuilder.IsUndershirtMesh(mi)) continue;
                if (!mi.Name.ToString().StartsWith("G_Chest", StringComparison.OrdinalIgnoreCase)) continue;
                for (var s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                    if (mi.GetActiveMaterial(s) is StandardMaterial3D sm)
                    { var clone = (StandardMaterial3D)sm.Duplicate(); clone.AlbedoColor = blended; mi.SetSurfaceOverrideMaterial(s, clone); }
            }
        }

        internal static void PlayIdleIfAvailable(Node root)
        {
            if (root is AnimationPlayer ap)
            {
                foreach (var n in ap.GetAnimationList())
                    if (n.Contains("idle", StringComparison.OrdinalIgnoreCase) && !n.Contains("crouch", StringComparison.OrdinalIgnoreCase)
                        && !n.Contains("prone", StringComparison.OrdinalIgnoreCase) && !n.Contains("sit", StringComparison.OrdinalIgnoreCase))
                    { ap.Play(n); ap.Advance(0.0); return; }
                return;
            }
            for (var i = 0; i < root.GetChildCount(); i++) PlayIdleIfAvailable(root.GetChild(i));
        }

        internal static bool IsSlotEquipped(IReadOnlyDictionary<string, string> slots, string key, out string item)
        {
            item = "";
            if (slots == null) return false;
            foreach (var kv in slots)
            {
                if (!kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                var v = kv.Value?.Trim() ?? "";
                if (string.IsNullOrEmpty(v) || v.Equals("Empty", StringComparison.OrdinalIgnoreCase)
                    || v.Equals("None", StringComparison.OrdinalIgnoreCase) || v == "-" || v == "—") return false;
                item = v; return true;
            }
            return false;
        }

        internal static string ResolveGarmentMesh(string slotKey, string itemName, GodotSurvivorDraft draft)
        {
            var n = (itemName ?? "").ToLowerInvariant();
            return slotKey.ToLowerInvariant() switch
            {
                "torso" => n.Contains("singlet") || n.Contains("tank") ? "G_Chest_Singlet_Shirt"
                    : n.Contains("vest") || n.Contains("armor") || n.Contains("armour") || n.Contains("swat") ? "G_Chest_Swat_Armour"
                    : n.Contains("hi_vis") || n.Contains("hivis") ? "G_Chest_Hi_Vis_Jacket"
                    : n.Contains("fur") ? "G_Chest_Fur_Rimmed_Jacket"
                    : n.Contains("denim") ? "G_Chest_Denim_Jacket" : n.Contains("flannel") || n.Contains("plaid") ? "G_Chest_Plaid_Jacket"
                    : n.Contains("long") ? "G_Chest_Long_shirt" : n.Contains("police") ? "G_Chest_Police_Shirt"
                    : n.Contains("white") ? "G_Chest_White_Shirt" : n.Contains("shirt") ? "G_Chest_Button_Up_Shirt"
                    : GodotCharacterCreatorBridge.ResolveChestMesh(draft?.JacketIdx ?? 0),
                "legs" => n.Contains("gym") && n.Contains("short") ? "G_Legs_Gym_Shorts"
                    : n.Contains("short") ? "G_Legs_Denim_Shorts" : n.Contains("leather") ? "G_Legs_Leather_Pants"
                    : n.Contains("hi_vis") || n.Contains("hivis") ? "G_Legs_Hi_Vis_Pants" : n.Contains("suit") ? "G_Legs_Suit_Pants"
                    : n.Contains("police") ? "G_Legs_Police_Pants" : n.Contains("swat") || n.Contains("tactical") ? "G_Legs_Swat_Pants"
                    : n.Contains("camo") || n.Contains("cargo") ? "G_Legs_Camo_Pants" : GodotCharacterCreatorBridge.ResolvePantsMesh(draft?.PantsIdx ?? 0),
                "feet" => n.Contains("cowboy") ? "G_Feet_Brown_Cowboy_Boots"
                    : n.Contains("camo") && n.Contains("boot") ? "G_Feet_Camo_boots" : n.Contains("boot") ? "G_Feet_Swat_Boots"
                    : n.Contains("dress") ? "G_Feet_Black_Dress_Shoes" : n.Contains("jog") || n.Contains("sneak") ? "G_Feet_Red_Joggers"
                    : "G_Feet_Black_Canvas_Shoes",
                "hands" => n.Contains("boxing") ? "G_Hands_Boxing_Gloves" : n.Contains("rubber") ? "G_Hands_Rubber_Gloves"
                    : n.Contains("swat") ? "G_Hands_Swat_Gloves" : n.Contains("leather") ? "G_Hands_Brown_Leather_Gloves"
                    : n.Contains("fire") ? "G_Hands_Fire_Mans_Gloves" : n.Contains("surg") || n.Contains("med") ? "G_Hands_Surgical_Gloves"
                    : "G_Hands_Black_Tactical_Gloves",
                "head" => n.Contains("fire") ? "G_Helmet_Fire_Man_Helmet" : n.Contains("police") ? "G_Helmet_Police_Hat"
                    : n.Contains("cap") || n.Contains("hat") || n.Contains("camo") ? "G_Helmet_Camo_Hat" : "G_Helmet_Swat_Helmet",
                "back" => "G_Cape_Backpack",
                _ => null
            };
        }

        internal static string ResolveBoughtWeaponKey(string itemName)
        {
            var n = (itemName ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            for (var i = 0; i < BoughtWeaponRules.Length; i++)
                for (var j = 0; j < BoughtWeaponRules[i].Tokens.Length; j++)
                    if (n.Contains(BoughtWeaponRules[i].Tokens[j], StringComparison.Ordinal)) return BoughtWeaponRules[i].Key;
            return "";
        }

        internal static Node3D AttachWeaponToRig(
            ZomberaAssetPaths paths, Skeleton3D skel, Node3D actorRoot, string itemName, bool holsterOnHip)
        {
            if (actorRoot == null || string.IsNullOrWhiteSpace(itemName)) return null;
            Node3D anchor = actorRoot;
            if (skel != null)
            {
                var bone = holsterOnHip ? (skel.FindBone("Hips") >= 0 ? "Hips" : "Spine") : (skel.FindBone("RightHand") >= 0 ? "RightHand" : "RightForeArm");
                if (skel.FindBone(bone) >= 0) { var ba = new BoneAttachment3D { Name = holsterOnHip ? "G_SidearmAttach" : "G_PrimaryAttach", BoneName = bone }; skel.AddChild(ba); anchor = ba; }
            }
            var holder = new Node3D
            {
                Name = holsterOnHip ? "PaperdollSidearm" : "PaperdollPrimary",
                Position = holsterOnHip ? new Vector3(0.16f, -0.02f, 0.04f) : new Vector3(0.03f, 0.02f, 0.04f),
                RotationDegrees = holsterOnHip ? new Vector3(75f, 10f, 0f) : new Vector3(12f, 90f, -18f)
            };
            anchor.AddChild(holder);
            var boughtKey = ResolveBoughtWeaponKey(itemName);
            if (!string.IsNullOrEmpty(boughtKey) && GodotBoughtWeaponVisuals.TryAttachWeaponNode(paths, holder, boughtKey, out _, false))
                return anchor == actorRoot ? holder : anchor;
            holder.AddChild(BuildSculptedFallbackWeapon(itemName));
            return anchor == actorRoot ? holder : anchor;
        }

        private static Node3D BuildSculptedFallbackWeapon(string itemName)
        {
            var n = (itemName ?? "").ToLowerInvariant();
            var root = new Node3D { Name = "SculptedWeapon" };
            var steel = Mat(new(0.68f, 0.71f, 0.75f), 0.28f, 0.82f); var wood = Mat(new(0.48f, 0.30f, 0.16f), 0.72f); var dark = Mat(new(0.14f, 0.15f, 0.18f), 0.42f, 0.55f);
            if (n.Contains("bat") || n.Contains("club"))
            { AddPart(root, new CylinderMesh { TopRadius = 0.036f, BottomRadius = 0.017f, Height = 0.78f }, wood, new(0f, 0.36f, 0f)); for (var i = 0; i < 4; i++) AddPart(root, new BoxMesh { Size = new(0.11f, 0.012f, 0.012f) }, steel, new(0f, 0.50f + i * 0.06f, 0f), new(0f, i * 45f, 0f)); }
            else if (n.Contains("spear") || n.Contains("lance"))
            { AddPart(root, new CylinderMesh { TopRadius = 0.016f, BottomRadius = 0.016f, Height = 1.45f }, wood, new(0f, 0.55f, 0f)); AddPart(root, new CylinderMesh { TopRadius = 0.002f, BottomRadius = 0.032f, Height = 0.24f }, steel, new(0f, 1.38f, 0f)); AddPart(root, new CylinderMesh { TopRadius = 0.022f, BottomRadius = 0.022f, Height = 0.06f }, Mat(new(0.76f, 0.14f, 0.16f), 0.50f), new(0f, 1.24f, 0f)); }
            else if (n.Contains("machete") || n.Contains("knife") || n.Contains("blade"))
            { AddPart(root, new BoxMesh { Size = new(0.026f, 0.14f, 0.032f) }, dark, new(0f, 0.05f, 0f)); AddPart(root, new BoxMesh { Size = new(0.010f, 0.52f, 0.054f) }, steel, new(0f, 0.38f, 0.01f)); }
            else { AddPart(root, new BoxMesh { Size = new(0.034f, 0.10f, 0.045f) }, dark, new(0f, 0.03f, 0f), new(-14f, 0f, 0f)); AddPart(root, new BoxMesh { Size = new(0.032f, 0.044f, 0.22f) }, steel, new(0f, 0.10f, 0.07f)); }
            return root;
        }

        internal static StandardMaterial3D Mat(Color col, float rough, float metal = 0f) =>
            new() { AlbedoColor = col, Roughness = rough, Metallic = metal };

        internal static void AddPart(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null) =>
            parent.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos, RotationDegrees = rotDeg ?? Vector3.Zero });
    }

    /// <summary>Interactive full-body 3D Equipment Paperdoll for F2 Inventory (drag to rotate, visibly equips/unequips gear).</summary>
    public sealed partial class GodotEquipmentPaperdollWidget : SubViewportContainer
    {
        private readonly List<MeshInstance3D> _attachedGarments = new(8);
        private readonly List<Node3D> _attachedWeapons = new(2);
        private readonly StringBuilder _sigSb = new(160);
        private SubViewport _vp;
        private Node3D _pivot, _actorRoot;
        private Skeleton3D _skeleton;
        private bool _dragging, _loadedFemale, _studioBuilt;
        private float _orbitYaw = 0.24f, _breathPhase;
        private string _lastSig = "";

        public int AttachedGarmentCount => _attachedGarments.Count;
        public int AttachedWeaponCount => _attachedWeapons.Count;
        public bool LastTorsoEquipped { get; private set; }
        public string LastEquippedSignature => _lastSig;

        public GodotEquipmentPaperdollWidget()
        {
            Name = "GodotEquipmentPaperdollWidget"; Stretch = true; CustomMinimumSize = new Vector2(210, 260);
            MouseFilter = MouseFilterEnum.Stop; MouseDefaultCursorShape = CursorShape.Drag;
        }

        public override void _Process(double delta)
        {
            if (_pivot == null || !Visible) return;
            var dt = (float)delta;
            _breathPhase = (_breathPhase + dt * 1.8f) % Mathf.Tau;
            if (!_dragging) _orbitYaw = (_orbitYaw + dt * 0.16f) % Mathf.Tau;
            _pivot.Rotation = new Vector3(0f, _orbitYaw, 0f);
            if (_actorRoot != null)
            { _actorRoot.Position = new Vector3(0f, 0.07f + MathF.Sin(_breathPhase) * 0.006f, 0f); GodotLiveCharacterStudio.SyncHeadSpaceOnSkinMaterials(_actorRoot, _skeleton, _loadedFemale); }
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left) _dragging = mb.Pressed;
            else if (@event is InputEventMouseMotion mm && _dragging) _orbitYaw += mm.Relative.X * 0.013f;
        }

        public void SyncSurvivorAndEquipment(
            GodotSurvivorDraft draft, IReadOnlyDictionary<string, string> equippedSlots, ZomberaAssetPaths paths)
        {
            draft ??= new GodotSurvivorDraft();
            LastTorsoEquipped = GodotLiveCharacterStudio.IsSlotEquipped(equippedSlots, "Torso", out _);
            var sig = BuildSignature(draft, equippedSlots);
            if (sig == _lastSig) return;
            _lastSig = sig;
            if (GodotLiveCharacterStudio.IsHeadless) { TrackHeadlessCounts(equippedSlots); return; }

            EnsureStudio();
            var resolved = GodotLiveCharacterStudio.ResolvePaths(paths);
            if (_actorRoot == null || _loadedFemale != draft.IsFemale) RebuildBaseBody(draft, resolved);
            RebuildEquipment(draft, equippedSlots, resolved);
            ApplyDnaAndSkin(draft);
        }

        private void EnsureStudio()
        {
            if (_studioBuilt) return;
            _studioBuilt = true;
            _vp = new SubViewport { OwnWorld3D = true, TransparentBg = false, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible };
            var root = new Node3D { Name = "PaperdollStudioRoot" }; _vp.AddChild(root);
            GodotLiveCharacterStudio.AddStudioLighting(root, new Color(0.045f, 0.048f, 0.062f));
            GodotLiveCharacterStudio.AddPart(root, new CylinderMesh { TopRadius = 0.68f, BottomRadius = 0.76f, Height = 0.12f, RadialSegments = 36 },
                GodotLiveCharacterStudio.Mat(new(0.11f, 0.12f, 0.15f), 0.50f, 0.34f), new(0f, 0.01f, 0f));
            var ringMat = GodotLiveCharacterStudio.Mat(new(0.72f, 0.14f, 0.17f), 0.40f);
            ringMat.EmissionEnabled = true; ringMat.Emission = new Color(0.45f, 0.07f, 0.09f);
            GodotLiveCharacterStudio.AddPart(root, new CylinderMesh { TopRadius = 0.69f, BottomRadius = 0.69f, Height = 0.012f, RadialSegments = 36 }, ringMat, new(0f, 0.068f, 0f));
            var eye = new Vector3(0f, 1.05f, 3.26f);
            root.AddChild(new Camera3D { Fov = 35f, Current = true, Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 0.95f, 0f) - eye).Normalized(), Vector3.Up), eye) });
            _pivot = new Node3D { Name = "PaperdollPivot" }; root.AddChild(_pivot);
            AddChild(_vp);
        }

        private void RebuildBaseBody(GodotSurvivorDraft draft, ZomberaAssetPaths paths)
        {
            _loadedFemale = draft.IsFemale; _attachedGarments.Clear(); _attachedWeapons.Clear();
            for (var i = _pivot.GetChildCount() - 1; i >= 0; i--) { var c = _pivot.GetChild(i); _pivot.RemoveChild(c); c.QueueFree(); }
            var glb = draft.IsFemale ? paths?.FemaleGlbPath : paths?.PlayerGlbPath;
            _actorRoot = !string.IsNullOrEmpty(glb) ? GodotGlbMeshExtractor.LoadScene(glb) : null;
            if (_actorRoot == null)
            {
                _actorRoot = new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.22f, Height = 1.66f }, MaterialOverride = GodotLiveCharacterStudio.Mat(GodotLiveCharacterStudio.ResolveSkinColor(draft), 0.7f) };
                _skeleton = null;
            }
            else { GodotLiveCharacterStudio.PlayIdleIfAvailable(_actorRoot); _skeleton = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(_actorRoot); }
            _actorRoot.Position = new Vector3(0f, 0.07f, 0f); _pivot.AddChild(_actorRoot);
        }

        private void ApplyDnaAndSkin(GodotSurvivorDraft d)
        {
            if (_actorRoot == null) return;
            GodotLiveCharacterStudio.ApplySkinTone(_actorRoot, GodotLiveCharacterStudio.ResolveSkinColor(d), d.IsFemale);
            GodotLiveCharacterStudio.SyncHeadSpaceOnSkinMaterials(_actorRoot, _skeleton, d.IsFemale);
            var h = d.BodyDna != null && d.BodyDna.Length > 0 ? 0.90f + d.BodyDna[0] * 0.20f : 1f;
            var w = d.BodyDna != null && d.BodyDna.Length > 2 ? 0.86f + (d.BodyDna[1] * 0.6f + d.BodyDna[2] * 0.4f) * 0.26f : 1f;
            _actorRoot.Scale = new Vector3(w, h, w);
            if (_skeleton != null) GodotCharacterHairBuilder.AttachHairToSkeleton(_skeleton, d.IsFemale, GodotLiveCharacterStudio.ResolveHairColor(d), out _);
        }

        private void RebuildEquipment(GodotSurvivorDraft draft, IReadOnlyDictionary<string, string> slots, ZomberaAssetPaths paths)
        {
            ClearList(_attachedGarments); ClearList(_attachedWeapons);
            if (_skeleton != null) GodotCharacterRigPool.StripAllGarmentNodes(_skeleton, includeHairAttachments: false);
            var garments = GodotLiveCharacterStudio.GetSharedGarments(paths);
            if (_skeleton != null)
            {
                var names = new List<string>(6);
                string[] gSlots = { "Torso", "Legs", "Feet", "Hands", "Head", "Back" };
                for (var i = 0; i < gSlots.Length; i++)
                    if (GodotLiveCharacterStudio.IsSlotEquipped(slots, gSlots[i], out var item))
                    { var mesh = GodotLiveCharacterStudio.ResolveGarmentMesh(gSlots[i], item, draft); if (!string.IsNullOrEmpty(mesh)) names.Add(mesh); }
                if (names.Count > 0) garments.AttachOutfit(_skeleton, draft.IsFemale, names.ToArray(), _attachedGarments);
                if (LastTorsoEquipped || draft.IsFemale) GodotCharacterHairBuilder.EnsureUndershirtAttached(_skeleton, garments, draft.IsFemale, _attachedGarments);
                GodotLiveCharacterStudio.TintNonUndershirtGarments(_attachedGarments, GodotLiveCharacterStudio.ResolveJacketColor(draft));
            }
            var hasPrimary = GodotLiveCharacterStudio.IsSlotEquipped(slots, "Primary", out var primaryItem);
            if (hasPrimary && GodotLiveCharacterStudio.AttachWeaponToRig(paths, _skeleton, _actorRoot, primaryItem, false) is { } pNode) _attachedWeapons.Add(pNode);
            if (GodotLiveCharacterStudio.IsSlotEquipped(slots, "Sidearm", out var sideItem) && GodotLiveCharacterStudio.AttachWeaponToRig(paths, _skeleton, _actorRoot, sideItem, hasPrimary) is { } sNode) _attachedWeapons.Add(sNode);
        }

        private void TrackHeadlessCounts(IReadOnlyDictionary<string, string> slots)
        {
            _attachedGarments.Clear(); _attachedWeapons.Clear();
            string[] gSlots = { "Torso", "Legs", "Feet", "Hands", "Head", "Back" };
            for (var i = 0; i < gSlots.Length; i++) if (GodotLiveCharacterStudio.IsSlotEquipped(slots, gSlots[i], out _)) _attachedGarments.Add(null);
            if (GodotLiveCharacterStudio.IsSlotEquipped(slots, "Primary", out _)) _attachedWeapons.Add(null);
            if (GodotLiveCharacterStudio.IsSlotEquipped(slots, "Sidearm", out _)) _attachedWeapons.Add(null);
        }

        private string BuildSignature(GodotSurvivorDraft d, IReadOnlyDictionary<string, string> slots)
        {
            _sigSb.Clear(); _sigSb.Append(GodotLiveCharacterStudio.ComputeDraftKey(d, 0));
            string[] keys = { "Head", "Torso", "Hands", "Legs", "Feet", "Primary", "Sidearm", "Back" };
            for (var i = 0; i < keys.Length; i++) { _sigSb.Append('|').Append(keys[i]).Append('='); if (GodotLiveCharacterStudio.IsSlotEquipped(slots, keys[i], out var item)) _sigSb.Append(item); }
            return _sigSb.ToString();
        }

        private static void ClearList<T>(List<T> list) where T : Node
        {
            for (var i = list.Count - 1; i >= 0; i--)
                if (list[i] != null && IsInstanceValid(list[i])) { list[i].GetParent()?.RemoveChild(list[i]); list[i].QueueFree(); }
            list.Clear();
        }
    }
}
