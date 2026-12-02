// GodotSeedPickerView.cs — Step 02 / WORLD SEED view (Crimson Containment Style 05).
// Strictly matches docs/agents/ui-toolkit-crimson.md §1.4: Seed selector, interactive relief+vector
// map, Spawn Pin quick settlements, and Outbreak Rules (NO Map Size, NO Climate).

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSeedPickerView : Control
    {
        private static readonly string[] PresetSeeds = { "seed-1", "seed-2", "seed-3", "seed-7", "seed-42" };
        private static readonly string[] MapStyleLabels = { "ILLUSTRATED", "TACTICAL", "ATLAS" };
        private static readonly string[] EscalationModes = { "Slow", "Standard (Stage I -> V)", "Rapid Collapse" };
        private static readonly string[] DensityModes = { "Low", "Normal", "High", "Overwhelming" };
        private static readonly string[] ScarcityModes = { "Abundant", "Balanced", "Scarce" };

        public event Action BackScenarioRequested;
        public event Action<GodotNewWorldConfig> NextCreatorRequested;

        private readonly Button[] _seedBtns = new Button[PresetSeeds.Length];
        private readonly Button[] _styleBtns = new Button[MapStyleLabels.Length];
        private readonly Button[] _layerBtns = new Button[GodotSeedMapControl.LayerLabels.Length];
        private readonly Button[] _escalationBtns = new Button[EscalationModes.Length];
        private readonly Button[] _densityBtns = new Button[DensityModes.Length];
        private readonly Button[] _scarcityBtns = new Button[ScarcityModes.Length];
        private readonly Random _rng = new();

        private string _repoRoot = "", _liveSeedLabel = "seed-1";
        private LoadedWorldSimScene _liveScene;
        private GodotNewWorldConfig _config;
        private GodotSeedMapControl _map;
        private VBoxContainer _sitesList;
        private Label _spawnReadout, _countsPill;
        private bool _mapLoaded;

        public void Initialize(string repoRoot, GodotNewWorldConfig config)
        {
            _repoRoot = repoRoot ?? "";
            _config = config ?? new GodotNewWorldConfig();
            Name = "GodotSeedPickerView";
            SetAnchorsPreset(LayoutPreset.FullRect);

            var bg = new ColorRect { Color = GodotCrimsonTheme.Obsidian, MouseFilter = MouseFilterEnum.Ignore };
            bg.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(bg);

            var rootVBox = new VBoxContainer();
            rootVBox.SetAnchorsPreset(LayoutPreset.FullRect);
            rootVBox.AddThemeConstantOverride("separation", 0);
            AddChild(rootVBox);

            rootVBox.AddChild(BuildStepperBar());
            rootVBox.AddChild(BuildMainColumns());
            rootVBox.AddChild(BuildFooterBar());

            SelectEscalation(Math.Max(0, Array.IndexOf(EscalationModes, _config.StageEscalation)));
            SelectDensity(Math.Max(0, Array.IndexOf(DensityModes, _config.InfectedDensity)));
            SelectScarcity(Math.Max(0, Array.IndexOf(ScarcityModes, _config.LootScarcity)));
            SelectMapStyle(0);
            if (string.IsNullOrWhiteSpace(_config.SeedId)) _config.SeedId = PresetSeeds[0];
        }

        public void BindLiveWorld(LoadedWorldSimScene scene, string liveSeedLabel)
        {
            _liveScene = scene;
            _liveSeedLabel = string.IsNullOrWhiteSpace(liveSeedLabel) ? "seed-1" : liveSeedLabel;
            if (_mapLoaded && _map != null && scene != null
                && GodotTopographicMapCache.NormalizeSeedId(_config?.SeedId) == GodotTopographicMapCache.NormalizeSeedId(_liveSeedLabel))
            {
                _map.BindLiveWorldScene(scene);
                _countsPill.Text = $"{_config.SeedId.ToUpperInvariant()}  //  {_map.CountsText}  ·  Scroll Zoom · Drag Pan · Click Pin";
            }
        }

        public void EnsureMapLoaded()
        {
            if (_mapLoaded) return;
            _mapLoaded = true;
            SelectSeed(string.IsNullOrWhiteSpace(_config?.SeedId) ? PresetSeeds[0] : _config.SeedId);
        }

        private static Control BuildStepperBar()
        {
            var bar = new PanelContainer { CustomMinimumSize = new Vector2(0, 48) };
            bar.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 0, 24, 10));
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 18);
            row.AddChild(GodotCrimsonTheme.MakeLabel("NEW WORLD //", 12, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("01  START SCENARIO", false));
            row.AddChild(GodotCrimsonTheme.MakeLabel("→", 13, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("02  WORLD SEED", true));
            row.AddChild(GodotCrimsonTheme.MakeLabel("→", 13, GodotCrimsonTheme.Muted));
            row.AddChild(MakeStepBadge("03  SURVIVORS", false));
            bar.AddChild(row);
            return bar;
        }

        private static Control MakeStepBadge(string text, bool active)
        {
            var pill = new PanelContainer();
            pill.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(
                active ? GodotCrimsonTheme.CrimsonFill : GodotCrimsonTheme.PanelCard,
                active ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.HairlineSoft, 1, 2, 12, 4, active ? 3 : 1));
            pill.AddChild(GodotCrimsonTheme.MakeLabel(text, 12, active ? Colors.White : GodotCrimsonTheme.Muted));
            return pill;
        }

        private Control BuildMainColumns()
        {
            var hbox = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
            hbox.AddThemeConstantOverride("separation", 14);

            var leftWrap = new MarginContainer { CustomMinimumSize = new Vector2(396, 0) };
            leftWrap.AddThemeConstantOverride("margin_left", 16);
            leftWrap.AddThemeConstantOverride("margin_top", 12);
            leftWrap.AddThemeConstantOverride("margin_bottom", 12);
            leftWrap.AddChild(BuildLeftColumn());
            hbox.AddChild(leftWrap);

            var rightWrap = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            rightWrap.AddThemeConstantOverride("margin_right", 16);
            rightWrap.AddThemeConstantOverride("margin_top", 12);
            rightWrap.AddThemeConstantOverride("margin_bottom", 12);
            rightWrap.AddChild(BuildMapStage());
            hbox.AddChild(rightWrap);
            return hbox;
        }

        private Control BuildLeftColumn()
        {
            var panel = new PanelContainer { CustomMinimumSize = new Vector2(380, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
            panel.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelBg, GodotCrimsonTheme.Hairline, 1, 2, 14, 12, 3));
            var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
            panel.AddChild(scroll);

            var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            col.AddThemeConstantOverride("separation", 7);
            scroll.AddChild(col);

            col.AddChild(GodotCrimsonTheme.MakeLabel("02 // WORLD SEED CARTOGRAPHY", 12, GodotCrimsonTheme.CrimsonBright));
            var seedGrid = new GridContainer { Columns = 3 };
            seedGrid.AddThemeConstantOverride("h_separation", 6); seedGrid.AddThemeConstantOverride("v_separation", 6);
            for (var i = 0; i < PresetSeeds.Length; i++)
            {
                var sid = PresetSeeds[i];
                var btn = GodotCrimsonTheme.MakeCompactButton(sid.ToUpperInvariant(), false, 11, 29);
                btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                btn.Pressed += () => SelectSeed(sid);
                _seedBtns[i] = btn;
                seedGrid.AddChild(btn);
            }
            var randBtn = GodotCrimsonTheme.MakeCompactButton("RANDOM", false, 11, 29);
            randBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            randBtn.Pressed += () => SelectSeed(PresetSeeds[_rng.Next(PresetSeeds.Length)]);
            seedGrid.AddChild(randBtn);
            col.AddChild(seedGrid);

            col.AddChild(GodotCrimsonTheme.MakeHairline());
            col.AddChild(GodotCrimsonTheme.MakeLabel("SELECTED SPAWN PIN", 11, GodotCrimsonTheme.Muted));
            _spawnReadout = GodotCrimsonTheme.MakeLabel("Westbridge Suburbs", 13, GodotCrimsonTheme.Bone);
            col.AddChild(_spawnReadout);

            col.AddChild(GodotCrimsonTheme.MakeLabel("ALL SETTLEMENTS", 11, GodotCrimsonTheme.Muted));
            var sitesScroll = new ScrollContainer
            {
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                CustomMinimumSize = new Vector2(0, 176)
            };
            _sitesList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _sitesList.AddThemeConstantOverride("separation", 4);
            sitesScroll.AddChild(_sitesList);
            col.AddChild(sitesScroll);

            col.AddChild(GodotCrimsonTheme.MakeHairline());
            col.AddChild(GodotCrimsonTheme.MakeLabel("OUTBREAK RULES // STAGE ESCALATION", 11, GodotCrimsonTheme.Muted));
            AddSelectorRow(col, EscalationModes, _escalationBtns, SelectEscalation, 1);
            col.AddChild(GodotCrimsonTheme.MakeLabel("INFECTED DENSITY", 11, GodotCrimsonTheme.Muted));
            AddSelectorRow(col, DensityModes, _densityBtns, SelectDensity, 2);
            col.AddChild(GodotCrimsonTheme.MakeLabel("LOOT SCARCITY", 11, GodotCrimsonTheme.Muted));
            AddSelectorRow(col, ScarcityModes, _scarcityBtns, SelectScarcity, 3);
            return panel;
        }

        private static void AddSelectorRow(VBoxContainer parent, string[] labels, Button[] target, Action<int> onPick, int cols)
        {
            var grid = new GridContainer { Columns = cols };
            grid.AddThemeConstantOverride("h_separation", 6); grid.AddThemeConstantOverride("v_separation", 5);
            for (var i = 0; i < labels.Length; i++)
            {
                var idx = i;
                var btn = GodotCrimsonTheme.MakeCompactButton(labels[i], false, 11, 27);
                btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                btn.Pressed += () => onPick(idx);
                target[i] = btn;
                grid.AddChild(btn);
            }
            parent.AddChild(grid);
        }

        private Control BuildMapStage()
        {
            var frame = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            frame.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.Obsidian, GodotCrimsonTheme.Hairline, 1, 2, 0, 0));
            var host = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            frame.AddChild(host);

            _map = new GodotSeedMapControl();
            _map.SetAnchorsPreset(LayoutPreset.FullRect);
            _map.SiteSelected += OnMapSiteSelected;
            host.AddChild(_map);

            var topBar = new HBoxContainer { Position = new Vector2(12, 12) };
            topBar.AddThemeConstantOverride("separation", 6);
            for (var i = 0; i < MapStyleLabels.Length; i++)
            {
                var idx = i;
                var btn = GodotCrimsonTheme.MakeCompactButton(MapStyleLabels[i], i == 0, 11, 28);
                btn.Pressed += () => SelectMapStyle(idx);
                _styleBtns[i] = btn;
                topBar.AddChild(btn);
            }
            var resetBtn = GodotCrimsonTheme.MakeCompactButton("RESET ZOOM", false, 11, 28);
            resetBtn.Pressed += () => _map.ResetView();
            topBar.AddChild(resetBtn);
            host.AddChild(topBar);

            var layerBar = new HBoxContainer { Position = new Vector2(12, 46) };
            layerBar.AddThemeConstantOverride("separation", 5);
            for (var i = 0; i < GodotSeedMapControl.LayerLabels.Length; i++)
            {
                var idx = i;
                var btn = GodotCrimsonTheme.MakeCompactButton(GodotSeedMapControl.LayerLabels[i], true, 10, 24);
                btn.Pressed += () => { var on = _map.ToggleLayer(idx); GodotCrimsonTheme.ApplyButtonTheme(btn, on, 10, 8, 3); };
                _layerBtns[i] = btn;
                layerBar.AddChild(btn);
            }
            host.AddChild(layerBar);

            var countsCard = new PanelContainer { AnchorTop = 1f, AnchorBottom = 1f, OffsetLeft = 12, OffsetBottom = -12, OffsetTop = -44, OffsetRight = 560 };
            countsCard.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 2, 12, 6, 3));
            _countsPill = GodotCrimsonTheme.MakeLabel("LOADING CARTOGRAPHY...", 12, GodotCrimsonTheme.Bone);
            countsCard.AddChild(_countsPill);
            host.AddChild(countsCard);
            return frame;
        }

        private Control BuildFooterBar()
        {
            var bar = new PanelContainer { CustomMinimumSize = new Vector2(0, 62) };
            bar.AddThemeStyleboxOverride("panel", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 0, 24, 10));
            var row = new HBoxContainer();

            var backBtn = GodotCrimsonTheme.MakeNavButton("←  START SCENARIO", false, null, 13);
            backBtn.CustomMinimumSize = new Vector2(200, 40); backBtn.Alignment = HorizontalAlignment.Center;
            backBtn.Pressed += () => BackScenarioRequested?.Invoke();

            var nextBtn = GodotCrimsonTheme.MakeNavButton("NEXT: SURVIVORS  →", true, null, 14);
            nextBtn.CustomMinimumSize = new Vector2(240, 42); nextBtn.Alignment = HorizontalAlignment.Center;
            nextBtn.Pressed += () => NextCreatorRequested?.Invoke(_config);

            row.AddChild(backBtn);
            row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
            row.AddChild(nextBtn);
            bar.AddChild(row);
            return bar;
        }

        private void SelectSeed(string seedId)
        {
            _config.SeedId = seedId;
            for (var i = 0; i < _seedBtns.Length; i++)
                GodotCrimsonTheme.ApplyButtonTheme(_seedBtns[i], PresetSeeds[i].Equals(seedId, StringComparison.OrdinalIgnoreCase), 11, 8, 4);

            var matchLive = _liveScene != null
                && GodotTopographicMapCache.NormalizeSeedId(seedId) == GodotTopographicMapCache.NormalizeSeedId(_liveSeedLabel);
            _map.LoadSeed(_repoRoot, seedId, matchLive ? _liveScene : null);
            _countsPill.Text = $"{seedId.ToUpperInvariant()}  //  {_map.CountsText}  ·  Scroll Zoom · Drag Pan · Click Pin";
            RebuildQuickSites();
            if (_map.Sites.Count > 0) OnMapSiteSelected(_map.Sites[0].Name, new Vector2(_map.Sites[0].NormX, _map.Sites[0].NormZ), _map.Sites[0].Type);
        }

        private void RebuildQuickSites()
        {
            for (var i = _sitesList.GetChildCount() - 1; i >= 0; i--) { var ch = _sitesList.GetChild(i); _sitesList.RemoveChild(ch); ch.QueueFree(); }
            for (var i = 0; i < _map.Sites.Count; i++)
            {
                var site = _map.Sites[i];
                var btn = GodotCrimsonTheme.MakeCompactButton($"{site.Name}  ·  {site.Type}", i == 0, 11, 26);
                btn.Alignment = HorizontalAlignment.Left;
                btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                btn.Pressed += () => _map.SelectSiteByName(site.Name, true);
                _sitesList.AddChild(btn);
            }
        }

        private void OnMapSiteSelected(string siteName, Vector2 normXZ, string siteType)
        {
            _config.SpawnPinName = siteName;
            _config.SpawnNormXZ = normXZ;
            _spawnReadout.Text = $"{siteName} ({siteType})  ·  [{normXZ.X:F2}, {normXZ.Y:F2}]";
            var prefix = $"{siteName}  ·  ";
            for (var i = 0; i < _sitesList.GetChildCount(); i++)
                if (_sitesList.GetChild(i) is Button b)
                    GodotCrimsonTheme.ApplyButtonTheme(b, b.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase), 11, 6, 3);
        }

        private void SelectMapStyle(int style) { _map.MapStyle = style; HighlightGroup(_styleBtns, style, 10); }
        private void SelectEscalation(int idx) { _config.StageEscalation = EscalationModes[idx]; HighlightGroup(_escalationBtns, idx, 8); }
        private void SelectDensity(int idx) { _config.InfectedDensity = DensityModes[idx]; HighlightGroup(_densityBtns, idx, 8); }
        private void SelectScarcity(int idx) { _config.LootScarcity = ScarcityModes[idx]; HighlightGroup(_scarcityBtns, idx, 8); }

        private static void HighlightGroup(Button[] group, int activeIdx, int padH)
        {
            for (var i = 0; i < group.Length; i++) GodotCrimsonTheme.ApplyButtonTheme(group[i], i == activeIdx, 11, padH, 4);
        }
    }
}
