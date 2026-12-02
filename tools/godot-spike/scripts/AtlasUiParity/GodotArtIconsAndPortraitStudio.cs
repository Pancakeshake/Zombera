// G54 2D Art catalog (BuildingIcons / UI textures / loading screens) + live 3D UMA portrait studio
// (#04 A3, #07, #08 A1) + unified ItemPreviews catalog (#09 A2, #10).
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
        const int MaxLivePortraitViewports = 16;

        readonly Dictionary<string, string> _buildingIcons = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _uiIcons = new(StringComparer.OrdinalIgnoreCase);
        readonly List<string> _loadingScreens = new();
        readonly Dictionary<string, int> _portraitSlots = new();
        readonly Dictionary<string, ImageTexture> _portraitCache = new();
        readonly Dictionary<string, SubViewport> _livePortraitVps = new();
        readonly Queue<string> _liveVpOrder = new();
        readonly Dictionary<string, ImageTexture> _textureCache = new(StringComparer.OrdinalIgnoreCase);
        readonly Random _rng = new();
        readonly bool _isHeadless = GodotLiveCharacterStudio.IsHeadless;

        Node _portraitHostRoot;
        GodotItemPreviewCatalog _itemPreviews;

        public int BuildingIconCount => _buildingIcons.Count;
        public int UiTextureCount => _uiIcons.Count;
        public int LoadingScreenCount => _loadingScreens.Count;
        public int CachedTextureCount => _textureCache.Count;
        public GodotItemPreviewCatalog ItemPreviews => _itemPreviews ??= new GodotItemPreviewCatalog(this);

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
                map[Path.GetFileNameWithoutExtension(f)] = f;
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
            const string full = @"A:\Zombera\Assets\02_Shared\Art";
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
                foreach (var kv in dto.Building) { if (!File.Exists(kv.Value)) return false; break; }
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

        // ---- Live 3D UMA portrait studio (SubViewport, never black) --------
        public string PortraitCacheKey(string unitId, int appearanceHash) => $"{unitId}#{appearanceHash:X8}";

        /// <summary>Reserve a stable portrait slot/cache key. Headless returns deterministic placeholder metadata.</summary>
        public (string key, int slot, int size, bool placeholder) ReservePortrait(string unitId, int appearanceHash)
        {
            var key = PortraitCacheKey(unitId, appearanceHash);
            if (!_portraitSlots.TryGetValue(key, out int slot)) { slot = _portraitSlots.Count; _portraitSlots[key] = slot; }
            return (key, slot, PortraitSize, _isHeadless || !_portraitCache.ContainsKey(key));
        }

        /// <summary>Live 3D UMA headshot for legacy hash-keyed callers. Never caches an unrendered black frame; null in headless.</summary>
        public Texture2D GetPortrait(Node host, string unitId, int appearanceHash)
        {
            var key = PortraitCacheKey(unitId, appearanceHash);
            ReservePortrait(unitId, appearanceHash);
            if (_portraitCache.TryGetValue(key, out var snap) && snap != null) return snap;
            if (_isHeadless || host == null) return null;
            var draft = GodotLiveCharacterStudio.SynthesizeDraftFromHash(unitId, appearanceHash);
            return GetOrCreateLivePortraitTexture(host, key, draft, null);
        }

        /// <summary>Live 3D UMA headshot for an actual GodotSurvivorDraft (real hair, skin, jacket, gender). Never returns all-black.</summary>
        public Texture2D GetDraftPortraitTexture(Node host, GodotSurvivorDraft draft, int slotIdx, ZomberaAssetPaths paths = null)
        {
            draft ??= new GodotSurvivorDraft();
            var key = GodotLiveCharacterStudio.ComputeDraftKey(draft, slotIdx);
            ReservePortrait($"draft_{slotIdx}", key.GetHashCode(StringComparison.Ordinal));
            if (_portraitCache.TryGetValue(key, out var snap) && snap != null) return snap;
            if (_isHeadless || host == null) return null;
            return GetOrCreateLivePortraitTexture(host, key, draft, paths);
        }

        /// <summary>Creates an embeddable live 3D UMA headshot SubViewportContainer for Character Creator / Squad cards.</summary>
        public GodotLiveHeadshotWidget CreateLiveHeadshotControl(
            GodotSurvivorDraft draft, ZomberaAssetPaths paths = null, int sizePx = PortraitSize) =>
            GodotLiveCharacterStudio.CreateLiveHeadshotControl(draft, paths, sizePx);

        Texture2D GetOrCreateLivePortraitTexture(Node host, string key, GodotSurvivorDraft draft, ZomberaAssetPaths paths)
        {
            if (_livePortraitVps.TryGetValue(key, out var existing) && existing != null && GodotObject.IsInstanceValid(existing))
                return existing.GetTexture();

            EnsurePortraitHostRoot(host);
            TrimLivePortraitPool();

            var resolved = GodotLiveCharacterStudio.ResolvePaths(paths, host);
            var vp = GodotLiveCharacterStudio.CreateHeadshotSubViewport(draft, resolved, PortraitSize, imgTex =>
            {
                if (imgTex != null) _portraitCache[key] = imgTex;
            });
            _portraitHostRoot.AddChild(vp);
            _livePortraitVps[key] = vp;
            _liveVpOrder.Enqueue(key);
            return vp.GetTexture();
        }

        void EnsurePortraitHostRoot(Node host)
        {
            if (_portraitHostRoot != null && GodotObject.IsInstanceValid(_portraitHostRoot)) return;
            _portraitHostRoot = new Node { Name = "LivePortraitStudioPool" };
            host.AddChild(_portraitHostRoot);
        }

        void TrimLivePortraitPool()
        {
            while (_liveVpOrder.Count >= MaxLivePortraitViewports)
            {
                var oldest = _liveVpOrder.Dequeue();
                if (_livePortraitVps.TryGetValue(oldest, out var oldVp))
                {
                    _livePortraitVps.Remove(oldest);
                    if (oldVp != null && GodotObject.IsInstanceValid(oldVp)) oldVp.QueueFree();
                }
            }
        }

        public void Dispose()
        {
            foreach (var kv in _livePortraitVps)
                if (kv.Value != null && GodotObject.IsInstanceValid(kv.Value)) kv.Value.QueueFree();
            _livePortraitVps.Clear();
            _liveVpOrder.Clear();
            if (_portraitHostRoot != null && GodotObject.IsInstanceValid(_portraitHostRoot)) _portraitHostRoot.QueueFree();
            _portraitHostRoot = null;
            _portraitCache.Clear();
            _textureCache.Clear();
            _itemPreviews?.ClearCache();
            GodotLiveCharacterStudio.ResetCache();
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
            bool reserveOk = r1.key == r2.key && r1.slot == r2.slot && r3.key != r1.key && r1.key.Length > 0;
            bool draftSafe = GetDraftPortraitTexture(null, new GodotSurvivorDraft(), 0) == null;
            bool paperdollOk = RunPaperdollHeadlessCheck();
            bool iconsOk = RunItemIconsHeadlessCheck();
            bool portraitOk = reserveOk && draftSafe && paperdollOk && iconsOk;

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

        static bool RunPaperdollHeadlessCheck()
        {
            var pd = new GodotEquipmentPaperdollWidget();
            try
            {
                var draft = new GodotSurvivorDraft { Name = "Test", HairColorHex = "#332211", JacketColorHex = "#2d3d2f" };
                var equipped = new Dictionary<string, string> { ["Torso"] = "Field Parka", ["Primary"] = "Fire_Axe", ["Sidearm"] = "Glock" };
                pd.SyncSurvivorAndEquipment(draft, equipped, null);
                bool eqOk = pd.LastTorsoEquipped && pd.AttachedGarmentCount == 1 && pd.AttachedWeaponCount == 2;
                var stripped = new Dictionary<string, string> { ["Torso"] = "Empty", ["Primary"] = "Empty", ["Sidearm"] = "Empty" };
                pd.SyncSurvivorAndEquipment(draft, stripped, null);
                bool unEqOk = !pd.LastTorsoEquipped && pd.AttachedGarmentCount == 0 && pd.AttachedWeaponCount == 0;
                return eqOk && unEqOk;
            }
            finally { pd.Free(); }
        }

        bool RunItemIconsHeadlessCheck()
        {
            string[] samples = { "Glock", "Fire_Axe", "9mm rounds", "Ammo 12Gauge", "Bandage", "Splint", "Cash", "Canned food", "Spiked Bat", "Machete", "Spear", "Repair Blade" };
            for (var i = 0; i < samples.Length; i++)
            {
                var tex = ItemPreviews.GetItemIcon(samples[i], 64);
                if (tex == null || !GodotLiveCharacterStudio.IsImageNonBlack(tex.GetImage())) return false;
            }
            return true;
        }
    }

    /// <summary>Live 3D SubViewport headshot control rendering the actual UMA survivor and freezing at 0ms GPU cost.</summary>
    public sealed partial class GodotLiveHeadshotWidget : SubViewportContainer
    {
        private SubViewport _vp;
        private string _lastKey = "";

        public Texture2D GetViewportTexture() => _vp?.GetTexture();

        public void Configure(GodotSurvivorDraft draft, ZomberaAssetPaths paths, int sizePx = 128)
        {
            var sz = Math.Clamp(sizePx, 48, 512);
            Stretch = true; CustomMinimumSize = new Vector2(sz, sz); MouseFilter = MouseFilterEnum.Ignore;
            if (GodotLiveCharacterStudio.IsHeadless) return;
            _vp = GodotLiveCharacterStudio.CreateHeadshotSubViewport(draft, paths, sz);
            _lastKey = GodotLiveCharacterStudio.ComputeDraftKey(draft, 0);
            AddChild(_vp);
        }

        public void SetDraft(GodotSurvivorDraft draft, ZomberaAssetPaths paths = null)
        {
            var key = GodotLiveCharacterStudio.ComputeDraftKey(draft, 0);
            if (key == _lastKey || _vp == null) return;
            _lastKey = key;
            var actorHost = _vp.GetNodeOrNull<Node3D>("HeadshotRigRoot/ActorHost");
            var cam = _vp.GetNodeOrNull<Camera3D>("HeadshotRigRoot/HeadshotCamera");
            if (actorHost == null || cam == null) return;
            for (var i = actorHost.GetChildCount() - 1; i >= 0; i--) { var c = actorHost.GetChild(i); actorHost.RemoveChild(c); c.QueueFree(); }
            var headY = GodotLiveCharacterStudio.PopulateHeadshotActor(actorHost, draft ?? new GodotSurvivorDraft(), GodotLiveCharacterStudio.ResolvePaths(paths));
            GodotLiveCharacterStudio.FrameHeadshotCamera(cam, headY);
            RequestReRender();
        }

        public void RequestReRender() => _vp?.GetNodeOrNull<HeadshotRenderGovernor>("HeadshotGov")?.ReArm();
    }

    internal sealed partial class HeadshotRenderGovernor : Node
    {
        private SubViewport _vp;
        private Action<ImageTexture> _onReady;
        private int _framesLeft = 4, _retriesLeft = 16;
        private bool _done;

        public void Bind(SubViewport vp, Action<ImageTexture> onReady) { _vp = vp; _onReady = onReady; ReArm(); }
        public void ReArm() { _framesLeft = 4; _retriesLeft = 16; _done = false; if (_vp != null) _vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Always; }

        public override void _Process(double delta)
        {
            if (_done || _vp == null || !IsInsideTree()) return;
            if (_framesLeft > 0) { _framesLeft--; return; }
            var img = _vp.GetTexture()?.GetImage();
            if (GodotLiveCharacterStudio.IsImageNonBlack(img))
            { _vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled; _done = true; if (_onReady != null) _onReady(ImageTexture.CreateFromImage(img)); return; }
            if (--_retriesLeft <= 0) { _vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled; _done = true; }
        }
    }
}
