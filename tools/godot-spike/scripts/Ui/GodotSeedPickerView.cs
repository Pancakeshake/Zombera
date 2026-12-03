// GodotSeedPickerView.cs — Step 02 / WORLD SEED view (Crimson Containment Style 05).
// Interactive relief+vector map paired with wealth-gated Towns & physical Homes selection,
// clickable property pins, live Step 01 wealth-gate sync, and Outbreak Rules.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSeedPickerView : Control
    {
        private static readonly string[] PresetSeeds = { "seed-1", "seed-2", "seed-3", "seed-7", "seed-42" };
        private static readonly string[] MapStyleLabels = { "ILLUSTRATED", "TACTICAL", "ATLAS" };
        private static readonly string[] EscalationModes = { "Slow", "Standard (Stage I -> V)", "Rapid Collapse" };
        private static readonly string[] DensityModes = { "Low", "Normal", "High", "Overwhelming" };
        private static readonly string[] ScarcityModes = { "Abundant", "Balanced", "Scarce" };

        private static readonly Color LockedBg = new(0.05f, 0.05f, 0.06f, 0.65f);
        private static readonly Color LockedHoverBg = new(0.08f, 0.07f, 0.08f, 0.78f);
        private static readonly Color LockedText = new(0.48f, 0.47f, 0.47f, 0.86f);
        private static readonly Color ExactMatchBg = new(0.07f, 0.11f, 0.09f, 0.94f);
        private static readonly Color ExactMatchHover = new(0.10f, 0.16f, 0.12f, 0.98f);

        public event Action BackScenarioRequested;
        public event Action<GodotNewWorldConfig> NextCreatorRequested;

        public string SelectedTownName => _selectedTown?.Name ?? "";
        public int SelectedBuildingIndex => _selectedProperty?.BuildingIndex ?? -1;

        private readonly Button[] _seedBtns = new Button[PresetSeeds.Length];
        private readonly Button[] _styleBtns = new Button[MapStyleLabels.Length];
        private readonly Button[] _layerBtns = new Button[GodotSeedMapControl.LayerLabels.Length];
        private readonly Button[] _escalationBtns = new Button[EscalationModes.Length];
        private readonly Button[] _densityBtns = new Button[DensityModes.Length];
        private readonly Button[] _scarcityBtns = new Button[ScarcityModes.Length];
        private readonly List<MapPropertyPin> _pinBuffer = new(24);
        private readonly Random _rng = new();

        private string _repoRoot = "", _liveSeedLabel = "seed-1";
        private LoadedWorldSimScene _liveScene;
        private GodotNewWorldConfig _config;
        private GodotSeedMapControl _map;
        private GameStartPropertyCatalog _catalog;
        private GameStartTownEntry _selectedTown;
        private GameStartPropertyEntry _selectedProperty;
        private VBoxContainer _townsList, _homesList;
        private Label _gateBanner, _selectionReadout, _gateHint, _townsHeader, _homesHeader, _countsPill;
        private int _wealthTierIdx = 1;
        private bool _mapLoaded;

        public void Initialize(string repoRoot, GodotNewWorldConfig config)
        {
            _repoRoot = repoRoot ?? "";
            _config = config ?? new GodotNewWorldConfig();
            Name = "GodotSeedPickerView";
            SetAnchorsPreset(LayoutPreset.FullRect);
            var bg = new ColorRect { Color = CT.Obsidian, MouseFilter = MouseFilterEnum.Ignore };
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
            if (!_mapLoaded || _map == null || scene == null) return;
            if (GodotTopographicMapCache.NormalizeSeedId(_config?.SeedId) != GodotTopographicMapCache.NormalizeSeedId(_liveSeedLabel)) return;
            _map.BindLiveWorldScene(scene);
            _countsPill.Text = $"{_config.SeedId.ToUpperInvariant()}  //  {_map.CountsText}  ·  Click Town or Home Pin";
            RebuildCatalogForActiveSeed(true);
        }

        public void EnsureMapLoaded()
        {
            if (!_mapLoaded) { _mapLoaded = true; SelectSeed(string.IsNullOrWhiteSpace(_config?.SeedId) ? PresetSeeds[0] : _config.SeedId); return; }
            RefreshWealthGateFromConfig();
        }

        public void RefreshWealthGateFromConfig()
        {
            _wealthTierIdx = GodotGameStartContract.MatchWealth(_config?.WealthTier).Index;
            UpdateGateBanner();
            ClearGateHint();
            if (_catalog == null || _catalog.Towns.Count == 0) return;
            _selectedTown ??= _catalog.Towns[0];
            ReconcileSelectionWithWealth();
            RebuildTownsList(); RebuildHomesList(); PushTownPropertyPins(); UpdateSelectionReadout();
        }

        private static Control BuildStepperBar()
        {
            var bar = new PanelContainer { CustomMinimumSize = new Vector2(0, 48) };
            bar.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelDeep, CT.Hairline, 1, 0, 24, 10));
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 18);
            row.AddChild(CT.MakeLabel("NEW WORLD //", 12, CT.Muted));
            row.AddChild(MakeStepBadge("01  START SCENARIO", false));
            row.AddChild(CT.MakeLabel("→", 13, CT.Muted));
            row.AddChild(MakeStepBadge("02  WORLD SEED", true));
            row.AddChild(CT.MakeLabel("→", 13, CT.Muted));
            row.AddChild(MakeStepBadge("03  SURVIVORS", false));
            bar.AddChild(row);
            return bar;
        }

        private static Control MakeStepBadge(string text, bool active)
        {
            var pill = new PanelContainer();
            pill.AddThemeStyleboxOverride("panel", CT.MakeBox(active ? CT.CrimsonFill : CT.PanelCard, active ? CT.CrimsonBright : CT.HairlineSoft, 1, 2, 12, 4, active ? 3 : 1));
            pill.AddChild(CT.MakeLabel(text, 12, active ? Colors.White : CT.Muted));
            return pill;
        }

        private Control BuildMainColumns()
        {
            var hbox = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
            hbox.AddThemeConstantOverride("separation", 14);
            hbox.AddChild(WrapMargins(BuildLeftColumn(), 16, 12, 0, 12, 432, false));
            hbox.AddChild(WrapMargins(BuildMapStage(), 0, 12, 16, 12, 0, true));
            return hbox;
        }

        private static MarginContainer WrapMargins(Control child, int l, int t, int r, int b, int minW, bool expandH)
        {
            var m = new MarginContainer { CustomMinimumSize = minW > 0 ? new Vector2(minW, 0) : Vector2.Zero, SizeFlagsHorizontal = expandH ? SizeFlags.ExpandFill : SizeFlags.Fill, SizeFlagsVertical = SizeFlags.ExpandFill };
            if (l > 0) m.AddThemeConstantOverride("margin_left", l); if (t > 0) m.AddThemeConstantOverride("margin_top", t);
            if (r > 0) m.AddThemeConstantOverride("margin_right", r); if (b > 0) m.AddThemeConstantOverride("margin_bottom", b);
            m.AddChild(child);
            return m;
        }

        private Control BuildLeftColumn()
        {
            var panel = new PanelContainer { CustomMinimumSize = new Vector2(416, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
            panel.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelBg, CT.Hairline, 1, 2, 14, 12, 3));
            var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill };
            panel.AddChild(scroll);

            var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            col.AddThemeConstantOverride("separation", 7);
            scroll.AddChild(col);

            col.AddChild(CT.MakeLabel("02 // WORLD SEED CARTOGRAPHY", 12, CT.CrimsonBright));
            col.AddChild(BuildSeedGrid());
            col.AddChild(CT.MakeHairline());
            col.AddChild(BuildSelectionSummaryCard());
            _townsHeader = CT.MakeLabel("TOWNS", 11, CT.Muted);
            col.AddChild(_townsHeader);
            col.AddChild(MakeScrollList(136, out _townsList));
            _homesHeader = CT.MakeLabel("HOMES IN TOWN", 11, CT.Muted);
            col.AddChild(_homesHeader);
            col.AddChild(MakeScrollList(204, out _homesList));
            col.AddChild(CT.MakeHairline());
            col.AddChild(CT.MakeLabel("OUTBREAK RULES // STAGE ESCALATION", 11, CT.Muted));
            AddSelectorRow(col, EscalationModes, _escalationBtns, SelectEscalation, 1);
            col.AddChild(CT.MakeLabel("INFECTED DENSITY", 11, CT.Muted));
            AddSelectorRow(col, DensityModes, _densityBtns, SelectDensity, 2);
            col.AddChild(CT.MakeLabel("LOOT SCARCITY", 11, CT.Muted));
            AddSelectorRow(col, ScarcityModes, _scarcityBtns, SelectScarcity, 3);
            return panel;
        }

        private Control BuildSeedGrid()
        {
            var grid = new GridContainer { Columns = 3 };
            grid.AddThemeConstantOverride("h_separation", 6); grid.AddThemeConstantOverride("v_separation", 6);
            for (var i = 0; i < PresetSeeds.Length; i++) { var sid = PresetSeeds[i]; var btn = CT.MakeCompactButton(sid.ToUpperInvariant(), false, 11, 28); btn.SizeFlagsHorizontal = SizeFlags.ExpandFill; btn.Pressed += () => SelectSeed(sid); _seedBtns[i] = btn; grid.AddChild(btn); }
            var randBtn = CT.MakeCompactButton("RANDOM", false, 11, 28);
            randBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill; randBtn.Pressed += () => SelectSeed(PresetSeeds[_rng.Next(PresetSeeds.Length)]);
            grid.AddChild(randBtn);
            return grid;
        }

        private Control BuildSelectionSummaryCard()
        {
            var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelCard, CT.Hairline, 1, 2, 10, 8, 3));
            var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            box.AddThemeConstantOverride("separation", 4);
            _gateBanner = CT.MakeLabel("WEALTH GATE // WORKING CLASS · UP TO $220,000", 10, CT.HpGood);
            _selectionReadout = CT.MakeLabel("Select a town & home below", 12, CT.Bone);
            _selectionReadout.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _gateHint = CT.MakeLabel("", 10, CT.AmberWarn);
            _gateHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _gateHint.Visible = false;
            box.AddChild(_gateBanner); box.AddChild(_selectionReadout); box.AddChild(_gateHint);
            card.AddChild(box);
            return card;
        }

        private static ScrollContainer MakeScrollList(int heightPx, out VBoxContainer list)
        {
            var sc = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(0, heightPx) };
            list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            list.AddThemeConstantOverride("separation", 4);
            sc.AddChild(list);
            return sc;
        }

        private static void AddSelectorRow(VBoxContainer parent, string[] labels, Button[] target, Action<int> onPick, int cols)
        {
            var grid = new GridContainer { Columns = cols };
            grid.AddThemeConstantOverride("h_separation", 6); grid.AddThemeConstantOverride("v_separation", 5);
            for (var i = 0; i < labels.Length; i++) { var idx = i; var btn = CT.MakeCompactButton(labels[i], false, 11, 27); btn.SizeFlagsHorizontal = SizeFlags.ExpandFill; btn.Pressed += () => onPick(idx); target[i] = btn; grid.AddChild(btn); }
            parent.AddChild(grid);
        }

        private Control BuildMapStage()
        {
            var frame = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            frame.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.Obsidian, CT.Hairline, 1, 2, 0, 0));
            var host = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            frame.AddChild(host);

            _map = new GodotSeedMapControl();
            _map.SetAnchorsPreset(LayoutPreset.FullRect);
            _map.SiteSelected += OnMapSiteSelected;
            _map.PropertyPinClicked += OnMapPropertyPinClicked;
            host.AddChild(_map);

            var topBar = new HBoxContainer { Position = new Vector2(12, 12) };
            topBar.AddThemeConstantOverride("separation", 6);
            for (var i = 0; i < MapStyleLabels.Length; i++) { var idx = i; var btn = CT.MakeCompactButton(MapStyleLabels[i], i == 0, 11, 28); btn.Pressed += () => SelectMapStyle(idx); _styleBtns[i] = btn; topBar.AddChild(btn); }
            var resetBtn = CT.MakeCompactButton("RESET ZOOM", false, 11, 28);
            resetBtn.Pressed += () => _map.ResetView();
            topBar.AddChild(resetBtn); host.AddChild(topBar);

            var layerBar = new HBoxContainer { Position = new Vector2(12, 46) };
            layerBar.AddThemeConstantOverride("separation", 5);
            for (var i = 0; i < GodotSeedMapControl.LayerLabels.Length; i++) { var idx = i; var btn = CT.MakeCompactButton(GodotSeedMapControl.LayerLabels[i], true, 10, 24); btn.Pressed += () => CT.ApplyButtonTheme(btn, _map.ToggleLayer(idx), 10, 8, 3); _layerBtns[i] = btn; layerBar.AddChild(btn); }
            host.AddChild(layerBar);

            var countsCard = new PanelContainer { AnchorTop = 1f, AnchorBottom = 1f, OffsetLeft = 12, OffsetBottom = -12, OffsetTop = -44, OffsetRight = 600 };
            countsCard.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelDeep, CT.Hairline, 1, 2, 12, 6, 3));
            _countsPill = CT.MakeLabel("LOADING CARTOGRAPHY...", 12, CT.Bone);
            countsCard.AddChild(_countsPill); host.AddChild(countsCard);
            return frame;
        }

        private Control BuildFooterBar()
        {
            var bar = new PanelContainer { CustomMinimumSize = new Vector2(0, 62) };
            bar.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelDeep, CT.Hairline, 1, 0, 24, 10));
            var row = new HBoxContainer();
            var backBtn = CT.MakeNavButton("←  START SCENARIO", false, null, 13);
            backBtn.CustomMinimumSize = new Vector2(200, 40); backBtn.Alignment = HorizontalAlignment.Center;
            backBtn.Pressed += () => BackScenarioRequested?.Invoke();
            var nextBtn = CT.MakeNavButton("NEXT: SURVIVORS  →", true, null, 14);
            nextBtn.CustomMinimumSize = new Vector2(240, 42); nextBtn.Alignment = HorizontalAlignment.Center;
            nextBtn.Pressed += () => NextCreatorRequested?.Invoke(_config);
            row.AddChild(backBtn);
            row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
            row.AddChild(nextBtn); bar.AddChild(row);
            return bar;
        }

        private void SelectSeed(string seedId)
        {
            _config.SeedId = seedId;
            for (var i = 0; i < _seedBtns.Length; i++)
                CT.ApplyButtonTheme(_seedBtns[i], PresetSeeds[i].Equals(seedId, StringComparison.OrdinalIgnoreCase), 11, 8, 4);
            var matchLive = _liveScene != null && GodotTopographicMapCache.NormalizeSeedId(seedId) == GodotTopographicMapCache.NormalizeSeedId(_liveSeedLabel);
            _map.LoadSeed(_repoRoot, seedId, matchLive ? _liveScene : null);
            _countsPill.Text = $"{seedId.ToUpperInvariant()}  //  {_map.CountsText}  ·  Click Town or Home Pin";
            RebuildCatalogForActiveSeed(matchLive);
        }

        private void RebuildCatalogForActiveSeed(bool matchLive)
        {
            _wealthTierIdx = GodotGameStartContract.MatchWealth(_config?.WealthTier).Index;
            _catalog = matchLive && _liveScene != null
                ? GodotGameStartPropertyCatalog.BuildFromScene(_liveScene, _config.SeedId)
                : GodotGameStartPropertyCatalog.BuildFromSeedJson(GodotTopographicMapCache.ResolveSeedJsonPath(_repoRoot, _config.SeedId), _config.SeedId);
            _selectedTown = _catalog.Towns.Count > 0 ? _catalog.Towns[0] : null;
            _selectedProperty = null;
            UpdateGateBanner(); ClearGateHint();
            SelectTown(_selectedTown, zoomMap: false);
        }

        private void SelectTown(GameStartTownEntry town, bool zoomMap)
        {
            _selectedTown = town; ClearGateHint();
            if (town == null)
            {
                _selectedProperty = null; GodotGameStartContract.ClearSelectedProperty(_config); _map.ClearPropertyPins();
                RebuildTownsList(); RebuildHomesList(); UpdateSelectionReadout();
                return;
            }
            _selectedProperty = GodotGameStartPropertyCatalog.PickBestPropertyForTown(town, _wealthTierIdx);
            CommitSelectionToConfig();
            if (zoomMap) _map.FocusOnNormalizedPoint(town.NormX, town.NormZ, 3.0f, town.Name);
            RebuildTownsList(); RebuildHomesList(); PushTownPropertyPins(); UpdateSelectionReadout();
        }

        private void SelectProperty(GameStartPropertyEntry prop, bool focusOnMap)
        {
            if (prop == null) return;
            if (!prop.IsEligibleForWealth(_wealthTierIdx))
            {
                ShowGateHint($"LOCKED · {prop.Address} ({GodotGameStartPropertyCatalog.FormatUsd(prop.AppraisedValueUsd)}) — "
                    + GodotGameStartPropertyCatalog.GetLockedHint(_wealthTierIdx, prop.RequiredWealthTier));
                return;
            }
            ClearGateHint(); _selectedProperty = prop; CommitSelectionToConfig();
            if (focusOnMap) _map.FocusOnNormalizedPoint(prop.NormX, prop.NormZ, 3.6f, prop.TownName);
            RebuildHomesList(); PushTownPropertyPins(); UpdateSelectionReadout();
        }

        private void ReconcileSelectionWithWealth()
        {
            if (_wealthTierIdx <= 0) { _selectedProperty = null; CommitSelectionToConfig(); return; }
            if (_selectedProperty == null || _selectedProperty.TownName != _selectedTown?.Name || !_selectedProperty.IsEligibleForWealth(_wealthTierIdx))
                _selectedProperty = GodotGameStartPropertyCatalog.PickBestPropertyForTown(_selectedTown, _wealthTierIdx);
            CommitSelectionToConfig();
        }

        private void CommitSelectionToConfig()
        {
            if (_selectedProperty != null && _wealthTierIdx >= 1)
            {
                GodotGameStartContract.TrySelectPropertyForConfig(_config, _selectedProperty, out _);
                _config.SpawnNormXZ = ComputeMapNorm(_selectedProperty.WorldX, _selectedProperty.WorldZ);
                return;
            }
            var townName = _selectedTown?.Name ?? "";
            GodotGameStartContract.SetSelectedProperty(_config, -1, townName);
            if (_selectedTown == null) return;
            _config.SpawnPinName = townName;
            _config.SpawnNormXZ = ComputeMapNorm(_selectedTown.CenterX, _selectedTown.CenterZ);
        }

        private void RebuildTownsList()
        {
            ClearChildren(_townsList);
            var count = _catalog?.Towns?.Count ?? 0;
            _townsHeader.Text = $"TOWNS ({count})";
            for (var i = 0; i < count; i++)
            {
                var town = _catalog.Towns[i];
                var sub = _wealthTierIdx <= 0 ? "Starting Town" : $"{town.CountEligible(_wealthTierIdx)}/{town.Properties.Count} eligible";
                var btn = CT.MakeCompactButton($"{town.Name}  ·  {sub}", ReferenceEquals(town, _selectedTown), 11, 27);
                btn.Alignment = HorizontalAlignment.Left; btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                btn.Pressed += () => SelectTown(town, zoomMap: true);
                _townsList.AddChild(btn);
            }
        }

        private void RebuildHomesList()
        {
            ClearChildren(_homesList);
            if (_selectedTown == null) { _homesHeader.Text = "HOMES"; return; }
            var townUpper = _selectedTown.Name.ToUpperInvariant();
            _homesHeader.Text = _wealthTierIdx <= 0
                ? $"HOMES IN {townUpper} (DESTITUTE — NO OWNED HOME)"
                : $"HOMES IN {townUpper} ({_selectedTown.CountEligible(_wealthTierIdx)} UNLOCKED)";

            for (var i = 0; i < _selectedTown.Properties.Count; i++)
            {
                var prop = _selectedTown.Properties[i];
                var eligible = prop.IsEligibleForWealth(_wealthTierIdx);
                var label = $"{prop.Address} · {prop.ArchetypeLabel}   {GodotGameStartPropertyCatalog.FormatUsd(prop.AppraisedValueUsd)}\n{prop.GetWealthGateBadge(_wealthTierIdx)}  ·  {prop.Floors}F  ·  {prop.DistrictLabel}";
                var btn = new Button
                {
                    Text = label, Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(0, 42),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None,
                    MouseDefaultCursorShape = eligible ? CursorShape.PointingHand : CursorShape.Forbidden
                };
                StylePropertyButton(btn, eligible && _selectedProperty?.BuildingIndex == prop.BuildingIndex, eligible, prop.IsExactWealthMatch(_wealthTierIdx));
                btn.Pressed += () => SelectProperty(prop, focusOnMap: false);
                _homesList.AddChild(btn);
            }
        }

        private static void StylePropertyButton(Button btn, bool selected, bool eligible, bool exactMatch)
        {
            if (selected) { CT.ApplyButtonTheme(btn, true, 11, 9, 5); return; }
            if (eligible && !exactMatch) { CT.ApplyButtonTheme(btn, false, 11, 9, 5); return; }
            var slash = eligible ? 3 : 1;
            btn.AddThemeStyleboxOverride("normal", CT.MakeBox(eligible ? ExactMatchBg : LockedBg, eligible ? CT.HpGood : CT.HairlineSoft, 1, 2, 9, 5, slash));
            btn.AddThemeStyleboxOverride("hover", CT.MakeBox(eligible ? ExactMatchHover : LockedHoverBg, eligible ? CT.CrimsonBright : CT.Hairline, 1, 2, 9, 5, slash));
            btn.AddThemeStyleboxOverride("pressed", CT.MakeBox(eligible ? CT.CrimsonFill : LockedHoverBg, eligible ? CT.CrimsonBright : CT.AmberWarn, 1, 2, 9, 5, 2));
            btn.AddThemeColorOverride("font_color", eligible ? CT.Bone : LockedText);
            btn.AddThemeColorOverride("font_hover_color", eligible ? Colors.White : CT.Muted);
            btn.AddThemeColorOverride("font_pressed_color", eligible ? Colors.White : CT.AmberWarn);
            btn.AddThemeFontSizeOverride("font_size", 11);
        }

        private void PushTownPropertyPins()
        {
            _pinBuffer.Clear();
            if (_selectedTown == null) { _map.ClearPropertyPins(); return; }
            for (var i = 0; i < _selectedTown.Properties.Count; i++)
            {
                var p = _selectedTown.Properties[i];
                var norm = ComputeMapNorm(p.WorldX, p.WorldZ);
                var tag = $"{p.Address} · {GodotGameStartPropertyCatalog.FormatUsd(p.AppraisedValueUsd)}";
                _pinBuffer.Add(new MapPropertyPin(p.BuildingIndex, p.Address, p.TownName, tag, norm.X, norm.Y,
                    p.RequiredWealthTier, p.IsEligibleForWealth(_wealthTierIdx), p.IsExactWealthMatch(_wealthTierIdx)));
            }
            var focus = _selectedProperty != null ? ComputeMapNorm(_selectedProperty.WorldX, _selectedProperty.WorldZ) : ComputeMapNorm(_selectedTown.CenterX, _selectedTown.CenterZ);
            _map.SetPropertyPins(_pinBuffer, _selectedProperty?.BuildingIndex ?? -1, focus);
        }

        private void OnMapSiteSelected(string siteName, Vector2 normXZ, string siteType)
        {
            if (_catalog == null || _catalog.Towns.Count == 0) return;
            var town = _catalog.FindTown(siteName) ?? _catalog.FindNearestTown(normXZ.X, normXZ.Y);
            if (town != null) SelectTown(town, zoomMap: true);
        }

        private void OnMapPropertyPinClicked(int buildingIdx)
        {
            var prop = _catalog?.FindPropertyByBuildingIndex(buildingIdx);
            if (prop != null) SelectProperty(prop, focusOnMap: false);
        }

        private void UpdateGateBanner()
        {
            var (text, color) = _wealthTierIdx switch
            {
                0 => ("WEALTH GATE // DESTITUTE · NO OWNED HOME (CHOOSE TOWN)", CT.Muted),
                1 => ("WEALTH GATE // WORKING CLASS · UP TO $220,000", CT.HpGood),
                2 => ("WEALTH GATE // MIDDLE CLASS · UP TO $480,000", CT.AmberWarn),
                _ => ("WEALTH GATE // AFFLUENT ESTATE · UNLIMITED BUDGET", CT.CrimsonBright)
            };
            _gateBanner.Text = text;
            _gateBanner.AddThemeColorOverride("font_color", color);
        }

        private void UpdateSelectionReadout()
        {
            if (_selectedProperty != null && _wealthTierIdx >= 1)
                _selectionReadout.Text = $"Selected Home: {_selectedProperty.Address}, {_selectedProperty.TownName} · {GodotGameStartPropertyCatalog.FormatUsd(_selectedProperty.AppraisedValueUsd)}";
            else if (_selectedTown != null)
                _selectionReadout.Text = _wealthTierIdx <= 0
                    ? $"Starting Town: {_selectedTown.Name} · No Owned Home (Destitute)"
                    : $"Starting Town: {_selectedTown.Name} · No eligible homes";
            else _selectionReadout.Text = "No town available for this seed";
        }

        private void ShowGateHint(string text) { _gateHint.Text = text; _gateHint.Visible = true; }
        private void ClearGateHint() { _gateHint.Text = ""; _gateHint.Visible = false; }
        private Vector2 ComputeMapNorm(float worldX, float worldZ) => new(Math.Clamp(worldX / MathF.Max(1f, _map.WorldWidthM), 0.01f, 0.99f), Math.Clamp(worldZ / MathF.Max(1f, _map.WorldHeightM), 0.01f, 0.99f));
        private static void ClearChildren(Node parent) { for (var i = parent.GetChildCount() - 1; i >= 0; i--) { var ch = parent.GetChild(i); parent.RemoveChild(ch); ch.QueueFree(); } }
        private void SelectMapStyle(int style) { _map.MapStyle = style; HighlightGroup(_styleBtns, style, 10); }
        private void SelectEscalation(int idx) { _config.StageEscalation = EscalationModes[idx]; HighlightGroup(_escalationBtns, idx, 8); }
        private void SelectDensity(int idx) { _config.InfectedDensity = DensityModes[idx]; HighlightGroup(_densityBtns, idx, 8); }
        private void SelectScarcity(int idx) { _config.LootScarcity = ScarcityModes[idx]; HighlightGroup(_scarcityBtns, idx, 8); }
        private static void HighlightGroup(Button[] group, int activeIdx, int padH) { for (var i = 0; i < group.Length; i++) CT.ApplyButtonTheme(group[i], i == activeIdx, 11, padH, 4); }
    }
}
