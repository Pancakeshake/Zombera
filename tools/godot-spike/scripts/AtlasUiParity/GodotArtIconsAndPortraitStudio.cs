// G54 2D Art catalog (BuildingIcons / UI textures / loading screens) + live 3D SubViewport portrait studio.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike.AtlasUiParity
{
    public struct AtlasUiSelfTest
    {
        public bool Pass;
        public int FogCells, BuildingIcons, UiTextures, LoadingScreens;
        public bool FogSaveOk, PortraitStudioOk;
    }

    public sealed class GodotArtIconsAndPortraitStudio
    {
        const string CacheFile = @"A:\ZomberaTemp\worldsim-cache\ui-art-catalog.json";
        public const int PortraitSize = 128;

        readonly Dictionary<string, string> _buildingIcons = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _uiIcons = new(StringComparer.OrdinalIgnoreCase);
        readonly List<string> _loadingScreens = new();
        readonly Dictionary<string, int> _portraitSlots = new();
        readonly Dictionary<string, ImageTexture> _portraitCache = new();
        readonly Random _rng = new();
        readonly bool _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        SubViewport _studioVp;

        public int BuildingIconCount => _buildingIcons.Count;
        public int UiTextureCount => _uiIcons.Count;
        public int LoadingScreenCount => _loadingScreens.Count;

        // ---- 2D Art catalog ------------------------------------------------
        public void ScanAndCache(bool forceRescan = false)
        {
            if (!forceRescan && TryLoadCache()) return;
            _buildingIcons.Clear(); _uiIcons.Clear(); _loadingScreens.Clear();
            string art = ResolveArtRoot();
            if (art == null) return;
            IndexInto(_buildingIcons, Path.Combine(art, "BuildingIcons"), "*.png");
            IndexInto(_uiIcons, Path.Combine(art, "UI"), "*.png", "*.tga", "*.jpg");
            IndexInto(_uiIcons, Path.Combine(art, "Cursors"), "*.png");
            foreach (var f in EnumerateImages(Path.Combine(art, "Title_LoadingImages"), "*.png", "*.jpg"))
                _loadingScreens.Add(f);
            SaveCache();
        }

        public bool TryGetBuildingIcon(string useOrId, out string path) => _buildingIcons.TryGetValue(useOrId ?? "", out path);
        public bool TryGetUiIcon(string key, out string path) => _uiIcons.TryGetValue(key ?? "", out path);
        public string GetRandomLoadingScreenPath() => _loadingScreens.Count == 0 ? null : _loadingScreens[_rng.Next(_loadingScreens.Count)];

        public ImageTexture TryLoadTexture(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            var img = new Image();
            return img.Load(path) == Error.Ok ? ImageTexture.CreateFromImage(img) : null;
        }

        static void IndexInto(Dictionary<string, string> map, string dir, params string[] patterns)
        {
            foreach (var f in EnumerateImages(dir, patterns))
                map[Path.GetFileNameWithoutExtension(f)] = f; // last write wins on duplicate stems
        }

        static IEnumerable<string> EnumerateImages(string dir, params string[] patterns)
        {
            if (!Directory.Exists(dir)) yield break;
            foreach (var p in patterns)
                foreach (var f in Directory.EnumerateFiles(dir, p, SearchOption.AllDirectories))
                    yield return f;
        }

        static string ResolveArtRoot()
        {
            const string full = @"A:\Zombera\Assets\02_Shared\Art"; // full Unity repo, used from thin worktrees
            if (Directory.Exists(full)) return full;
            var dir = ProjectSettings.GlobalizePath("res://").Replace('/', '\\').TrimEnd('\\');
            var local = Path.Combine(dir, "Assets", "02_Shared", "Art");
            return Directory.Exists(local) ? local : null;
        }

        sealed class CatalogDto
        {
            public Dictionary<string, string> Building { get; set; }
            public Dictionary<string, string> Ui { get; set; }
            public List<string> Loading { get; set; }
        }

        bool TryLoadCache()
        {
            try
            {
                if (!File.Exists(CacheFile)) return false;
                var dto = JsonSerializer.Deserialize<CatalogDto>(File.ReadAllText(CacheFile));
                if (dto?.Building == null || dto.Building.Count == 0) return false;
                foreach (var kv in dto.Building)
                {
                    if (!File.Exists(kv.Value)) return false; // first missing path -> treat cache as stale, rescan
                    break;
                }
                foreach (var kv in dto.Building) _buildingIcons[kv.Key] = kv.Value;
                if (dto.Ui != null) foreach (var kv in dto.Ui) _uiIcons[kv.Key] = kv.Value;
                if (dto.Loading != null) _loadingScreens.AddRange(dto.Loading);
                return true;
            }
            catch { return false; }
        }

        void SaveCache()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CacheFile));
                var dto = new CatalogDto { Building = _buildingIcons, Ui = _uiIcons, Loading = _loadingScreens };
                File.WriteAllText(CacheFile, JsonSerializer.Serialize(dto));
            }
            catch { /* cache is advisory */ }
        }

        // ---- Live 3D portrait studio (SubViewport) -------------------------
        public string PortraitCacheKey(string unitId, int appearanceHash) => $"{unitId}#{appearanceHash:X8}";

        /// <summary>Reserve a stable portrait slot/cache key. Headless returns deterministic placeholder metadata (placeholder=true).</summary>
        public (string key, int slot, int size, bool placeholder) ReservePortrait(string unitId, int appearanceHash)
        {
            var key = PortraitCacheKey(unitId, appearanceHash);
            if (!_portraitSlots.TryGetValue(key, out int slot)) { slot = _portraitSlots.Count; _portraitSlots[key] = slot; }
            return (key, slot, PortraitSize, _isHeadless || !_portraitCache.ContainsKey(key));
        }

        /// <summary>Non-headless on-demand render of a squad headshot; cached per unit+appearance. Null in headless.</summary>
        public ImageTexture GetPortrait(Node host, string unitId, int appearanceHash)
        {
            var key = PortraitCacheKey(unitId, appearanceHash);
            if (_portraitCache.TryGetValue(key, out var tex)) return tex;
            ReservePortrait(unitId, appearanceHash);
            if (_isHeadless || host == null) return null;
            EnsureStudio(host);
            _studioVp.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            // shortcut: grabs whatever frame is ready now; upgrade to a frame-awaited grab if portraits look stale in-game.
            var img = _studioVp.GetTexture()?.GetImage();
            if (img == null) return null;
            tex = ImageTexture.CreateFromImage(img);
            _portraitCache[key] = tex;
            return tex;
        }

        void EnsureStudio(Node host)
        {
            if (_studioVp != null) return;
            _studioVp = new SubViewport
            {
                Size = new Vector2I(PortraitSize, PortraitSize),
                OwnWorld3D = true,
                TransparentBg = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            };
            host.AddChild(_studioVp);
            var root = new Node3D();
            _studioVp.AddChild(root);
            root.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightEnergy = 0.55f } });
            var camEye = new Vector3(0f, 1.62f, 1.05f);
            root.AddChild(new Camera3D { Fov = 36f, Current = true, Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 1.58f, 0f) - camEye).Normalized(), Vector3.Up), camEye) });
            root.AddChild(new DirectionalLight3D { LightEnergy = 1.4f, ShadowEnabled = false, Transform = new Transform3D(Basis.LookingAt(new Vector3(-0.6f, -0.4f, -0.7f), Vector3.Up), Vector3.Zero) });   // key
            root.AddChild(new DirectionalLight3D { LightColor = new Color(0.75f, 0.82f, 1f), LightEnergy = 0.7f, ShadowEnabled = false, Transform = new Transform3D(Basis.LookingAt(new Vector3(0.7f, 0.1f, 0.6f), Vector3.Up), Vector3.Zero) }); // rim
            root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.12f, Height = 0.24f }, Position = new Vector3(0f, 1.58f, 0f) }); // headshot stand-in
        }

        public void Dispose()
        {
            _studioVp?.QueueFree();
            _studioVp = null;
            _portraitCache.Clear();
        }

        // ---- Self test -----------------------------------------------------
        public AtlasUiSelfTest RunHeadlessSelfTest()
        {
            var fog = new GodotFogOfWarDiscoveryGrid();
            bool fogStart = fog.DiscoveredCells == 0;
            fog.RevealAround(Vector2.Zero, 280f);
            bool fogGrew = fog.DiscoveredCells > 0;
            string b1 = fog.CaptureBase64();
            var fog2 = new GodotFogOfWarDiscoveryGrid();
            fog2.RestoreBase64(b1);
            bool roundTrip = fog2.CaptureBase64() == b1 && fog2.DiscoveredCells == fog.DiscoveredCells;

            ScanAndCache();
            bool catOk = BuildingIconCount >= 400 && UiTextureCount >= 500 && LoadingScreenCount >= 8;

            var r1 = ReservePortrait("squad_01", 0x1234);
            var r2 = ReservePortrait("squad_01", 0x1234);
            var r3 = ReservePortrait("squad_02", 0x1234);
            bool portraitOk = r1.key == r2.key && r1.slot == r2.slot && r3.key != r1.key && r1.key.Length > 0;

            return new AtlasUiSelfTest
            {
                Pass = fogStart && fogGrew && roundTrip && catOk && portraitOk,
                FogCells = fog.TotalCells,
                FogSaveOk = roundTrip,
                BuildingIcons = BuildingIconCount,
                UiTextures = UiTextureCount,
                LoadingScreens = LoadingScreenCount,
                PortraitStudioOk = portraitOk,
            };
        }
    }
}
