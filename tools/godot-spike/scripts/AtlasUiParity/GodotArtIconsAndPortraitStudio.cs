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
        readonly Dictionary<string, ImageTexture> _textureCache = new(StringComparer.OrdinalIgnoreCase);
        readonly Random _rng = new();
        readonly bool _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        SubViewport _studioVp;
        StandardMaterial3D _bustSkinMat, _bustHairMat, _bustCoatMat;

        public int BuildingIconCount => _buildingIcons.Count;
        public int UiTextureCount => _uiIcons.Count;
        public int LoadingScreenCount => _loadingScreens.Count;
        public int CachedTextureCount => _textureCache.Count;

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
            if (_textureCache.TryGetValue(path, out var cached) && cached != null) return cached;
            var img = new Image();
            if (img.Load(path) != Error.Ok) return null;
            var tex = ImageTexture.CreateFromImage(img);
            _textureCache[path] = tex;
            return tex;
        }

        public ImageTexture TryResolveBuildingIcon(string preferredKey, params string[] fallbacks)
        {
            if (_buildingIcons.Count == 0) ScanAndCache();
            if (TryGetBuildingIcon(preferredKey, out var exact))
            {
                var tex = TryLoadTexture(exact);
                if (tex != null) return tex;
            }
            if (fallbacks != null)
            {
                for (int i = 0; i < fallbacks.Length; i++)
                {
                    if (TryGetBuildingIcon(fallbacks[i], out var fbPath))
                    {
                        var tex = TryLoadTexture(fbPath);
                        if (tex != null) return tex;
                    }
                }
            }
            if (!string.IsNullOrWhiteSpace(preferredKey))
            {
                foreach (var kv in _buildingIcons)
                {
                    if (kv.Key.IndexOf(preferredKey, StringComparison.OrdinalIgnoreCase) >= 0)
                        return TryLoadTexture(kv.Value);
                }
            }
            return null;
        }

        public ImageTexture TryLoadUiIconTexture(string key) =>
            TryGetUiIcon(key, out var path) ? TryLoadTexture(path) : null;

        public ImageTexture TryLoadRandomLoadingTexture()
        {
            if (_loadingScreens.Count == 0) ScanAndCache();
            return TryLoadTexture(GetRandomLoadingScreenPath());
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
            ApplyAppearanceToBust(appearanceHash);
            _studioVp.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            var img = _studioVp.GetTexture()?.GetImage();
            if (img == null) return null;
            tex = ImageTexture.CreateFromImage(img);
            _portraitCache[key] = tex;
            return tex;
        }

        void ApplyAppearanceToBust(int hash)
        {
            int h = Math.Abs(hash);
            Color[] skins = { new(0.86f, 0.72f, 0.60f), new(0.76f, 0.58f, 0.44f), new(0.56f, 0.39f, 0.28f), new(0.90f, 0.78f, 0.68f) };
            Color[] hairs = { new(0.12f, 0.09f, 0.07f), new(0.32f, 0.20f, 0.12f), new(0.54f, 0.42f, 0.24f), new(0.24f, 0.24f, 0.26f) };
            Color[] coats = { new(0.16f, 0.20f, 0.24f), new(0.26f, 0.22f, 0.18f), new(0.20f, 0.26f, 0.20f), new(0.36f, 0.14f, 0.16f) };
            if (_bustSkinMat != null) _bustSkinMat.AlbedoColor = skins[h % skins.Length];
            if (_bustHairMat != null) _bustHairMat.AlbedoColor = hairs[(h / 4) % hairs.Length];
            if (_bustCoatMat != null) _bustCoatMat.AlbedoColor = coats[(h / 16) % coats.Length];
        }

        void EnsureStudio(Node host)
        {
            if (_studioVp != null) return;
            _studioVp = new SubViewport
            {
                Size = new Vector2I(PortraitSize, PortraitSize),
                OwnWorld3D = true,
                TransparentBg = false,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            };
            host.AddChild(_studioVp);
            var root = new Node3D();
            _studioVp.AddChild(root);
            root.AddChild(new WorldEnvironment
            {
                Environment = new Godot.Environment
                {
                    BackgroundMode = Godot.Environment.BGMode.Color,
                    BackgroundColor = new Color(0.05f, 0.055f, 0.07f),
                    AmbientLightSource = Godot.Environment.AmbientSource.Color,
                    AmbientLightEnergy = 0.55f
                }
            });
            var camEye = new Vector3(0.06f, 1.62f, 0.92f);
            root.AddChild(new Camera3D { Fov = 34f, Current = true, Transform = new Transform3D(Basis.LookingAt((new Vector3(0f, 1.56f, 0f) - camEye).Normalized(), Vector3.Up), camEye) });
            root.AddChild(new DirectionalLight3D { LightEnergy = 1.45f, ShadowEnabled = false, Transform = new Transform3D(Basis.LookingAt(new Vector3(-0.6f, -0.4f, -0.7f), Vector3.Up), Vector3.Zero) });
            root.AddChild(new DirectionalLight3D { LightColor = new Color(0.85f, 0.25f, 0.28f), LightEnergy = 0.80f, ShadowEnabled = false, Transform = new Transform3D(Basis.LookingAt(new Vector3(0.75f, 0.12f, 0.55f), Vector3.Up), Vector3.Zero) });

            _bustSkinMat = new StandardMaterial3D { AlbedoColor = new Color(0.84f, 0.68f, 0.56f), Roughness = 0.68f };
            _bustHairMat = new StandardMaterial3D { AlbedoColor = new Color(0.14f, 0.10f, 0.08f), Roughness = 0.82f };
            _bustCoatMat = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.20f, 0.24f), Roughness = 0.78f };

            root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.115f, Height = 0.25f }, MaterialOverride = _bustSkinMat, Position = new Vector3(0f, 1.60f, 0f) });
            root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.122f, Height = 0.16f }, MaterialOverride = _bustHairMat, Position = new Vector3(0f, 1.66f, -0.02f) });
            root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.048f, BottomRadius = 0.056f, Height = 0.11f }, MaterialOverride = _bustSkinMat, Position = new Vector3(0f, 1.46f, 0f) });
            root.AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.16f, Height = 0.42f }, MaterialOverride = _bustCoatMat, Position = new Vector3(0f, 1.29f, -0.01f), Rotation = new Vector3(0f, 0f, Mathf.Pi * 0.5f) });
        }

        public void Dispose()
        {
            _studioVp?.QueueFree();
            _studioVp = null;
            _portraitCache.Clear();
            _textureCache.Clear();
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
            bool artDecodeOk = TryResolveBuildingIcon("SM_Wood_Wall_root") != null && TryLoadRandomLoadingTexture() != null;

            var r1 = ReservePortrait("squad_01", 0x1234);
            var r2 = ReservePortrait("squad_01", 0x1234);
            var r3 = ReservePortrait("squad_02", 0x1234);
            bool portraitOk = r1.key == r2.key && r1.slot == r2.slot && r3.key != r1.key && r1.key.Length > 0;

            return new AtlasUiSelfTest
            {
                Pass = fogStart && fogGrew && roundTrip && catOk && artDecodeOk && portraitOk,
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
