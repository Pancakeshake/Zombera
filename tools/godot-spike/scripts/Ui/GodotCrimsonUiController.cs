// GodotCrimsonUiController.cs — Production Crimson Containment Gameplay HUD:
// Flush Top Command Bar (F1-F8 SVG nav tabs, [B] Build, Stage/Day/Clock, red speed ||/1x/2x/4x),
// Flush/Minimal collapsible Squad Portrait Deck, in-place Build Mode Catalog swap, and
// edge-to-edge GodotFullBleedPanels host (F1-F8 + contextual Trade/Loot).

using System;
using System.Text;
using Godot;
using Zombera.GodotSpike.Crowd;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCrimsonUiController
    {
        private const float TopBarH = 42f, FlushDeckH = 112f, MinimalDeckH = 46f, BuildDeckH = 64f;

        private static readonly string[] TopNavLabels =
            { "F1 SQUAD", "F2 INV", "F3 CRAFT", "F4 MAP", "F5 MISSIONS", "F6 FORM", "F7 JOBS", "F8 FACTIONS" };
        private static readonly string[] TopNavIcons =
            { "nav-squad.svg", "nav-inventory.svg", "nav-crafting.svg", "nav-map.svg", "nav-missions.svg", "nav-formations.svg", "nav-jobs.svg", "nav-factions.svg" };
        private static readonly string[] DefaultHotbar = { "[1] Knife", "[2] Sidearm", "[3] Rifle", "[4] Bandage", "[5] Ration" };
        private static readonly string[] BuildPieces = { "[1] WOOD WALL", "[2] BARRICADE", "[3] FLOOR DECK", "[4] WATCHTOWER" };
        private static readonly string[] SpeedLabels = { "||", "1x", "2x", "4x" };
        private static readonly float[] SpeedValues = { 0f, 1f, 2f, 4f };

        private readonly Button[] _topNavBtns = new Button[8];
        private readonly Button[] _speedBtns = new Button[4];
        private readonly Button[] _hotbarBtns = new Button[5];
        private readonly Button[] _minHotbarBtns = new Button[5];
        private readonly Button[] _buildPieceBtns = new Button[4];
        private readonly PortraitCard[] _cards = new PortraitCard[4];
        private readonly StringBuilder _statusSb = new(192);

        private CanvasLayer _layer;
        private Control _root, _flushBox, _minimalBox, _buildBox;
        private GodotFullBleedPanels _panels;
        private PanelContainer _bottomDeck;
        private Label _clockLbl, _toastFlush, _toastMin;
        private Button _topBuildBtn, _camBtn, _collapseBtn;
        private ProgressBar _minHp, _minSta, _minFood, _minWater;
        private StyleBoxFlat _hpGoodFill, _hpLowFill;

        private string _repoRoot = @"A:\Zombera", _seedId = "seed-1", _lastClock = "", _lastToast = "";
        private string _cPhase = "", _cClockRaw = "", _cWeapon = "", _cHealthState = "", _cVehSum = "", _cRideSum = "";
        private GodotNewWorldConfig _config = new();
        private int _activePanel = -1, _selectedSlot, _selectedBuild = 1, _activeSpeed = 1, _cDay = -1;
        private int _cHpInt = -1, _cMag = -1, _cCap = -1, _cRes = -1, _cWanted = -1;
        private bool _deckMinimal, _lastBuildMode, _lastHpLow, _cMelee, _cInVeh, _cHorse, _hudArtLoaded;

        private sealed class PortraitCard
        {
            public PanelContainer Card; public TextureRect Portrait;
            public Label NameLbl, RoleLbl; public ProgressBar Hp, Sta, Food, Water;
        }

        public event Action BuildModeToggled;
        public event Action CameraModeToggled;
        public event Action<int> HotbarSlotSelected;
        public event Action<string> ActionRequested;
        public event Action PauseRequested;
        public event Action<float> TimeSpeedChanged;
        public event Action<int> BuildPieceSelected;

        public int ActivePanelIndex => _activePanel;
        public bool IsDeckMinimal => _deckMinimal;
        public bool IsTacticalPaused => _activeSpeed == 0;
        public GodotTacticalSaveState CaptureTacticalState() => _panels?.CaptureTacticalState();
        public void ApplyTacticalState(GodotTacticalSaveState state) => _panels?.ApplyTacticalState(state);
        public void BindOutbreakHeatmap(GodotOutbreakHeatmapBridge bridge) => _panels?.BindOutbreakHeatmap(bridge);
        public void BindLiveWorld(ZomberaMain host) => BindLiveWorldHost(host);

        public bool ToggleTacticalPause()
        {
            SelectTimeSpeed(_activeSpeed == 0 ? 1 : 0);
            return _activeSpeed == 0;
        }

        public void UpdateLeadSurvivorProfile(GodotSurvivorDraft draft)
        {
            if (draft == null) return;
            if (_config?.Household != null)
            {
                if (_config.Household.Count == 0) _config.Household.Add(draft);
                else _config.Household[0] = draft;
            }
            if (_cards[0]?.NameLbl != null) _cards[0].NameLbl.Text = draft.Name;
            if (_cards[0]?.Portrait != null && !string.IsNullOrWhiteSpace(draft.PortraitFile))
                _cards[0].Portrait.Texture = CT.LoadArt(_repoRoot, $"Portraits/{draft.PortraitFile}");
        }

        public void Initialize(Node parent)
        {
            _hpGoodFill = MakeFill(CT.HpGood); _hpLowFill = MakeFill(CT.Crimson);
            _layer = new CanvasLayer { Name = "CrimsonContainmentUi", Layer = 2, Visible = false }; parent.AddChild(_layer);
            _root = new Control { Name = "CrimsonRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
            _root.SetAnchorsPreset(Control.LayoutPreset.FullRect); _layer.AddChild(_root);

            BuildFlushTopBar(_root);
            BuildPanelsHost(_root);
            BuildBottomDeck(_root);
            InitFieldManualOverlay(parent);
            SelectHotbarSlot(0);
            ApplyDeckLayout(false);
        }

        public void ConfigureAssets(string repoRoot, string seedId, GodotNewWorldConfig config)
        {
            _repoRoot = string.IsNullOrWhiteSpace(repoRoot) ? @"A:\Zombera" : repoRoot;
            _seedId = string.IsNullOrWhiteSpace(seedId) ? "seed-1" : seedId;
            _config = config ?? new GodotNewWorldConfig();
            _hudArtLoaded = false; if (_layer != null && _layer.Visible) EnsureHudArtLoaded();
            _panels?.Initialize(_repoRoot, _seedId, _config);
        }

        public void SetVisible(bool visible) { if (_layer != null) _layer.Visible = visible; SyncFieldManualMenuState(visible); if (visible) EnsureHudArtLoaded(); }
        private void EnsureHudArtLoaded() { if (_hudArtLoaded) return; _hudArtLoaded = true; ApplyTopNavIcons(); ApplyBuildCatalogIcons(); RefreshPortraitCardsStatic(); }

        public void TogglePanel(int index)
        {
            if (index < 0 || index > 8) return;
            _activePanel = _activePanel == index ? -1 : index;
            SyncActivePanel();
        }

        public void ToggleTradePanel() => TogglePanel(8);
        public void ClosePanel() { if (_activePanel < 0) return; _activePanel = -1; SyncActivePanel(); }

        public void SelectHotbarSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _hotbarBtns.Length) return;
            _selectedSlot = slotIndex;
            for (var i = 0; i < 5; i++)
            {
                var on = i == _selectedSlot;
                if (_hotbarBtns[i] != null) CT.ApplyButtonTheme(_hotbarBtns[i], on, 11, 8, 4);
                if (_minHotbarBtns[i] != null) CT.ApplyButtonTheme(_minHotbarBtns[i], on, 11, 8, 2);
            }
        }

        public void Refresh(
            GameSimFrame frame, PlaytestStateSnapshot playtest, GodotPhysicsAndNavSystem physNav,
            bool buildMode, bool followCamera, string toast) =>
            UpdateTelemetry(frame, playtest, physNav?.JoltColliderCount ?? 0, physNav?.LastNavBakeMs ?? 0.0, buildMode, followCamera, toast);

        public void UpdateTelemetry(
            GameSimFrame frame, PlaytestStateSnapshot playtest, GodotPhysicsAndNavSystem physNav,
            bool buildMode, bool followCamera, string toast) =>
            UpdateTelemetry(frame, playtest, physNav?.JoltColliderCount ?? 0, physNav?.LastNavBakeMs ?? 0.0, buildMode, followCamera, toast);

        public void UpdateTelemetry(
            GameSimFrame frame, PlaytestStateSnapshot playtest, int joltColliders, double navBakeMs,
            bool buildMode = false, bool followCamera = false, string toast = null)
        {
            if (_root == null) return;
            if (buildMode != _lastBuildMode)
            {
                _lastBuildMode = buildMode;
                if (buildMode && _activePanel >= 0) ClosePanel();
                ApplyDeckLayout(buildMode);
                if (_topBuildBtn != null) CT.ApplyButtonTheme(_topBuildBtn, buildMode, 11, 10, 4);
            }
            RefreshClockAndCamera(frame, followCamera);
            RefreshVitalsAndToast(playtest, toast);
            RefreshHotbarLabels(playtest);
            _panels?.RefreshLiveTelemetry(frame, playtest, joltColliders, navBakeMs);
        }

        private void BuildFlushTopBar(Control root)
        {
            var bar = new PanelContainer
            {
                Name = "FlushTopCommandBar", AnchorLeft = 0f, AnchorRight = 1f,
                AnchorTop = 0f, AnchorBottom = 0f, OffsetTop = 0f, OffsetBottom = TopBarH
            };
            bar.AddThemeStyleboxOverride("panel", MakeEdgeStyle(true)); root.AddChild(bar);
            var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 4); bar.AddChild(row);

            for (var i = 0; i < 8; i++)
            {
                var idx = i; var b = CT.MakeCompactButton(TopNavLabels[i], false, 11, 30);
                b.Pressed += () => TogglePanel(idx); row.AddChild(b); _topNavBtns[i] = b;
            }
            _topBuildBtn = CT.MakeCompactButton("[B] BUILD", false, 11, 30);
            _topBuildBtn.Pressed += () => BuildModeToggled?.Invoke(); row.AddChild(_topBuildBtn);
            row.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });

            _clockLbl = CT.MakeLabel("STAGE I · DAY 1 · 10:30 · INCIPIENT", 11, CT.Bone);
            var pill = new PanelContainer();
            pill.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.Obsidian, CT.Crimson, 1, 2, 8, 3));
            pill.AddChild(_clockLbl); row.AddChild(pill);

            for (var i = 0; i < 4; i++)
            {
                var idx = i; var b = CT.MakeCompactButton(SpeedLabels[i], i == _activeSpeed, 11, 28);
                b.Pressed += () => SelectTimeSpeed(idx); row.AddChild(b); _speedBtns[i] = b;
            }
            _camBtn = CT.MakeCompactButton("[V] RTS", false, 11, 28);
            _camBtn.Pressed += () => CameraModeToggled?.Invoke(); row.AddChild(_camBtn);
            AddFieldManualTopBarButton(row);
            var menu = CT.MakeCompactButton("[ESC] MENU", false, 11, 28);
            menu.Pressed += () => PauseRequested?.Invoke(); row.AddChild(menu);
            ApplyTopNavIcons();
        }

        private void BuildPanelsHost(Control root)
        {
            _panels = new GodotFullBleedPanels();
            _panels.CloseRequested += ClosePanel;
            _panels.ActionRequested += act => ActionRequested?.Invoke(act);
            _panels.StatusToastRequested += ShowLocalStatusToast;
            root.AddChild(_panels); _panels.Initialize(_repoRoot, _seedId, _config);
        }

        private void ShowLocalStatusToast(string msg)
        {
            if (string.IsNullOrWhiteSpace(msg)) return;
            _lastToast = msg;
            if (_toastFlush != null) _toastFlush.Text = msg;
            if (_toastMin != null) _toastMin.Text = msg;
        }

        private void BuildBottomDeck(Control root)
        {
            _bottomDeck = new PanelContainer
            {
                Name = "BottomSquadDeck", AnchorLeft = 0f, AnchorRight = 1f,
                AnchorTop = 1f, AnchorBottom = 1f, OffsetTop = -FlushDeckH, OffsetBottom = 0f
            };
            _bottomDeck.AddThemeStyleboxOverride("panel", MakeEdgeStyle(false)); root.AddChild(_bottomDeck);

            var stack = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            _bottomDeck.AddChild(stack);
            _flushBox = BuildFlushDeck(stack); _minimalBox = BuildMinimalDeck(stack); _buildBox = BuildCatalogBar(stack);

            _collapseBtn = CT.MakeCompactButton("▾ MINIMAL", false, 10, 22);
            _collapseBtn.AnchorLeft = 1f; _collapseBtn.AnchorRight = 1f;
            _collapseBtn.AnchorTop = 0f; _collapseBtn.AnchorBottom = 0f;
            _collapseBtn.OffsetLeft = -96f; _collapseBtn.OffsetRight = -4f;
            _collapseBtn.OffsetTop = 2f; _collapseBtn.OffsetBottom = 24f;
            _collapseBtn.Pressed += () => { _deckMinimal = !_deckMinimal; ApplyDeckLayout(_lastBuildMode); };
            stack.AddChild(_collapseBtn);
            RefreshPortraitCardsStatic();
        }

        private Control BuildFlushDeck(Control p)
        {
            var row = MakeFullRow(p, 10);
            var deck = new HBoxContainer(); deck.AddThemeConstantOverride("separation", 6); row.AddChild(deck);
            for (var i = 0; i < 4; i++) _cards[i] = CreateCard(deck, i == 0);

            var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            right.AddThemeConstantOverride("separation", 6); row.AddChild(right);
            var util = new HBoxContainer(); util.AddThemeConstantOverride("separation", 6); right.AddChild(util);
            _toastFlush = CT.MakeLabel("Ready — F1-F8 Panels | B Build | Space Melee | F Loot", 11, CT.Bone);
            _toastFlush.ClipText = true;
            _toastFlush.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; util.AddChild(_toastFlush);

            var trade = CT.MakeCompactButton("[T] TRADE", false, 11, 26); trade.Pressed += ToggleTradePanel; util.AddChild(trade);
            var loot = CT.MakeCompactButton("[F] LOOT", false, 11, 26); loot.Pressed += () => ActionRequested?.Invoke("inventory.loot"); util.AddChild(loot);
            util.AddChild(new Control { CustomMinimumSize = new Vector2(100f, 0f), MouseFilter = Control.MouseFilterEnum.Ignore });

            var bar = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            bar.AddThemeConstantOverride("separation", 5); right.AddChild(bar);
            FillHotbar(bar, _hotbarBtns, 46);
            return row;
        }

        private Control BuildMinimalDeck(Control p)
        {
            var row = MakeFullRow(p, 8); row.Visible = false;
            _minHp = AddMicroBar(row, "HP", CT.HpGood, 56f); _minSta = AddMicroBar(row, "STA", CT.StaminaCol, 52f);
            _minFood = AddMicroBar(row, "FD", CT.HungerCol, 44f); _minWater = AddMicroBar(row, "H2O", CT.ThirstCol, 44f);
            var bar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            bar.AddThemeConstantOverride("separation", 4); row.AddChild(bar); FillHotbar(bar, _minHotbarBtns, 30);
            _toastMin = CT.MakeLabel("Ready", 11, CT.Bone); _toastMin.ClipText = true;
            _toastMin.CustomMinimumSize = new Vector2(210f, 0f); row.AddChild(_toastMin);
            row.AddChild(new Control { CustomMinimumSize = new Vector2(96f, 0f), MouseFilter = Control.MouseFilterEnum.Ignore });
            return row;
        }

        private Control BuildCatalogBar(Control p)
        {
            var row = MakeFullRow(p, 8); row.Visible = false;
            row.AddChild(CT.MakeLabel("BUILD CATALOG", 12, CT.CrimsonBright));
            for (var i = 0; i < 4; i++)
            {
                var idx = i; var b = CT.MakeCompactButton(BuildPieces[i], i == _selectedBuild, 11, 38);
                b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                b.Pressed += () => SelectBuildPiece(idx); row.AddChild(b); _buildPieceBtns[i] = b;
            }
            row.AddChild(CT.MakeLabel("[R] ROTATE  |  [LMB] PLACE", 11, CT.Muted));
            var exit = CT.MakeCompactButton("[B] EXIT BUILD", true, 11, 36);
            exit.Pressed += () => BuildModeToggled?.Invoke(); row.AddChild(exit);
            return row;
        }

        private PortraitCard CreateCard(HBoxContainer p, bool leader)
        {
            var card = new PanelContainer { CustomMinimumSize = new Vector2(204f, 94f) };
            card.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelCard, leader ? CT.Crimson : CT.Hairline, 1, 2, 6, 6, leader ? 3 : 1));
            p.AddChild(card);
            var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 6); card.AddChild(row);
            var port = new TextureRect { CustomMinimumSize = new Vector2(64f, 64f), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered };
            row.AddChild(port);
            var info = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            info.AddThemeConstantOverride("separation", 2); row.AddChild(info);
            var n = CT.MakeLabel("Survivor", 11, CT.Bone); var r = CT.MakeLabel("LEADER", 10, leader ? CT.CrimsonBright : CT.Muted);
            info.AddChild(n); info.AddChild(r);
            return new PortraitCard { Card = card, Portrait = port, NameLbl = n, RoleLbl = r, Hp = SlimBar(info, CT.HpGood, 100f), Sta = SlimBar(info, CT.StaminaCol, 100f), Food = SlimBar(info, CT.HungerCol, 80f), Water = SlimBar(info, CT.ThirstCol, 92f) };
        }

        private void ApplyTopNavIcons()
        {
            for (var i = 0; i < 8; i++) if (_topNavBtns[i] != null) _topNavBtns[i].Icon = CT.LoadIcon(_repoRoot, TopNavIcons[i], 0.85f);
            if (_topBuildBtn != null) _topBuildBtn.Icon = CT.LoadIcon(_repoRoot, "ui-build.svg", 0.85f);
        }

        private void RefreshPortraitCardsStatic()
        {
            var count = Math.Clamp(_config?.Household?.Count ?? 1, 1, 4);
            for (var i = 0; i < 4; i++)
            {
                var c = _cards[i]; if (c == null) continue;
                c.Card.Visible = i < count; if (i >= count) continue;
                var d = _config.Household[i];
                c.NameLbl.Text = d.Name; c.RoleLbl.Text = d.Role.ToUpperInvariant();
                c.Portrait.Texture = ResolveCardPortrait(i, d);
            }
        }

        private void SyncActivePanel()
        {
            _panels?.ShowPanel(_activePanel);
            for (var i = 0; i < 8; i++) if (_topNavBtns[i] != null) CT.ApplyButtonTheme(_topNavBtns[i], i == _activePanel, 11, 10, 4);
        }

        private void ApplyDeckLayout(bool buildMode)
        {
            if (_bottomDeck == null) return;
            var h = buildMode ? BuildDeckH : (_deckMinimal ? MinimalDeckH : FlushDeckH);
            _bottomDeck.OffsetTop = -h;
            if (_flushBox != null) _flushBox.Visible = !buildMode && !_deckMinimal;
            if (_minimalBox != null) _minimalBox.Visible = !buildMode && _deckMinimal;
            if (_buildBox != null) _buildBox.Visible = buildMode;
            if (_collapseBtn != null) { _collapseBtn.Visible = !buildMode; _collapseBtn.Text = _deckMinimal ? "▴ FLUSH" : "▾ MINIMAL"; }
            _panels?.SetDeckClearance(h);
        }

        private void SelectTimeSpeed(int idx)
        {
            _activeSpeed = idx;
            for (var i = 0; i < 4; i++) CT.ApplyButtonTheme(_speedBtns[i], i == idx, 11, 8, 4);
            TimeSpeedChanged?.Invoke(SpeedValues[idx]);
        }

        private void SelectBuildPiece(int idx)
        {
            _selectedBuild = idx;
            for (var i = 0; i < 4; i++) CT.ApplyButtonTheme(_buildPieceBtns[i], i == idx, 11, 10, 4);
            BuildPieceSelected?.Invoke(idx);
        }

        private void RefreshClockAndCamera(GameSimFrame frame, bool followCamera)
        {
            var rawPhase = frame?.OutbreakPhase ?? "incipient";
            var day = frame?.DayNumber ?? 1;
            var clockRaw = frame?.ClockText ?? "10:30";
            if (_clockLbl != null && (day != _cDay || !string.Equals(clockRaw, _cClockRaw, StringComparison.Ordinal) || !string.Equals(rawPhase, _cPhase, StringComparison.Ordinal)))
            {
                _cDay = day; _cClockRaw = clockRaw; _cPhase = rawPhase;
                var phase = rawPhase.ToUpperInvariant();
                var stage = phase == "SATURATED" ? "STAGE IV" : phase == "ESCALATING" ? "STAGE II" : "STAGE I";
                _lastClock = $"{stage} · DAY {day} · {clockRaw} · {phase}";
                _clockLbl.Text = _lastClock;
            }
            if (_camBtn != null)
            {
                var txt = followCamera ? "[V] FOLLOW" : "[V] RTS";
                if (_camBtn.Text != txt) { _camBtn.Text = txt; CT.ApplyButtonTheme(_camBtn, followCamera, 11, 8, 4); }
            }
        }

        private void RefreshVitalsAndToast(PlaytestStateSnapshot pt, string toast)
        {
            var maxHp = pt?.Health != null && pt.Health.MaxHp > 0.01f ? pt.Health.MaxHp : 100f;
            var hp = pt?.Health != null ? Math.Clamp((pt.Health.Hp / maxHp) * 100f, 0f, 100f) : 100f;
            var sta = pt?.Combat != null ? Math.Clamp(pt.Combat.Stamina, 0f, 100f) : 100f;
            var food = pt?.Needs != null ? Math.Clamp(pt.Needs.FedKcal / 20f, 0f, 100f) : 80f;
            var water = pt?.Needs != null ? Math.Clamp(pt.Needs.Hydration * 100f, 0f, 100f) : 92f;
            var isLow = hp < 35f;

            if (_cards[0] != null)
            {
                _cards[0].Hp.Value = hp; _cards[0].Sta.Value = sta; _cards[0].Food.Value = food; _cards[0].Water.Value = water;
                if (isLow != _lastHpLow) _cards[0].Hp.AddThemeStyleboxOverride("fill", isLow ? _hpLowFill : _hpGoodFill);
            }
            if (_minHp != null)
            {
                _minHp.Value = hp;
                if (isLow != _lastHpLow) _minHp.AddThemeStyleboxOverride("fill", isLow ? _hpLowFill : _hpGoodFill);
            }
            _lastHpLow = isLow;
            if (_minSta != null) _minSta.Value = sta;
            if (_minFood != null) _minFood.Value = food;
            if (_minWater != null) _minWater.Value = water;

            RefreshDeckStatusLine(pt, (int)MathF.Round(hp), ResolveEffectiveHudToast(toast));
        }

        private void RefreshDeckStatusLine(PlaytestStateSnapshot pt, int hpInt, string toast)
        {
            var c = pt?.Combat; var m = pt?.WorldMeta;
            var weapon = c?.EquippedWeaponName ?? "";
            var melee = c?.IsMelee ?? true;
            var mag = c?.MagRounds ?? 0; var cap = c?.MagCapacity ?? 0; var res = c?.ReserveRounds ?? 0;
            var hState = pt?.Health?.HealthState ?? "Healthy";
            var wanted = m?.WantedStars ?? 0;
            var inVeh = m?.InVehicle ?? false; var horse = m?.MountedHorse ?? false;
            var vehSum = inVeh ? (m?.VehicleSummary ?? "") : "";
            var rideSum = !inVeh && horse ? (m?.RidingSummary ?? "") : "";
            var toastClean = toast ?? "";

            if (hpInt == _cHpInt && melee == _cMelee && mag == _cMag && cap == _cCap && res == _cRes
                && wanted == _cWanted && inVeh == _cInVeh && horse == _cHorse
                && string.Equals(weapon, _cWeapon, StringComparison.Ordinal)
                && string.Equals(hState, _cHealthState, StringComparison.Ordinal)
                && string.Equals(vehSum, _cVehSum, StringComparison.Ordinal)
                && string.Equals(rideSum, _cRideSum, StringComparison.Ordinal)
                && string.Equals(toastClean, _lastToast, StringComparison.Ordinal))
                return;

            _cHpInt = hpInt; _cMelee = melee; _cMag = mag; _cCap = cap; _cRes = res;
            _cWanted = wanted; _cInVeh = inVeh; _cHorse = horse;
            _cWeapon = weapon; _cHealthState = hState; _cVehSum = vehSum; _cRideSum = rideSum; _lastToast = toastClean;

            _statusSb.Clear();
            if (!string.IsNullOrEmpty(weapon))
            {
                _statusSb.Append(weapon);
                if (!melee) _statusSb.Append(' ').Append(mag).Append('/').Append(cap).Append(" (").Append(res).Append(')');
                _statusSb.Append(" · ");
            }
            _statusSb.Append("HP ").Append(hpInt).Append("% · ").Append(hState);
            if (wanted > 0) _statusSb.Append(" · ★").Append(wanted);
            if (!string.IsNullOrEmpty(vehSum)) _statusSb.Append(" · ").Append(vehSum);
            else if (!string.IsNullOrEmpty(rideSum)) _statusSb.Append(" · ").Append(rideSum);
            if (!string.IsNullOrEmpty(toastClean)) _statusSb.Append("  |  ").Append(toastClean);

            var line = _statusSb.ToString();
            if (_toastFlush != null) _toastFlush.Text = line;
            if (_toastMin != null) _toastMin.Text = line;
        }

        private void RefreshHotbarLabels(PlaytestStateSnapshot pt)
        {
            var items = pt?.Inventory?.Items;
            for (var i = 0; i < 5; i++)
            {
                var txt = items != null && i < items.Count ? $"[{i + 1}] {items[i].DisplayName}" : DefaultHotbar[i];
                if (_hotbarBtns[i] != null && _hotbarBtns[i].Text != txt) _hotbarBtns[i].Text = txt;
                if (_minHotbarBtns[i] != null && _minHotbarBtns[i].Text != txt) _minHotbarBtns[i].Text = txt;
            }
        }

        private void FillHotbar(HBoxContainer strip, Button[] dst, int minH)
        {
            for (var i = 0; i < 5; i++) { var idx = i; var b = CT.MakeCompactButton(DefaultHotbar[i], i == 0, 11, minH); b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; b.Pressed += () => HotbarSlotSelected?.Invoke(idx); strip.AddChild(b); dst[i] = b; }
        }

        private static HBoxContainer MakeFullRow(Control p, int sep) { var r = new HBoxContainer(); r.SetAnchorsPreset(Control.LayoutPreset.FullRect); r.AddThemeConstantOverride("separation", sep); p.AddChild(r); return r; }

        private static ProgressBar AddMicroBar(HBoxContainer p, string tag, Color fill, float w)
        {
            p.AddChild(CT.MakeLabel(tag, 10, CT.Muted));
            var b = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 100, ShowPercentage = false, CustomMinimumSize = new Vector2(w, 10f) };
            b.AddThemeStyleboxOverride("background", CT.MakeBox(CT.Obsidian, CT.Hairline, 1, 2, 0, 0)); b.AddThemeStyleboxOverride("fill", MakeFill(fill));
            p.AddChild(b); return b;
        }

        private static ProgressBar SlimBar(VBoxContainer p, Color fill, float val)
        {
            var b = new ProgressBar { MinValue = 0, MaxValue = 100, Value = val, ShowPercentage = false, CustomMinimumSize = new Vector2(0f, 6f) };
            b.AddThemeStyleboxOverride("background", CT.MakeBox(CT.Obsidian, CT.HairlineSoft, 1, 1, 0, 0)); b.AddThemeStyleboxOverride("fill", MakeFill(fill));
            p.AddChild(b); return b;
        }

        private static StyleBoxFlat MakeFill(Color c) => new() { BgColor = c, CornerRadiusTopLeft = 1, CornerRadiusTopRight = 1, CornerRadiusBottomLeft = 1, CornerRadiusBottomRight = 1 };

        private static StyleBoxFlat MakeEdgeStyle(bool top) => new()
        {
            BgColor = CT.PanelDeep, BorderColor = CT.Crimson, BorderWidthTop = top ? 0 : 2, BorderWidthBottom = top ? 2 : 0,
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 5, ContentMarginBottom = 5
        };
    }
}
