// GodotCrimsonTheme.cs — Official Crimson Containment (Style 05) design tokens, cached read-only
// art/SVG loader (Assets/01_Game/08_UI/Toolkit/), shared Flow/Config models, and Godot UI helpers.
// Strictly mirrors docs/agents/ui-toolkit-crimson.md without editing any Unity Assets/.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public enum GodotGameScreen
    {
        MainMenu,
        NewWorldScenario,
        NewWorldSeed,
        CharacterCreator,
        LoadingWorld,
        Playing,
        Paused,
        Settings,
        LoadWorld
    }

    public sealed class GodotSurvivorDraft
    {
        public static readonly string[] AllSkillNames =
        {
            "Strength", "Perception", "Agility", "Endurance", "Firearms",
            "Melee", "Stealth", "Medical", "Crafting", "Construction",
            "Farming", "Cooking", "Mechanics", "Electronics", "Riding"
        };

        public static readonly string[] GeneticNames = { "STR", "AGI", "END", "INT", "PER", "WIL" };

        public static readonly string[] GeneticBoostLabels =
        {
            "+Melee / Construction / Strength XP",
            "+Stealth / Agility / Riding XP",
            "+Endurance / Farming XP",
            "+Medical / Crafting / Electronics XP",
            "+Firearms / Perception XP",
            "+Cooking / Mechanics XP"
        };

        public string Name = "Alex Mercer";
        public string Role = "Leader";
        public bool IsFemale;
        public string PortraitFile = "portrait_01.jpg";
        public int JacketIdx;
        public int PantsIdx;
        public int HairTintIdx;
        public int SkinTintIdx = 1;
        public string HairColorHex = "";
        public string JacketColorHex = "";
        public float[] BodyDna = { 0.50f, 0.52f, 0.54f, 0.50f, 0.50f, 0.50f, 0.48f, 0.50f, 0.55f };
        public int[] Attributes = { 6, 7, 6, 6, 7, 6 }; // Genetics: STR, AGI, END, INT, PER, WIL
        public int[] SkillLevels = { 3, 4, 3, 3, 3, 4, 2, 2, 2, 3, 1, 1, 2, 1, 1 }; // 15 skills matching F1 Squad
        public int[] SkillInspirations = { 0, 1, 0, 0, 1, 2, 1, 0, 0, 1, 0, 0, 0, 0, 0 }; // 0=None, 1=Minor(1.5x), 2=Burning(2.25x)
    }

    public sealed class GodotNewWorldConfig
    {
        public string ScenarioId = "solo";
        public string ScenarioTitle = "Lone Survivor";
        public string WealthTier = "Working Class (Starter Home + Sedan)";
        public string LivingLocation = "Suburban Cul-de-Sac";
        public string SeedId = "seed-1";
        public string SpawnPinName = "Westbridge Suburbs";
        public Vector2 SpawnNormXZ = new(0.46f, 0.52f);
        public string StageEscalation = "Standard (Stage I -> V)";
        public string InfectedDensity = "Normal";
        public string LootScarcity = "Balanced";
        public readonly List<GodotSurvivorDraft> Household = new() { new GodotSurvivorDraft() };
    }

    public sealed class GodotSettingsState
    {
        public bool HighGraphics = true;
        public bool Vsync = true;
        public bool Fullscreen;
        public int ResolutionIndex = 1; // 0=1280x720, 1=1600x900, 2=1920x1080, 3=2560x1440
        public float MasterVolume = 0.85f;
        public float SfxVolume = 0.80f;
        public float MusicVolume = 0.65f;
        public float CameraSensitivity = 1.0f;
        public bool EdgeScroll = true;
        public bool ShowDebugTelemetry;
        public bool ReducedGlitch;
        public float UiScale = 1.0f;
    }

    public static class GodotCrimsonTheme
    {
        // Official Crimson Containment tokens (docs/agents/ui-toolkit-crimson.md §2)
        public static readonly Color Obsidian = new(0.035f, 0.031f, 0.039f, 1.0f);       // #09080A
        public static readonly Color PanelBg = new(0.055f, 0.051f, 0.063f, 0.90f);       // rgba(14,13,16,0.90)
        public static readonly Color PanelDeep = new(0.035f, 0.031f, 0.039f, 0.95f);     // rgba(9,8,10,0.95)
        public static readonly Color PanelCard = new(0.086f, 0.082f, 0.098f, 0.92f);
        public static readonly Color Crimson = new(0.851f, 0.169f, 0.227f, 1.0f);        // #D92B3A
        public static readonly Color CrimsonFill = new(0.851f, 0.169f, 0.227f, 0.86f);
        public static readonly Color CrimsonBright = new(0.945f, 0.302f, 0.329f, 1.0f);  // #F14D54
        public static readonly Color Bone = new(0.906f, 0.898f, 0.863f, 1.0f);           // #E7E5DC
        public static readonly Color Muted = new(0.647f, 0.635f, 0.612f, 1.0f);          // #A5A29C
        public static readonly Color Hairline = new(1.0f, 1.0f, 1.0f, 0.16f);            // rgba(255,255,255,0.16)
        public static readonly Color HairlineSoft = new(1.0f, 1.0f, 1.0f, 0.09f);
        public static readonly Color HpGood = new(0.224f, 0.659f, 0.412f, 1.0f);         // #39A869
        public static readonly Color StaminaCol = new(0.306f, 0.659f, 0.871f, 1.0f);     // #4EA8DE
        public static readonly Color HungerCol = new(0.851f, 0.608f, 0.169f, 1.0f);
        public static readonly Color ThirstCol = new(0.220f, 0.741f, 0.973f, 1.0f);
        public static readonly Color AmberWarn = new(0.93f, 0.66f, 0.24f, 1.0f);

        private static readonly Dictionary<string, Texture2D> TextureCache = new(StringComparer.OrdinalIgnoreCase);

        public static string ResolveToolkitRoot(string repoRoot)
        {
            var resolved = ZomberaWorldLocator.ResolveUiToolkitDir(repoRoot);
            if (!string.IsNullOrEmpty(resolved)) return resolved;
            var root = string.IsNullOrWhiteSpace(repoRoot) ? @"A:\Zombera" : repoRoot;
            var p = Path.Combine(root, "Assets", "01_Game", "08_UI", "Toolkit");
            return Directory.Exists(p) ? p : "";
        }

        public static Texture2D LoadArt(string repoRoot, string relativePath)
        {
            var full = Path.Combine(ResolveToolkitRoot(repoRoot), "Art", relativePath);
            if (TextureCache.TryGetValue(full, out var cached)) return cached;
            if (!File.Exists(full)) return null;
            var img = new Image();
            if (img.Load(full) != Error.Ok) return null;
            var tex = ImageTexture.CreateFromImage(img);
            TextureCache[full] = tex;
            return tex;
        }

        public static Texture2D LoadIcon(string repoRoot, string iconFile, float scale = 1.4f)
        {
            var full = Path.Combine(ResolveToolkitRoot(repoRoot), "Icons", iconFile);
            var key = $"{full}@{scale:F1}";
            if (TextureCache.TryGetValue(key, out var cached)) return cached;
            if (!File.Exists(full)) return null;
            try
            {
                var bytes = File.ReadAllBytes(full);
                var img = new Image();
                if (img.LoadSvgFromBuffer(bytes, scale) != Error.Ok) return null;
                var tex = ImageTexture.CreateFromImage(img);
                TextureCache[key] = tex;
                return tex;
            }
            catch { return null; }
        }

        public static StyleBoxFlat MakeBox(
            Color bg, Color border, int borderW = 1, int radius = 2,
            int padH = 12, int padV = 8, int leftSlashW = -1)
        {
            var sb = new StyleBoxFlat
            {
                BgColor = bg,
                BorderColor = border,
                BorderWidthLeft = leftSlashW >= 0 ? leftSlashW : borderW,
                BorderWidthTop = borderW,
                BorderWidthRight = borderW,
                BorderWidthBottom = borderW,
                CornerRadiusTopLeft = radius,
                CornerRadiusTopRight = radius,
                CornerRadiusBottomLeft = radius,
                CornerRadiusBottomRight = radius,
                ContentMarginLeft = padH,
                ContentMarginRight = padH,
                ContentMarginTop = padV,
                ContentMarginBottom = padV
            };
            return sb;
        }

        public static Button MakeNavButton(string text, bool primary = false, Texture2D icon = null, int fontSize = 14)
        {
            var btn = new Button
            {
                Text = text,
                Icon = icon,
                ExpandIcon = icon != null,
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0, primary ? 44 : 38),
                FocusMode = Control.FocusModeEnum.None,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand
            };
            ApplyButtonTheme(btn, primary, fontSize);
            return btn;
        }

        public static Button MakeCompactButton(string text, bool active = false, int fontSize = 12, int minH = 30)
        {
            var btn = new Button
            {
                Text = text,
                CustomMinimumSize = new Vector2(0, minH),
                FocusMode = Control.FocusModeEnum.None,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand
            };
            ApplyButtonTheme(btn, active, fontSize, padH: 10, padV: 4);
            return btn;
        }

        public static void ApplyButtonTheme(Button btn, bool active, int fontSize = 13, int padH = 14, int padV = 8)
        {
            var normalBg = active ? CrimsonFill : PanelDeep;
            var normalBorder = active ? CrimsonBright : Hairline;
            var hoverBg = active ? CrimsonBright : new Color(0.14f, 0.12f, 0.14f, 0.96f);
            var pressedBg = active ? Crimson : new Color(0.22f, 0.08f, 0.10f, 0.96f);
            var slash = active ? 3 : 1;
            btn.AddThemeStyleboxOverride("normal", MakeBox(normalBg, normalBorder, 1, 2, padH, padV, slash));
            btn.AddThemeStyleboxOverride("hover", MakeBox(hoverBg, CrimsonBright, 1, 2, padH, padV, 3));
            btn.AddThemeStyleboxOverride("pressed", MakeBox(pressedBg, Crimson, 1, 2, padH, padV, 3));
            btn.AddThemeColorOverride("font_color", Bone);
            btn.AddThemeColorOverride("font_hover_color", Colors.White);
            btn.AddThemeColorOverride("font_pressed_color", Colors.White);
            btn.AddThemeColorOverride("icon_normal_color", active ? Colors.White : Muted);
            btn.AddThemeColorOverride("icon_hover_color", Colors.White);
            btn.AddThemeFontSizeOverride("font_size", fontSize);
        }

        public static Label MakeLabel(string text, int size, Color color, HorizontalAlignment align = HorizontalAlignment.Left)
        {
            var lbl = new Label { Text = text, HorizontalAlignment = align };
            lbl.AddThemeFontSizeOverride("font_size", size);
            lbl.AddThemeColorOverride("font_color", color);
            return lbl;
        }

        public static ColorRect MakeHairline(bool vertical = false, float thickness = 1f)
        {
            return new ColorRect
            {
                Color = Hairline,
                CustomMinimumSize = vertical ? new Vector2(thickness, 0) : new Vector2(0, thickness),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
        }

        public static TextureRect CreateFullBleedBackdrop(Control parent, Texture2D tex, string name = "Backdrop")
        {
            var rect = new TextureRect
            {
                Name = name,
                Texture = tex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            parent.AddChild(rect);
            return rect;
        }

        public static TextureRect CreateLeftScrim(Control parent, float leftAlpha = 0.86f, float midAlpha = 0.42f)
        {
            var grad = new Gradient();
            grad.SetColor(0, new Color(0.035f, 0.031f, 0.039f, leftAlpha));
            grad.SetColor(1, new Color(0.035f, 0.031f, 0.039f, 0.05f));
            grad.AddPoint(0.42f, new Color(0.035f, 0.031f, 0.039f, midAlpha));
            var tex = new GradientTexture2D
            {
                Gradient = grad,
                Width = 256,
                Height = 16,
                FillFrom = new Vector2(0f, 0.5f),
                FillTo = new Vector2(1f, 0.5f)
            };
            var scrim = new TextureRect
            {
                Name = "LeftScrim",
                Texture = tex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            scrim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            parent.AddChild(scrim);
            return scrim;
        }
    }
}
