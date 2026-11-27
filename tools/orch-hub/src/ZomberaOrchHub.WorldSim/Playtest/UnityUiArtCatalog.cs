#nullable enable
// UnityUiArtCatalog.cs — Read-only Unity HUD sprite-sheet (.meta) + item/building icon resolver.
// Parses real Assets/02_Shared/Art/UI/*.png.meta sprite rects and item inventoryIcon GUIDs without touching Assets/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class UnitySpriteRectDto
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int W { get; set; }
        public int H { get; set; }
    }

    public sealed class UnitySpriteSheetDto
    {
        public string AssetPath { get; set; } = "";
        public int Width { get; set; }
        public int Height { get; set; }
        public Dictionary<string, UnitySpriteRectDto> Sprites { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class UnityUiArtManifest
    {
        public string LoadedUtc { get; set; } = "";
        public Dictionary<string, UnitySpriteSheetDto> Sheets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Direct { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> ItemIcons { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> BuildingIcons { get; set; } = new();
        public Dictionary<string, float> Layout { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public static class UnityUiArtCatalog
    {
        private static readonly Regex GuidRx = new(@"guid:\s*([0-9a-f]{32})", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly string[] AllowedPrefixes =
        {
            "Assets/02_Shared/Art/",
            "Assets/01_Game/08_UI/",
            "Assets/01_Game/03_Characters/Clothing/",
            "Assets/01_Game/05_Combat/Weapons/",
            "Assets/01_Game/06_Inventory/",
            "Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/UI/Montserrat Font/",
            "Assets/TextMesh Pro/Fonts/"
        };

        private static readonly (string Key, string RelPath)[] SheetSpecs =
        {
            ("tabs", "Assets/02_Shared/Art/UI/JobButtons.png"),
            ("speed", "Assets/02_Shared/Art/UI/PauseButtons.png"),
            ("dayNight", "Assets/02_Shared/Art/UI/DayNighticons.png"),
            ("bars", "Assets/02_Shared/Art/UI/healthstamina.png"),
            ("barToggle", "Assets/02_Shared/Art/UI/Dropdownarrow.png"),
            ("buildToggle", "Assets/02_Shared/Art/UI/Buildsquad.png"),
            ("squadCard", "Assets/02_Shared/Art/UI/HUD/SquadCard.png")
        };

        private static readonly (string Key, string RelPath)[] DirectSpecs =
        {
            ("topbar", "Assets/02_Shared/Art/UI/Topbar.png"),
            ("pauseMenu", "Assets/02_Shared/Art/UI/pause_menu.png"),
            ("settingsBg", "Assets/02_Shared/Art/UI/settingsrefbase.png"),
            ("togglesSheet", "Assets/02_Shared/Art/UI/toggles.png"),
            ("scrollArea", "Assets/02_Shared/Art/UI/ScrollArea.png"),
            ("scrollBar", "Assets/02_Shared/Art/UI/ScrollBar.png"),
            ("squadTab", "Assets/02_Shared/Art/UI/HUD/SquadTab.png"),
            ("squadTabSelected", "Assets/02_Shared/Art/UI/HUD/SquadTab_Selected.png"),
            ("addSquadTab", "Assets/02_Shared/Art/UI/HUD/AddSquadTab.png"),
            ("addSquadTabSelected", "Assets/02_Shared/Art/UI/HUD/AddSquadTab_Selected.png"),
            ("formationDef", "Assets/02_Shared/Art/UI/HUD/Formation_DEF.png"),
            ("formationDefSelected", "Assets/02_Shared/Art/UI/HUD/Formation_DEF_Selected.png"),
            ("formationSpr", "Assets/02_Shared/Art/UI/HUD/Formation_SPR.png"),
            ("formationSprSelected", "Assets/02_Shared/Art/UI/HUD/Formation_SPR_Selected.png"),
            ("formationWdg", "Assets/02_Shared/Art/UI/HUD/Formation_WDG.png"),
            ("formationWdgSelected", "Assets/02_Shared/Art/UI/HUD/Formation_WDG_Selected.png"),
            ("formationCir", "Assets/02_Shared/Art/UI/HUD/Formation_CIR.png"),
            ("formationCirSelected", "Assets/02_Shared/Art/UI/HUD/Formation_CIR_Selected.png"),
            ("formationSpw", "Assets/02_Shared/Art/UI/HUD/Formation_SPW.png"),
            ("formationSpwSelected", "Assets/02_Shared/Art/UI/HUD/Formation_SPW_Selected.png"),
            ("distressedPanel", "Assets/01_Game/08_UI/Textures/UI_Panel_Distressed.png"),
            ("distressedCard", "Assets/01_Game/08_UI/Textures/UI_Card_Distressed.png"),
            ("distressedSlot", "Assets/01_Game/08_UI/Textures/UI_Slot_Distressed.png"),
            ("portrait1", "Assets/02_Shared/Art/Character_Portraits/Character_Portrait1.png"),
            ("portrait2", "Assets/02_Shared/Art/Character_Portraits/Character_Portrait2.png"),
            ("portraitSurvivor", "Assets/02_Shared/Art/UI/HudPreview/Sprites/Card_Portrait_Survivor.png"),
            ("fontRegular", "Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/UI/Montserrat Font/Montserrat-Regular.ttf"),
            ("fontSemiBold", "Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/UI/Montserrat Font/Montserrat-SemiBold.ttf"),
            ("fontBold", "Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/UI/Montserrat Font/Montserrat-Bold.ttf"),
            ("fontExtraBold", "Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/UI/Montserrat Font/Montserrat-ExtraBold.ttf")
        };

        public static UnityUiArtManifest Load(string repoRoot, UnityLoadedCatalog? catalog)
        {
            var root = string.IsNullOrWhiteSpace(repoRoot) ? @"A:\Zombera" : repoRoot;
            var manifest = new UnityUiArtManifest { LoadedUtc = DateTime.UtcNow.ToString("o") };

            foreach (var (key, rel) in SheetSpecs)
            {
                var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(full)) continue;
                manifest.Sheets[key] = ParseSpriteSheet(full, rel);
            }

            AddSyntheticTogglesSheet(root, manifest);

            foreach (var (key, rel) in DirectSpecs)
            {
                var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(full)) manifest.Direct[key] = rel;
            }

            PopulateItemIcons(root, catalog, manifest.ItemIcons);
            PopulateBuildingIcons(root, manifest.BuildingIcons);
            PopulateLayoutMetrics(manifest.Layout);
            return manifest;
        }

        public static bool TryResolveSafeAssetPath(
            string repoRoot, string? relPath, out string fullPath, out string mime)
        {
            fullPath = "";
            mime = "";
            if (string.IsNullOrWhiteSpace(relPath)) return false;

            var clean = relPath.Replace('\\', '/').TrimStart('/');
            if (clean.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(clean)) return false;
            if (!IsAllowedPrefix(clean)) return false;

            var ext = Path.GetExtension(clean).ToLowerInvariant();
            mime = ext switch
            {
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".ttf" => "font/ttf",
                ".otf" => "font/otf",
                _ => ""
            };
            if (string.IsNullOrEmpty(mime)) return false;

            var rootFull = Path.GetFullPath(string.IsNullOrWhiteSpace(repoRoot) ? @"A:\Zombera" : repoRoot);
            var candidate = Path.GetFullPath(Path.Combine(rootFull, clean.Replace('/', Path.DirectorySeparatorChar)));
            if (!candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return false;
            if (!File.Exists(candidate)) return false;

            fullPath = candidate;
            return true;
        }

        private static bool IsAllowedPrefix(string relPath)
        {
            foreach (var p in AllowedPrefixes)
                if (relPath.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static UnitySpriteSheetDto ParseSpriteSheet(string pngPath, string relPath)
        {
            var (imgW, imgH) = ReadPngDimensions(pngPath);
            var sheet = new UnitySpriteSheetDto { AssetPath = relPath, Width = imgW, Height = imgH };
            var metaPath = pngPath + ".meta";
            if (!File.Exists(metaPath)) return sheet;

            string? currentName = null;
            int rx = 0, ry = 0, rw = 0, rh = 0;
            var inRect = false;

            foreach (var raw in File.ReadLines(metaPath))
            {
                var t = raw.Trim();
                if (t.StartsWith("name:", StringComparison.Ordinal))
                {
                    CommitSprite(sheet, currentName, rx, ry, rw, rh, imgH);
                    currentName = t[5..].Trim();
                    rx = ry = rw = rh = 0;
                    inRect = false;
                }
                else if (t == "rect:") { inRect = true; }
                else if (inRect && t.StartsWith("x:", StringComparison.Ordinal)) rx = ParseNum(t[2..]);
                else if (inRect && t.StartsWith("y:", StringComparison.Ordinal)) ry = ParseNum(t[2..]);
                else if (inRect && t.StartsWith("width:", StringComparison.Ordinal)) rw = ParseNum(t[6..]);
                else if (inRect && t.StartsWith("height:", StringComparison.Ordinal)) rh = ParseNum(t[7..]);
                else if (inRect && t.StartsWith("alignment:", StringComparison.Ordinal)) inRect = false;
            }
            CommitSprite(sheet, currentName, rx, ry, rw, rh, imgH);
            return sheet;
        }

        private static void CommitSprite(
            UnitySpriteSheetDto sheet, string? name, int rx, int ry, int rw, int rh, int imgH)
        {
            if (string.IsNullOrWhiteSpace(name) || rw <= 0 || rh <= 0) return;
            var topY = imgH > 0 ? Math.Max(0, imgH - ry - rh) : ry;
            sheet.Sprites[name] = new UnitySpriteRectDto { X = rx, Y = topY, W = rw, H = rh };
        }

        private static void AddSyntheticTogglesSheet(string root, UnityUiArtManifest manifest)
        {
            const string rel = "Assets/02_Shared/Art/UI/toggles.png";
            var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) return;
            var (w, h) = ReadPngDimensions(full);
            if (w < 64 || h < 16) return;

            var cellW = w / 8;
            var bandTop = (int)(h * 0.39f);
            var bandH = Math.Max(16, (int)(h * 0.22f));
            var dto = new UnitySpriteSheetDto { AssetPath = rel, Width = w, Height = h };
            dto.Sprites["Toggle_Off"] = new UnitySpriteRectDto { X = 0, Y = bandTop, W = cellW, H = bandH };
            dto.Sprites["Toggle_On"] = new UnitySpriteRectDto { X = cellW * 7, Y = bandTop, W = w - cellW * 7, H = bandH };
            manifest.Sheets["toggles"] = dto;
        }

        private static (int W, int H) ReadPngDimensions(string pngPath)
        {
            try
            {
                Span<byte> buf = stackalloc byte[24];
                using var fs = File.OpenRead(pngPath);
                if (fs.Read(buf) < 24) return (0, 0);
                if (buf[0] != 0x89 || buf[1] != 0x50 || buf[2] != 0x4E || buf[3] != 0x47) return (0, 0);
                var w = (buf[16] << 24) | (buf[17] << 16) | (buf[18] << 8) | buf[19];
                var h = (buf[20] << 24) | (buf[21] << 16) | (buf[22] << 8) | buf[23];
                return (w, h);
            }
            catch { return (0, 0); }
        }

        private static void PopulateItemIcons(string root, UnityLoadedCatalog? catalog, Dictionary<string, string> target)
        {
            if (catalog == null) return;
            var pngGuids = IndexPngGuids(root);
            foreach (var item in catalog.ItemsById.Values)
            {
                if (string.IsNullOrEmpty(item.AssetPath) || !item.AssetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                    continue;
                var fullAsset = Path.Combine(root, item.AssetPath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(fullAsset)) continue;
                var iconGuid = ReadInventoryIconGuid(fullAsset);
                if (!string.IsNullOrEmpty(iconGuid) && pngGuids.TryGetValue(iconGuid, out var relIcon))
                    target[item.ItemId] = relIcon;
            }
        }

        private static Dictionary<string, string> IndexPngGuids(string root)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var dirs = new[] { @"Assets\01_Game\05_Combat\Weapons", @"Assets\01_Game\03_Characters\Clothing", @"Assets\01_Game\06_Inventory" };
            foreach (var relDir in dirs)
            {
                var fullDir = Path.Combine(root, relDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (var meta in Directory.EnumerateFiles(fullDir, "*.png.meta", SearchOption.AllDirectories))
                {
                    var guid = ReadMetaGuid(meta);
                    if (guid.Length != 32) continue;
                    var pngRel = Path.GetRelativePath(root, meta[..^5]).Replace('\\', '/');
                    map[guid] = pngRel;
                }
            }
            return map;
        }

        private static string ReadMetaGuid(string metaPath)
        {
            try
            {
                using var sr = new StreamReader(metaPath);
                for (var i = 0; i < 6 && !sr.EndOfStream; i++)
                {
                    var line = sr.ReadLine();
                    if (line != null && line.StartsWith("guid:", StringComparison.Ordinal)) return line[5..].Trim();
                }
            }
            catch { }
            return "";
        }

        private static string ReadInventoryIconGuid(string assetPath)
        {
            try
            {
                using var sr = new StreamReader(assetPath);
                for (var i = 0; i < 40 && !sr.EndOfStream; i++)
                {
                    var line = sr.ReadLine();
                    if (line == null || !line.Contains("inventoryIcon:", StringComparison.Ordinal)) continue;
                    var m = GuidRx.Match(line);
                    return m.Success ? m.Groups[1].Value : "";
                }
            }
            catch { }
            return "";
        }

        private static void PopulateBuildingIcons(string root, List<string> target)
        {
            var dir = Path.Combine(root, @"Assets\02_Shared\Art\BuildingIcons\Generated");
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.EnumerateFiles(dir, "*.png", SearchOption.TopDirectoryOnly))
                target.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
            target.Sort(StringComparer.OrdinalIgnoreCase);
        }

        private static void PopulateLayoutMetrics(Dictionary<string, float> layout)
        {
            layout["refWidth"] = 1920f;
            layout["refHeight"] = 1080f;
            layout["topBarHeight"] = 120f;
            layout["bottomBarHeight"] = 200f;
            layout["bottomBarCollapsed"] = 48f;
            layout["tabSlotHeight"] = 100f;
            layout["speedSlotHeight"] = 76f;
            layout["portraitSize"] = 140f;
            layout["dayNightTextLeft"] = 0.33f;
            layout["dayNightTextRight"] = 0.93f;
            layout["dayNightStretch"] = 1.2f;
            layout["barChannelLeft"] = 0.082f;
            layout["barChannelRight"] = 0.021f;
            layout["barChannelVertical"] = 0.189f;
        }

        private static int ParseNum(string raw)
        {
            return float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f)
                ? (int)MathF.Round(f) : 0;
        }
    }
}
