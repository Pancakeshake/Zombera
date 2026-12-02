// GodotItemPreviewCatalog.cs — Real 3D weapon mesh + crisp anti-aliased procedural item icons (#09 A2)
// and live F3 Crafting Preview Cards (#10). 100% headless-safe, memory-cached, never blank/black.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike.AtlasUiParity
{
    public enum ItemIconCategory
    {
        Pistol, LongGun, Axe, Blade, SpikedBat, Spear, AmmoBox, ShotgunShells,
        Bandage, Splint, Cash, CannedFood, WaterBottle, Wood, Nails, Scrap, RepairKit, Apparel, Fortify, Generic
    }

    public sealed class GodotItemPreviewCatalog
    {
        private static readonly (ItemIconCategory Cat, Color Accent, string Label, string[] Tokens)[] CategoryRules =
        {
            (ItemIconCategory.RepairKit,     new(0.76f, 0.62f, 0.26f), "REPAIR KIT",          new[] { "repair" }),
            (ItemIconCategory.ShotgunShells, new(0.84f, 0.22f, 0.22f), "AMMUNITION",          new[] { "12g", "12 g", "shell", "buckshot" }),
            (ItemIconCategory.AmmoBox,       new(0.86f, 0.68f, 0.26f), "AMMUNITION",          new[] { "9mm", "7.62", "5.56", "ammo", "round", "bullet" }),
            (ItemIconCategory.Pistol,        new(0.64f, 0.70f, 0.78f), "FIREARM // SIDEARM",  new[] { "glock", "pistol", "revolver", "sidearm" }),
            (ItemIconCategory.LongGun,       new(0.72f, 0.76f, 0.82f), "FIREARM // PRIMARY",  new[] { "shotgun", "rifle", "m14", "uzi", "smg", "lmg", "50", "crossbow" }),
            (ItemIconCategory.Axe,           new(0.86f, 0.24f, 0.22f), "MELEE // HEAVY",      new[] { "axe", "hatchet", "sledge", "hammer" }),
            (ItemIconCategory.SpikedBat,     new(0.76f, 0.52f, 0.28f), "MELEE // BLUNT",      new[] { "bat", "club", "cue" }),
            (ItemIconCategory.Spear,         new(0.74f, 0.56f, 0.34f), "MELEE // POLEARM",    new[] { "spear", "lance" }),
            (ItemIconCategory.Blade,         new(0.74f, 0.78f, 0.84f), "MELEE // BLADE",      new[] { "machete", "katana", "knife", "blade", "sword" }),
            (ItemIconCategory.Bandage,       new(0.90f, 0.22f, 0.26f), "MEDICAL",             new[] { "bandage", "medkit", "gauze", "first aid" }),
            (ItemIconCategory.Splint,        new(0.82f, 0.58f, 0.36f), "MEDICAL // TRAUMA",   new[] { "splint", "brace" }),
            (ItemIconCategory.Cash,          new(0.28f, 0.74f, 0.40f), "CURRENCY",            new[] { "cash", "money", "dollar", "bill" }),
            (ItemIconCategory.WaterBottle,   new(0.32f, 0.68f, 0.88f), "HYDRATION",           new[] { "water", "bottle", "canteen", "drink" }),
            (ItemIconCategory.CannedFood,    new(0.86f, 0.50f, 0.24f), "PROVISIONS",          new[] { "can", "food", "bean", "ration", "soup", "meat" }),
            (ItemIconCategory.Nails,         new(0.70f, 0.74f, 0.80f), "FASTENERS",           new[] { "nail", "screw", "bolt" }),
            (ItemIconCategory.Wood,          new(0.68f, 0.46f, 0.24f), "MATERIAL // TIMBER",  new[] { "wood", "plank", "timber", "log", "lumber" }),
            (ItemIconCategory.Scrap,         new(0.56f, 0.64f, 0.72f), "MATERIAL // SALVAGE", new[] { "scrap", "metal", "steel", "wire", "elec", "part" }),
            (ItemIconCategory.Apparel,       new(0.46f, 0.62f, 0.52f), "APPAREL // GEAR",     new[] { "jacket", "vest", "armour", "armor", "shirt", "pants", "boot", "shoe", "glove", "helmet", "hat", "pack" }),
            (ItemIconCategory.Fortify,       new(0.84f, 0.46f, 0.20f), "FORTIFICATION",       new[] { "wall", "barricade", "campfire", "generator", "fortif" })
        };

        private readonly Dictionary<string, Texture2D> _iconCache = new(StringComparer.OrdinalIgnoreCase);
        private readonly GodotArtIconsAndPortraitStudio _artStudio;

        public static GodotItemPreviewCatalog Shared { get; } = new(null);
        public GodotItemPreviewCatalog(GodotArtIconsAndPortraitStudio artStudio = null) => _artStudio = artStudio;
        public int CachedIconCount => _iconCache.Count;
        public void ClearCache() => _iconCache.Clear();

        /// <summary>Returns a crisp, unmistakable, cached icon Texture2D for any inventory/craftable item (never null/black).</summary>
        public Texture2D GetItemIcon(string itemIdOrName, int sizePx = 64)
        {
            var sz = Math.Clamp(sizePx, 24, 256);
            var key = $"{(itemIdOrName ?? "item").Trim().ToLowerInvariant()}@{sz}";
            if (_iconCache.TryGetValue(key, out var cached) && cached != null) return cached;
            if (TryResolveRealBuildingIcon(itemIdOrName) is { } realArt) { _iconCache[key] = realArt; return realArt; }

            var cat = ClassifyItem(itemIdOrName, out var accent, out _);
            var canvas = new IconCanvas(sz);
            canvas.FillBackdrop(accent);
            DrawCategoryIcon(canvas, cat, itemIdOrName ?? "", accent);
            var tex = ImageTexture.CreateFromImage(canvas.Image);
            _iconCache[key] = tex;
            return tex;
        }

        /// <summary>Creates a framed Crimson preview card (live 3D weapon turntable when GLB exists, else high-res studio icon + specs).</summary>
        public Control CreateItemPreviewCard(string itemIdOrName, int widthPx = 280, int heightPx = 150, ZomberaAssetPaths paths = null)
        {
            var cat = ClassifyItem(itemIdOrName, out var accent, out var catLabel);
            var card = new PanelContainer { Name = "ItemPreviewCard", CustomMinimumSize = new Vector2(Math.Max(180, widthPx), Math.Max(110, heightPx)) };
            card.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelCard, accent.Lerp(GodotCrimsonTheme.Hairline, 0.55f), 1, 2, 8, 8, 3));
            var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 10); card.AddChild(row);
            row.AddChild(BuildVisualStage(itemIdOrName, Math.Clamp(heightPx - 18, 88, 160), paths));

            var info = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            info.AddThemeConstantOverride("separation", 5); row.AddChild(info);
            var badge = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
            badge.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(accent.Darkened(0.68f), accent, 1, 2, 6, 2));
            badge.AddChild(GodotCrimsonTheme.MakeLabel(catLabel, 9, accent.Lightened(0.35f))); info.AddChild(badge);
            var titleLbl = GodotCrimsonTheme.MakeLabel(FormatDisplayName(itemIdOrName), 13, GodotCrimsonTheme.Bone);
            titleLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart; info.AddChild(titleLbl);
            info.AddChild(GodotCrimsonTheme.MakeLabel(DescribeMaterials(cat, itemIdOrName), 10, GodotCrimsonTheme.Muted));

            var swatches = new HBoxContainer(); swatches.AddThemeConstantOverride("separation", 4);
            Color[] chips = { accent, accent.Darkened(0.35f), new(0.68f, 0.72f, 0.78f) };
            for (var i = 0; i < chips.Length; i++) swatches.AddChild(new ColorRect { Color = chips[i], CustomMinimumSize = new Vector2(18, 6) });
            info.AddChild(swatches);
            return card;
        }

        private Control BuildVisualStage(string itemIdOrName, int stagePx, ZomberaAssetPaths paths)
        {
            var frame = new PanelContainer { CustomMinimumSize = new Vector2(stagePx, stagePx) };
            frame.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.Obsidian, GodotCrimsonTheme.HairlineSoft, 1, 2, 2, 2));
            var boughtKey = GodotLiveCharacterStudio.ResolveBoughtWeaponKey(itemIdOrName);
            if (!GodotLiveCharacterStudio.IsHeadless && !string.IsNullOrEmpty(boughtKey)
                && GodotBoughtWeaponVisuals.TryGetWeaponMesh(GodotLiveCharacterStudio.ResolvePaths(paths), boughtKey, out var mesh))
            { frame.AddChild(Build3DWeaponPreview(mesh, stagePx - 4)); return frame; }

            frame.AddChild(new TextureRect
            {
                Texture = GetItemIcon(itemIdOrName, Math.Clamp(stagePx, 96, 160)), CustomMinimumSize = new Vector2(stagePx - 4, stagePx - 4),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
            });
            return frame;
        }

        private static SubViewportContainer Build3DWeaponPreview(ArrayMesh mesh, int px)
        {
            var svc = new SubViewportContainer { Stretch = true, CustomMinimumSize = new Vector2(px, px), MouseFilter = Control.MouseFilterEnum.Ignore };
            var vp = new SubViewport { Size = new Vector2I(px, px), OwnWorld3D = true, TransparentBg = false, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenParentVisible };
            var root = new Node3D(); vp.AddChild(root);
            GodotLiveCharacterStudio.AddStudioLighting(root, new Color(0.05f, 0.055f, 0.072f));
            var aabb = mesh.GetAabb();
            var spin = new ItemPreviewTurntable(); root.AddChild(spin);
            spin.AddChild(new MeshInstance3D { Mesh = mesh, Position = -(aabb.Position + aabb.Size * 0.5f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            var dist = MathF.Max(0.08f, aabb.Size.Length() * 0.52f) / MathF.Tan(Mathf.DegToRad(16f)) * 1.12f;
            var eye = new Vector3(dist * 0.35f, dist * 0.24f, dist);
            root.AddChild(new Camera3D { Fov = 32f, Current = true, Transform = new Transform3D(Basis.LookingAt((-eye).Normalized(), Vector3.Up), eye) });
            svc.AddChild(vp);
            return svc;
        }

        private Texture2D TryResolveRealBuildingIcon(string item)
        {
            if (_artStudio == null || string.IsNullOrWhiteSpace(item)) return null;
            var n = item.ToLowerInvariant();
            if (n.Contains("wood") && n.Contains("wall")) return _artStudio.TryResolveBuildingIcon("SM_Wood_Wall_root");
            if (n.Contains("metal") && n.Contains("wall")) return _artStudio.TryResolveBuildingIcon("SM_Metal_Wall_root");
            if (n.Contains("stair")) return _artStudio.TryResolveBuildingIcon("SM_Wood_Stair_root");
            if (n.Contains("floor")) return _artStudio.TryResolveBuildingIcon("SM_Wood_Floor_root");
            return n.Contains("foundation") ? _artStudio.TryResolveBuildingIcon("SM_Wood_Foundation_root") : null;
        }

        public static ItemIconCategory ClassifyItem(string raw, out Color accent, out string label)
        {
            var n = (raw ?? "").Trim().ToLowerInvariant();
            for (var i = 0; i < CategoryRules.Length; i++)
            {
                var r = CategoryRules[i];
                if (!ContainsAny(n, r.Tokens)) continue;
                accent = r.Accent; label = r.Label; return r.Cat;
            }
            accent = new(0.58f, 0.62f, 0.68f); label = "FIELD ITEM"; return ItemIconCategory.Generic;
        }

        private static bool ContainsAny(string text, string[] tokens)
        {
            for (var i = 0; i < tokens.Length; i++) if (text.Contains(tokens[i], StringComparison.Ordinal)) return true;
            return false;
        }

        private static void DrawCategoryIcon(IconCanvas c, ItemIconCategory cat, string raw, Color accent)
        {
            switch (cat)
            {
                case ItemIconCategory.Pistol: DrawPistol(c); break;
                case ItemIconCategory.LongGun: DrawLongGun(c); break;
                case ItemIconCategory.Axe: DrawFireAxe(c); break;
                case ItemIconCategory.Blade: DrawBlade(c); break;
                case ItemIconCategory.SpikedBat: DrawSpikedBat(c); break;
                case ItemIconCategory.Spear: DrawSpear(c); break;
                case ItemIconCategory.AmmoBox: DrawAmmoBox(c); break;
                case ItemIconCategory.ShotgunShells: DrawShotgunShells(c); break;
                case ItemIconCategory.Bandage: DrawBandage(c); break;
                case ItemIconCategory.Splint: DrawSplint(c); break;
                case ItemIconCategory.Cash: DrawCash(c); break;
                case ItemIconCategory.CannedFood: DrawCannedFood(c); break;
                case ItemIconCategory.WaterBottle: DrawWaterBottle(c); break;
                case ItemIconCategory.Wood: DrawWood(c); break;
                case ItemIconCategory.Nails: DrawNails(c); break;
                case ItemIconCategory.Scrap: DrawScrap(c); break;
                case ItemIconCategory.RepairKit: DrawRepairKit(c, raw); break;
                case ItemIconCategory.Apparel: DrawApparel(c, raw); break;
                case ItemIconCategory.Fortify: DrawFortify(c); break;
                default: c.Box(0.20f, 0.22f, 0.80f, 0.78f, accent.Darkened(0.30f), 0.06f); c.Seg(0.24f, 0.26f, 0.76f, 0.74f, 0.03f, accent); c.Seg(0.76f, 0.26f, 0.24f, 0.74f, 0.03f, accent); break;
            }
        }

        private static void DrawPistol(IconCanvas c)
        {
            Color gun = new(0.26f, 0.29f, 0.34f), hi = new(0.74f, 0.79f, 0.86f), grip = new(0.16f, 0.17f, 0.20f);
            c.Seg(0.36f, 0.46f, 0.28f, 0.78f, 0.082f, grip); c.Box(0.22f, 0.26f, 0.80f, 0.43f, gun, 0.025f);
            c.Box(0.25f, 0.27f, 0.78f, 0.31f, hi, 0.01f); c.Box(0.32f, 0.42f, 0.64f, 0.49f, grip, 0.015f);
            c.Seg(0.45f, 0.48f, 0.56f, 0.56f, 0.022f, gun); c.Seg(0.56f, 0.56f, 0.58f, 0.47f, 0.020f, gun); c.Box(0.76f, 0.23f, 0.80f, 0.27f, hi, 0.005f);
        }

        private static void DrawLongGun(IconCanvas c)
        {
            Color wood = new(0.50f, 0.31f, 0.17f), steel = new(0.34f, 0.38f, 0.44f), hi = new(0.78f, 0.82f, 0.88f);
            c.Seg(0.14f, 0.72f, 0.36f, 0.56f, 0.068f, wood); c.Seg(0.34f, 0.56f, 0.62f, 0.38f, 0.056f, steel);
            c.Seg(0.58f, 0.40f, 0.86f, 0.22f, 0.028f, hi); c.Seg(0.48f, 0.49f, 0.56f, 0.66f, 0.036f, new(0.18f, 0.20f, 0.24f)); c.Seg(0.46f, 0.46f, 0.68f, 0.32f, 0.034f, wood);
        }

        private static void DrawFireAxe(IconCanvas c)
        {
            Color wood = new(0.66f, 0.44f, 0.22f), red = new(0.84f, 0.16f, 0.18f), edge = new(0.90f, 0.93f, 0.96f);
            c.Seg(0.20f, 0.82f, 0.66f, 0.28f, 0.042f, wood); c.Seg(0.18f, 0.84f, 0.30f, 0.70f, 0.048f, new(0.18f, 0.16f, 0.16f));
            c.Tri(new(0.54f, 0.26f), new(0.84f, 0.34f), new(0.72f, 0.56f), red); c.Tri(new(0.54f, 0.26f), new(0.64f, 0.14f), new(0.46f, 0.20f), red);
            c.Seg(0.83f, 0.35f, 0.73f, 0.55f, 0.024f, edge);
        }

        private static void DrawBlade(IconCanvas c)
        {
            c.Seg(0.18f, 0.82f, 0.34f, 0.66f, 0.044f, new(0.20f, 0.17f, 0.15f)); c.Seg(0.30f, 0.60f, 0.40f, 0.70f, 0.026f, new(0.42f, 0.44f, 0.48f));
            c.Tri(new(0.34f, 0.62f), new(0.82f, 0.16f), new(0.46f, 0.64f), new(0.62f, 0.68f, 0.75f)); c.Tri(new(0.46f, 0.64f), new(0.82f, 0.16f), new(0.86f, 0.24f), new(0.94f, 0.96f, 1.0f));
        }

        private static void DrawSpikedBat(IconCanvas c)
        {
            Color nail = new(0.88f, 0.92f, 0.96f);
            c.Seg(0.18f, 0.82f, 0.42f, 0.58f, 0.036f, new(0.20f, 0.20f, 0.22f)); c.Seg(0.38f, 0.62f, 0.76f, 0.24f, 0.068f, new(0.74f, 0.52f, 0.26f));
            c.Seg(0.50f, 0.38f, 0.66f, 0.52f, 0.016f, nail); c.Seg(0.58f, 0.28f, 0.76f, 0.44f, 0.016f, nail); c.Seg(0.66f, 0.18f, 0.82f, 0.34f, 0.016f, nail);
        }

        private static void DrawSpear(IconCanvas c)
        {
            c.Seg(0.16f, 0.84f, 0.66f, 0.34f, 0.028f, new(0.62f, 0.42f, 0.22f)); c.Seg(0.60f, 0.40f, 0.68f, 0.32f, 0.042f, new(0.80f, 0.18f, 0.20f));
            c.Tri(new(0.63f, 0.28f), new(0.86f, 0.14f), new(0.72f, 0.37f), new(0.86f, 0.90f, 0.95f));
        }

        private static void DrawAmmoBox(IconCanvas c)
        {
            Color brass = new(0.88f, 0.72f, 0.26f), copper = new(0.86f, 0.46f, 0.24f);
            c.Box(0.16f, 0.46f, 0.84f, 0.82f, new(0.28f, 0.36f, 0.24f), 0.04f); c.Box(0.22f, 0.58f, 0.78f, 0.68f, brass, 0.015f);
            for (var i = 0; i < 4; i++) { var x = 0.27f + i * 0.15f; c.Box(x - 0.045f, 0.28f, x + 0.045f, 0.50f, brass, 0.015f); c.Disc(x, 0.26f, 0.045f, copper); }
        }

        private static void DrawShotgunShells(IconCanvas c)
        {
            for (var i = 0; i < 3; i++) { var x = 0.27f + i * 0.23f; c.Box(x - 0.08f, 0.20f, x + 0.08f, 0.64f, new(0.84f, 0.16f, 0.18f), 0.025f); c.Box(x - 0.085f, 0.62f, x + 0.085f, 0.80f, new(0.88f, 0.72f, 0.26f), 0.02f); }
        }

        private static void DrawBandage(IconCanvas c)
        {
            c.Box(0.18f, 0.26f, 0.76f, 0.76f, new(0.92f, 0.93f, 0.90f), 0.12f); c.Box(0.68f, 0.30f, 0.84f, 0.72f, new(0.74f, 0.76f, 0.74f), 0.08f);
            c.Box(0.41f, 0.35f, 0.53f, 0.67f, new(0.86f, 0.16f, 0.20f), 0.01f); c.Box(0.31f, 0.45f, 0.63f, 0.57f, new(0.86f, 0.16f, 0.20f), 0.01f);
        }

        private static void DrawSplint(IconCanvas c)
        {
            Color wood = new(0.72f, 0.50f, 0.28f), strap = new(0.92f, 0.92f, 0.88f);
            c.Seg(0.24f, 0.80f, 0.66f, 0.20f, 0.055f, wood); c.Seg(0.36f, 0.84f, 0.78f, 0.24f, 0.055f, wood.Darkened(0.12f));
            c.Seg(0.30f, 0.64f, 0.54f, 0.74f, 0.042f, strap); c.Seg(0.50f, 0.32f, 0.74f, 0.42f, 0.042f, strap); c.Disc(0.50f, 0.52f, 0.06f, new(0.86f, 0.18f, 0.20f));
        }

        private static void DrawCash(IconCanvas c)
        {
            Color bill = new(0.24f, 0.56f, 0.32f);
            c.Box(0.18f, 0.36f, 0.86f, 0.74f, bill.Darkened(0.22f), 0.03f); c.Box(0.14f, 0.28f, 0.82f, 0.66f, bill, 0.03f);
            c.Box(0.20f, 0.33f, 0.76f, 0.61f, new(0.38f, 0.74f, 0.44f), 0.02f); c.Box(0.42f, 0.28f, 0.56f, 0.66f, new(0.92f, 0.88f, 0.72f), 0.01f); c.Disc(0.49f, 0.47f, 0.065f, bill);
        }

        private static void DrawCannedFood(IconCanvas c)
        {
            c.Box(0.26f, 0.20f, 0.74f, 0.82f, new(0.76f, 0.80f, 0.84f), 0.06f); c.Box(0.26f, 0.34f, 0.74f, 0.70f, new(0.80f, 0.34f, 0.18f), 0.01f);
            c.Box(0.34f, 0.45f, 0.66f, 0.59f, new(0.94f, 0.86f, 0.68f), 0.02f); c.Box(0.28f, 0.21f, 0.72f, 0.26f, new(0.92f, 0.95f, 0.98f), 0.02f);
        }

        private static void DrawWaterBottle(IconCanvas c)
        {
            c.Box(0.42f, 0.14f, 0.58f, 0.24f, new(0.20f, 0.36f, 0.56f), 0.02f); c.Box(0.32f, 0.28f, 0.68f, 0.84f, new(0.30f, 0.68f, 0.88f), 0.08f);
            c.Box(0.36f, 0.44f, 0.64f, 0.62f, new(0.82f, 0.94f, 1.0f), 0.02f);
        }

        private static void DrawWood(IconCanvas c)
        {
            Color w1 = new(0.68f, 0.46f, 0.24f);
            c.Seg(0.18f, 0.66f, 0.82f, 0.38f, 0.065f, new(0.56f, 0.36f, 0.18f)); c.Seg(0.18f, 0.42f, 0.82f, 0.70f, 0.065f, w1); c.Seg(0.22f, 0.26f, 0.78f, 0.26f, 0.055f, w1.Lightened(0.12f));
        }

        private static void DrawNails(IconCanvas c)
        {
            Color steel = new(0.80f, 0.84f, 0.90f); float[] xs = { 0.26f, 0.44f, 0.60f, 0.76f };
            for (var i = 0; i < xs.Length; i++) { var y0 = 0.22f + (i % 2) * 0.08f; c.Seg(xs[i], y0, xs[i] - 0.04f, 0.78f, 0.020f, steel); c.Box(xs[i] - 0.06f, y0 - 0.03f, xs[i] + 0.06f, y0 + 0.025f, steel.Lightened(0.12f), 0.01f); }
        }

        private static void DrawScrap(IconCanvas c)
        {
            Color metal = new(0.56f, 0.62f, 0.68f);
            c.Box(0.18f, 0.44f, 0.64f, 0.80f, new(0.24f, 0.28f, 0.34f), 0.03f); c.Disc(0.58f, 0.46f, 0.24f, metal);
            for (var i = 0; i < 6; i++) { var a = i * Mathf.Pi / 3f; c.Disc(0.58f + MathF.Cos(a) * 0.25f, 0.46f + MathF.Sin(a) * 0.25f, 0.06f, metal); }
            c.Disc(0.58f, 0.46f, 0.09f, new(0.08f, 0.09f, 0.11f));
        }

        private static void DrawRepairKit(IconCanvas c, string raw)
        {
            Color steel = new(0.76f, 0.80f, 0.86f); var n = (raw ?? "").ToLowerInvariant();
            var badge = n.Contains("firearm") ? new Color(0.88f, 0.70f, 0.24f) : n.Contains("garment") ? new Color(0.36f, 0.72f, 0.56f) : new Color(0.86f, 0.24f, 0.26f);
            c.Seg(0.24f, 0.76f, 0.72f, 0.28f, 0.056f, steel); c.Disc(0.74f, 0.26f, 0.13f, steel); c.Disc(0.79f, 0.21f, 0.065f, new(0.08f, 0.09f, 0.11f)); c.Disc(0.24f, 0.76f, 0.09f, badge);
        }

        private static void DrawApparel(IconCanvas c, string raw)
        {
            var n = (raw ?? "").ToLowerInvariant(); Color cloth = new(0.34f, 0.46f, 0.38f);
            if (n.Contains("helmet") || n.Contains("hat")) { c.Disc(0.50f, 0.50f, 0.28f, cloth); c.Box(0.20f, 0.54f, 0.82f, 0.66f, cloth.Darkened(0.2f), 0.04f); return; }
            if (n.Contains("pack")) { c.Box(0.26f, 0.22f, 0.74f, 0.80f, new(0.46f, 0.36f, 0.24f), 0.10f); c.Box(0.34f, 0.48f, 0.66f, 0.72f, new(0.34f, 0.26f, 0.18f), 0.05f); return; }
            c.Box(0.28f, 0.22f, 0.72f, 0.80f, cloth, 0.06f); c.Seg(0.28f, 0.32f, 0.16f, 0.54f, 0.072f, cloth.Darkened(0.12f)); c.Seg(0.72f, 0.32f, 0.84f, 0.54f, 0.072f, cloth.Darkened(0.12f));
            c.Seg(0.50f, 0.24f, 0.50f, 0.78f, 0.018f, new(0.84f, 0.86f, 0.88f));
        }

        private static void DrawFortify(IconCanvas c)
        {
            for (var i = 0; i < 4; i++) c.Box(0.18f + i * 0.17f, 0.22f, 0.30f + i * 0.17f, 0.80f, new(0.66f, 0.44f, 0.22f), 0.02f);
            c.Box(0.14f, 0.36f, 0.86f, 0.45f, new(0.44f, 0.48f, 0.54f), 0.015f); c.Box(0.14f, 0.60f, 0.86f, 0.69f, new(0.44f, 0.48f, 0.54f), 0.015f);
        }

        private static string FormatDisplayName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Field Item";
            var clean = raw.Trim().Replace("weapon_", "").Replace("med_", "").Replace('_', ' ');
            return char.ToUpperInvariant(clean[0]) + clean.Substring(1);
        }

        private static string DescribeMaterials(ItemIconCategory cat, string raw) => cat switch
        {
            ItemIconCategory.Pistol or ItemIconCategory.LongGun => "Polymer · Forged Steel · Rifled Barrel",
            ItemIconCategory.Axe or ItemIconCategory.SpikedBat or ItemIconCategory.Spear => "Seasoned Hickory · Hardened Steel",
            ItemIconCategory.Blade => "High-Carbon Steel · Riveted Grip",
            ItemIconCategory.AmmoBox or ItemIconCategory.ShotgunShells => "Brass Casing · Smokeless Powder",
            ItemIconCategory.Bandage or ItemIconCategory.Splint => "Sterile Gauze · Field Trauma Kit",
            ItemIconCategory.RepairKit => $"Maintenance Tooling ({FormatDisplayName(raw)})",
            ItemIconCategory.Apparel => "Reinforced Ripstop · Weather-Sealed",
            _ => "Field Scavenged Supply"
        };
    }

    internal sealed partial class ItemPreviewTurntable : Node3D { public override void _Process(double delta) => RotateY((float)delta * 0.85f); }

    internal readonly struct IconCanvas
    {
        public readonly Image Image;
        private readonly int _sz;
        public IconCanvas(int size) { _sz = size; Image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8); }

        public void FillBackdrop(Color accent)
        {
            Color top = new(0.11f, 0.12f, 0.15f), bot = new(0.055f, 0.06f, 0.08f);
            for (var y = 0; y < _sz; y++)
            for (var x = 0; x < _sz; x++)
            {
                float u = (x + 0.5f) / _sz, v = (y + 0.5f) / _sz;
                float d = MathF.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f));
                var c = top.Lerp(bot, v).Lerp(accent.Darkened(0.55f), Math.Clamp(0.45f - d * 0.78f, 0f, 0.38f));
                if (x == 0 || y == 0 || x == _sz - 1 || y == _sz - 1) c = accent.Lerp(new(0.28f, 0.30f, 0.34f), 0.65f);
                Image.SetPixel(x, y, c);
            }
        }

        public void Box(float x0, float y0, float x1, float y1, Color col, float r)
        {
            float cx = (x0 + x1) * 0.5f, cy = (y0 + y1) * 0.5f, hx = (x1 - x0) * 0.5f - r, hy = (y1 - y0) * 0.5f - r, aa = 1.2f / _sz;
            int ix0 = Math.Max(1, (int)((x0 - 0.04f) * _sz)), ix1 = Math.Min(_sz - 2, (int)((x1 + 0.04f) * _sz));
            int iy0 = Math.Max(1, (int)((y0 - 0.04f) * _sz)), iy1 = Math.Min(_sz - 2, (int)((y1 + 0.04f) * _sz));
            for (var y = iy0; y <= iy1; y++)
            for (var x = ix0; x <= ix1; x++)
            {
                float dx = MathF.Max(MathF.Abs((x + 0.5f) / _sz - cx) - hx, 0f), dy = MathF.Max(MathF.Abs((y + 0.5f) / _sz - cy) - hy, 0f);
                BlendSdf(x, y, MathF.Sqrt(dx * dx + dy * dy) - r, aa, col, ((y + 0.5f) / _sz - y0) / MathF.Max(0.01f, y1 - y0));
            }
        }

        public void Seg(float x0, float y0, float x1, float y1, float r, Color col)
        {
            float vx = x1 - x0, vy = y1 - y0, len2 = MathF.Max(1e-5f, vx * vx + vy * vy), aa = 1.2f / _sz;
            int ix0 = Math.Max(1, (int)((MathF.Min(x0, x1) - r - 0.04f) * _sz)), ix1 = Math.Min(_sz - 2, (int)((MathF.Max(x0, x1) + r + 0.04f) * _sz));
            int iy0 = Math.Max(1, (int)((MathF.Min(y0, y1) - r - 0.04f) * _sz)), iy1 = Math.Min(_sz - 2, (int)((MathF.Max(y0, y1) + r + 0.04f) * _sz));
            for (var y = iy0; y <= iy1; y++)
            for (var x = ix0; x <= ix1; x++)
            {
                float px = (x + 0.5f) / _sz - x0, py = (y + 0.5f) / _sz - y0, t = Math.Clamp((px * vx + py * vy) / len2, 0f, 1f);
                float dx = px - vx * t, dy = py - vy * t;
                BlendSdf(x, y, MathF.Sqrt(dx * dx + dy * dy) - r, aa, col, t * 0.5f);
            }
        }

        public void Disc(float cx, float cy, float r, Color col)
        {
            float aa = 1.2f / _sz;
            int ix0 = Math.Max(1, (int)((cx - r - 0.04f) * _sz)), ix1 = Math.Min(_sz - 2, (int)((cx + r + 0.04f) * _sz));
            int iy0 = Math.Max(1, (int)((cy - r - 0.04f) * _sz)), iy1 = Math.Min(_sz - 2, (int)((cy + r + 0.04f) * _sz));
            for (var y = iy0; y <= iy1; y++)
            for (var x = ix0; x <= ix1; x++)
            {
                float dx = (x + 0.5f) / _sz - cx, dy = (y + 0.5f) / _sz - cy;
                BlendSdf(x, y, MathF.Sqrt(dx * dx + dy * dy) - r, aa, col, 0.5f + dy / MathF.Max(0.01f, 2f * r));
            }
        }

        public void Tri(Vector2 a, Vector2 b, Vector2 c, Color col)
        {
            float minX = MathF.Min(a.X, MathF.Min(b.X, c.X)), maxX = MathF.Max(a.X, MathF.Max(b.X, c.X));
            float minY = MathF.Min(a.Y, MathF.Min(b.Y, c.Y)), maxY = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
            int ix0 = Math.Max(1, (int)((minX - 0.03f) * _sz)), ix1 = Math.Min(_sz - 2, (int)((maxX + 0.03f) * _sz));
            int iy0 = Math.Max(1, (int)((minY - 0.03f) * _sz)), iy1 = Math.Min(_sz - 2, (int)((maxY + 0.03f) * _sz));
            for (var y = iy0; y <= iy1; y++)
            for (var x = ix0; x <= ix1; x++)
            {
                var p = new Vector2((x + 0.5f) / _sz, (y + 0.5f) / _sz);
                float s1 = Cross(b - a, p - a), s2 = Cross(c - b, p - b), s3 = Cross(a - c, p - c);
                if ((s1 >= 0 && s2 >= 0 && s3 >= 0) || (s1 <= 0 && s2 <= 0 && s3 <= 0))
                    Image.SetPixel(x, y, col.Lightened(Math.Clamp((maxY - p.Y) * 0.35f, 0f, 0.16f)));
            }
        }

        private void BlendSdf(int x, int y, float sdf, float aa, Color col, float grad)
        {
            if (sdf > 0.020f + aa) return;
            var dst = Image.GetPixel(x, y);
            if (sdf > aa) { Image.SetPixel(x, y, dst.Lerp(new(0.02f, 0.02f, 0.03f), Math.Clamp(1f - (sdf - aa) / 0.020f, 0f, 0.62f))); return; }
            Image.SetPixel(x, y, dst.Lerp(col.Lightened(Math.Clamp(0.16f - grad * 0.24f, -0.14f, 0.16f)), Math.Clamp(0.5f - sdf / (2f * aa), 0f, 1f)));
        }

        private static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
    }
}
